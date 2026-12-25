using System.IO.Compression;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;
using RikiPath.Domain.Entities;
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
        string? skillFocus = null, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Forbidden();
        var normalizedFocus = CohortSkillFocuses.Normalize(skillFocus);
        if (normalizedFocus is null)
            return ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>.Fail(
                "Trọng tâm lớp học không hợp lệ.", HttpStatusCode.BadRequest);
        var levels = await uow.CertificateLevels.Query().AsNoTracking()
            .Where(x => !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive
                && x.CertificateType.Name.ToUpper() == "JLPT")
            .Select(x => x.Code.ToUpper()).ToListAsync(ct);
        try
        {
            var supabase = RequireSupabaseLevelStorage();
            var result = new List<LevelPreparationZipStatusResponse>();
            foreach (var level in levels.Where(MentorSlotPolicy.IsSupportedClassLevel).Distinct().OrderBy(MentorSlotPolicy.GetJlptRank))
                result.Add(new(level, await supabase.LevelPreparationZipExistsAsync(level, ct, normalizedFocus), normalizedFocus));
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
        string? skillFocus = null, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<LevelPreparationZipStatusResponse>.Forbidden();
        var normalized = level.Trim().ToUpperInvariant();
        if (!await LevelExistsAsync(normalized, ct))
            return ApiResponse<LevelPreparationZipStatusResponse>.NotFound("Không tìm thấy cấp độ lớp hợp lệ.");
        var normalizedFocus = CohortSkillFocuses.Normalize(skillFocus);
        if (normalizedFocus is null)
            return ApiResponse<LevelPreparationZipStatusResponse>.Fail(
                "Trọng tâm lớp học không hợp lệ.", HttpStatusCode.BadRequest);
        if (!ValidZip(content))
            return ApiResponse<LevelPreparationZipStatusResponse>.Fail(
                "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 25 MB / 500 tệp / 250 MB sau giải nén.",
                HttpStatusCode.BadRequest);
        var supabase = RequireSupabaseLevelStorage();
        content.Position = 0;
        await supabase.UploadLevelPreparationZipAsync(normalized, content, ct, normalizedFocus);
        return ApiResponse<LevelPreparationZipStatusResponse>.Success(new(normalized, true, normalizedFocus));
    }

    public async Task<ApiResponse<LevelPreparationZipDownloadResponse>> GetLevelAsync(string level,
        string? skillFocus = null, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<LevelPreparationZipDownloadResponse>.Forbidden();
        var normalized = level.Trim().ToUpperInvariant();
        if (!await LevelExistsAsync(normalized, ct))
            return ApiResponse<LevelPreparationZipDownloadResponse>.NotFound("Không tìm thấy cấp độ lớp hợp lệ.");
        var normalizedFocus = CohortSkillFocuses.Normalize(skillFocus);
        if (normalizedFocus is null)
            return ApiResponse<LevelPreparationZipDownloadResponse>.Fail(
                "Trọng tâm lớp học không hợp lệ.", HttpStatusCode.BadRequest);
        var supabase = RequireSupabaseLevelStorage();
        var downloadUrl = await supabase.GetLevelPreparationZipDownloadUrlAsync(normalized, ct, normalizedFocus);
        if (downloadUrl is null)
            return ApiResponse<LevelPreparationZipDownloadResponse>.NotFound("Cấp độ và trọng tâm này chưa có ZIP tài liệu chuẩn bị.");
        var fileName = string.Equals(normalizedFocus, CohortSkillFocuses.Jlpt, StringComparison.OrdinalIgnoreCase)
            ? $"Tai-lieu-chuan-bi-{normalized}.zip"
            : $"Tai-lieu-chuan-bi-{normalized}-{normalizedFocus}.zip";
        return ApiResponse<LevelPreparationZipDownloadResponse>.Success(new(
            normalized, fileName, downloadUrl, DateTime.UtcNow.AddSeconds(60), normalizedFocus));
    }

    private Task<bool> LevelExistsAsync(string level, CancellationToken ct)
        => !string.IsNullOrWhiteSpace(level)
            ? uow.CertificateLevels.Query().AnyAsync(x => x.Code.ToUpper() == level && !x.IsDeleted
                && !x.CertificateType.IsDeleted && x.CertificateType.IsActive, ct)
            : Task.FromResult(false);

    private static string NormalizePackLevel(string? level)
    {
        if (string.IsNullOrWhiteSpace(level)) return "ALL";
        var normalized = level.Trim().ToUpperInvariant();
        return normalized is "ALL" or "TATCA" ? "ALL" : normalized;
    }

    private static string NormalizePackSkillFocus(string? skillFocus)
    {
        if (string.IsNullOrWhiteSpace(skillFocus)) return CohortSkillFocuses.Jlpt;
        return CohortSkillFocuses.Normalize(skillFocus) ?? skillFocus.Trim();
    }

    private static PreparationMaterialPackResponse ToPackResponse(PreparationMaterialPack pack)
        => new(
            pack.Id,
            pack.Title,
            pack.Description,
            pack.Level,
            pack.SkillFocus,
            pack.FileName,
            pack.SizeBytes,
            pack.IsDefaultForTrack);

    public async Task<ApiResponse<IReadOnlyList<PreparationMaterialPackResponse>>> ListPacksAsync(
        string? level = null, string? skillFocus = null, string? search = null, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<IReadOnlyList<PreparationMaterialPackResponse>>.Forbidden();

        // Tự động đồng bộ các ZIP cấp độ cũ đã có sẵn trên Supabase khi thư viện còn trống.
        if (!await uow.PreparationMaterialPacks.Query().AsNoTracking().AnyAsync(ct))
        {
            await TryImportLegacyLevelZipsAsync(ct);
        }

        IQueryable<PreparationMaterialPack> query = uow.PreparationMaterialPacks.Query().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(level) && !string.Equals(level.Trim(), "ANY", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedLevel = NormalizePackLevel(level);
            query = query.Where(x => x.Level == normalizedLevel);
        }
        if (!string.IsNullOrWhiteSpace(skillFocus) && !string.Equals(skillFocus.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedFocus = NormalizePackSkillFocus(skillFocus);
            query = query.Where(x => x.SkillFocus.ToLower() == normalizedFocus.ToLower());
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim().ToLowerInvariant();
            query = query.Where(x =>
                x.Title.ToLower().Contains(q)
                || (x.Description != null && x.Description.ToLower().Contains(q))
                || x.FileName.ToLower().Contains(q)
                || x.SkillFocus.ToLower().Contains(q));
        }

        var rows = await query
            .OrderByDescending(x => x.IsDefaultForTrack)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        return ApiResponse<IReadOnlyList<PreparationMaterialPackResponse>>.Success(
            rows.Select(ToPackResponse).ToList());
    }

    public async Task<ApiResponse<PreparationMaterialPackResponse>> CreatePackAsync(
        string title, string? description, string? level, string? skillFocus, bool isDefaultForTrack,
        string fileName, Stream content, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<PreparationMaterialPackResponse>.Forbidden();

        var cleanTitle = title?.Trim() ?? string.Empty;
        if (cleanTitle.Length is < 2 or > 200)
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Tên bộ tài liệu phải từ 2 đến 200 ký tự.", HttpStatusCode.BadRequest);

        var cleanDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (cleanDescription is { Length: > 1000 })
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Mô tả bộ tài liệu tối đa 1000 ký tự.", HttpStatusCode.BadRequest);

        var normalizedLevel = NormalizePackLevel(level);
        if (normalizedLevel != "ALL" && !await LevelExistsAsync(normalizedLevel, ct))
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Cấp độ lớp không hợp lệ.", HttpStatusCode.BadRequest);

        var normalizedFocus = NormalizePackSkillFocus(skillFocus);
        if (normalizedFocus.Length is < 1 or > 64)
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Trọng tâm kỹ năng phải từ 1 đến 64 ký tự.", HttpStatusCode.BadRequest);

        if (!ValidZip(content))
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 25 MB / 500 tệp / 250 MB sau giải nén.",
                HttpStatusCode.BadRequest);

        try
        {
            var supabase = RequireSupabaseLevelStorage();
            var fileKey = Guid.NewGuid();
            var objectPath = SupabaseFileStorageService.PreparationLibraryPath(fileKey);
            content.Position = 0;
            var sizeBytes = content.Length;
            await supabase.UploadPreparationLibraryZipAsync(fileKey, content, ct);

            if (isDefaultForTrack)
                await ClearDefaultForTrackAsync(normalizedLevel, normalizedFocus, null, ct);

            var safeFileName = string.IsNullOrWhiteSpace(fileName) ? $"{cleanTitle}.zip" : Path.GetFileName(fileName.Trim());
            if (safeFileName.Length > 255) safeFileName = safeFileName[..255];

            var pack = new PreparationMaterialPack
            {
                Title = cleanTitle,
                Description = cleanDescription,
                Level = normalizedLevel,
                SkillFocus = normalizedFocus,
                FileKey = fileKey,
                ObjectPath = objectPath,
                FileName = safeFileName,
                SizeBytes = sizeBytes,
                IsDefaultForTrack = isDefaultForTrack,
            };
            await uow.PreparationMaterialPacks.AddAsync(pack, ct);
            await uow.SaveChangesAsync(ct);

            return ApiResponse<PreparationMaterialPackResponse>.Success(ToPackResponse(pack));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Không thể tải ZIP lên Supabase. Vui lòng thử lại sau.", HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<PreparationMaterialPackResponse>> UpdatePackAsync(
        int packId, string title, string? description, string? level, string? skillFocus, bool isDefaultForTrack,
        string? fileName, Stream? content, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<PreparationMaterialPackResponse>.Forbidden();

        var pack = await uow.PreparationMaterialPacks.Query()
            .FirstOrDefaultAsync(x => x.Id == packId, ct);
        if (pack is null)
            return ApiResponse<PreparationMaterialPackResponse>.NotFound("Không tìm thấy bộ tài liệu ZIP.");

        var cleanTitle = title?.Trim() ?? string.Empty;
        if (cleanTitle.Length is < 2 or > 200)
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Tên bộ tài liệu phải từ 2 đến 200 ký tự.", HttpStatusCode.BadRequest);

        var cleanDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (cleanDescription is { Length: > 1000 })
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Mô tả bộ tài liệu tối đa 1000 ký tự.", HttpStatusCode.BadRequest);

        var normalizedLevel = NormalizePackLevel(level);
        if (normalizedLevel != "ALL" && !await LevelExistsAsync(normalizedLevel, ct))
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Cấp độ lớp không hợp lệ.", HttpStatusCode.BadRequest);

        var normalizedFocus = NormalizePackSkillFocus(skillFocus);
        if (normalizedFocus.Length is < 1 or > 64)
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Trọng tâm kỹ năng phải từ 1 đến 64 ký tự.", HttpStatusCode.BadRequest);

        try
        {
            if (content is not null)
            {
                if (!ValidZip(content))
                    return ApiResponse<PreparationMaterialPackResponse>.Fail(
                        "ZIP không hợp lệ, rỗng hoặc vượt giới hạn 25 MB / 500 tệp / 250 MB sau giải nén.",
                        HttpStatusCode.BadRequest);

                var supabase = RequireSupabaseLevelStorage();
                var oldPath = pack.ObjectPath;
                var newKey = Guid.NewGuid();
                var newPath = SupabaseFileStorageService.PreparationLibraryPath(newKey);
                content.Position = 0;
                var sizeBytes = content.Length;
                await supabase.UploadPreparationLibraryZipAsync(newKey, content, ct);

                pack.FileKey = newKey;
                pack.ObjectPath = newPath;
                pack.SizeBytes = sizeBytes;
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    var safeName = Path.GetFileName(fileName.Trim());
                    pack.FileName = safeName.Length > 255 ? safeName[..255] : safeName;
                }

                if (!string.IsNullOrWhiteSpace(oldPath)
                    && oldPath.StartsWith("preparation-library/", StringComparison.OrdinalIgnoreCase))
                {
                    try { await supabase.DeletePrivateObjectAsync(oldPath, ct); }
                    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException) { }
                }
            }

            if (isDefaultForTrack)
                await ClearDefaultForTrackAsync(normalizedLevel, normalizedFocus, pack.Id, ct);

            pack.Title = cleanTitle;
            pack.Description = cleanDescription;
            pack.Level = normalizedLevel;
            pack.SkillFocus = normalizedFocus;
            pack.IsDefaultForTrack = isDefaultForTrack;

            uow.PreparationMaterialPacks.Update(pack);
            await uow.SaveChangesAsync(ct);

            return ApiResponse<PreparationMaterialPackResponse>.Success(ToPackResponse(pack));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<PreparationMaterialPackResponse>.Fail(
                "Không thể cập nhật tệp ZIP trên Supabase. Vui lòng thử lại sau.", HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<PreparationMaterialPackDownloadResponse>> DownloadPackAsync(
        int packId, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<PreparationMaterialPackDownloadResponse>.Forbidden();

        var pack = await uow.PreparationMaterialPacks.Query().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == packId, ct);
        if (pack is null)
            return ApiResponse<PreparationMaterialPackDownloadResponse>.NotFound("Không tìm thấy bộ tài liệu ZIP.");

        try
        {
            var supabase = RequireSupabaseLevelStorage();
            var url = await supabase.GetPrivateObjectDownloadUrlAsync(pack.ObjectPath, ct);
            if (url is null)
                return ApiResponse<PreparationMaterialPackDownloadResponse>.NotFound(
                    "Không tìm thấy tệp ZIP trên Supabase.");

            return ApiResponse<PreparationMaterialPackDownloadResponse>.Success(new(
                pack.Id, pack.Title, pack.FileName, url, DateTime.UtcNow.AddSeconds(60)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return ApiResponse<PreparationMaterialPackDownloadResponse>.Fail(
                "Không thể tạo liên kết tải ZIP lúc này.", HttpStatusCode.BadGateway);
        }
    }

    public async Task<ApiResponse<object>> DeletePackAsync(int packId, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<object>.Forbidden();

        var pack = await uow.PreparationMaterialPacks.Query()
            .FirstOrDefaultAsync(x => x.Id == packId, ct);
        if (pack is null)
            return ApiResponse<object>.NotFound("Không tìm thấy bộ tài liệu ZIP.");

        var objectPath = pack.ObjectPath;
        uow.PreparationMaterialPacks.Remove(pack);
        await uow.SaveChangesAsync(ct);

        if (!string.IsNullOrWhiteSpace(objectPath)
            && objectPath.StartsWith("preparation-library/", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var supabase = RequireSupabaseLevelStorage();
                await supabase.DeletePrivateObjectAsync(objectPath, ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException) { }
        }

        return ApiResponse<object>.Success(new { id = packId, deleted = true });
    }

    private async Task ClearDefaultForTrackAsync(string level, string skillFocus, int? excludePackId, CancellationToken ct)
    {
        var existingDefaults = await uow.PreparationMaterialPacks.Query()
            .Where(x => x.Level == level
                && x.SkillFocus.ToLower() == skillFocus.ToLower()
                && x.IsDefaultForTrack
                && (!excludePackId.HasValue || x.Id != excludePackId.Value))
            .ToListAsync(ct);
        foreach (var item in existingDefaults)
        {
            item.IsDefaultForTrack = false;
            uow.PreparationMaterialPacks.Update(item);
        }
    }

    private async Task TryImportLegacyLevelZipsAsync(CancellationToken ct)
    {
        try
        {
            var supabase = levelStorage is { IsConfigured: true } ? levelStorage : storage as SupabaseFileStorageService;
            if (supabase is not { IsConfigured: true }) return;

            var levels = await uow.CertificateLevels.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive
                    && x.CertificateType.Name.ToUpper() == "JLPT")
                .Select(x => x.Code.ToUpper()).ToListAsync(ct);

            var added = false;

            foreach (var lvl in levels
                .Where(MentorSlotPolicy.IsSupportedClassLevel)
                .Distinct()
                .OrderBy(MentorSlotPolicy.GetJlptRank))
            {
                if (!await supabase.LevelPreparationZipExistsAsync(lvl, ct, CohortSkillFocuses.Jlpt))
                    continue;
                await uow.PreparationMaterialPacks.AddAsync(new PreparationMaterialPack
                {
                    Title = $"Tài liệu bài học JLPT {lvl}",
                    Description = $"Bộ tài liệu ZIP chuẩn bị theo cấp độ JLPT {lvl}.",
                    Level = lvl,
                    SkillFocus = CohortSkillFocuses.Jlpt,
                    FileKey = Guid.NewGuid(),
                    ObjectPath = $"level-preparation/{lvl}/materials.zip",
                    FileName = $"Tai-lieu-chuan-bi-{lvl}.zip",
                    SizeBytes = 0,
                    IsDefaultForTrack = true,
                }, ct);
                added = true;
            }

            if (added) await uow.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            // Bỏ qua nếu Supabase tạm không truy cập được khi đồng bộ tự động.
        }
    }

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
        var (level, skillFocus, packId, authError) = await AuthorizeReadAsync(cohortId, ct);
        if (authError is not null)
            return authError;
        try
        {
            var supabase = levelStorage is { IsConfigured: true } ? levelStorage : storage as SupabaseFileStorageService;
            if (supabase is { IsConfigured: true })
            {
                // 1) Ưu tiên bộ tài liệu ZIP đã gắn trực tiếp với lớp học (FK PreparationMaterialPackId)
                PreparationMaterialPack? libraryPack = null;
                if (packId.HasValue)
                {
                    libraryPack = await uow.PreparationMaterialPacks.Query().AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == packId.Value, ct);
                }

                // 2) Nếu lớp chưa gắn riêng, lấy bộ ZIP mặc định/mới nhất theo (Level, SkillFocus) rồi fallback JLPT
                if (libraryPack is null && !string.IsNullOrWhiteSpace(level))
                {
                    var normalizedLevel = level!.Trim().ToUpperInvariant();
                    var normalizedFocus = CohortSkillFocuses.Normalize(skillFocus) ?? CohortSkillFocuses.Jlpt;

                    libraryPack = await uow.PreparationMaterialPacks.Query().AsNoTracking()
                        .Where(x => x.Level == normalizedLevel && x.SkillFocus.ToLower() == normalizedFocus.ToLower())
                        .OrderByDescending(x => x.IsDefaultForTrack)
                        .ThenByDescending(x => x.Id)
                        .FirstOrDefaultAsync(ct);
                    if (libraryPack is null && !string.Equals(normalizedFocus, CohortSkillFocuses.Jlpt, StringComparison.OrdinalIgnoreCase))
                    {
                        libraryPack = await uow.PreparationMaterialPacks.Query().AsNoTracking()
                            .Where(x => x.Level == normalizedLevel && x.SkillFocus.ToLower() == CohortSkillFocuses.Jlpt.ToLower())
                            .OrderByDescending(x => x.IsDefaultForTrack)
                            .ThenByDescending(x => x.Id)
                            .FirstOrDefaultAsync(ct);
                    }
                }

                if (libraryPack is not null)
                {
                    var packUrl = await supabase.GetPrivateObjectDownloadUrlAsync(libraryPack.ObjectPath, ct);
                    if (packUrl is not null)
                        return ApiResponse<CohortPreparationZipResponse>.Success(new(
                            cohortId, libraryPack.FileName, packUrl, DateTime.UtcNow.AddSeconds(60), null, libraryPack.SizeBytes > 0 ? libraryPack.SizeBytes : null));
                }

                // 3) Fallback đường dẫn cũ theo cấp độ trên Supabase
                if (MentorSlotPolicy.IsSupportedClassLevel(level))
                {
                    var normalizedLevel = level!.Trim().ToUpperInvariant();
                    var normalizedFocus = CohortSkillFocuses.Normalize(skillFocus) ?? CohortSkillFocuses.Jlpt;
                    var levelDownloadUrl = await supabase.GetLevelPreparationZipDownloadUrlAsync(normalizedLevel, ct, normalizedFocus);
                    if (levelDownloadUrl is null && !string.Equals(normalizedFocus, CohortSkillFocuses.Jlpt, StringComparison.OrdinalIgnoreCase))
                        levelDownloadUrl = await supabase.GetLevelPreparationZipDownloadUrlAsync(normalizedLevel, ct, CohortSkillFocuses.Jlpt);
                    if (levelDownloadUrl is not null)
                        return ApiResponse<CohortPreparationZipResponse>.Success(new(
                            cohortId, FileName(cohortId), levelDownloadUrl, DateTime.UtcNow.AddSeconds(60)));
                }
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
        var (_, _, _, authError) = await AuthorizeReadAsync(cohortId, ct);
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

    private async Task<(string? Level, string? SkillFocus, int? PreparationMaterialPackId, ApiResponse<CohortPreparationZipResponse>? Error)> AuthorizeReadAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(c => c.Id == cohortId).Select(c => new { c.MentorId, c.Status, c.Level, c.SkillFocus, c.PreparationMaterialPackId }).FirstOrDefaultAsync(ct);
        if (cohort is null)
            return (null, null, null, ApiResponse<CohortPreparationZipResponse>.NotFound("Không tìm thấy lớp học."));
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
            ? (cohort.Level, cohort.SkillFocus, cohort.PreparationMaterialPackId, null)
            : (null, null, null, ApiResponse<CohortPreparationZipResponse>.Forbidden("Bạn không có quyền tải tài liệu lớp."));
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
