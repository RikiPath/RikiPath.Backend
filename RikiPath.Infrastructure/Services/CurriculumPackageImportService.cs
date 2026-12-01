using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RikiPath.Application;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;
using RikiPath.Application.Services;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Imports the RikiPath Unified Content V2 + N5–N2 Resource ZIP packages strictly as Draft items
/// in dependency order with deterministic identity keys, idempotent duplicate detection, and asset upload.
/// </summary>
public sealed class CurriculumPackageImportService(
    IUnitOfWork unitOfWork,
    IFileStorageService fileStorage,
    IConfiguration configuration,
    ILogger<CurriculumPackageImportService> logger,
    IContentAudioTranscriptionService? audioTranscriptions = null) : ICurriculumPackageImportService
{
    private const string SystemZipName = "RIKIPATH_SYSTEM_INTEGRATION.zip";
    private const string SourceTypeTag = "CurriculumV2";
    private const string PendingRightsStatus = "Pending";
    private static readonly string[] SupportedLevels = ["N5", "N4", "N3", "N2"];
    private static readonly JsonSerializerOptions PascalJson = new();
    private static readonly Regex PythonListRegex = new(@"^\[(.*)\]$", RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly (string FileName, string? LevelCode)[] ExpectedArchives =
    [
        (SystemZipName, null),
        ("RIKIPATH_N5_RESOURCES.zip", "N5"),
        ("RIKIPATH_N4_RESOURCES.zip", "N4"),
        ("RIKIPATH_N3_RESOURCES.zip", "N3"),
        ("RIKIPATH_N2_RESOURCES.zip", "N2"),
    ];

    public async Task<ApiResponse<CurriculumPackageInventoryResponse>> GetInventoryAsync(CancellationToken cancellationToken)
    {
        var root = FindResourcesDirectory();
        var response = new CurriculumPackageInventoryResponse
        {
            PackageRootFound = root is not null,
            PackageRootDisplay = root is null ? null : Path.GetFileName(root),
        };

        if (root is null)
        {
            response.Warnings.Add("Không tìm thấy thư mục resources chứa gói dữ liệu RIKIPATH_SYSTEM_INTEGRATION.zip.");
            return ApiResponse<CurriculumPackageInventoryResponse>.Success(response);
        }

        foreach (var (fileName, levelCode) in ExpectedArchives)
        {
            var fullPath = Path.Combine(root, fileName);
            response.Archives.Add(InspectArchive(fullPath, fileName, levelCode));
        }

        var systemZipPath = Path.Combine(root, SystemZipName);
        if (!File.Exists(systemZipPath))
        {
            response.Warnings.Add($"Thiếu tệp chính {SystemZipName}.");
            return ApiResponse<CurriculumPackageInventoryResponse>.Success(response);
        }

        var dbSnapshot = await LoadDatabaseSnapshotAsync(cancellationToken);
        using var systemZip = ZipFile.OpenRead(systemZipPath);
        var entries = IndexSafeEntries(systemZip);

        var assetRows = LoadAssetMappings(systemZip, entries);
        var srsNodes = ReadJsonArray(systemZip, entries, "01_CORE_COMPATIBLE_DATA/GLOBAL/srs_card_templates.json");
        response.TotalGlobalSrsTemplates = srsNodes.Count;

        foreach (var lvl in SupportedLevels)
        {
            dbSnapshot.LevelIdByCode.TryGetValue(lvl, out var levelId);
            var topics = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/topics.json");
            var lessons = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/lessons.json");
            var vocabs = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/vocabulary.json");
            var kanjis = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/kanji.json");
            var grammars = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/grammar_patterns.json");
            var practices = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/practice_exercises.json");
            var mocks = ReadJsonArray(systemZip, entries, $"01_CORE_COMPATIBLE_DATA/{lvl}/mock_tests_public.json");

            var lessonCountByTopic = lessons
                .GroupBy(l => Str(l, "topicExternalId") ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var levelAssets = assetRows.Where(a => a.Level.Equals(lvl, StringComparison.OrdinalIgnoreCase)).ToList();
            var levelSrsCount = srsNodes.Count(s => string.Equals(Str(s, "firstIntroducedLevel"), lvl, StringComparison.OrdinalIgnoreCase));

            response.Levels.Add(new CurriculumPackageLevelSummary
            {
                LevelCode = lvl,
                CertificateLevelId = levelId > 0 ? levelId : null,
                TopicCount = topics.Count,
                LessonCount = lessons.Count,
                VocabularyCount = vocabs.Count,
                KanjiCount = kanjis.Count,
                GrammarCount = grammars.Count,
                PracticeExerciseCount = practices.Count,
                MockTestCount = mocks.Count,
                AudioCount = levelAssets.Count(a => a.AssetType.Contains("WAV", StringComparison.OrdinalIgnoreCase)),
                ImageCount = levelAssets.Count(a => a.AssetType.Contains("IMAGE", StringComparison.OrdinalIgnoreCase)),
                SrsTemplateCount = levelSrsCount,
            });

            foreach (var t in topics.OrderBy(x => IntVal(x, "orderIndex")))
            {
                var topicCode = Str(t, "externalStableId") ?? "";
                var chapterLessons = lessonCountByTopic.GetValueOrDefault(topicCode) ?? [];
                var publishedCount = 0;
                var draftCount = 0;

                foreach (var cl in chapterLessons)
                {
                    var extId = Str(cl, "externalStableId") ?? "";
                    var title = Truncate(Str(cl, "titleVi") ?? extId, 300);
                    var prov = $"{SourceTypeTag}:{extId}";
                    if (dbSnapshot.Lessons.Any(l =>
                        l.SourceProvenance == prov ||
                        (levelId > 0 && l.CertificateLevelId == levelId && l.Title.Equals(title, StringComparison.OrdinalIgnoreCase))))
                    {
                        publishedCount++;
                    }
                    else if (dbSnapshot.OpenOrApprovedRowKeys.Contains((ImportEntityType.Lesson, extId)))
                    {
                        draftCount++;
                    }
                }

                response.Chapters.Add(new CurriculumPackageChapterInfo
                {
                    LevelCode = lvl,
                    TopicCode = topicCode,
                    OrderIndex = IntVal(t, "orderIndex"),
                    TitleVi = Str(t, "titleVi") ?? topicCode,
                    TitleJa = Str(t, "titleJa"),
                    Description = Str(t, "description"),
                    LessonCount = chapterLessons.Count,
                    ExistingPublishedLessonCount = publishedCount,
                    ExistingDraftCount = draftCount,
                });
            }
        }

        return ApiResponse<CurriculumPackageInventoryResponse>.Success(response);
    }

    public async Task<ApiResponse<CurriculumPackagePreviewResponse>> PreviewAsync(
        CurriculumPackagePreviewRequest request,
        CancellationToken cancellationToken)
    {
        var root = FindResourcesDirectory();
        if (root is null || !File.Exists(Path.Combine(root, SystemZipName)))
            return ApiResponse<CurriculumPackagePreviewResponse>.Fail("Không tìm thấy gói giáo trình hợp lệ trong thư mục resources.");

        var scope = NormalizeScope(request.Levels, request.TopicCodes, request.MockTestIds,
            request.IncludeLessons, request.IncludeVocabKanjiGrammar, request.IncludePracticeExercises,
            request.IncludeSrsTemplates, request.IncludeMockTests, request.UploadAssets);

        var built = await BuildPackageCandidatesAsync(root, scope, uploadAssets: false, actorUserId: 0, cancellationToken);

        var pageSize = Math.Clamp(request.PageSize <= 0 ? 25 : request.PageSize, 5, 200);
        var totalPages = Math.Max(1, (int)Math.Ceiling(built.Items.Count / (double)pageSize));
        var page = Math.Clamp(request.Page <= 0 ? 1 : request.Page, 1, totalPages);

        var pagedItems = built.Items
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => x.Preview)
            .ToList();

        var response = new CurriculumPackagePreviewResponse
        {
            SelectedLevels = scope.Levels,
            SelectedTopicCodes = scope.TopicCodes.ToList(),
            TotalItems = built.Items.Count,
            NewCount = built.Items.Count(x => x.Preview.Action == "New"),
            ExistingCount = built.Items.Count(x => x.Preview.Action == "Existing"),
            ModifiedCount = built.Items.Count(x => x.Preview.Action == "Modified"),
            WarningCount = built.Issues.Count(i => i.Severity == "Warning"),
            ErrorCount = built.Issues.Count(i => i.Severity == "Error"),
            AudioAssetCount = built.ReferencedAudioKeys.Count,
            ImageAssetCount = built.ReferencedImageKeys.Count,
            CanConfirm = built.Items.Any(x => x.CanStage && x.Preview.Action != "Existing") && built.Issues.All(i => i.Severity != "Error"),
            ByEntityType = built.Items
                .GroupBy(x => x.Preview.EntityType)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase),
            DependencyOrder =
            [
                "1. Chủ đề & Bài học (Topic / Lesson)",
                "2. Từ vựng, Hán tự, Ngữ pháp & Liên kết bài học",
                "3. Bài luyện tập nhanh & Kiểm tra cuối chặng",
                "4. Thẻ mẫu SRS",
                "5. Đề thi thử JLPT chuẩn (MockTest + Passage + Audio/Illustration)",
            ],
            Issues = built.Issues.Take(100).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalPages = totalPages,
            Items = pagedItems,
        };

        return ApiResponse<CurriculumPackagePreviewResponse>.Success(response);
    }

    public async Task<ApiResponse<CurriculumPackageConfirmResponse>> ConfirmAsync(
        CurriculumPackageConfirmRequest request,
        int actorUserId,
        CancellationToken cancellationToken)
    {
        if (actorUserId <= 0)
            return ApiResponse<CurriculumPackageConfirmResponse>.Fail("Không xác định được tài khoản tác giả nội dung.");

        var root = FindResourcesDirectory();
        if (root is null || !File.Exists(Path.Combine(root, SystemZipName)))
            return ApiResponse<CurriculumPackageConfirmResponse>.Fail("Không tìm thấy gói giáo trình hợp lệ trong thư mục resources.");

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var idemKey = Truncate(request.IdempotencyKey.Trim(), 100);
            var existingByIdem = await unitOfWork.ContentApprovalRequests.Query()
                .AsNoTracking()
                .Where(x => !x.IsDeleted && x.SubmittedByUserId == actorUserId && x.IdempotencyKey == idemKey)
                .ToListAsync(cancellationToken);
            if (existingByIdem.Count > 0)
            {
                return ApiResponse<CurriculumPackageConfirmResponse>.Success(new CurriculumPackageConfirmResponse
                {
                    BatchId = existingByIdem[0].BatchId,
                    Status = "Draft",
                    PublishedReady = false,
                    RightsStatus = PendingRightsStatus,
                    DraftsCreatedCount = 0,
                    SkippedExistingCount = existingByIdem.Count,
                    CreatedRequestIds = existingByIdem.Select(x => x.Id).ToList(),
                    ByEntityType = existingByIdem.GroupBy(x => x.EntityType.ToString())
                        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase),
                    Warnings = ["Yêu cầu đã được xử lý trước đó (IdempotencyKey trùng khớp). Không tạo bản sao mới."],
                });
            }
        }

        var scope = NormalizeScope(request.Levels, request.TopicCodes, request.MockTestIds,
            request.IncludeLessons, request.IncludeVocabKanjiGrammar, request.IncludePracticeExercises,
            request.IncludeSrsTemplates, request.IncludeMockTests, request.UploadAssets);

        var built = await BuildPackageCandidatesAsync(root, scope, scope.UploadAssets, actorUserId, cancellationToken);
        var fatalErrors = built.Issues.Where(i => i.Severity == "Error").ToList();
        if (fatalErrors.Count > 0)
        {
            return ApiResponse<CurriculumPackageConfirmResponse>.Fail(
                $"Phát hiện {fatalErrors.Count} lỗi cấu trúc gói dữ liệu: {fatalErrors[0].Target} — {fatalErrors[0].Message}");
        }

        var batchId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var scopeLabel = scope.TopicCodes.Count > 0
            ? $"{string.Join(",", scope.Levels)}:{string.Join(",", scope.TopicCodes.Take(4))}"
            : string.Join(",", scope.Levels);
        var sourceFileName = Truncate($"CurriculumV2:{scopeLabel}", 260);
        var trimmedIdemKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : Truncate(request.IdempotencyKey.Trim(), 100);

        var drafts = new List<ContentApprovalRequest>();
        var skippedCount = 0;

        foreach (var candidate in built.Items)
        {
            if (!candidate.CanStage || candidate.Action == ImportRowAction.Unchanged || candidate.PayloadJson is null)
            {
                skippedCount++;
                continue;
            }

            var key = Truncate(candidate.Preview.RowKey, 500);
            if (built.Snapshot.OpenOrApprovedRowKeys.Contains((candidate.EntityType, key)))
            {
                skippedCount++;
                continue;
            }
            if (candidate.TargetEntityId.HasValue &&
                built.Snapshot.OpenTargetIds.Contains((candidate.EntityType, candidate.TargetEntityId.Value)))
            {
                skippedCount++;
                continue;
            }

            built.Snapshot.OpenOrApprovedRowKeys.Add((candidate.EntityType, key));
            if (candidate.TargetEntityId.HasValue)
                built.Snapshot.OpenTargetIds.Add((candidate.EntityType, candidate.TargetEntityId.Value));

            drafts.Add(new ContentApprovalRequest
            {
                BatchId = batchId,
                EntityType = candidate.EntityType,
                Action = candidate.Action,
                TargetEntityId = candidate.Action == ImportRowAction.Modified ? candidate.TargetEntityId : null,
                RowKey = key,
                SourceRowNumber = drafts.Count + 1,
                SourceFileName = sourceFileName,
                SourceType = SourceTypeTag,
                SourceReference = Truncate(candidate.Preview.ExternalId, 300),
                RightsStatus = PendingRightsStatus,
                RightsConfirmed = false,
                IdempotencyKey = drafts.Count == 0 ? trimmedIdemKey : null,
                PayloadJson = candidate.PayloadJson,
                Status = ContentApprovalStatus.Draft,
                SubmittedByUserId = actorUserId,
                SubmittedAt = now,
            });
        }

        if (drafts.Count > 0)
        {
            await unitOfWork.ContentApprovalRequests.AddRangeAsync(drafts, cancellationToken);
            await SyncContentBankDraftsAsync(drafts, actorUserId, batchId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ApiResponse<CurriculumPackageConfirmResponse>.Success(new CurriculumPackageConfirmResponse
        {
            BatchId = batchId,
            Status = "Draft",
            PublishedReady = false,
            RightsStatus = PendingRightsStatus,
            DraftsCreatedCount = drafts.Count,
            SkippedExistingCount = skippedCount,
            UploadedAudioCount = built.UploadedAudioCount,
            UploadedImageCount = built.UploadedImageCount,
            CreatedRequestIds = drafts.Select(d => d.Id).ToList(),
            ByEntityType = drafts.GroupBy(d => d.EntityType.ToString())
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase),
            Warnings = built.Issues.Where(i => i.Severity == "Warning")
                .Select(i => $"{i.Target}: {i.Message}")
                .Distinct()
                .Take(25)
                .ToList(),
        });
    }

    private async Task<BuiltPackageResult> BuildPackageCandidatesAsync(
        string resourcesRoot,
        PackageScope scope,
        bool uploadAssets,
        int actorUserId,
        CancellationToken ct)
    {
        var result = new BuiltPackageResult(await LoadDatabaseSnapshotAsync(ct));
        using var systemZip = ZipFile.OpenRead(Path.Combine(resourcesRoot, SystemZipName));
        var sysEntries = IndexSafeEntries(systemZip);

        var pathResolver = ReadAssetMappingsResolver(systemZip, sysEntries);
        var csvAssets = LoadAssetMappings(systemZip, sysEntries);
        var kaiwaByLesson = LoadKaiwaByLesson(systemZip, sysEntries);
        var srsNodes = scope.IncludeSrsTemplates
            ? ReadJsonArray(systemZip, sysEntries, "01_CORE_COMPATIBLE_DATA/GLOBAL/srs_card_templates.json")
            : [];

        // Open level resource ZIPs lazily as needed.
        var resourceZips = new Dictionary<string, (ZipArchive Zip, Dictionary<string, ZipArchiveEntry> Entries, Dictionary<string, ZipArchiveEntry> ByFileName)>(StringComparer.OrdinalIgnoreCase);
        var uploadedUrlCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var levelCode in scope.Levels)
            {
                if (!result.Snapshot.LevelIdByCode.TryGetValue(levelCode, out var levelId))
                {
                    result.Issues.Add(new CurriculumPackageIssueResponse
                    {
                        Severity = "Error",
                        Code = "LEVEL_NOT_FOUND",
                        Target = levelCode,
                        Message = $"Cấp độ {levelCode} chưa được kích hoạt trong DB.",
                    });
                    continue;
                }

                var topics = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/topics.json");
                var selectedTopics = topics
                    .Where(t => scope.TopicCodes.Count == 0 || scope.TopicCodes.Contains(Str(t, "externalStableId") ?? ""))
                    .OrderBy(t => IntVal(t, "orderIndex"))
                    .ToList();
                var topicMap = selectedTopics.ToDictionary(
                    t => Str(t, "externalStableId") ?? "",
                    t => t,
                    StringComparer.OrdinalIgnoreCase);

                var allLessons = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/lessons.json");
                var selectedLessons = allLessons
                    .Where(l => topicMap.ContainsKey(Str(l, "topicExternalId") ?? ""))
                    .OrderBy(l => IntVal(l, "orderIndex"))
                    .ToList();
                var selectedLessonIds = selectedLessons
                    .Select(l => Str(l, "externalStableId") ?? "")
                    .Where(id => id.Length > 0)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var resTuple = OpenLevelResourceZip(resourcesRoot, levelCode, resourceZips);
                var richData = ExtractRichCurriculumData(levelCode, resTuple?.Zip, resTuple?.Entries);

                var lessonTitleByExtId = selectedLessons.ToDictionary(
                    l => Str(l, "externalStableId") ?? "",
                    l => Truncate(Str(l, "titleVi") ?? Str(l, "externalStableId") ?? "", 300),
                    StringComparer.OrdinalIgnoreCase);

                var lvLinks = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/lesson_vocabulary.json");
                var lkLinks = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/lesson_kanji.json");
                var lgLinks = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/lesson_grammar.json");

                var primaryLessonForVocab = FirstLessonLookup(lvLinks, "vocabularyExternalId", selectedLessonIds, lessonTitleByExtId);
                var primaryLessonForKanji = FirstLessonLookup(lkLinks, "kanjiExternalId", selectedLessonIds, lessonTitleByExtId);
                var primaryLessonForGrammar = FirstLessonLookup(lgLinks, "grammarExternalId", selectedLessonIds, lessonTitleByExtId);

                var assetByLesson = csvAssets
                    .Where(a => a.Level.Equals(levelCode, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.LinkedLessonId))
                    .GroupBy(a => a.LinkedLessonId!, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

                // Helper to resolve + optionally upload asset inside the level ZIPs.
                async Task<(string? Url, string? LogicalRef)> ResolveMediaAsync(string? logicalOrRelativePath, bool isAudio)
                {
                    if (string.IsNullOrWhiteSpace(logicalOrRelativePath)) return (null, null);
                    var (zipArchive, entry) = LocateZipEntry(logicalOrRelativePath, levelCode, pathResolver, resourceZips);
                    if (zipArchive is null || entry is null)
                    {
                        result.Issues.Add(new CurriculumPackageIssueResponse
                        {
                            Severity = "Warning",
                            Code = "ASSET_NOT_FOUND",
                            Target = logicalOrRelativePath,
                            Message = "Không tìm thấy tệp tài nguyên tương ứng trong gói nén RESOURCES.",
                        });
                        return (null, logicalOrRelativePath);
                    }

                    var cacheKey = $"{zipArchive.GetHashCode()}:{entry.FullName}";
                    if (isAudio) result.ReferencedAudioKeys.Add(entry.FullName);
                    else result.ReferencedImageKeys.Add(entry.FullName);

                    if (!uploadAssets)
                        return (null, entry.FullName);

                    if (uploadedUrlCache.TryGetValue(cacheKey, out var cached))
                        return (cached, entry.FullName);

                    var url = await UploadZipEntryAsync(entry, isAudio, actorUserId, ct);
                    uploadedUrlCache[cacheKey] = url;
                    if (isAudio) result.UploadedAudioCount++;
                    else result.UploadedImageCount++;
                    return (url, entry.FullName);
                }

                // 1. Lessons (Dependency 1 — Lesson creates Topic & links Knowledge + QuickCheck in ContentApprovalService)
                var globalSortOffsetByTopic = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (scope.IncludeLessons)
                {
                    var vocabMapForPrompt = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/vocabulary.json")
                        .GroupBy(v => Str(v, "externalStableId") ?? "", StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                    foreach (var l in selectedLessons)
                    {
                        var extId = Str(l, "externalStableId") ?? "";
                        var topicExtId = Str(l, "topicExternalId") ?? "";
                        topicMap.TryGetValue(topicExtId, out var topicJson);
                        var topicTitle = Truncate(Str(topicJson, "titleVi") ?? topicExtId, 300);
                        var title = Truncate(Str(l, "titleVi") ?? extId, 300);
                        JsonElement? richLesson = richData.LessonsById.TryGetValue(extId, out var rl) ? rl : null;

                        var audioPath = assetByLesson.GetValueOrDefault(extId)?.FirstOrDefault(a => a.AssetType.Contains("WAV", StringComparison.OrdinalIgnoreCase))?.LogicalAssetPath
                            ?? FirstResolvedAudio(richLesson);
                        var (audioUrl, audioDisplay) = await ResolveMediaAsync(audioPath, isAudio: true);

                        var lessonImgPath = assetByLesson.GetValueOrDefault(extId)?.FirstOrDefault(a => a.AssetType.Contains("IMAGE", StringComparison.OrdinalIgnoreCase))?.LogicalAssetPath;
                        var (imageUrl, imgDisplay) = await ResolveMediaAsync(lessonImgPath, isAudio: false);

                        var orderInChapter = IntVal(l, "orderIndex");
                        var chapterOrder = IntVal(topicJson, "orderIndex");
                        var globalSort = chapterOrder * 100 + Math.Max(1, orderInChapter);
                        globalSortOffsetByTopic[topicExtId] = globalSort;

                        var prereqTitle = ResolvePrerequisiteTitle(richLesson, lessonTitleByExtId);
                        var kaiwaList = kaiwaByLesson.GetValueOrDefault(extId) ?? [];
                        var description = BuildLessonMarkdown(l, richLesson, kaiwaList, vocabMapForPrompt);
                        var objectives = BuildLearningObjectives(richLesson, l);

                        var skillId = ResolveSkillId(result.Snapshot, Str(l, "primaryLanguageSkillRef") ?? Str(l, "lessonType"));
                        var payload = new LessonImportPayloadResponse
                        {
                            Title = title,
                            Description = description,
                            AudioUrl = audioUrl,
                            ImageUrl = imageUrl,
                            SortOrder = globalSort,
                            EstimatedMinutes = Math.Max(10, IntVal(richLesson, "estimatedDurationMinutes", 25)),
                            LearningObjectives = TruncateNullable(objectives, 1000),
                            PrerequisiteLessonTitle = prereqTitle,
                            SourceProvenance = Truncate($"{SourceTypeTag}:{extId}", 300),
                            CertificateLevelId = levelId,
                            CertificateLevelCode = levelCode,
                            LanguageSkillId = skillId,
                            TopicTitle = topicTitle,
                            StageCode = TruncateNullable(topicExtId, 60),
                            StageSortOrder = chapterOrder + 1,
                            StageObjectives = TruncateNullable(Str(topicJson, "description"), 1000),
                        };

                        var existingLesson = FindExistingLesson(result.Snapshot, payload.SourceProvenance, title, levelId);
                        AddCandidate(
                            result,
                            ImportEntityType.Lesson,
                            extId,
                            levelCode,
                            topicExtId,
                            extId,
                            title,
                            existingLesson?.Id,
                            JsonSerializer.Serialize(payload, PascalJson),
                            audioDisplay,
                            imgDisplay,
                            richLesson is not null && richLesson.Value.TryGetProperty("practiceQuestions", out var pq) && pq.ValueKind == JsonValueKind.Array ? pq.GetArrayLength() : 0);
                    }
                }

                // 2. Vocabulary, Kanji, Grammar (Dependency 2 — auto-linked to Lesson via LessonTitle in ContentApprovalService)
                var selectedVocabItems = new List<JsonElement>();
                var selectedKanjiItems = new List<JsonElement>();
                var selectedGrammarItems = new List<JsonElement>();

                if (scope.IncludeVocabKanjiGrammar || scope.IncludeSrsTemplates)
                {
                    var allVocab = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/vocabulary.json");
                    var allKanji = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/kanji.json");
                    var allGrammar = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/grammar_patterns.json");

                    var linkedVocabIds = lvLinks.Where(x => selectedLessonIds.Contains(Str(x, "lessonExternalId") ?? ""))
                        .Select(x => Str(x, "vocabularyExternalId") ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var linkedKanjiIds = lkLinks.Where(x => selectedLessonIds.Contains(Str(x, "lessonExternalId") ?? ""))
                        .Select(x => Str(x, "kanjiExternalId") ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var linkedGrammarIds = lgLinks.Where(x => selectedLessonIds.Contains(Str(x, "lessonExternalId") ?? ""))
                        .Select(x => Str(x, "grammarExternalId") ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);

                    selectedVocabItems = scope.TopicCodes.Count > 0
                        ? allVocab.Where(x => linkedVocabIds.Contains(Str(x, "externalStableId") ?? "")).ToList()
                        : allVocab;
                    selectedKanjiItems = scope.TopicCodes.Count > 0
                        ? allKanji.Where(x => linkedKanjiIds.Contains(Str(x, "externalStableId") ?? "")).ToList()
                        : allKanji;
                    selectedGrammarItems = scope.TopicCodes.Count > 0
                        ? allGrammar.Where(x => linkedGrammarIds.Contains(Str(x, "externalStableId") ?? "")).ToList()
                        : allGrammar;
                }

                if (scope.IncludeVocabKanjiGrammar)
                {
                    var seenVocabNatural = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var v in selectedVocabItems)
                    {
                        var extId = Str(v, "externalStableId") ?? "";
                        var word = Truncate(Str(v, "Word") ?? "", 200);
                        var reading = Truncate(string.IsNullOrWhiteSpace(Str(v, "Reading")) ? word : Str(v, "Reading")!, 200);
                        var meaning = Truncate(Str(v, "Meaning") ?? "", 300);
                        if (word.Length == 0 || meaning.Length == 0) continue;

                        var natural = $"{word}\u001f{reading}";
                        if (!seenVocabNatural.Add(natural)) continue;

                        primaryLessonForVocab.TryGetValue(extId, out var lessonTitle);
                        var existingId = result.Snapshot.VocabIdByWordReading.TryGetValue(natural, out var vid) ? vid : (int?)null;

                        var payload = new VocabularyImportPayloadResponse
                        {
                            Word = word,
                            Reading = reading,
                            Meaning = meaning,
                            ExampleSentence = TruncateNullable(Str(v, "ExampleSentence"), 1000),
                            ExampleSentenceMeaning = TruncateNullable(Str(v, "ExampleSentenceMeaning"), 1000),
                            AudioUrl = TruncateNullable(Str(v, "AudioUrl"), 1000),
                            ImageUrl = TruncateNullable(Str(v, "ImageUrl"), 1000),
                            CertificateLevelCode = levelCode,
                            CertificateLevelId = levelId,
                            LessonTitle = lessonTitle,
                        };

                        AddCandidate(result, ImportEntityType.Vocabulary, extId, levelCode, null, extId,
                            $"{word} ({reading})", existingId, JsonSerializer.Serialize(payload, PascalJson), null, null, 0,
                            skipIfAlreadyLinkedToLesson: existingId.HasValue && lessonTitle is not null &&
                                result.Snapshot.LessonVocabPairs.Contains((lessonTitle, levelId, existingId.Value)));
                    }

                    var seenKanjiChars = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var k in selectedKanjiItems)
                    {
                        var extId = Str(k, "externalStableId") ?? "";
                        var ch = Truncate(Str(k, "Character") ?? "", 10);
                        var meaning = Truncate(Str(k, "Meaning") ?? "", 300);
                        if (ch.Length == 0 || meaning.Length == 0) continue;
                        if (!seenKanjiChars.Add(ch)) continue;

                        primaryLessonForKanji.TryGetValue(extId, out var lessonTitle);
                        var existingId = result.Snapshot.KanjiIdByChar.TryGetValue(ch, out var kid) ? kid : (int?)null;

                        var payload = new KanjiImportPayloadResponse
                        {
                            Character = ch,
                            Meaning = meaning,
                            SinoVietnamese = TruncateNullable(Str(k, "SinoVietnamese"), 100),
                            OnYomi = TruncateNullable(CleanPythonList(Str(k, "OnYomi")), 200),
                            KunYomi = TruncateNullable(CleanPythonList(Str(k, "KunYomi")), 200),
                            StrokeCount = Math.Max(1, IntVal(k, "StrokeCount", 1)),
                            StrokeOrderImageUrl = TruncateNullable(Str(k, "StrokeOrderImageUrl"), 500),
                            AudioUrl = TruncateNullable(Str(k, "AudioUrl"), 500),
                            CertificateLevelCode = levelCode,
                            CertificateLevelId = levelId,
                            LessonTitle = lessonTitle,
                        };

                        AddCandidate(result, ImportEntityType.Kanji, extId, levelCode, null, extId,
                            $"{ch} — {meaning}", existingId, JsonSerializer.Serialize(payload, PascalJson), null, null, 0,
                            skipIfAlreadyLinkedToLesson: existingId.HasValue && lessonTitle is not null &&
                                result.Snapshot.LessonKanjiPairs.Contains((lessonTitle, levelId, existingId.Value)));
                    }

                    var seenGrammarTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var g in selectedGrammarItems)
                    {
                        var extId = Str(g, "externalStableId") ?? "";
                        var title = Truncate(Str(g, "Title") ?? "", 300);
                        var structure = Truncate(string.IsNullOrWhiteSpace(Str(g, "Structure")) ? title : Str(g, "Structure")!, 300);
                        if (title.Length == 0) continue;
                        if (!seenGrammarTitles.Add(title)) continue;

                        primaryLessonForGrammar.TryGetValue(extId, out var lessonTitle);
                        var existingId = result.Snapshot.GrammarIdByTitle.TryGetValue(title, out var gid) ? gid : (int?)null;

                        var payload = new GrammarImportPayloadResponse
                        {
                            Title = title,
                            Structure = structure,
                            UsageNotes = TruncateNullable(Str(g, "UsageNotes"), 2000),
                            ExampleSentence = TruncateNullable(Str(g, "ExampleSentence"), 1000),
                            ExampleSentenceMeaning = TruncateNullable(Str(g, "ExampleSentenceMeaning"), 1000),
                            CertificateLevelCode = levelCode,
                            CertificateLevelId = levelId,
                            LessonTitle = lessonTitle,
                        };

                        AddCandidate(result, ImportEntityType.Grammar, extId, levelCode, null, extId,
                            title, existingId, JsonSerializer.Serialize(payload, PascalJson), null, null, 0,
                            skipIfAlreadyLinkedToLesson: existingId.HasValue && lessonTitle is not null &&
                                result.Snapshot.LessonGrammarPairs.Contains((lessonTitle, levelId, existingId.Value)));
                    }
                }

                // 3. Practice Exercises (LessonQuickCheck + GroupQuiz)
                if (scope.IncludePracticeExercises)
                {
                    foreach (var l in selectedLessons)
                    {
                        var extId = Str(l, "externalStableId") ?? "";
                        var topicExtId = Str(l, "topicExternalId") ?? "";
                        if (!richData.LessonsById.TryGetValue(extId, out var richLesson)) continue;
                        var parsedQuestions = ExtractPracticeQuestions(richLesson, extId, result.Issues);
                        if (parsedQuestions.Count == 0) continue;

                        lessonTitleByExtId.TryGetValue(extId, out var lessonTitle);
                        var exRowKey = $"{extId}-PRACTICE";
                        var exTitle = Truncate($"Luyện tập nhanh: {lessonTitle}", 300);
                        var existingId = result.Snapshot.ExerciseIdByLevelTitle.TryGetValue((levelId, exTitle), out var peId) ? peId : (int?)null;
                        var skillId = ResolveSkillId(result.Snapshot, Str(l, "primaryLanguageSkillRef") ?? Str(l, "lessonType"));

                        var payload = new PracticeExerciseImportPayloadResponse
                        {
                            Title = exTitle,
                            Description = TruncateNullable($"Bài luyện tập củng cố kiến thức cho {lessonTitle}.", 1000),
                            SortOrder = Math.Max(1, IntVal(l, "orderIndex")),
                            Scope = PracticeExerciseScopes.LessonQuickCheck,
                            PassingScorePercent = 70,
                            LessonTitle = lessonTitle ?? "",
                            CertificateLevelId = levelId,
                            CertificateLevelCode = levelCode,
                            LanguageSkillId = skillId,
                            LanguageSkillName = result.Snapshot.SkillNameById.GetValueOrDefault(skillId, "Vocabulary"),
                            Questions = parsedQuestions,
                        };

                        AddCandidate(result, ImportEntityType.PracticeExercise, exRowKey, levelCode, topicExtId, exRowKey,
                            exTitle, existingId, JsonSerializer.Serialize(payload, PascalJson), null, null, parsedQuestions.Count);
                    }

                    foreach (var t in selectedTopics)
                    {
                        var topicCode = Str(t, "externalStableId") ?? "";
                        if (!richData.ChapterAssessmentsById.TryGetValue(topicCode, out var assessJson)) continue;
                        var assessQuestions = ExtractPracticeQuestions(assessJson, topicCode, result.Issues);
                        if (assessQuestions.Count == 0) continue;

                        var assessId = Str(assessJson, "assessmentId") ?? $"{topicCode}-ASSESS";
                        var topicTitle = Truncate(Str(t, "titleVi") ?? topicCode, 300);
                        var exTitle = Truncate(Str(assessJson, "titleVi") ?? $"Kiểm tra cuối chương {topicCode}: {topicTitle}", 300);
                        var existingId = result.Snapshot.ExerciseIdByLevelTitle.TryGetValue((levelId, exTitle), out var peId) ? peId : (int?)null;
                        var grammarSkillId = ResolveSkillId(result.Snapshot, "Grammar");

                        var payload = new PracticeExerciseImportPayloadResponse
                        {
                            Title = exTitle,
                            Description = TruncateNullable($"Đánh giá tổng hợp chặng {topicCode} ({topicTitle}).", 1000),
                            SortOrder = (IntVal(t, "orderIndex") + 1) * 100,
                            Scope = PracticeExerciseScopes.GroupQuiz,
                            PassingScorePercent = Math.Max(50, IntVal(assessJson, "passingScorePercent", 75)),
                            LessonTitle = string.Empty,
                            TopicTitle = topicTitle,
                            CertificateLevelId = levelId,
                            CertificateLevelCode = levelCode,
                            LanguageSkillId = grammarSkillId,
                            LanguageSkillName = result.Snapshot.SkillNameById.GetValueOrDefault(grammarSkillId, "Grammar"),
                            Questions = assessQuestions,
                        };

                        AddCandidate(result, ImportEntityType.PracticeExercise, assessId, levelCode, topicCode, assessId,
                            exTitle, existingId, JsonSerializer.Serialize(payload, PascalJson), null, null, assessQuestions.Count);
                    }
                }

                // 4. SRS Card Templates
                if (scope.IncludeSrsTemplates && srsNodes.Count > 0)
                {
                    var matchGlobalIds = selectedVocabItems.Select(x => Str(x, "externalStableId") ?? "")
                        .Concat(selectedKanjiItems.Select(x => Str(x, "externalStableId") ?? ""))
                        .Concat(selectedGrammarItems.Select(x => Str(x, "externalStableId") ?? ""))
                        .Where(x => x.Length > 0)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var matchFrontTexts = selectedVocabItems.Select(x => Str(x, "Word") ?? "")
                        .Concat(selectedKanjiItems.Select(x => Str(x, "Character") ?? ""))
                        .Concat(selectedGrammarItems.Select(x => Str(x, "Title") ?? ""))
                        .Where(x => x.Length > 0)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var seenNormKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var s in srsNodes)
                    {
                        if (!string.Equals(Str(s, "firstIntroducedLevel"), levelCode, StringComparison.OrdinalIgnoreCase)) continue;
                        var canonicalId = Str(s, "canonicalGlobalId") ?? "";
                        var frontJa = Str(s, "frontTextJa") ?? "";
                        if (scope.TopicCodes.Count > 0 && !matchGlobalIds.Contains(canonicalId) && !matchFrontTexts.Contains(frontJa))
                            continue;

                        var extId = Str(s, "externalStableId") ?? "";
                        var rawType = (Str(s, "knowledgeType") ?? "VOCABULARY").ToUpperInvariant();
                        var cardType = rawType switch
                        {
                            "KANJI" => "Kanji",
                            "GRAMMAR" => "Grammar",
                            _ => "Vocabulary",
                        };
                        var front = Truncate(frontJa, 500);
                        var back = Truncate(Str(s, "backMeaningVi") ?? "", 1000);
                        if (front.Length == 0 || back.Length == 0) continue;

                        var normKey = Truncate($"{levelCode}:{cardType}:{front}", 300);
                        if (!seenNormKeys.Add(normKey)) continue;

                        var reading = cardType == "Kanji"
                            ? CleanPythonList(Str(s, "frontReadingKana"))
                            : Str(s, "frontReadingKana");

                        var payload = new SrsCardTemplateImportPayloadResponse
                        {
                            CardType = cardType,
                            FrontText = front,
                            BackText = back,
                            Reading = TruncateNullable(reading, 300),
                            Meaning = TruncateNullable(back, 500),
                            CertificateLevelId = levelId,
                            CertificateLevelCode = levelCode,
                            NormalizedContentKey = normKey,
                            ExternalStableId = extId,
                        };

                        var existingId = result.Snapshot.SrsIdByNormalizedKey.TryGetValue(normKey, out var sid) ? sid : (int?)null;
                        AddCandidate(result, ImportEntityType.SrsCardTemplate, extId, levelCode, null, extId,
                            $"{cardType}: {front}", existingId, JsonSerializer.Serialize(payload, PascalJson), null, null, 0);
                    }
                }

                // 5. Mock Tests (Server-side private answers combined securely; 4 JLPT skills split across active DB CertificateSections)
                if (scope.IncludeMockTests)
                {
                    var mocksPublic = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/mock_tests_public.json");
                    var mocksPrivate = ReadJsonArray(systemZip, sysEntries, $"01_CORE_COMPATIBLE_DATA/{levelCode}/mock_tests_private_answers.json")
                        .GroupBy(m => Str(m, "mockExternalId") ?? "", StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                    foreach (var m in mocksPublic)
                    {
                        var extId = Str(m, "externalStableId") ?? "";
                        if (scope.MockTestIds.Count > 0 && !scope.MockTestIds.Contains(extId))
                            continue;

                        mocksPrivate.TryGetValue(extId, out var privJson);
                        var candidate = await BuildMockTestCandidateAsync(
                            m, privJson, levelId, levelCode, csvAssets, ResolveMediaAsync, result.Snapshot, result.Issues);
                        if (candidate is not null)
                            result.Items.Add(candidate);
                    }
                }
            }
        }
        finally
        {
            foreach (var entry in resourceZips.Values)
                entry.Zip.Dispose();
        }

        return result;
    }

    private async Task<StagedCandidate?> BuildMockTestCandidateAsync(
        JsonElement mockPublic,
        JsonElement? mockPrivate,
        int levelId,
        string levelCode,
        List<CsvAssetRow> csvAssets,
        Func<string?, bool, Task<(string? Url, string? LogicalRef)>> resolveMediaAsync,
        DbSnapshot snapshot,
        List<CurriculumPackageIssueResponse> issues)
    {
        var extId = Str(mockPublic, "externalStableId") ?? "";
        var title = Truncate(Str(mockPublic, "titleVi") ?? extId, 300);
        if (!mockPublic.TryGetProperty("publicLearnerPayload", out var pubPayload) || pubPayload.ValueKind != JsonValueKind.Object)
        {
            issues.Add(new CurriculumPackageIssueResponse
            {
                Severity = "Error",
                Code = "MOCK_PAYLOAD_MISSING",
                Target = extId,
                Message = "Đề thi thiếu publicLearnerPayload.",
            });
            return null;
        }

        // Answer key map: N5 uses "answers", N4-N2 uses "answerKeyAndExplanations".
        var answerMap = new Dictionary<string, (int CorrectIndex, string? Explanation)>(StringComparer.OrdinalIgnoreCase);
        var audioPlanByRefOrQ = new Dictionary<string, (string? FileName, string? Script, string? Translation)>(StringComparer.OrdinalIgnoreCase);

        if (mockPrivate is { ValueKind: JsonValueKind.Object } priv)
        {
            var ansArrayName = priv.TryGetProperty("answers", out _) ? "answers" : "answerKeyAndExplanations";
            if (priv.TryGetProperty(ansArrayName, out var ansArr) && ansArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in ansArr.EnumerateArray())
                {
                    var qid = Str(a, "questionId");
                    if (string.IsNullOrWhiteSpace(qid)) continue;
                    answerMap[qid] = (IntVal(a, "correctOptionIndex", 0), Str(a, "explanationVi"));
                }
            }

            if (priv.TryGetProperty("listeningScriptsAndAudioPlan", out var audioArr) && audioArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in audioArr.EnumerateArray())
                {
                    var script = CombineScriptAndTranslation(Str(a, "scriptJa"), Str(a, "translationVi"));
                    var fileName = Str(a, "fileName");
                    var refId = Str(a, "audioRefId") ?? Str(a, "audioId");
                    var linkedQ = Str(a, "linkedQuestionId");
                    if (!string.IsNullOrWhiteSpace(refId)) audioPlanByRefOrQ[refId] = (fileName, script, Str(a, "translationVi"));
                    if (!string.IsNullOrWhiteSpace(linkedQ)) audioPlanByRefOrQ[linkedQ] = (fileName, script, Str(a, "translationVi"));
                }
            }
        }

        // Map assets from CSV linked to this mock (match e.g. N5-FULL-MOCK-01 inside N5-FULL-MOCK-01-COMPLETE).
        var mockCsvAssets = csvAssets.Where(a =>
            a.Level.Equals(levelCode, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(a.LinkedChapterOrExam) &&
            (extId.StartsWith(a.LinkedChapterOrExam, StringComparison.OrdinalIgnoreCase) ||
             a.LinkedChapterOrExam.StartsWith(extId, StringComparison.OrdinalIgnoreCase))).ToList();

        var assetByQuestionId = mockCsvAssets
            .Where(a => !string.IsNullOrWhiteSpace(a.LinkedQuestionId))
            .GroupBy(a => a.LinkedQuestionId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var assetByExtId = mockCsvAssets
            .Where(a => !string.IsNullOrWhiteSpace(a.AssetExternalId))
            .GroupBy(a => a.AssetExternalId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // Passages indexed by passageId.
        var passagesById = new Dictionary<string, MockPassageImportPayloadResponse>(StringComparer.OrdinalIgnoreCase);
        if (pubPayload.TryGetProperty("passages", out var passagesArr) && passagesArr.ValueKind == JsonValueKind.Array)
        {
            var sortIdx = 0;
            foreach (var psg in passagesArr.EnumerateArray())
            {
                var pid = Str(psg, "passageId") ?? Str(psg, "code") ?? $"P-{++sortIdx}";
                var pText = Str(psg, "passageJa") ?? Str(psg, "passageText") ?? Str(psg, "contentJa") ?? string.Empty;
                var pTitle = Truncate(Str(psg, "titleVi") ?? Str(psg, "titleJa") ?? pid, 300);
                passagesById[pid] = new MockPassageImportPayloadResponse
                {
                    PassageCode = Truncate(pid, 80),
                    Title = pTitle,
                    PassageText = pText,
                    SortOrder = ++sortIdx,
                    SourceReference = Truncate($"{SourceTypeTag}:{extId}", 300),
                };
            }
        }

        // Resolve DB sections for the 4 required JLPT study skills.
        var certSections = snapshot.CertSectionsByLevelId.GetValueOrDefault(levelId) ?? [];
        if (certSections.Count == 0)
        {
            issues.Add(new CurriculumPackageIssueResponse
            {
                Severity = "Error",
                Code = "MISSING_CERT_SECTION",
                Target = extId,
                Message = $"Cấp độ {levelCode} chưa có CertificateSection trong DB để gắn đề thi thử.",
            });
            return null;
        }

        var bucketVocab = new List<(MockQuestionPayloadResponse Q, string? PassageId)>();
        var bucketGrammar = new List<(MockQuestionPayloadResponse Q, string? PassageId)>();
        var bucketReading = new List<(MockQuestionPayloadResponse Q, string? PassageId)>();
        var bucketListening = new List<(MockQuestionPayloadResponse Q, string? PassageId)>();

        var audioCount = 0;
        var imageCount = 0;
        var globalOrder = 0;

        if (pubPayload.TryGetProperty("questions", out var qArr) && qArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var q in qArr.EnumerateArray())
            {
                var qid = Str(q, "questionId") ?? $"Q{globalOrder + 1}";
                var prompt = SanitizeQuestionText(Str(q, "prompt") ?? Str(q, "promptJa") ?? Str(q, "questionText") ?? "");
                if (string.IsNullOrWhiteSpace(prompt)) continue;

                var rawOptions = new List<string>();
                if (q.TryGetProperty("options", out var optEl) && optEl.ValueKind == JsonValueKind.Array)
                    foreach (var o in optEl.EnumerateArray())
                        rawOptions.Add(SanitizeOptionText(o.GetString() ?? ""));

                if (rawOptions.Count < 2) continue;

                // Ensure option texts are unique & non-empty.
                rawOptions = DeduplicateOptions(rawOptions);
                var ansInfo = answerMap.GetValueOrDefault(qid);
                var correctIdx = Math.Clamp(ansInfo.CorrectIndex, 0, rawOptions.Count - 1);

                var options = rawOptions.Select((optText, idx) => new ImportOptionPayloadResponse
                {
                    SortOrder = idx + 1,
                    OptionText = optText,
                    IsCorrect = idx == correctIdx,
                }).ToList();

                var skillBucket = ClassifyMockQuestionSkill(q);
                var audioRefId = Str(q, "audioRefId");
                var qAssetList = assetByQuestionId.GetValueOrDefault(qid)
                    ?? (!string.IsNullOrWhiteSpace(audioRefId) ? assetByExtId.GetValueOrDefault(audioRefId) : null)
                    ?? [];

                var wavLogical = qAssetList.FirstOrDefault(a => a.AssetType.Contains("WAV", StringComparison.OrdinalIgnoreCase))?.LogicalAssetPath
                    ?? Str(q, "linkedAudioFile")
                    ?? (audioPlanByRefOrQ.TryGetValue(qid, out var planByQ) ? planByQ.FileName : null)
                    ?? (!string.IsNullOrWhiteSpace(audioRefId) && audioPlanByRefOrQ.TryGetValue(audioRefId, out var planByRef) ? planByRef.FileName : null);

                var imgLogical = qAssetList.FirstOrDefault(a => a.AssetType.Contains("IMAGE", StringComparison.OrdinalIgnoreCase))?.LogicalAssetPath
                    ?? Str(q, "linkedIllustrationFile");

                var (audioUrl, _) = skillBucket == JlptStudySkill.Listening
                    ? await resolveMediaAsync(wavLogical, true)
                    : (null, null);
                var (imgUrl, _) = !string.IsNullOrWhiteSpace(imgLogical)
                    ? await resolveMediaAsync(imgLogical, false)
                    : (null, null);

                if (audioUrl is not null) audioCount++;
                if (imgUrl is not null) imageCount++;

                if (skillBucket == JlptStudySkill.Listening && string.IsNullOrWhiteSpace(audioUrl) && wavLogical is null)
                {
                    issues.Add(new CurriculumPackageIssueResponse
                    {
                        Severity = "Warning",
                        Code = "MOCK_LISTENING_NO_AUDIO",
                        Target = $"{extId}/{qid}",
                        Message = "Câu nghe thiếu tệp WAV tương ứng trong asset_mapping.csv.",
                    });
                }

                string? transcript = null;
                if (audioPlanByRefOrQ.TryGetValue(qid, out var p1)) transcript = p1.Script;
                else if (!string.IsNullOrWhiteSpace(audioRefId) && audioPlanByRefOrQ.TryGetValue(audioRefId, out var p2)) transcript = p2.Script;

                var passageRef = Str(q, "passageRefId") ?? Str(q, "passageId");
                var qPayload = new MockQuestionPayloadResponse
                {
                    SortOrder = ++globalOrder,
                    GroupSortOrder = globalOrder,
                    QuestionText = prompt,
                    QuestionType = imgUrl is not null && skillBucket == JlptStudySkill.Listening
                        ? JlptMockQuestionFormats.VisualMultipleChoice
                        : "SingleChoice",
                    AudioUrl = audioUrl,
                    AudioTranscript = transcript,
                    ImageUrl = imgUrl,
                    Explanation = ansInfo.Explanation,
                    PassageCode = passageRef is not null && passagesById.ContainsKey(passageRef) ? Truncate(passageRef, 80) : null,
                    Options = options,
                };

                switch (skillBucket)
                {
                    case JlptStudySkill.Vocabulary: bucketVocab.Add((qPayload, qPayload.PassageCode)); break;
                    case JlptStudySkill.Grammar: bucketGrammar.Add((qPayload, qPayload.PassageCode)); break;
                    case JlptStudySkill.Reading: bucketReading.Add((qPayload, qPayload.PassageCode)); break;
                    case JlptStudySkill.Listening: bucketListening.Add((qPayload, qPayload.PassageCode)); break;
                }
            }
        }

        // Guarantee ValidateMockTestCoverage passes if a mock omitted one of the 4 splits slightly or rebalances cleanly.
        var sections = new List<MockTestSectionPayloadResponse>();
        void AddMockSection(string secTitle, JlptStudySkill skill, List<(MockQuestionPayloadResponse Q, string? PassageId)> items, int duration)
        {
            if (items.Count == 0) return;
            var skillId = ResolveSkillId(snapshot, skill.ToString());
            var certSection = MatchCertificateSection(certSections, skill);
            var passageCodesNeeded = items.Select(x => x.PassageId).Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(c => passagesById[c!])
                .ToList();

            sections.Add(new MockTestSectionPayloadResponse
            {
                Title = Truncate(secTitle, 200),
                SortOrder = sections.Count + 1,
                LanguageSkillId = skillId,
                LanguageSkillName = snapshot.SkillNameById.GetValueOrDefault(skillId, skill.ToString()),
                CertificateSectionCode = certSection.Code,
                DurationMinutes = duration,
                Passages = passageCodesNeeded,
                Questions = items.Select(x => x.Q).ToList(),
            });
        }

        AddMockSection($"Kiến thức ngôn ngữ — Từ vựng ({levelCode})", JlptStudySkill.Vocabulary, bucketVocab, 20);
        AddMockSection($"Kiến thức ngôn ngữ — Ngữ pháp ({levelCode})", JlptStudySkill.Grammar, bucketGrammar, 25);
        AddMockSection($"Đọc hiểu ({levelCode})", JlptStudySkill.Reading, bucketReading, 30);
        AddMockSection($"Nghe hiểu ({levelCode})", JlptStudySkill.Listening, bucketListening, 30);

        if (sections.Count < 4)
        {
            issues.Add(new CurriculumPackageIssueResponse
            {
                Severity = "Warning",
                Code = "MOCK_INCOMPLETE_SECTIONS",
                Target = extId,
                Message = $"Đề thi chỉ phân tách được {sections.Count}/4 phần kỹ năng.",
            });
        }

        var payload = new MockTestImportPayloadResponse
        {
            Title = title,
            Description = TruncateNullable($"Đề thi thử JLPT {levelCode} nhập chuẩn từ gói giáo trình ({globalOrder} câu, đáp án bảo mật phía máy chủ).", 1000),
            TimeLimitMinutes = Math.Max(30, sections.Sum(s => s.DurationMinutes ?? 20)),
            IsPlacementAssessment = false,
            CertificateLevelCode = levelCode,
            CertificateLevelId = levelId,
            Sections = sections,
        };

        var existingId = snapshot.MockIdBySourceOrTitle.TryGetValue(extId, out var m1)
            ? m1
            : snapshot.MockIdByLevelTitle.TryGetValue((levelId, title), out var m2) ? m2 : (int?)null;

        var rowKey = extId;
        var existsOpen = snapshot.OpenOrApprovedRowKeys.Contains((ImportEntityType.MockTest, rowKey));
        var action = (existingId.HasValue || existsOpen) ? ImportRowAction.Unchanged : ImportRowAction.New;

        return new StagedCandidate
        {
            EntityType = ImportEntityType.MockTest,
            Action = action,
            TargetEntityId = existingId,
            PayloadJson = JsonSerializer.Serialize(payload, PascalJson),
            CanStage = action != ImportRowAction.Unchanged,
            Preview = new CurriculumPackagePreviewItemResponse
            {
                ExternalId = extId,
                EntityType = nameof(ImportEntityType.MockTest),
                LevelCode = levelCode,
                RowKey = rowKey,
                Title = title,
                Action = existingId.HasValue ? "Existing" : existsOpen ? "Existing" : "New",
                Status = "Draft",
                PublishedReady = false,
                AudioAsset = audioCount > 0 ? $"{audioCount} WAV" : null,
                ImageAsset = imageCount > 0 ? $"{imageCount} Ảnh" : null,
                ChildCount = globalOrder,
            },
        };
    }

    private async Task<string> UploadZipEntryAsync(
        ZipArchiveEntry entry,
        bool isAudio,
        int actorUserId,
        CancellationToken ct)
    {
        await using var entryStream = entry.Open();
        await using var ms = new MemoryStream();
        await entryStream.CopyToAsync(ms, ct);
        ms.Position = 0;

        var fileName = Path.GetFileName(entry.FullName);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (isAudio)
        {
            var contentType = ListeningAudioFilePolicy.GetContentType(ext);
            var storedAudio = await fileStorage.UploadAsync(ms, fileName, contentType, "jlpt-curriculum-audio", ct);
            if (audioTranscriptions is not null && actorUserId > 0)
            {
                try { await audioTranscriptions.QueueAsync(storedAudio.Url, actorUserId, ct); }
                catch (Exception ex) { logger.LogDebug(ex, "Queueing curriculum WAV transcription skipped for {Url}", storedAudio.Url); }
            }
            return storedAudio.Url;
        }

        var imgMime = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/jpeg",
        };
        var storedImg = await fileStorage.UploadAsync(ms, fileName, imgMime, "jlpt-curriculum-images", ct);
        return storedImg.Url;
    }

    private async Task SyncContentBankDraftsAsync(
        List<ContentApprovalRequest> drafts,
        int actorUserId,
        Guid batchId,
        CancellationToken ct)
    {
        var keys = drafts.Select(d => ComputeContentBankKey(d.EntityType, d.RowKey, d.PayloadJson)).Distinct().ToArray();
        var existing = await unitOfWork.ContentBankItems.Query()
            .Where(x => !x.IsDeleted && x.OwnerUserId == actorUserId && keys.Contains(x.NaturalKey))
            .ToListAsync(ct);

        foreach (var draft in drafts)
        {
            var nk = ComputeContentBankKey(draft.EntityType, draft.RowKey, draft.PayloadJson);
            var item = existing.FirstOrDefault(x => x.EntityType == draft.EntityType && x.NaturalKey == nk);
            if (item is null)
            {
                item = new ContentBankItem
                {
                    OwnerUserId = actorUserId,
                    EntityType = draft.EntityType,
                    NaturalKey = nk,
                };
                await unitOfWork.ContentBankItems.AddAsync(item, ct);
                existing.Add(item);
            }
            item.PayloadJson = draft.PayloadJson;
            item.TargetEntityId = draft.TargetEntityId;
            item.Status = ContentApprovalStatus.Draft;
            item.LatestBatchId = batchId;
        }
    }

    private static string ComputeContentBankKey(ImportEntityType type, string rowKey, string payloadJson)
    {
        if (type != ImportEntityType.PracticeExercise) return Truncate(rowKey, 490);
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.TryGetProperty("CertificateLevelId", out var lvl) && lvl.ValueKind == JsonValueKind.Number)
                return $"{Truncate(rowKey, 460)} / level:{lvl.GetInt32()}";
        }
        catch (JsonException) { }
        return Truncate(rowKey, 490);
    }

    private static void AddCandidate(
        BuiltPackageResult result,
        ImportEntityType entityType,
        string externalId,
        string levelCode,
        string? topicCode,
        string rowKey,
        string title,
        int? existingTargetId,
        string payloadJson,
        string? audioAsset,
        string? imageAsset,
        int childCount,
        bool skipIfAlreadyLinkedToLesson = false)
    {
        var alreadyOpenOrApproved = result.Snapshot.OpenOrApprovedRowKeys.Contains((entityType, rowKey));
        var isLessonOrExerciseOrSrs = entityType is ImportEntityType.Lesson or ImportEntityType.PracticeExercise or ImportEntityType.SrsCardTemplate or ImportEntityType.MockTest;

        ImportRowAction action;
        string previewAction;
        if (alreadyOpenOrApproved || skipIfAlreadyLinkedToLesson || (isLessonOrExerciseOrSrs && existingTargetId.HasValue))
        {
            action = ImportRowAction.Unchanged;
            previewAction = "Existing";
        }
        else if (existingTargetId.HasValue)
        {
            action = ImportRowAction.Modified;
            previewAction = "Modified";
        }
        else
        {
            action = ImportRowAction.New;
            previewAction = "New";
        }

        result.Items.Add(new StagedCandidate
        {
            EntityType = entityType,
            Action = action,
            TargetEntityId = existingTargetId,
            PayloadJson = payloadJson,
            CanStage = action != ImportRowAction.Unchanged,
            Preview = new CurriculumPackagePreviewItemResponse
            {
                ExternalId = externalId,
                EntityType = entityType.ToString(),
                LevelCode = levelCode,
                TopicCode = topicCode,
                RowKey = rowKey,
                Title = title,
                Action = previewAction,
                Status = "Draft",
                PublishedReady = false,
                AudioAsset = audioAsset,
                ImageAsset = imageAsset,
                ChildCount = childCount,
            },
        });
    }

    private async Task<DbSnapshot> LoadDatabaseSnapshotAsync(CancellationToken ct)
    {
        var levels = await unitOfWork.CertificateLevels.Query()
            .AsNoTracking()
            .Where(l => !l.IsDeleted && !l.CertificateType.IsDeleted && l.CertificateType.Name == "JLPT")
            .Select(l => new { l.Id, l.Code })
            .ToListAsync(ct);

        var skills = await unitOfWork.LanguageSkills.Query()
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.Name })
            .ToListAsync(ct);

        var certSections = await unitOfWork.CertificateSections.Query()
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .ToListAsync(ct);

        var lessons = await unitOfWork.Lessons.Query()
            .AsNoTracking()
            .Where(l => !l.IsDeleted)
            .Select(l => new LessonSnap(l.Id, l.Title, l.CertificateLevelId, l.SourceProvenance))
            .ToListAsync(ct);

        var vocabs = await unitOfWork.Vocabularies.Query()
            .AsNoTracking()
            .Where(v => !v.IsDeleted)
            .Select(v => new { v.Id, v.Word, v.Reading })
            .ToListAsync(ct);

        var kanjis = await unitOfWork.Kanjis.Query()
            .AsNoTracking()
            .Where(k => !k.IsDeleted)
            .Select(k => new { k.Id, k.Character })
            .ToListAsync(ct);

        var grammars = await unitOfWork.GrammarPatterns.Query()
            .AsNoTracking()
            .Where(g => !g.IsDeleted)
            .Select(g => new { g.Id, g.Title })
            .ToListAsync(ct);

        var exercises = await unitOfWork.PracticeExercises.Query()
            .AsNoTracking()
            .Where(e => !e.IsDeleted)
            .Select(e => new { e.Id, e.Title, e.CertificateLevelId })
            .ToListAsync(ct);

        var mocks = await unitOfWork.MockTests.Query()
            .AsNoTracking()
            .Where(m => !m.IsDeleted && !m.IsArchivedVersion)
            .Select(m => new { m.Id, m.Title, m.CertificateLevelId, m.SourceReference })
            .ToListAsync(ct);

        var srs = await unitOfWork.SrsCardTemplates.Query()
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.NormalizedContentKey })
            .ToListAsync(ct);

        var requests = await unitOfWork.ContentApprovalRequests.Query()
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.Status != ContentApprovalStatus.Rejected)
            .Select(r => new { r.EntityType, r.RowKey, r.TargetEntityId, r.Status })
            .ToListAsync(ct);

        var lvLinks = await unitOfWork.LessonVocabularies.Query()
            .AsNoTracking()
            .Where(lv => !lv.Lesson.IsDeleted)
            .Select(lv => new { lv.Lesson.Title, lv.Lesson.CertificateLevelId, lv.VocabularyId })
            .ToListAsync(ct);

        var lkLinks = await unitOfWork.LessonKanjis.Query()
            .AsNoTracking()
            .Where(lk => !lk.Lesson.IsDeleted)
            .Select(lk => new { lk.Lesson.Title, lk.Lesson.CertificateLevelId, lk.KanjiId })
            .ToListAsync(ct);

        var lgLinks = await unitOfWork.LessonGrammars.Query()
            .AsNoTracking()
            .Where(lg => !lg.Lesson.IsDeleted)
            .Select(lg => new { lg.Lesson.Title, lg.Lesson.CertificateLevelId, lg.GrammarPatternId })
            .ToListAsync(ct);

        return new DbSnapshot
        {
            LevelIdByCode = levels.ToDictionary(l => l.Code, l => l.Id, StringComparer.OrdinalIgnoreCase),
            SkillIdByName = skills.ToDictionary(s => s.Name, s => s.Id, StringComparer.OrdinalIgnoreCase),
            SkillNameById = skills.ToDictionary(s => s.Id, s => s.Name),
            CertSectionsByLevelId = certSections.GroupBy(s => s.CertificateLevelId).ToDictionary(g => g.Key, g => g.ToList()),
            Lessons = lessons,
            VocabIdByWordReading = vocabs.GroupBy(v => $"{v.Word}\u001f{v.Reading}", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase),
            KanjiIdByChar = kanjis.GroupBy(k => k.Character, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal),
            GrammarIdByTitle = grammars.GroupBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase),
            ExerciseIdByLevelTitle = exercises.Where(e => e.CertificateLevelId.HasValue)
                .GroupBy(e => (e.CertificateLevelId!.Value, e.Title))
                .ToDictionary(g => g.Key, g => g.First().Id),
            MockIdBySourceOrTitle = mocks.Where(m => !string.IsNullOrWhiteSpace(m.SourceReference))
                .GroupBy(m => m.SourceReference!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase),
            MockIdByLevelTitle = mocks.GroupBy(m => (m.CertificateLevelId, m.Title))
                .ToDictionary(g => g.Key, g => g.First().Id),
            SrsIdByNormalizedKey = srs.GroupBy(s => s.NormalizedContentKey, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase),
            OpenOrApprovedRowKeys = requests.Select(r => (r.EntityType, r.RowKey)).ToHashSet(),
            OpenTargetIds = requests
                .Where(r => r.TargetEntityId.HasValue && (r.Status == ContentApprovalStatus.Draft || r.Status == ContentApprovalStatus.PendingReview))
                .Select(r => (r.EntityType, r.TargetEntityId!.Value))
                .ToHashSet(),
            LessonVocabPairs = lvLinks.Select(x => (x.Title, x.CertificateLevelId, x.VocabularyId)).ToHashSet(),
            LessonKanjiPairs = lkLinks.Select(x => (x.Title, x.CertificateLevelId, x.KanjiId)).ToHashSet(),
            LessonGrammarPairs = lgLinks.Select(x => (x.Title, x.CertificateLevelId, x.GrammarPatternId)).ToHashSet(),
        };
    }

    private string? FindResourcesDirectory()
    {
        var configured = configuration["CurriculumPackage:RootPath"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(Path.Combine(configured, SystemZipName)))
            return Path.GetFullPath(configured);

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            for (var i = 0; i < 8 && dir is not null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "resources");
                if (File.Exists(Path.Combine(candidate, SystemZipName)))
                    return candidate;
                if (File.Exists(Path.Combine(dir.FullName, SystemZipName)))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        return null;
    }

    private static CurriculumPackageArchiveInfo InspectArchive(string fullPath, string fileName, string? levelCode)
    {
        var info = new CurriculumPackageArchiveInfo { FileName = fileName, LevelCode = levelCode };
        if (!File.Exists(fullPath)) return info;

        var fi = new FileInfo(fullPath);
        info.Exists = true;
        info.SizeBytes = fi.Length;

        try
        {
            using var zip = ZipFile.OpenRead(fullPath);
            info.EntryCount = zip.Entries.Count;
            info.UnsafeEntryCount = zip.Entries.Count(e => IsUnsafeZipEntry(e.FullName));
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(fullPath);
            info.Sha256Short = Convert.ToHexString(sha.ComputeHash(fs))[..12].ToLowerInvariant();
        }
        catch (InvalidDataException)
        {
            info.UnsafeEntryCount = -1;
        }
        return info;
    }

    private static bool IsUnsafeZipEntry(string entryName) =>
        string.IsNullOrEmpty(entryName) ||
        entryName.StartsWith('/') ||
        entryName.StartsWith('\\') ||
        entryName.Contains("..", StringComparison.Ordinal) ||
        entryName.Contains(':');

    private static Dictionary<string, ZipArchiveEntry> IndexSafeEntries(ZipArchive zip)
    {
        var dict = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            if (IsUnsafeZipEntry(entry.FullName)) continue;
            var norm = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (norm.EndsWith('/')) continue;
            dict.TryAdd(norm, entry);
        }
        return dict;
    }

    private static (ZipArchive Zip, Dictionary<string, ZipArchiveEntry> Entries, Dictionary<string, ZipArchiveEntry> ByFileName)? OpenLevelResourceZip(
        string root,
        string levelCode,
        Dictionary<string, (ZipArchive Zip, Dictionary<string, ZipArchiveEntry> Entries, Dictionary<string, ZipArchiveEntry> ByFileName)> cache)
    {
        if (cache.TryGetValue(levelCode, out var existing)) return existing;
        var zipName = $"RIKIPATH_{levelCode.ToUpperInvariant()}_RESOURCES.zip";
        var full = Path.Combine(root, zipName);
        if (!File.Exists(full)) return null;

        var zip = ZipFile.OpenRead(full);
        var entries = IndexSafeEntries(zip);
        var byFile = entries.Values
            .GroupBy(e => Path.GetFileName(e.FullName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var tuple = (zip, entries, byFile);
        cache[levelCode] = tuple;
        return tuple;
    }

    private (ZipArchive? Zip, ZipArchiveEntry? Entry) LocateZipEntry(
        string logicalPath,
        string levelCode,
        Dictionary<string, string> resolver,
        Dictionary<string, (ZipArchive Zip, Dictionary<string, ZipArchiveEntry> Entries, Dictionary<string, ZipArchiveEntry> ByFileName)> resourceZips)
    {
        if (!resourceZips.TryGetValue(levelCode, out var res)) return (null, null);

        var target = resolver.TryGetValue(logicalPath, out var mapped) ? mapped : logicalPath;
        if (target.Contains("::", StringComparison.Ordinal))
        {
            var idx = target.IndexOf("::", StringComparison.Ordinal);
            target = target[(idx + 2)..];
        }
        target = target.Replace('\\', '/').TrimStart('/');

        if (res.Entries.TryGetValue(target, out var exact))
            return (res.Zip, exact);

        var bySuffix = res.Entries.FirstOrDefault(kv => kv.Key.EndsWith("/" + target, StringComparison.OrdinalIgnoreCase)).Value;
        if (bySuffix is not null)
            return (res.Zip, bySuffix);

        var fileName = Path.GetFileName(target);
        if (!string.IsNullOrEmpty(fileName) && res.ByFileName.TryGetValue(fileName, out var byName))
            return (res.Zip, byName);

        return (null, null);
    }

    private static List<JsonElement> ReadJsonArray(ZipArchive zip, Dictionary<string, ZipArchiveEntry> entries, string pathSuffix)
    {
        var entry = entries.TryGetValue(pathSuffix, out var e)
            ? e
            : entries.FirstOrDefault(kv => kv.Key.EndsWith("/" + pathSuffix, StringComparison.OrdinalIgnoreCase)).Value;
        if (entry is null) return [];

        using var stream = entry.Open();
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
        return doc.RootElement.EnumerateArray().Select(x => x.Clone()).ToList();
    }

    private static Dictionary<string, string> ReadAssetMappingsResolver(ZipArchive zip, Dictionary<string, ZipArchiveEntry> entries)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var entry = entries.FirstOrDefault(kv => kv.Key.EndsWith("consolidated_path_resolver.json", StringComparison.OrdinalIgnoreCase)).Value;
        if (entry is null) return dict;

        using var stream = entry.Open();
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.TryGetProperty("assetMappings", out var am) && am.ValueKind == JsonValueKind.Object)
            foreach (var p in am.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { } s)
                    dict[p.Name] = s;
        if (doc.RootElement.TryGetProperty("fileMappings", out var fm) && fm.ValueKind == JsonValueKind.Object)
            foreach (var p in fm.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { } s)
                    dict.TryAdd(p.Name, s);
        return dict;
    }

    private static List<CsvAssetRow> LoadAssetMappings(ZipArchive zip, Dictionary<string, ZipArchiveEntry> entries)
    {
        var rows = new List<CsvAssetRow>();
        var entry = entries.FirstOrDefault(kv => kv.Key.EndsWith("04_ASSET_REFERENCES/asset_mapping.csv", StringComparison.OrdinalIgnoreCase)).Value;
        if (entry is null) return rows;

        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        var headerLine = reader.ReadLine();
        if (headerLine is null) return rows;
        var headers = ParseCsvLine(headerLine);
        var col = headers.Select((h, i) => (h, i)).ToDictionary(x => x.h.Trim(), x => x.i, StringComparer.OrdinalIgnoreCase);

        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cols = ParseCsvLine(line);
            string GetCol(string name) => col.TryGetValue(name, out var idx) && idx < cols.Count ? cols[idx].Trim() : "";
            rows.Add(new CsvAssetRow(
                GetCol("assetType"),
                GetCol("level"),
                GetCol("assetExternalId"),
                GetCol("linkedChapterOrExam"),
                GetCol("linkedLessonId"),
                GetCol("linkedQuestionId"),
                GetCol("logicalAssetPath")));
        }
        return rows;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else sb.Append(c);
        }
        result.Add(sb.ToString());
        return result;
    }

    private static Dictionary<string, List<JsonElement>> LoadKaiwaByLesson(ZipArchive zip, Dictionary<string, ZipArchiveEntry> entries)
    {
        var dict = new Dictionary<string, List<JsonElement>>(StringComparer.OrdinalIgnoreCase);
        var list = ReadJsonArray(zip, entries, "02_EXTENDED_LEARNING_DATA/KAIWA/n4_n2_kaiwa_dialogues.json");
        foreach (var item in list)
        {
            var lid = Str(item, "lessonExternalId");
            if (string.IsNullOrWhiteSpace(lid)) continue;
            if (!dict.TryGetValue(lid, out var bucket)) dict[lid] = bucket = [];
            bucket.Add(item);
        }
        return dict;
    }

    private static RichCurriculumData ExtractRichCurriculumData(
        string levelCode,
        ZipArchive? resZip,
        Dictionary<string, ZipArchiveEntry>? entries)
    {
        var data = new RichCurriculumData();
        if (resZip is null || entries is null) return data;

        foreach (var kv in entries)
        {
            if (!kv.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            if (kv.Key.Contains("/Lessons/", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = JsonDocument.Parse(kv.Value.Open());
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var lid = Str(doc.RootElement, "lessonId") ?? Path.GetFileNameWithoutExtension(kv.Key);
                    data.LessonsById[lid] = doc.RootElement.Clone();
                }
            }
            else if (kv.Key.EndsWith("Chapter_Content.json", StringComparison.OrdinalIgnoreCase) ||
                     Regex.IsMatch(Path.GetFileName(kv.Key), @"^N[2-4]_CH\d+_CONTENT\.json$", RegexOptions.IgnoreCase))
            {
                using var doc = JsonDocument.Parse(kv.Value.Open());
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                var chId = Str(root, "chapterId");
                if (!string.IsNullOrWhiteSpace(chId) && root.TryGetProperty("chapterAssessment", out var ca) && ca.ValueKind == JsonValueKind.Object)
                    data.ChapterAssessmentsById[chId] = ca.Clone();
                if (root.TryGetProperty("lessons", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var l in arr.EnumerateArray())
                    {
                        var lid = Str(l, "lessonId");
                        if (!string.IsNullOrWhiteSpace(lid) && !data.LessonsById.ContainsKey(lid))
                            data.LessonsById[lid] = l.Clone();
                    }
                }
            }
        }
        return data;
    }

    private List<PracticeQuestionPayloadResponse> ExtractPracticeQuestions(
        JsonElement container,
        string sourceTag,
        List<CurriculumPackageIssueResponse> issues)
    {
        var list = new List<PracticeQuestionPayloadResponse>();
        var prop = container.TryGetProperty("practiceQuestions", out var pq) ? pq
            : container.TryGetProperty("questions", out var qs) ? qs
            : default;
        if (prop.ValueKind != JsonValueKind.Array) return list;

        var order = 0;
        foreach (var q in prop.EnumerateArray())
        {
            var prompt = SanitizeQuestionText(Str(q, "prompt") ?? Str(q, "questionText") ?? "");
            if (string.IsNullOrWhiteSpace(prompt)) continue;

            var rawOpts = new List<string>();
            if (q.TryGetProperty("options", out var optsEl) && optsEl.ValueKind == JsonValueKind.Array)
                foreach (var o in optsEl.EnumerateArray())
                    if (o.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(o.GetString()))
                        rawOpts.Add(SanitizeOptionText(o.GetString()!));

            if (rawOpts.Count < 2)
            {
                issues.Add(new CurriculumPackageIssueResponse
                {
                    Severity = "Warning",
                    Code = "PRACTICE_SKIPPED_FEW_OPTIONS",
                    Target = sourceTag,
                    Message = $"Bỏ qua câu luyện tập '{Truncate(prompt, 40)}' vì không có đủ 2 lựa chọn (dạng tự luận/không tương thích MCQ).",
                });
                continue;
            }

            rawOpts = DeduplicateOptions(rawOpts);
            var correctIdx = Math.Clamp(IntVal(q, "correctOptionIndex", 0), 0, rawOpts.Count - 1);

            list.Add(new PracticeQuestionPayloadResponse
            {
                SortOrder = ++order,
                QuestionText = prompt,
                Explanation = Str(q, "explanationVi") ?? Str(q, "explanation"),
                Options = rawOpts.Select((optText, i) => new ImportOptionPayloadResponse
                {
                    SortOrder = i + 1,
                    OptionText = optText,
                    IsCorrect = i == correctIdx,
                }).ToList(),
            });
        }
        return list;
    }

    private static string BuildLessonMarkdown(
        JsonElement indexLesson,
        JsonElement? richLesson,
        List<JsonElement> kaiwaList,
        Dictionary<string, JsonElement> vocabByExtId)
    {
        _ = vocabByExtId;
        var sb = new StringBuilder();
        var note = Str(indexLesson, "multiSkillNote");
        var focus = richLesson is { ValueKind: JsonValueKind.Object } rl ? Str(rl, "focus") : null;
        if (!string.IsNullOrWhiteSpace(focus))
            sb.AppendLine($"**Trọng tâm bài học:** {focus}").AppendLine();
        else if (!string.IsNullOrWhiteSpace(note) && !note.Contains("Extended_Learning_Data", StringComparison.OrdinalIgnoreCase))
            sb.AppendLine(note).AppendLine();

        if (richLesson is { ValueKind: JsonValueKind.Object } r)
        {
            if (r.TryGetProperty("contentSections", out var sections) && sections.ValueKind == JsonValueKind.Array)
            {
                foreach (var sec in sections.EnumerateArray())
                {
                    var h = Str(sec, "headingVi") ?? Str(sec, "title");
                    var body = Str(sec, "bodyMarkdown") ?? Str(sec, "content");
                    if (!string.IsNullOrWhiteSpace(h)) sb.AppendLine($"### {h}");
                    if (!string.IsNullOrWhiteSpace(body)) sb.AppendLine(body);
                    sb.AppendLine();
                }
            }

            if (r.TryGetProperty("grammarPoints", out var gp) && gp.ValueKind == JsonValueKind.Array && gp.GetArrayLength() > 0)
            {
                sb.AppendLine("### Điểm ngữ pháp trọng tâm");
                foreach (var g in gp.EnumerateArray())
                {
                    var pattern = Str(g, "pattern") ?? Str(g, "title") ?? "";
                    var structure = Str(g, "structure") ?? "";
                    var meaning = Str(g, "meaningVi") ?? Str(g, "explanationVi") ?? Str(g, "usageNotes") ?? "";
                    if (!string.IsNullOrWhiteSpace(pattern)) sb.AppendLine($"- **{pattern}**: {meaning}");
                    if (!string.IsNullOrWhiteSpace(structure)) sb.AppendLine($"  - Cấu trúc: `{structure}`");
                    if (g.TryGetProperty("examples", out var exs) && exs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var ex in exs.EnumerateArray().Take(3))
                        {
                            var ja = Str(ex, "sentenceJa") ?? Str(ex, "japanese") ?? "";
                            var vi = Str(ex, "meaningVi") ?? Str(ex, "vietnamese") ?? "";
                            if (!string.IsNullOrWhiteSpace(ja)) sb.AppendLine($"  - Ví dụ: {ja} — {vi}");
                        }
                    }
                }
                sb.AppendLine();
            }

            if (r.TryGetProperty("grammarItems", out var gi) && gi.ValueKind == JsonValueKind.Array && gi.GetArrayLength() > 0)
            {
                sb.AppendLine("### Mẫu ngữ pháp trong bài");
                foreach (var g in gi.EnumerateArray())
                {
                    var title = Str(g, "title") ?? Str(g, "pattern") ?? "";
                    var meaning = Str(g, "meaningVi") ?? Str(g, "explanationVi") ?? Str(g, "usageNotes") ?? "";
                    if (!string.IsNullOrWhiteSpace(title)) sb.AppendLine($"- **{title}**: {meaning}");
                }
                sb.AppendLine();
            }

            if (r.TryGetProperty("readingPassages", out var rp) && rp.ValueKind == JsonValueKind.Array && rp.GetArrayLength() > 0)
            {
                foreach (var p in rp.EnumerateArray())
                {
                    var t = Str(p, "titleVi") ?? Str(p, "titleJa") ?? "Bài đọc";
                    var tJa = Str(p, "titleJa");
                    var text = Str(p, "passageJa") ?? Str(p, "passageText") ?? "";
                    var trans = Str(p, "translationVi");
                    sb.AppendLine($"### Bài đọc: {t}" + (!string.IsNullOrWhiteSpace(tJa) && tJa != t ? $" ({tJa})" : ""));
                    if (!string.IsNullOrWhiteSpace(text)) sb.AppendLine(text);
                    if (!string.IsNullOrWhiteSpace(trans)) sb.AppendLine().AppendLine($"*Dịch tham khảo:* {trans}");
                    sb.AppendLine();
                }
            }

            if (r.TryGetProperty("listeningItems", out var li) && li.ValueKind == JsonValueKind.Array && li.GetArrayLength() > 0)
            {
                foreach (var item in li.EnumerateArray())
                {
                    var topic = Str(item, "topic") ?? Str(item, "title") ?? "Bài nghe";
                    var ctx = Str(item, "context") ?? "";
                    var script = Str(item, "scriptJa") ?? Str(item, "transcript") ?? "";
                    var trans = Str(item, "translationVi") ?? "";
                    sb.AppendLine($"### Nghe hiểu: {topic}");
                    if (!string.IsNullOrWhiteSpace(ctx)) sb.AppendLine($"**Ngữ cảnh:** {ctx}");
                    if (!string.IsNullOrWhiteSpace(script)) sb.AppendLine().AppendLine("**Lời thoại (Transcript):**").AppendLine(script);
                    if (!string.IsNullOrWhiteSpace(trans)) sb.AppendLine().AppendLine("**Bản dịch:**").AppendLine(trans);
                    sb.AppendLine();
                }
            }
        }

        if (kaiwaList.Count > 0)
        {
            sb.AppendLine("### Hội thoại thực hành (Kaiwa)");
            foreach (var kw in kaiwaList)
            {
                var ped = Str(kw, "pedagogicalNoteVi");
                if (!string.IsNullOrWhiteSpace(ped)) sb.AppendLine($"*{ped}*");
                if (kw.TryGetProperty("turns", out var turns) && turns.ValueKind == JsonValueKind.Array)
                {
                    foreach (var turn in turns.EnumerateArray())
                    {
                        var sp = Str(turn, "speaker") ?? "";
                        var textJa = Str(turn, "textJa") ?? Str(turn, "lineJa") ?? "";
                        var textVi = Str(turn, "translationVi") ?? Str(turn, "meaningVi") ?? "";
                        if (!string.IsNullOrWhiteSpace(textJa))
                            sb.AppendLine($"- **{sp}:** {textJa}" + (!string.IsNullOrWhiteSpace(textVi) ? $" ({textVi})" : ""));
                    }
                }
                sb.AppendLine();
            }
        }

        var output = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(output) ? Str(indexLesson, "titleVi") ?? "Nội dung bài học JLPT." : output;
    }

    private static string? BuildLearningObjectives(JsonElement? richLesson, JsonElement indexLesson)
    {
        if (richLesson is { ValueKind: JsonValueKind.Object } r &&
            r.TryGetProperty("learningObjectives", out var objEl) &&
            objEl.ValueKind == JsonValueKind.Array)
        {
            var items = objEl.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(x.GetString()))
                .Select(x => "• " + x.GetString()!.Trim())
                .ToList();
            if (items.Count > 0) return string.Join("\n", items);
        }
        return Str(indexLesson, "multiSkillNote");
    }

    private static string? ResolvePrerequisiteTitle(JsonElement? richLesson, Dictionary<string, string> lessonTitleByExtId)
    {
        if (richLesson is not { ValueKind: JsonValueKind.Object } r) return null;
        if (!r.TryGetProperty("prerequisites", out var pr) || pr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in pr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } id) continue;
            if (lessonTitleByExtId.TryGetValue(id, out var title)) return title;
        }
        return null;
    }

    private static string? FirstResolvedAudio(JsonElement? richLesson)
    {
        if (richLesson is not { ValueKind: JsonValueKind.Object } r) return null;
        if (!r.TryGetProperty("resolvedAudioReferences", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        return arr.EnumerateArray()
            .Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s) && s!.EndsWith(".wav", StringComparison.OrdinalIgnoreCase));
    }

    private static LessonSnap? FindExistingLesson(DbSnapshot snap, string provenance, string title, int levelId) =>
        snap.Lessons.FirstOrDefault(l =>
            (!string.IsNullOrWhiteSpace(l.SourceProvenance) && l.SourceProvenance.Equals(provenance, StringComparison.OrdinalIgnoreCase)) ||
            (l.CertificateLevelId == levelId && l.Title.Equals(title, StringComparison.OrdinalIgnoreCase)));

    private static Dictionary<string, string> FirstLessonLookup(
        List<JsonElement> links,
        string itemKeyName,
        HashSet<string> selectedLessonIds,
        Dictionary<string, string> lessonTitleByExtId)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in links)
        {
            var lid = Str(row, "lessonExternalId") ?? "";
            var iid = Str(row, itemKeyName) ?? "";
            if (!selectedLessonIds.Contains(lid) || string.IsNullOrWhiteSpace(iid)) continue;
            if (lessonTitleByExtId.TryGetValue(lid, out var title))
                dict.TryAdd(iid, title);
        }
        return dict;
    }

    private static int ResolveSkillId(DbSnapshot snap, string? raw)
    {
        var s = (raw ?? string.Empty).Trim().ToUpperInvariant();
        var candidates = s switch
        {
            "GRAMMAR" => new[] { "Grammar", "Ngữ pháp" },
            "READING" => new[] { "Reading", "Đọc hiểu" },
            "LISTENING" => new[] { "Listening", "Nghe hiểu" },
            "KANJI" => new[] { "Kanji", "Vocabulary", "Từ vựng" },
            "KAIWA" => new[] { "Listening", "Speaking", "Kaiwa" },
            _ => new[] { "Vocabulary", "Từ vựng" },
        };
        foreach (var name in candidates)
        {
            var hit = snap.SkillIdByName.FirstOrDefault(kv => kv.Key.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (hit.Value > 0) return hit.Value;
        }
        return snap.SkillIdByName.Values.FirstOrDefault(1);
    }

    private static CertificateSection MatchCertificateSection(List<CertificateSection> sections, JlptStudySkill skill)
    {
        bool Has(CertificateSection s, params string[] words) =>
            words.Any(w => s.Code.Contains(w, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

        var exact = skill switch
        {
            JlptStudySkill.Vocabulary => sections.FirstOrDefault(s => Has(s, "vocab", "goi", "moji", "từ")),
            JlptStudySkill.Grammar => sections.FirstOrDefault(s => Has(s, "grammar", "bunpo") && !Has(s, "read", "dokkai"))
                ?? sections.FirstOrDefault(s => Has(s, "gram", "language", "ngữ")),
            JlptStudySkill.Reading => sections.FirstOrDefault(s => Has(s, "read", "dokkai") && !Has(s, "gram", "bunpo"))
                ?? sections.FirstOrDefault(s => Has(s, "read", "gram", "language", "đọc")),
            JlptStudySkill.Listening => sections.FirstOrDefault(s => Has(s, "listen", "chok", "chouk", "nghe")),
            _ => null,
        };
        return exact ?? sections[0];
    }

    private static JlptStudySkill ClassifyMockQuestionSkill(JsonElement q)
    {
        var sec = Str(q, "sectionCode") ?? Str(q, "section") ?? Str(q, "session") ?? "";
        var mondai = Str(q, "jlptMondai") ?? Str(q, "mondai") ?? "";
        var qtype = Str(q, "questionType") ?? "";

        if (sec.Contains("LISTEN", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Listen", StringComparison.OrdinalIgnoreCase) ||
            mondai.StartsWith("Mondai 1", StringComparison.OrdinalIgnoreCase) && sec.Contains("Session2", StringComparison.OrdinalIgnoreCase) ||
            qtype.StartsWith("LISTEN", StringComparison.OrdinalIgnoreCase))
            return JlptStudySkill.Listening;

        if (mondai.Contains("Reading", StringComparison.OrdinalIgnoreCase) ||
            Str(q, "passageRefId") is not null ||
            Str(q, "passageId") is not null)
            return JlptStudySkill.Reading;

        if (sec.Equals("VOCAB", StringComparison.OrdinalIgnoreCase) ||
            sec.Contains("Vocab", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Vocab", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Kanji", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Orthography", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Paraphrase", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Context", StringComparison.OrdinalIgnoreCase))
            return JlptStudySkill.Vocabulary;

        if (sec.Contains("GRAM", StringComparison.OrdinalIgnoreCase) ||
            mondai.Contains("Grammar", StringComparison.OrdinalIgnoreCase) ||
            qtype.Contains("STAR", StringComparison.OrdinalIgnoreCase))
            return JlptStudySkill.Grammar;

        return JlptStudySkill.Vocabulary;
    }

    private static string CleanPythonList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var trimmed = raw.Trim();
        var m = PythonListRegex.Match(trimmed);
        if (!m.Success) return trimmed;
        var parts = m.Groups[1].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim().Trim('\'', '"', ' '))
            .Where(p => p.Length > 0);
        return string.Join("、", parts);
    }

    private static string SanitizeQuestionText(string raw) =>
        raw.Replace("Câu hỏi mẫu #", "Câu hỏi #", StringComparison.OrdinalIgnoreCase)
           .Replace("(Chính xác)", "", StringComparison.OrdinalIgnoreCase)
           .Trim();

    private static string SanitizeOptionText(string raw) =>
        raw.Replace("(Chính xác)", "", StringComparison.OrdinalIgnoreCase)
           .Replace("(Correct)", "", StringComparison.OrdinalIgnoreCase)
           .Trim();

    private static List<string> DeduplicateOptions(List<string> options)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(options.Count);
        foreach (var opt in options)
        {
            var val = string.IsNullOrWhiteSpace(opt) ? "—" : opt;
            var unique = val;
            var suffix = 2;
            while (!seen.Add(unique))
                unique = $"{val} ({suffix++})";
            result.Add(unique);
        }
        return result;
    }

    private static string? CombineScriptAndTranslation(string? script, string? trans)
    {
        if (string.IsNullOrWhiteSpace(script) && string.IsNullOrWhiteSpace(trans)) return null;
        if (string.IsNullOrWhiteSpace(trans)) return script?.Trim();
        if (string.IsNullOrWhiteSpace(script)) return trans.Trim();
        return $"{script.Trim()}\n\n[Dịch] {trans.Trim()}";
    }

    private static PackageScope NormalizeScope(
        List<string>? levels,
        List<string>? topicCodes,
        List<string>? mockTestIds,
        bool includeLessons,
        bool includeVocabKanjiGrammar,
        bool includePracticeExercises,
        bool includeSrsTemplates,
        bool includeMockTests,
        bool uploadAssets)
    {
        var cleanLevels = (levels ?? [])
            .Select(x => x?.Trim().ToUpperInvariant() ?? "")
            .Where(x => SupportedLevels.Contains(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (cleanLevels.Count == 0) cleanLevels = [.. SupportedLevels];

        var cleanTopics = (topicCodes ?? [])
            .Select(x => x?.Trim().ToUpperInvariant() ?? "")
            .Where(x => x.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var cleanMocks = (mockTestIds ?? [])
            .Select(x => x?.Trim().ToUpperInvariant() ?? "")
            .Where(x => x.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new PackageScope(
            cleanLevels, cleanTopics, cleanMocks,
            includeLessons, includeVocabKanjiGrammar, includePracticeExercises,
            includeSrsTemplates, includeMockTests, uploadAssets);
    }

    private static string? Str(JsonElement? el, string name) =>
        el is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()?.Trim()
            : null;

    private static int IntVal(JsonElement? el, string name, int fallback = 0)
    {
        if (el is not { ValueKind: JsonValueKind.Object } obj || !obj.TryGetProperty(name, out var v))
            return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var parsed)) return parsed;
        return fallback;
    }

    private static string Truncate(string value, int maxLen) =>
        value.Length <= maxLen ? value : value[..maxLen];

    private static string? TruncateNullable(string? value, int maxLen) =>
        string.IsNullOrWhiteSpace(value) ? null : (value.Trim().Length <= maxLen ? value.Trim() : value.Trim()[..maxLen]);

    private sealed record PackageScope(
        List<string> Levels,
        HashSet<string> TopicCodes,
        HashSet<string> MockTestIds,
        bool IncludeLessons,
        bool IncludeVocabKanjiGrammar,
        bool IncludePracticeExercises,
        bool IncludeSrsTemplates,
        bool IncludeMockTests,
        bool UploadAssets);

    private sealed record CsvAssetRow(
        string AssetType,
        string Level,
        string AssetExternalId,
        string LinkedChapterOrExam,
        string LinkedLessonId,
        string LinkedQuestionId,
        string LogicalAssetPath);

    private sealed record LessonSnap(int Id, string Title, int CertificateLevelId, string? SourceProvenance);

    private sealed class RichCurriculumData
    {
        public Dictionary<string, JsonElement> LessonsById { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, JsonElement> ChapterAssessmentsById { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class StagedCandidate
    {
        public ImportEntityType EntityType { get; init; }
        public ImportRowAction Action { get; init; }
        public int? TargetEntityId { get; init; }
        public string? PayloadJson { get; init; }
        public bool CanStage { get; init; }
        public CurriculumPackagePreviewItemResponse Preview { get; init; } = new();
    }

    private sealed class BuiltPackageResult(DbSnapshot snapshot)
    {
        public DbSnapshot Snapshot { get; } = snapshot;
        public List<StagedCandidate> Items { get; } = [];
        public List<CurriculumPackageIssueResponse> Issues { get; } = [];
        public HashSet<string> ReferencedAudioKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ReferencedImageKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int UploadedAudioCount { get; set; }
        public int UploadedImageCount { get; set; }
    }

    private sealed class DbSnapshot
    {
        public Dictionary<string, int> LevelIdByCode { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> SkillIdByName { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, string> SkillNameById { get; init; } = [];
        public Dictionary<int, List<CertificateSection>> CertSectionsByLevelId { get; init; } = [];
        public List<LessonSnap> Lessons { get; init; } = [];
        public Dictionary<string, int> VocabIdByWordReading { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> KanjiIdByChar { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> GrammarIdByTitle { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<(int LevelId, string Title), int> ExerciseIdByLevelTitle { get; init; } = [];
        public Dictionary<string, int> MockIdBySourceOrTitle { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<(int LevelId, string Title), int> MockIdByLevelTitle { get; init; } = [];
        public Dictionary<string, int> SrsIdByNormalizedKey { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<(ImportEntityType, string)> OpenOrApprovedRowKeys { get; init; } = [];
        public HashSet<(ImportEntityType, int)> OpenTargetIds { get; init; } = [];
        public HashSet<(string LessonTitle, int LevelId, int VocabId)> LessonVocabPairs { get; init; } = [];
        public HashSet<(string LessonTitle, int LevelId, int KanjiId)> LessonKanjiPairs { get; init; } = [];
        public HashSet<(string LessonTitle, int LevelId, int GrammarId)> LessonGrammarPairs { get; init; } = [];
    }
}
