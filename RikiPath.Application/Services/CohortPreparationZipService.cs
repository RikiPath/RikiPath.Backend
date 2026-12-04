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
    SupabaseFileStorageService storage) : ICohortPreparationZipService
{
    public const long MaxZipBytes = 25L * 1024 * 1024;
    private const long MaxExpandedBytes = 250L * 1024 * 1024;
    private const int MaxEntries = 500;

    public async Task<ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>> ListLevelsAsync(
        CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Forbidden();
        var levels = await uow.CertificateLevels.Query().AsNoTracking()
            .Where(x => !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive
                && x.CertificateType.Name.ToUpper() == "JLPT")
            .Select(x => x.Code.ToUpper()).ToListAsync(ct);
        var result = new List<LevelPreparationZipStatusResponse>();
        foreach (var level in levels.Where(MentorSlotPolicy.IsSupportedClassLevel).Distinct().OrderBy(MentorSlotPolicy.GetJlptRank))
            result.Add(new(level, await storage.LevelPreparationZipExistsAsync(level, ct)));
        return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Success(result);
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
        content.Position = 0;
        await storage.UploadLevelPreparationZipAsync(normalized, content, ct);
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
        var downloadUrl = await storage.GetLevelPreparationZipDownloadUrlAsync(normalized, ct);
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
        if (!ValidZip(content))
            return ApiResponse<CohortPreparationZipResponse>.Fail(
                "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 25 MB / 500 tệp / 250 MB sau giải nén.",
                HttpStatusCode.BadRequest);
        content.Position = 0;
        var storageUrl = await storage.UploadCohortPreparationZipAsync(cohortId, content, ct);
        var downloadUrl = await storage.SignCohortPreparationZipAsync(cohortId, ct);
        return ApiResponse<CohortPreparationZipResponse>.Success(new(
            cohortId, FileName(cohortId), downloadUrl, DateTime.UtcNow.AddSeconds(60), storageUrl));
    }

    public async Task<ApiResponse<CohortPreparationZipResponse>> GetAsync(int cohortId,
        CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(c => c.Id == cohortId).Select(c => new { c.MentorId, c.Level }).FirstOrDefaultAsync(ct);
        if (cohort is null) return ApiResponse<CohortPreparationZipResponse>.NotFound("Không tìm thấy lớp học.");
        var authorized = actor.Role switch
        {
            Role.Admin => true,
            Role.Mentor => cohort.MentorId == actor.Id,
            Role.Learner => await uow.StudyCourses.Query().AsNoTracking().AnyAsync(c =>
                c.CohortId == cohortId && c.LearnerId == actor.Id
                && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                && (c.Status == "Ready" || c.Status == "Active" || c.Status == "Completed"
                    || c.Status == "Transferred"), ct),
            _ => false
        };
        if (!authorized) return ApiResponse<CohortPreparationZipResponse>.Forbidden("Bạn không có quyền tải tài liệu lớp.");
        var downloadUrl = MentorSlotPolicy.IsSupportedClassLevel(cohort.Level)
            ? await storage.GetLevelPreparationZipDownloadUrlAsync(cohort.Level, ct)
            : null;
        downloadUrl ??= await storage.GetCohortPreparationZipDownloadUrlAsync(cohortId, ct);
        if (downloadUrl is null)
            return ApiResponse<CohortPreparationZipResponse>.NotFound("Lớp chưa có ZIP tài liệu chuẩn bị.");
        return ApiResponse<CohortPreparationZipResponse>.Success(new(
            cohortId, FileName(cohortId), downloadUrl, DateTime.UtcNow.AddSeconds(60)));
    }

    private static string FileName(int cohortId) => $"Tai-lieu-chuan-bi-lop-{cohortId}.zip";

    private static bool ValidZip(Stream content)
    {
        if (!content.CanSeek || content.Length is <= 0 or > MaxZipBytes) return false;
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
                if (files > MaxEntries || entry.Length < 0 || entry.Length > MaxExpandedBytes) return false;
                expandedBytes += entry.Length;
                if (expandedBytes > MaxExpandedBytes) return false;
            }
            return files > 0;
        }
        catch (InvalidDataException) { return false; }
        finally { content.Position = 0; }
    }
}
