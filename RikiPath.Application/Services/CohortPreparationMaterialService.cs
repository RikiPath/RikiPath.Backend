using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed class CohortPreparationMaterialService(
    IUnitOfWork uow,
    IClaimService claims,
    IFileStorageService storage,
    IDataProtectionProvider? dataProtection = null) : ICohortPreparationMaterialService
{
    public const string LegacyMaterialKey = "legacy";
    private static readonly Regex UploadIdRegex = new("^[0-9a-f]{32}$", RegexOptions.Compiled);
    private static readonly TimeSpan DraftLifetime = TimeSpan.FromHours(6);
    private static readonly TimeSpan TempSessionExpiry = TimeSpan.FromHours(6);

    private sealed record UploadSessionMeta(
        string UploadId,
        int UserId,
        int? CohortId,
        string FileName,
        string Extension,
        long SizeBytes,
        long ChunkSizeBytes,
        int TotalChunks,
        DateTime CreatedAtUtc);

    private ITimeLimitedDataProtector DraftProtector => (dataProtection
        ?? throw new InvalidOperationException("Dịch vụ bảo vệ tệp tài liệu chưa được cấu hình."))
        .CreateProtector("RikiPath.CohortPreparationMaterial.Draft.v1")
        .ToTimeLimitedDataProtector();

    public Task<ApiResponse<CohortMaterialUploadInitResponse>> InitDraftUploadAsync(
        string? fileName, long sizeBytes, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return Task.FromResult(ApiResponse<CohortMaterialUploadInitResponse>.Forbidden());

        return Task.FromResult(CreateUploadSession(actor.Id, cohortId: null, fileName, sizeBytes));
    }

    public Task<ApiResponse<CohortMaterialUploadChunkResponse>> UploadDraftChunkAsync(
        string uploadId, int chunkIndex, Stream chunkStream, long chunkLength, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return Task.FromResult(ApiResponse<CohortMaterialUploadChunkResponse>.Forbidden());

        return SaveUploadChunkAsync(actor.Id, cohortId: null, uploadId, chunkIndex, chunkStream, chunkLength, ct);
    }

    public Task<ApiResponse<CohortMaterialUploadSessionStatusResponse>> GetUploadSessionStatusAsync(
        string uploadId, int? cohortId, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return Task.FromResult(ApiResponse<CohortMaterialUploadSessionStatusResponse>.Forbidden());

        if (!TryLoadSession(uploadId, actor.Id, cohortId, out var meta, out var sessionDir, out var error))
            return Task.FromResult(ApiResponse<CohortMaterialUploadSessionStatusResponse>.Fail(error!, HttpStatusCode.BadRequest));

        var uploaded = ListUploadedChunkIndices(sessionDir, meta!.TotalChunks);
        return Task.FromResult(ApiResponse<CohortMaterialUploadSessionStatusResponse>.Success(
            new CohortMaterialUploadSessionStatusResponse(
                meta.UploadId, meta.FileName, meta.SizeBytes, meta.ChunkSizeBytes, meta.TotalChunks, uploaded)));
    }

    public async Task<ApiResponse<CohortPreparationDraftResponse>> CompleteDraftUploadAsync(
        string uploadId, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<CohortPreparationDraftResponse>.Forbidden();

        if (!TryLoadSession(uploadId, actor.Id, expectedCohortId: null, out var meta, out var sessionDir, out var error))
            return ApiResponse<CohortPreparationDraftResponse>.Fail(error!, HttpStatusCode.BadRequest);

        try
        {
            var assembledPath = await AssembleAndValidateAsync(sessionDir, meta!, ct);
            if (!assembledPath.Ok)
                return ApiResponse<CohortPreparationDraftResponse>.Fail(assembledPath.Error!, HttpStatusCode.BadRequest);

            var fileKey = Guid.NewGuid();
            var objectPath = $"cohort-preparation/drafts/{actor.Id}/{fileKey:N}{meta!.Extension}";
            string storageRef;
            await using (var fs = new FileStream(assembledPath.FilePath!, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                storageRef = await storage.UploadPrivateObjectAsync(objectPath, fs, assembledPath.ContentType!, ct);
            }

            var ticket = new CohortDraftMaterialTicket(
                actor.Id,
                fileKey,
                storageRef,
                objectPath,
                assembledPath.SanitizedFileName!,
                assembledPath.ContentType!,
                meta.SizeBytes);

            var draftToken = DraftProtector.Protect(JsonSerializer.Serialize(ticket), DraftLifetime);
            return ApiResponse<CohortPreparationDraftResponse>.Success(
                new CohortPreparationDraftResponse(
                    draftToken, ticket.FileName, ticket.ContentType, ticket.SizeBytes));
        }
        catch (InvalidOperationException ex)
        {
            return ApiResponse<CohortPreparationDraftResponse>.Fail(ex.Message, HttpStatusCode.BadGateway);
        }
        catch (HttpRequestException)
        {
            return ApiResponse<CohortPreparationDraftResponse>.Fail(
                "Không thể lưu tài liệu lên kho lưu trữ. Vui lòng thử lại.",
                HttpStatusCode.BadGateway);
        }
        finally
        {
            TryDeleteDirectory(sessionDir);
        }
    }

    public async Task<ApiResponse<bool>> DiscardDraftAsync(string draftToken, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<bool>.Forbidden();

        if (!TryUnprotectDraft(draftToken, actor.Id, out var ticket))
            return ApiResponse<bool>.Fail("Mã tệp nháp không hợp lệ hoặc đã hết hạn.", HttpStatusCode.BadRequest);

        var alreadyPersisted = await uow.StudyCohortPreparationMaterials.Query().AsNoTracking()
            .AnyAsync(x => x.FileKey == ticket!.FileKey || x.ObjectPath == ticket.ObjectPath, ct);
        if (alreadyPersisted)
            return ApiResponse<bool>.Conflict("Tài liệu đã được gắn vào lớp học nên không thể hủy.");

        try
        {
            await storage.DeletePrivateObjectAsync(ticket!.ObjectPath, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or ArgumentException)
        {
            return ApiResponse<bool>.Fail("Chưa xóa được tệp tạm trên kho lưu trữ.", HttpStatusCode.BadGateway);
        }

        return ApiResponse<bool>.Success(true);
    }

    public bool TryValidateDraftTokens(
        IReadOnlyList<string>? tokens, int adminUserId,
        out List<CohortDraftMaterialTicket> tickets, out string? errorMessage)
    {
        tickets = [];
        errorMessage = null;
        if (tokens is null || tokens.Count == 0)
            return true;

        if (tokens.Count > CohortPreparationMaterialPolicy.MaxMaterialsPerCohort)
        {
            errorMessage = $"Mỗi lớp chỉ được đính kèm tối đa {CohortPreparationMaterialPolicy.MaxMaterialsPerCohort} tệp tài liệu.";
            return false;
        }

        var seenKeys = new HashSet<Guid>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawToken in tokens)
        {
            if (string.IsNullOrWhiteSpace(rawToken) || !TryUnprotectDraft(rawToken, adminUserId, out var ticket))
            {
                errorMessage = "Có tệp tài liệu chưa tải lên xong hoặc phiên tải lên đã hết hạn. Vui lòng tải lại tệp.";
                return false;
            }
            if (!seenKeys.Add(ticket!.FileKey))
            {
                errorMessage = $"Tệp tài liệu '{ticket.FileName}' bị trùng lặp trong yêu cầu.";
                return false;
            }
            var dedupKey = $"{ticket.FileName}|{ticket.SizeBytes}";
            if (!seenNames.Add(dedupKey))
            {
                errorMessage = $"Tệp tài liệu '{ticket.FileName}' bị trùng lặp.";
                return false;
            }
            tickets.Add(ticket);
        }
        return true;
    }

    public async Task<ApiResponse<CohortPreparationMaterialListResponse>> ListAsync(
        int cohortId, CancellationToken ct = default)
    {
        if (await AuthorizeReadAsync(cohortId, ct) is { } authError)
            return ApiResponse<CohortPreparationMaterialListResponse>.Fail(authError.Message, authError.Status);

        var rows = await uow.StudyCohortPreparationMaterials.Query().AsNoTracking()
            .Where(x => x.CohortId == cohortId)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .ToListAsync(ct);

        var items = new List<CohortPreparationMaterialItemResponse>(rows.Count);
        foreach (var row in rows)
        {
            items.Add(new CohortPreparationMaterialItemResponse(
                row.FileKey,
                row.FileName,
                row.ContentType,
                row.SizeBytes,
                row.SortOrder,
                IsLegacy: false,
                DownloadUrl: MaterialDownloadPath(cohortId, row.FileKey.ToString("N")),
                row.CreatedAtUtc));
        }

        var hasLegacyReference = rows.Any(r =>
            string.Equals(r.ObjectPath, LegacyObjectPath(cohortId), StringComparison.Ordinal));
        if (!hasLegacyReference && items.Count == 0)
        {
            try
            {
                var legacyInfo = await storage.GetCohortPreparationZipInfoAsync(cohortId, ct);
                if (legacyInfo is not null)
                {
                    items.Add(new CohortPreparationMaterialItemResponse(
                        Guid.Empty,
                        $"Tai-lieu-chuan-bi-lop-{cohortId}.zip",
                        "application/zip",
                        legacyInfo.SizeBytes ?? 0,
                        0,
                        IsLegacy: true,
                        DownloadUrl: MaterialDownloadPath(cohortId, LegacyMaterialKey),
                        DateTime.UtcNow));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                return ApiResponse<CohortPreparationMaterialListResponse>.Fail(
                    "Không thể kiểm tra danh sách tài liệu của lớp lúc này.",
                    HttpStatusCode.BadGateway);
            }
        }

        var totalBytes = items.Sum(x => Math.Max(0, x.SizeBytes));
        return ApiResponse<CohortPreparationMaterialListResponse>.Success(
            new CohortPreparationMaterialListResponse(cohortId, items, items.Count, totalBytes));
    }

    public async Task<ApiResponse<CohortMaterialUploadInitResponse>> InitCohortUploadAsync(
        int cohortId, string? fileName, long sizeBytes, CancellationToken ct = default)
    {
        if (await EnsureAdminCanEditCohortAsync(cohortId, ct) is { } editError)
            return ApiResponse<CohortMaterialUploadInitResponse>.Fail(editError.Message, editError.Status);

        var currentCount = await uow.StudyCohortPreparationMaterials.Query().AsNoTracking()
            .CountAsync(x => x.CohortId == cohortId, ct);
        if (currentCount >= CohortPreparationMaterialPolicy.MaxMaterialsPerCohort)
        {
            return ApiResponse<CohortMaterialUploadInitResponse>.Fail(
                $"Mỗi lớp chỉ hỗ trợ tối đa {CohortPreparationMaterialPolicy.MaxMaterialsPerCohort} tệp tài liệu.",
                HttpStatusCode.BadRequest);
        }

        var actor = claims.GetUserClaim();
        return CreateUploadSession(actor.Id, cohortId, fileName, sizeBytes);
    }

    public async Task<ApiResponse<CohortMaterialUploadChunkResponse>> UploadCohortChunkAsync(
        int cohortId, string uploadId, int chunkIndex, Stream chunkStream, long chunkLength, CancellationToken ct = default)
    {
        if (await EnsureAdminCanEditCohortAsync(cohortId, ct) is { } editError)
            return ApiResponse<CohortMaterialUploadChunkResponse>.Fail(editError.Message, editError.Status);

        var actor = claims.GetUserClaim();
        return await SaveUploadChunkAsync(actor.Id, cohortId, uploadId, chunkIndex, chunkStream, chunkLength, ct);
    }

    public async Task<ApiResponse<CohortPreparationMaterialItemResponse>> CompleteCohortUploadAsync(
        int cohortId, string uploadId, Guid? replaceFileKey, bool replaceLegacy, CancellationToken ct = default)
    {
        if (await EnsureAdminCanEditCohortAsync(cohortId, ct) is { } editError)
            return ApiResponse<CohortPreparationMaterialItemResponse>.Fail(editError.Message, editError.Status);

        var actor = claims.GetUserClaim();
        if (!TryLoadSession(uploadId, actor.Id, cohortId, out var meta, out var sessionDir, out var error))
            return ApiResponse<CohortPreparationMaterialItemResponse>.Fail(error!, HttpStatusCode.BadRequest);

        string? uploadedObjectPath = null;
        string? objectToDeleteAfterCommit = null;
        try
        {
            var assembled = await AssembleAndValidateAsync(sessionDir, meta!, ct);
            if (!assembled.Ok)
                return ApiResponse<CohortPreparationMaterialItemResponse>.Fail(assembled.Error!, HttpStatusCode.BadRequest);

            var existingRows = await uow.StudyCohortPreparationMaterials.Query()
                .Where(x => x.CohortId == cohortId)
                .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
                .ToListAsync(ct);

            // Preserve any unmigrated legacy ZIP when Admin appends new files to a legacy cohort.
            if (existingRows.Count == 0 && !replaceLegacy)
            {
                var legacyInfo = await storage.GetCohortPreparationZipInfoAsync(cohortId, ct);
                if (legacyInfo is not null)
                {
                    var legacyPath = LegacyObjectPath(cohortId);
                    var importedLegacy = new StudyCohortPreparationMaterial
                    {
                        CohortId = cohortId,
                        FileKey = Guid.NewGuid(),
                        StorageReference = legacyPath,
                        ObjectPath = legacyPath,
                        FileName = $"Tai-lieu-chuan-bi-lop-{cohortId}.zip",
                        ContentType = "application/zip",
                        SizeBytes = Math.Clamp(legacyInfo.SizeBytes ?? 1, 1, CohortPreparationMaterialPolicy.MaxFileBytes),
                        SortOrder = 0,
                        UploadedByUserId = actor.Id,
                        CreatedAtUtc = DateTime.UtcNow,
                        UpdatedAtUtc = DateTime.UtcNow,
                    };
                    await uow.StudyCohortPreparationMaterials.AddAsync(importedLegacy, ct);
                    existingRows.Add(importedLegacy);
                }
            }

            StudyCohortPreparationMaterial? targetReplace = null;
            if (replaceFileKey.HasValue && replaceFileKey.Value != Guid.Empty)
            {
                targetReplace = existingRows.FirstOrDefault(x => x.FileKey == replaceFileKey.Value);
                if (targetReplace is null)
                    return ApiResponse<CohortPreparationMaterialItemResponse>.NotFound("Không tìm thấy tài liệu cần thay thế.");
            }
            else if (existingRows.Count >= CohortPreparationMaterialPolicy.MaxMaterialsPerCohort)
            {
                return ApiResponse<CohortPreparationMaterialItemResponse>.Fail(
                    $"Mỗi lớp chỉ hỗ trợ tối đa {CohortPreparationMaterialPolicy.MaxMaterialsPerCohort} tệp tài liệu.",
                    HttpStatusCode.BadRequest);
            }

            var fileKey = Guid.NewGuid();
            var objectPath = $"cohort-preparation/{cohortId}/{fileKey:N}{meta!.Extension}";
            string storageRef;
            await using (var fs = new FileStream(assembled.FilePath!, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                storageRef = await storage.UploadPrivateObjectAsync(objectPath, fs, assembled.ContentType!, ct);
            }
            uploadedObjectPath = objectPath;

            var now = DateTime.UtcNow;
            StudyCohortPreparationMaterial savedRow;
            if (targetReplace is not null)
            {
                if (!string.Equals(targetReplace.ObjectPath, LegacyObjectPath(cohortId), StringComparison.Ordinal))
                    objectToDeleteAfterCommit = targetReplace.ObjectPath;

                targetReplace.StorageReference = storageRef;
                targetReplace.ObjectPath = objectPath;
                targetReplace.FileName = assembled.SanitizedFileName!;
                targetReplace.ContentType = assembled.ContentType!;
                targetReplace.SizeBytes = meta.SizeBytes;
                targetReplace.UploadedByUserId = actor.Id;
                targetReplace.UpdatedAtUtc = now;
                uow.StudyCohortPreparationMaterials.Update(targetReplace);
                savedRow = targetReplace;
            }
            else
            {
                if (replaceLegacy)
                    objectToDeleteAfterCommit = LegacyObjectPath(cohortId);

                var nextOrder = existingRows.Count > 0 ? existingRows.Max(x => x.SortOrder) + 1 : 0;
                savedRow = new StudyCohortPreparationMaterial
                {
                    CohortId = cohortId,
                    FileKey = fileKey,
                    StorageReference = storageRef,
                    ObjectPath = objectPath,
                    FileName = assembled.SanitizedFileName!,
                    ContentType = assembled.ContentType!,
                    SizeBytes = meta.SizeBytes,
                    SortOrder = nextOrder,
                    UploadedByUserId = actor.Id,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };
                await uow.StudyCohortPreparationMaterials.AddAsync(savedRow, ct);
            }

            await uow.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(objectToDeleteAfterCommit))
            {
                try { await storage.DeletePrivateObjectAsync(objectToDeleteAfterCommit, ct); }
                catch { /* Best-effort cleanup of replaced blob */ }
            }

            return ApiResponse<CohortPreparationMaterialItemResponse>.Success(
                new CohortPreparationMaterialItemResponse(
                    savedRow.FileKey,
                    savedRow.FileName,
                    savedRow.ContentType,
                    savedRow.SizeBytes,
                    savedRow.SortOrder,
                    IsLegacy: false,
                    DownloadUrl: MaterialDownloadPath(cohortId, savedRow.FileKey.ToString("N")),
                    savedRow.CreatedAtUtc));
        }
        catch (InvalidOperationException ex)
        {
            await SafeDeleteUploadedObjectAsync(uploadedObjectPath, ct);
            return ApiResponse<CohortPreparationMaterialItemResponse>.Fail(ex.Message, HttpStatusCode.BadGateway);
        }
        catch (HttpRequestException)
        {
            await SafeDeleteUploadedObjectAsync(uploadedObjectPath, ct);
            return ApiResponse<CohortPreparationMaterialItemResponse>.Fail(
                "Không thể lưu tài liệu chuẩn bị lên kho lưu trữ.",
                HttpStatusCode.BadGateway);
        }
        finally
        {
            TryDeleteDirectory(sessionDir);
        }
    }

    public async Task<ApiResponse<bool>> DeleteMaterialAsync(
        int cohortId, string materialKey, CancellationToken ct = default)
    {
        if (await EnsureAdminCanEditCohortAsync(cohortId, ct) is { } editError)
            return ApiResponse<bool>.Fail(editError.Message, editError.Status);

        if (string.Equals(materialKey, LegacyMaterialKey, StringComparison.OrdinalIgnoreCase))
        {
            var legacyPath = LegacyObjectPath(cohortId);
            try { await storage.DeletePrivateObjectAsync(legacyPath, ct); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                return ApiResponse<bool>.Fail("Không thể xóa tài liệu khỏi kho lưu trữ.", HttpStatusCode.BadGateway);
            }
            return ApiResponse<bool>.Success(true);
        }

        if (!Guid.TryParse(materialKey, out var fileKey))
            return ApiResponse<bool>.Fail("Mã tài liệu không hợp lệ.", HttpStatusCode.BadRequest);

        var row = await uow.StudyCohortPreparationMaterials.Query()
            .FirstOrDefaultAsync(x => x.CohortId == cohortId && x.FileKey == fileKey, ct);
        if (row is null)
            return ApiResponse<bool>.NotFound("Không tìm thấy tài liệu cần xóa.");

        var objectPath = row.ObjectPath;
        uow.StudyCohortPreparationMaterials.Remove(row);
        await uow.SaveChangesAsync(ct);

        try { await storage.DeletePrivateObjectAsync(objectPath, ct); }
        catch { /* Row removed cleanly; orphan storage cleanup is non-fatal */ }

        return ApiResponse<bool>.Success(true);
    }

    public async Task<ApiResponse<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(
        int cohortId, string materialKey, CancellationToken ct = default)
    {
        if (await AuthorizeReadAsync(cohortId, ct) is { } authError)
            return ApiResponse<(Stream Content, string ContentType, string FileName)>.Fail(authError.Message, authError.Status);

        try
        {
            if (string.Equals(materialKey, LegacyMaterialKey, StringComparison.OrdinalIgnoreCase))
            {
                var legacy = await storage.OpenCohortPreparationZipAsync(cohortId, ct);
                if (legacy is null)
                    return ApiResponse<(Stream Content, string ContentType, string FileName)>.NotFound("Không tìm thấy tài liệu chuẩn bị.");
                return ApiResponse<(Stream Content, string ContentType, string FileName)>.Success(
                    (legacy.Content, legacy.ContentType, $"Tai-lieu-chuan-bi-lop-{cohortId}.zip"));
            }

            if (!Guid.TryParse(materialKey, out var fileKey))
                return ApiResponse<(Stream Content, string ContentType, string FileName)>.Fail("Mã tài liệu không hợp lệ.", HttpStatusCode.BadRequest);

            var row = await uow.StudyCohortPreparationMaterials.Query().AsNoTracking()
                .FirstOrDefaultAsync(x => x.CohortId == cohortId && x.FileKey == fileKey, ct);
            if (row is null)
                return ApiResponse<(Stream Content, string ContentType, string FileName)>.NotFound("Không tìm thấy tài liệu chuẩn bị.");

            var file = await storage.OpenPrivateObjectAsync(row.ObjectPath, ct);
            if (file is null)
                return ApiResponse<(Stream Content, string ContentType, string FileName)>.NotFound("Tệp tài liệu không còn tồn tại trong kho lưu trữ.");

            return ApiResponse<(Stream Content, string ContentType, string FileName)>.Success(
                (file.Content, string.IsNullOrWhiteSpace(row.ContentType) ? file.ContentType : row.ContentType, row.FileName));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<(Stream Content, string ContentType, string FileName)>.Fail(
                "Không thể tải tệp tài liệu chuẩn bị lúc này.",
                HttpStatusCode.BadGateway);
        }
    }

    private async Task<(string Message, HttpStatusCode Status)?> EnsureAdminCanEditCohortAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ("Bạn không có quyền chỉnh sửa tài liệu lớp học.", HttpStatusCode.Forbidden);

        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(c => c.Id == cohortId)
            .Select(c => new { c.Status })
            .FirstOrDefaultAsync(ct);

        if (cohort is null)
            return ("Không tìm thấy lớp học.", HttpStatusCode.NotFound);

        if (cohort.Status is "Cancelled" or "Completed")
            return ("Lớp đã kết thúc hoặc bị hủy; không thể chỉnh sửa tài liệu.", HttpStatusCode.Conflict);

        return null;
    }

    private async Task<(string Message, HttpStatusCode Status)?> AuthorizeReadAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(c => c.Id == cohortId)
            .Select(c => new { c.MentorId, c.Status })
            .FirstOrDefaultAsync(ct);

        if (cohort is null)
            return ("Không tìm thấy lớp học.", HttpStatusCode.NotFound);

        var authorized = actor.Role switch
        {
            Role.Admin => true,
            Role.Mentor => (cohort.Status != "Draft" && cohort.MentorId == actor.Id)
                || await uow.StudyCohortMentorInvitations.Query().AsNoTracking().AnyAsync(
                    i => i.CohortId == cohortId && i.MentorId == actor.Id
                        && (i.Status == StudyCohortMentorInvitation.Pending
                            || i.Status == StudyCohortMentorInvitation.Accepted),
                    ct),
            Role.Learner => await uow.StudyCourses.Query().AsNoTracking().AnyAsync(c =>
                c.CohortId == cohortId && c.LearnerId == actor.Id
                && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                && (c.Status == "Ready" || c.Status == "Active" || c.Status == "Completed"
                    || c.Status == "Transferred"), ct),
            _ => false
        };

        return authorized ? null : ("Bạn không có quyền truy cập tài liệu lớp học.", HttpStatusCode.Forbidden);
    }

    private ApiResponse<CohortMaterialUploadInitResponse> CreateUploadSession(
        int userId, int? cohortId, string? fileName, long sizeBytes)
    {
        if (!CohortPreparationMaterialPolicy.TryValidateMetadata(fileName, sizeBytes, out var cleanName, out var ext, out var error))
            return ApiResponse<CohortMaterialUploadInitResponse>.Fail(error, HttpStatusCode.BadRequest);

        CleanupExpiredSessions();

        var uploadId = Guid.NewGuid().ToString("N");
        var chunkSize = CohortPreparationMaterialPolicy.ChunkSizeBytes;
        var totalChunks = (int)((sizeBytes + chunkSize - 1) / chunkSize);
        var sessionDir = SessionDirectory(uploadId);
        Directory.CreateDirectory(sessionDir);

        var meta = new UploadSessionMeta(
            uploadId, userId, cohortId, cleanName, ext, sizeBytes, chunkSize, totalChunks, DateTime.UtcNow);
        File.WriteAllText(Path.Combine(sessionDir, "meta.json"), JsonSerializer.Serialize(meta));

        return ApiResponse<CohortMaterialUploadInitResponse>.Success(
            new CohortMaterialUploadInitResponse(uploadId, chunkSize, totalChunks));
    }

    private async Task<ApiResponse<CohortMaterialUploadChunkResponse>> SaveUploadChunkAsync(
        int userId, int? cohortId, string uploadId, int chunkIndex, Stream chunkStream, long chunkLength, CancellationToken ct)
    {
        if (!TryLoadSession(uploadId, userId, cohortId, out var meta, out var sessionDir, out var error))
            return ApiResponse<CohortMaterialUploadChunkResponse>.Fail(error!, HttpStatusCode.BadRequest);

        if (chunkIndex < 0 || chunkIndex >= meta!.TotalChunks)
            return ApiResponse<CohortMaterialUploadChunkResponse>.Fail("Chỉ số phân đoạn tải lên không hợp lệ.", HttpStatusCode.BadRequest);

        var expectedLength = chunkIndex < meta.TotalChunks - 1
            ? meta.ChunkSizeBytes
            : meta.SizeBytes - (meta.ChunkSizeBytes * (meta.TotalChunks - 1));

        if (chunkLength != expectedLength)
            return ApiResponse<CohortMaterialUploadChunkResponse>.Fail("Kích thước phân đoạn tải lên không khớp.", HttpStatusCode.BadRequest);

        var finalPath = ChunkFilePath(sessionDir, chunkIndex);
        var tempPath = $"{finalPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            long written = 0;
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await chunkStream.ReadAsync(buffer, ct)) > 0)
                {
                    written += read;
                    if (written > expectedLength)
                        return ApiResponse<CohortMaterialUploadChunkResponse>.Fail("Dữ liệu phân đoạn vượt quá kích thước khai báo.", HttpStatusCode.BadRequest);
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                await fs.FlushAsync(ct);
            }

            if (written != expectedLength)
            {
                TryDeleteFile(tempPath);
                return ApiResponse<CohortMaterialUploadChunkResponse>.Fail("Phân đoạn tải lên bị thiếu dữ liệu.", HttpStatusCode.BadRequest);
            }

            File.Move(tempPath, finalPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }

        var uploadedCount = ListUploadedChunkIndices(sessionDir, meta.TotalChunks).Count;
        return ApiResponse<CohortMaterialUploadChunkResponse>.Success(
            new CohortMaterialUploadChunkResponse(meta.UploadId, chunkIndex, uploadedCount, meta.TotalChunks));
    }

    private static async Task<(bool Ok, string? FilePath, string? ContentType, string? SanitizedFileName, string? Error)>
        AssembleAndValidateAsync(string sessionDir, UploadSessionMeta meta, CancellationToken ct)
    {
        for (var i = 0; i < meta.TotalChunks; i++)
        {
            if (!File.Exists(ChunkFilePath(sessionDir, i)))
                return (false, null, null, null, "Tệp tải lên chưa đầy đủ các phần dữ liệu. Vui lòng thử tải lại.");
        }

        var assembledPath = Path.Combine(sessionDir, "assembled.bin");
        await using (var target = new FileStream(assembledPath, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            var buffer = new byte[81920];
            for (var i = 0; i < meta.TotalChunks; i++)
            {
                await using var part = new FileStream(ChunkFilePath(sessionDir, i), FileMode.Open, FileAccess.Read, FileShare.Read,
                    81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                int read;
                while ((read = await part.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            await target.FlushAsync(ct);
        }

        await using var verifyStream = new FileStream(assembledPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (verifyStream.Length != meta.SizeBytes)
            return (false, null, null, null, "Tổng dung lượng tệp sau khi ghép không khớp với tệp ban đầu.");

        if (!CohortPreparationMaterialPolicy.TryValidateStream(verifyStream, meta.FileName,
            out var contentType, out var sanitizedName, out var error))
        {
            return (false, null, null, null, error);
        }

        return (true, assembledPath, contentType, sanitizedName, null);
    }

    private bool TryUnprotectDraft(string token, int expectedAdminId, out CohortDraftMaterialTicket? ticket)
    {
        ticket = null;
        try
        {
            ticket = JsonSerializer.Deserialize<CohortDraftMaterialTicket>(DraftProtector.Unprotect(token));
            return ticket is not null
                && ticket.AdminUserId == expectedAdminId
                && ticket.FileKey != Guid.Empty
                && ticket.SizeBytes is > 0 and <= CohortPreparationMaterialPolicy.MaxFileBytes
                && !string.IsNullOrWhiteSpace(ticket.ObjectPath)
                && ticket.ObjectPath.StartsWith($"cohort-preparation/drafts/{expectedAdminId}/", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    private static bool TryLoadSession(
        string uploadId, int expectedUserId, int? expectedCohortId,
        out UploadSessionMeta? meta, out string sessionDir, out string? error)
    {
        meta = null;
        sessionDir = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(uploadId) || !UploadIdRegex.IsMatch(uploadId))
        {
            error = "Phiên tải lên không hợp lệ.";
            return false;
        }

        sessionDir = SessionDirectory(uploadId);
        var metaPath = Path.Combine(sessionDir, "meta.json");
        if (!File.Exists(metaPath))
        {
            error = "Phiên tải lên không tồn tại hoặc đã hết hạn.";
            return false;
        }

        try
        {
            meta = JsonSerializer.Deserialize<UploadSessionMeta>(File.ReadAllText(metaPath));
        }
        catch (JsonException)
        {
            error = "Thông tin phiên tải lên bị lỗi.";
            return false;
        }

        if (meta is null || meta.UserId != expectedUserId || meta.CohortId != expectedCohortId)
        {
            error = "Bạn không có quyền thao tác với phiên tải lên này.";
            return false;
        }

        if (DateTime.UtcNow - meta.CreatedAtUtc > TempSessionExpiry)
        {
            TryDeleteDirectory(sessionDir);
            error = "Phiên tải lên đã hết hạn. Vui lòng thử tải lại tệp.";
            return false;
        }

        return true;
    }

    private async Task SafeDeleteUploadedObjectAsync(string? objectPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(objectPath)) return;
        try { await storage.DeletePrivateObjectAsync(objectPath, ct); }
        catch { /* Non-fatal cleanup */ }
    }

    private static List<int> ListUploadedChunkIndices(string sessionDir, int totalChunks)
    {
        var result = new List<int>();
        for (var i = 0; i < totalChunks; i++)
        {
            if (File.Exists(ChunkFilePath(sessionDir, i)))
                result.Add(i);
        }
        return result;
    }

    private static string SessionRoot()
        => Path.Combine(Path.GetTempPath(), "rikipath-cohort-upload-sessions");

    private static string SessionDirectory(string uploadId)
        => Path.Combine(SessionRoot(), uploadId);

    private static string ChunkFilePath(string sessionDir, int chunkIndex)
        => Path.Combine(sessionDir, string.Create(CultureInfo.InvariantCulture, $"chunk_{chunkIndex:D5}.part"));

    private static string LegacyObjectPath(int cohortId)
        => $"cohort-preparation/{cohortId}/materials.zip";

    private static string MaterialDownloadPath(int cohortId, string key)
        => $"/api/study-courses/cohorts/{cohortId}/preparation-materials/{key}/download";

    private static void CleanupExpiredSessions()
    {
        try
        {
            var root = SessionRoot();
            if (!Directory.Exists(root)) return;
            var cutoff = DateTime.UtcNow - TempSessionExpiry;
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                if (Directory.GetCreationTimeUtc(dir) < cutoff)
                    TryDeleteDirectory(dir);
            }
        }
        catch { /* Opportunistic temp cleanup */ }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* Ignore temp delete errors */ }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) File.Delete(path); }
        catch { /* Ignore temp delete errors */ }
    }
}
