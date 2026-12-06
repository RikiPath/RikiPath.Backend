using System.IO.Compression;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;
using RikiPath.Domain.Enums;
using RikiPath.Domain.MentorScheduling;

namespace RikiPath.Application.Services;

public sealed class CohortPreparationZipService(IUnitOfWork uow, IClaimService claims,
    IFileStorageService storage, SupabaseFileStorageService? levelStorage = null) : ICohortPreparationZipService
{
    public const long MaxZipBytes = 25L * 1024 * 1024;
    private const long MaxExpandedBytes = 250L * 1024 * 1024;
    private const int MaxEntries = 500;
    public const long MaxCohortZipBytes = CohortPreparationMaterialPolicy.MaxFileBytes;
    private const long MaxCohortExpandedBytes = CohortPreparationMaterialPolicy.MaxZipExpandedBytes;
    private const int MaxCohortEntries = CohortPreparationMaterialPolicy.MaxZipEntries;

    private SupabaseFileStorageService RequireSupabaseLevelStorage()
        => levelStorage is { IsConfigured: true }
            ? levelStorage
            : (storage as SupabaseFileStorageService)
                ?? throw new InvalidOperationException("Supabase chưa được cấu hình cho tài liệu theo cấp độ.");

    public async Task<ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>> ListLevelsAsync(
        CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Forbidden();
        var levels = await uow.CertificateLevels.Query().AsNoTracking()
            .Where(x => !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive
                && x.CertificateType.Name.ToUpper() == "JLPT")
            .Select(x => x.Code.ToUpper()).ToListAsync(ct);
        try
        {
            var supabase = RequireSupabaseLevelStorage();
            var result = new List<LevelPreparationZipStatusResponse>();
            foreach (var level in levels.Where(MentorSlotPolicy.IsSupportedClassLevel).Distinct().OrderBy(MentorSlotPolicy.GetJlptRank))
                result.Add(new(level, await supabase.LevelPreparationZipExistsAsync(level, ct)));
            return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Success(result);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Fail(
                "Không thể kiểm tra ZIP bài học theo cấp độ trên Supabase. Vui lòng thử lại.",
                HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<LevelPreparationZipStatusResponse>> UploadLevelAsync(string level, Stream content,
        CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<LevelPreparationZipStatusResponse>.Forbidden();
        var normalized = level.Trim().ToUpperInvariant();
        if (!await LevelExistsAsync(normalized, ct))
            return ApiResponse<LevelPreparationZipStatusResponse>.NotFound("Không tìm thấy cấp độ lớp hợp lệ.");
        if (!ValidZip(content))
            return ApiResponse<LevelPreparationZipStatusResponse>.Fail(
                "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 25 MB / 500 tệp / 250 MB sau giải nén.",
                HttpStatusCode.BadRequest);
        var supabase = RequireSupabaseLevelStorage();
        content.Position = 0;
        await supabase.UploadLevelPreparationZipAsync(normalized, content, ct);
        return ApiResponse<LevelPreparationZipStatusResponse>.Success(new(normalized, true));
    }

    public async Task<ApiResponse<LevelPreparationZipDownloadResponse>> GetLevelAsync(string level,
        CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<LevelPreparationZipDownloadResponse>.Forbidden();
        var normalized = level.Trim().ToUpperInvariant();
        if (!await LevelExistsAsync(normalized, ct))
            return ApiResponse<LevelPreparationZipDownloadResponse>.NotFound("Không tìm thấy cấp độ lớp hợp lệ.");
        var supabase = RequireSupabaseLevelStorage();
        var downloadUrl = await supabase.GetLevelPreparationZipDownloadUrlAsync(normalized, ct);
        if (downloadUrl is null)
            return ApiResponse<LevelPreparationZipDownloadResponse>.NotFound("Cấp độ này chưa có ZIP tài liệu chuẩn bị.");
        return ApiResponse<LevelPreparationZipDownloadResponse>.Success(new(
            normalized, $"Tai-lieu-chuan-bi-{normalized}.zip", downloadUrl, DateTime.UtcNow.AddSeconds(60)));
    }

    private Task<bool> LevelExistsAsync(string level, CancellationToken ct)
        => MentorSlotPolicy.IsSupportedClassLevel(level)
            ? uow.CertificateLevels.Query().AnyAsync(x => x.Code.ToUpper() == level && !x.IsDeleted
                && !x.CertificateType.IsDeleted && x.CertificateType.IsActive
                && x.CertificateType.Name.ToUpper() == "JLPT", ct)
            : Task.FromResult(false);

    public async Task<ApiResponse<CohortPreparationZipResponse>> UploadAsync(int cohortId, Stream content,
        CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin) return ApiResponse<CohortPreparationZipResponse>.Forbidden();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(c => c.Id == cohortId).Select(c => new { c.Status }).FirstOrDefaultAsync(ct);
        if (cohort is null) return ApiResponse<CohortPreparationZipResponse>.NotFound("Không tìm thấy lớp học.");
        if (cohort.Status is "Cancelled" or "Completed")
            return ApiResponse<CohortPreparationZipResponse>.Conflict("Lớp đã kết thúc hoặc bị hủy; không thể cập nhật tài liệu.");
        if (!IsValidZip(content))
            return ApiResponse<CohortPreparationZipResponse>.Fail(
                "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 100 MB / 2000 tệp / 500 MB sau giải nén.",
                HttpStatusCode.BadRequest);
        try
        {
            content.Position = 0;
            var sizeBytes = content.Length;
            var storageUrl = await storage.UploadCohortPreparationZipAsync(cohortId, content, ct);
            var downloadUrl = await storage.SignCohortPreparationZipAsync(cohortId, ct);
            return ApiResponse<CohortPreparationZipResponse>.Success(new(
                cohortId, FileName(cohortId), downloadUrl, DateTime.UtcNow.AddSeconds(60), storageUrl, sizeBytes));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<CohortPreparationZipResponse>.Fail(
                "Không thể lưu tệp ZIP tài liệu chuẩn bị. Vui lòng thử lại sau.",
                HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<CohortPreparationZipResponse>> UploadValidatedForNewCohortAsync(int cohortId, Stream content,
        CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin) return ApiResponse<CohortPreparationZipResponse>.Forbidden();
        if (!IsValidZip(content))
            return ApiResponse<CohortPreparationZipResponse>.Fail(
                "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 100 MB / 2000 tệp / 500 MB sau giải nén.",
                HttpStatusCode.BadRequest);
        try
        {
            content.Position = 0;
            var sizeBytes = content.Length;
            var storageUrl = await storage.UploadCohortPreparationZipAsync(cohortId, content, ct);
            var downloadUrl = await storage.SignCohortPreparationZipAsync(cohortId, ct);
            return ApiResponse<CohortPreparationZipResponse>.Success(new(
                cohortId, FileName(cohortId), downloadUrl, DateTime.UtcNow.AddSeconds(60), storageUrl, sizeBytes));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<CohortPreparationZipResponse>.Fail(
                "Không thể lưu tệp ZIP tài liệu chuẩn bị. Vui lòng thử lại sau.",
                HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<CohortPreparationZipResponse>> GetAsync(int cohortId,
        CancellationToken ct = default)
    {
        var (level, authError) = await AuthorizeReadAsync(cohortId, ct);
        if (authError is not null)
            return authError;
        try
        {
            var supabase = levelStorage is { IsConfigured: true } ? levelStorage : storage as SupabaseFileStorageService;
            if (supabase is { IsConfigured: true } && MentorSlotPolicy.IsSupportedClassLevel(level))
            {
                var levelDownloadUrl = await supabase.GetLevelPreparationZipDownloadUrlAsync(level!, ct);
                if (levelDownloadUrl is not null)
                    return ApiResponse<CohortPreparationZipResponse>.Success(new(
                        cohortId, FileName(cohortId), levelDownloadUrl, DateTime.UtcNow.AddSeconds(60)));
            }

            var info = await storage.GetCohortPreparationZipInfoAsync(cohortId, ct);
            if (info is null)
                return ApiResponse<CohortPreparationZipResponse>.NotFound("Lớp chưa có ZIP tài liệu chuẩn bị.");
            return ApiResponse<CohortPreparationZipResponse>.Success(new(
                cohortId, FileName(cohortId), info.DownloadUrl, DateTime.UtcNow.AddSeconds(60), null, info.SizeBytes));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<CohortPreparationZipResponse>.Fail(
                "Không thể kiểm tra tệp tài liệu chuẩn bị lúc này.",
                HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(int cohortId,
        CancellationToken ct = default)
    {
        var (_, authError) = await AuthorizeReadAsync(cohortId, ct);
        if (authError is not null)
        {
            return ApiResponse<(Stream Content, string ContentType, string FileName)>.Fail(
                authError.ErrorMessage ?? "Bạn không có quyền tải tài liệu lớp.",
                (HttpStatusCode)authError.StatusCode);
        }
        try
        {
            var file = await storage.OpenCohortPreparationZipAsync(cohortId, ct);
            if (file is null)
                return ApiResponse<(Stream Content, string ContentType, string FileName)>.NotFound("Lớp chưa có ZIP tài liệu chuẩn bị.");
            return ApiResponse<(Stream Content, string ContentType, string FileName)>.Success(
                (file.Content, file.ContentType, FileName(cohortId)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<(Stream Content, string ContentType, string FileName)>.Fail(
                "Không thể tải tệp tài liệu chuẩn bị lúc này.",
                HttpStatusCode.BadGateway);
        }
    }

    private async Task<(string? Level, ApiResponse<CohortPreparationZipResponse>? Error)> AuthorizeReadAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(c => c.Id == cohortId).Select(c => new { c.MentorId, c.Status, c.Level }).FirstOrDefaultAsync(ct);
        if (cohort is null)
            return (null, ApiResponse<CohortPreparationZipResponse>.NotFound("Không tìm thấy lớp học."));
        var authorized = actor.Role switch
        {
            Role.Admin => true,
            Role.Mentor => (cohort.Status != "Draft" && cohort.MentorId == actor.Id)
                || await uow.StudyCohortMentorInvitations.Query().AsNoTracking().AnyAsync(
                    i => i.CohortId == cohortId && i.MentorId == actor.Id
                        && (i.Status == Domain.Entities.StudyCohortMentorInvitation.Pending
                            || i.Status == Domain.Entities.StudyCohortMentorInvitation.Accepted),
                    ct),
            Role.Learner => await uow.StudyCourses.Query().AsNoTracking().AnyAsync(c =>
                c.CohortId == cohortId && c.LearnerId == actor.Id
                && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                && (c.Status == "Ready" || c.Status == "Active" || c.Status == "Completed"
                    || c.Status == "Transferred"), ct),
            _ => false
        };
        return authorized
            ? (cohort.Level, null)
            : (null, ApiResponse<CohortPreparationZipResponse>.Forbidden("Bạn không có quyền tải tài liệu lớp."));
    }

    private static string FileName(int cohortId) => $"Tai-lieu-chuan-bi-lop-{cohortId}.zip";

    private static bool ValidZip(Stream content)
        => ValidZipWithinLimits(content, MaxZipBytes, MaxEntries, MaxExpandedBytes);

    public static bool IsValidZip(Stream content)
        => ValidZipWithinLimits(content, MaxCohortZipBytes, MaxCohortEntries, MaxCohortExpandedBytes);

    private static bool ValidZipWithinLimits(Stream content, long maxZipBytes, int maxEntries, long maxExpandedBytes)
    {
        if (!content.CanSeek || content.Length <= 0 || content.Length > maxZipBytes) return false;
        try
        {
            content.Position = 0;
            using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            var files = 0;
            long expandedBytes = 0;
            foreach (var entry in archive.Entries)
            {
                var path = entry.FullName.Replace('\\', '/');
                if (path.StartsWith('/') || Path.IsPathRooted(path)
                    || path.Split('/').Any(part => part is "." or ".." || part.Contains(':'))) return false;
                if (string.IsNullOrEmpty(entry.Name)) continue;
                files++;
                if (files > maxEntries || entry.Length < 0 || entry.Length > maxExpandedBytes) return false;
                expandedBytes += entry.Length;
                if (expandedBytes > maxExpandedBytes) return false;
            }
            return files > 0;
        }
        catch (InvalidDataException) { return false; }
        finally { content.Position = 0; }
    }
}
