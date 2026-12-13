using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Handlers;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Content;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services
{
    /// <summary>
    /// Orchestrator: đọc workbook -> với mỗi handler đã đăng ký, tìm đúng sheet theo tên -> gọi handler
    /// diff -> gộp kết quả. Service này KHÔNG biết gì về Kanji/Vocabulary/... cụ thể, toàn bộ nghiệp vụ
    /// riêng từng loại nằm trong các ISheetImportHandler (xem thư mục Handlers/).
    /// </summary>
    public sealed class ExcelContentImportService(
        IUnitOfWork unitOfWork,
        IEnumerable<ISheetImportHandler> handlers,
        ManualContentService manualContent,
        IContentAudioTranscriptionService? audioTranscriptions = null) : IExcelContentImportService
    {
        public ApiResponse<WorkbookPreviewResponse> PreviewWorkbook(Stream fileStream, string fileName, CancellationToken cancellationToken)
        {
            try
            {
                return ApiResponse<WorkbookPreviewResponse>.Success(
                    ExcelSheetReader.ReadWorkbookPreview(fileStream, fileName, cancellationToken));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                return ApiResponse<WorkbookPreviewResponse>.Fail("Không đọc được file .xlsx. Hãy kiểm tra file rồi thử lại.");
            }
        }

        public ApiResponse<byte[]> EditWorkbook(Stream fileStream, IReadOnlyList<WorkbookCellEdit> edits, CancellationToken cancellationToken)
        {
            if (edits.Count == 0)
                return ApiResponse<byte[]>.Fail("Chưa có ô Excel nào được sửa.");
            try
            {
                return ApiResponse<byte[]>.Success(ExcelSheetReader.ApplyWorkbookEdits(fileStream, edits, cancellationToken));
            }
            catch (OperationCanceledException) { throw; }
            catch (ArgumentException ex) { return ApiResponse<byte[]>.Fail(ex.Message); }
            catch (Exception)
            {
                return ApiResponse<byte[]>.Fail("Không thể tạo bản Excel đã sửa. Hãy kiểm tra file rồi thử lại.");
            }
        }

        public async Task<ApiResponse<ImportPreviewResponse>> PreviewAsync(
            Stream fileStream, string fileName, ImportEntityType? onlyType, CancellationToken cancellationToken)
            => await PreviewCoreAsync(fileStream, fileName, onlyType, false, cancellationToken);

        public Task<ApiResponse<ImportPreviewResponse>> PreviewZipAsync(
            Stream fileStream, string fileName, CancellationToken cancellationToken)
            => PreviewCoreAsync(fileStream, fileName, null, true, cancellationToken);

        private async Task<ApiResponse<ImportPreviewResponse>> PreviewCoreAsync(
            Stream fileStream, string fileName, ImportEntityType? onlyType, bool zipMode, CancellationToken cancellationToken)
        {
            try
            {
                if (fileStream is null || fileStream.Length == 0)
                    return ApiResponse<ImportPreviewResponse>.Fail("File rỗng hoặc không đọc được.");

                var allHandlers = handlers.ToList();
                using var sourceWorkbook = ExcelSheetReader.OpenWorkbook(fileStream);
                using var normalizedWorkbook = ZipExcelWorkbookNormalizer.NeedsNormalization(sourceWorkbook)
                    ? ZipExcelWorkbookNormalizer.Combine([(fileName, sourceWorkbook)], allHandlers,
                        passingScorePercent: null, questionPoints: null, requireContent: false)
                    : null;
                var workbook = normalizedWorkbook ?? sourceWorkbook;
                var targetHandlers = (onlyType is null
                    ? allHandlers
                    : allHandlers.Where(h => h.EntityType == onlyType.Value)).ToList();

                var response = new ImportPreviewResponse { PreviewId = Guid.NewGuid(), FileName = fileName };
                response.SourceSheets = sourceWorkbook.Worksheets
                    .Select(sheet => new ImportSourceSheetResponse(sheet.Name, ExcelSheetReader.ReadRows(sheet).Count))
                    .ToList();
                var media = new WorkbookMediaPreparation();

                // Resolve Lesson rows first, even when only Practice Exercise was requested.
                var lessonHandler = allHandlers.FirstOrDefault(handler => handler.EntityType == ImportEntityType.Lesson);
                SheetImportResponse? lessonPreview = null;
                var workbookLessons = new List<LessonImportPayloadResponse>();
                if (lessonHandler is not null)
                {
                    var lessonSheet = ExcelSheetReader.FindSheet(workbook, lessonHandler.SheetName);
                    if (lessonSheet is not null)
                    {
                        var lessonRows = ToExcelRows(ExcelSheetReader.ReadRows(lessonSheet));
                        if (lessonRows.Count > 0)
                        {
                            await media.PrepareAsync(lessonRows, cancellationToken);
                            lessonPreview = zipMode && lessonHandler is LessonImportHandler zipLessonHandler
                                ? await zipLessonHandler.BuildZipDiffAsync(lessonRows, cancellationToken)
                                : await lessonHandler.BuildDiffAsync(lessonRows, cancellationToken);
                            foreach (var lessonRow in lessonPreview.Rows.Where(row =>
                                (row.Action is ImportRowAction.New or ImportRowAction.Modified)
                                && !string.IsNullOrWhiteSpace(row.PayloadJson)))
                            {
                                try
                                {
                                    var payload = JsonSerializer.Deserialize<LessonImportPayloadResponse>(lessonRow.PayloadJson!);
                                    if (payload is not null) workbookLessons.Add(payload);
                                }
                                catch (JsonException) { /* the Lesson preview already reports invalid rows */ }
                            }
                        }
                        else if (targetHandlers.Contains(lessonHandler))
                            lessonPreview = new SheetImportResponse
                            {
                                EntityType = ImportEntityType.Lesson,
                                SheetName = lessonHandler.SheetName,
                            };
                    }
                }

                if (lessonPreview is not null && targetHandlers.Contains(lessonHandler!))
                    response.Sheets.Add(lessonPreview);

                foreach (var handler in targetHandlers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (ReferenceEquals(handler, lessonHandler)) continue;

                    var names = handler.EntityType == ImportEntityType.MockTest
                        ? new[] { handler.SheetName, "Placement Test" }
                        : [handler.SheetName];
                    foreach (var name in names)
                    {
                        var sheet = ExcelSheetReader.FindSheet(workbook, name);
                        if (sheet is null) continue;
                        var rows = ToExcelRows(ExcelSheetReader.ReadRows(sheet));
                        if (rows.Count == 0)
                        {
                            response.Sheets.Add(new SheetImportResponse
                            {
                                EntityType = handler.EntityType,
                                SheetName = name,
                            });
                            continue;
                        }

                        await media.PrepareAsync(rows, cancellationToken);
                        var sheetResult = zipMode && handler is VocabularyImportHandler vocabularyHandler
                            ? await vocabularyHandler.BuildZipDiffAsync(rows, cancellationToken)
                            : zipMode && handler is KanjiImportHandler kanjiHandler
                                ? await kanjiHandler.BuildZipDiffAsync(rows, cancellationToken)
                                : zipMode && handler is GrammarImportHandler grammarHandler
                                    ? await grammarHandler.BuildZipDiffAsync(rows, cancellationToken)
                                    : handler is IWorkbookLessonAwareImportHandler lessonAwareHandler
                                        ? await lessonAwareHandler.BuildDiffAsync(rows, workbookLessons, cancellationToken)
                                        : await handler.BuildDiffAsync(rows, cancellationToken);
                        sheetResult.SheetName = name;
                        if (handler.EntityType == ImportEntityType.MockTest)
                            MockTestWorkbookRelations.Enrich(workbook, sheetResult, name == "Placement Test");
                        response.Sheets.Add(sheetResult);
                    }
                }

                if (response.Sheets.Count == 0)
                {
                    var expected = onlyType is null
                        ? string.Join(", ", allHandlers.Select(h => h.SheetName))
                        : targetHandlers.FirstOrDefault()?.SheetName ?? onlyType.Value.ToString();
                    return ApiResponse<ImportPreviewResponse>.Fail(
                        $"Không tìm thấy sheet hợp lệ nào trong file. Các tên sheet được hỗ trợ: {expected}.");
                }

                return ApiResponse<ImportPreviewResponse>.Success(response);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                return ApiResponse<ImportPreviewResponse>.Fail("Không đọc được file Excel: " + ex.Message);
            }
        }

        private static List<ExcelRow> ToExcelRows(IReadOnlyList<ExcelRow> rows)
            => rows.Select(row => new ExcelRow
            {
                RowNumber = row.RowNumber,
                Fields = row.Fields.ToDictionary(
                    pair => ExcelSheetReader.Normalize(pair.Key),
                    pair => pair.Value)
            }).ToList();

        public async Task<ApiResponse<ImportConfirmResponse>> ConfirmAsync(
            ConfirmImportRequest request, int actorUserId, CancellationToken cancellationToken)
        {
            var batchId = request.BatchId ?? Guid.NewGuid();
            var response = ApiResponse<ImportConfirmResponse>.Fail("Không thể lưu nội dung.");
            try
            {
                await unitOfWork.ExecuteContentAuthorWriteAsync(actorUserId, async token =>
                    response = await SaveDraftsAsync(request, actorUserId, batchId, token), cancellationToken);
                if (response.IsSuccess && request.SubmitForReview && response.Result is not null)
                {
                    var submitResult = await manualContent.SubmitBatchAsync(response.Result.BatchId, cancellationToken);
                    if (!submitResult.IsSuccess)
                    {
                        return ApiResponse<ImportConfirmResponse>.Fail(
                            submitResult.ErrorMessage ?? "Đã lưu dữ liệu nhưng chưa gửi duyệt được. Vui lòng kiểm tra trong Lịch sử nhập liệu.",
                            (System.Net.HttpStatusCode)submitResult.StatusCode);
                    }
                }
                return response;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return ApiResponse<ImportConfirmResponse>.Fail("Lỗi khi lưu bản nháp: " + ex.Message);
            }
        }

        private async Task<ApiResponse<ImportConfirmResponse>> SaveDraftsAsync(ConfirmImportRequest request, int actorUserId,
            Guid batchId, CancellationToken cancellationToken)
        {
            if (batchId == Guid.Empty || request.Rows is not { Count: > 0 })
                return ApiResponse<ImportConfirmResponse>.Fail("Không có dòng hợp lệ để lưu bản nháp.");
            var sourceFileName = string.IsNullOrWhiteSpace(request.SourceFileName)
                ? "Import Excel.xlsx" : Path.GetFileName(request.SourceFileName.Trim());
            if (sourceFileName.Length > 260)
                return ApiResponse<ImportConfirmResponse>.Fail("Tên file Excel quá dài.");
            var isZipImport = sourceFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

            var existingBatch = await unitOfWork.ContentApprovalRequests.Query()
                .Where(item => !item.IsDeleted && item.BatchId == batchId)
                .GroupBy(item => new { item.SubmittedByUserId, item.SourceFileName })
                .Select(group => new { AuthorId = group.Key.SubmittedByUserId, FileName = group.Key.SourceFileName,
                    Count = group.Count() })
                .ToListAsync(cancellationToken);
            if (existingBatch.Any(item => item.AuthorId != actorUserId || item.FileName != sourceFileName))
                return ApiResponse<ImportConfirmResponse>.Fail("Mã lô import đã được sử dụng cho file khác.");
            var existingCount = existingBatch.Sum(item => item.Count);
            var now = DateTime.UtcNow;
            var drafts = new List<ContentApprovalRequest>();

            var types = request.Rows.Select(row => row.EntityType).Distinct().ToArray();
            var openRows = await unitOfWork.ContentApprovalRequests.Query()
                .Where(item => !item.IsDeleted && item.SubmittedByUserId == actorUserId && types.Contains(item.EntityType) &&
                    (item.Status == ContentApprovalStatus.Draft || item.Status == ContentApprovalStatus.PendingReview))
                .Select(item => new { item.EntityType, item.RowKey,
                    PayloadJson = item.EntityType == ImportEntityType.PracticeExercise ? item.PayloadJson : null,
                    item.TargetEntityId }).ToListAsync(cancellationToken);
            var seen = openRows.Select(item => (item.EntityType, item.RowKey,
                item.EntityType == ImportEntityType.PracticeExercise ? ManualContentService.ReadListInfo(item.PayloadJson)?.CertificateLevelId : null))
                .ToHashSet();
            var savedBatchRows = existingCount == 0
                ? []
                : await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
                    .Where(item => !item.IsDeleted && item.BatchId == batchId)
                    .Select(item => new { item.EntityType, item.RowKey,
                        PayloadJson = item.EntityType == ImportEntityType.PracticeExercise ? item.PayloadJson : null,
                        item.TargetEntityId })
                    .ToListAsync(cancellationToken);
            seen.UnionWith(savedBatchRows.Select(item => (item.EntityType, item.RowKey,
                item.EntityType == ImportEntityType.PracticeExercise ? ManualContentService.ReadListInfo(item.PayloadJson)?.CertificateLevelId : null)));
            var skillNames = types.Contains(ImportEntityType.MockTest)
                ? (await unitOfWork.LanguageSkills.GetAllAsync(cancellationToken)).ToDictionary(skill => skill.Id, skill => skill.Name)
                : new Dictionary<int, string>();
            var importLevels = await unitOfWork.CertificateLevels.Query().AsNoTracking()
                .Where(level => !level.IsDeleted && !level.CertificateType.IsDeleted &&
                    level.CertificateType.IsActive && level.CertificateType.Name == "JLPT")
                .ToDictionaryAsync(level => level.Id, cancellationToken);
            var levelCodes = importLevels.ToDictionary(pair => pair.Key, pair => pair.Value.Code);
            var seenTargets = openRows.Where(item => item.TargetEntityId.HasValue)
                .Select(item => (item.EntityType, item.TargetEntityId!.Value)).ToHashSet();
            seenTargets.UnionWith(savedBatchRows.Where(item => item.TargetEntityId.HasValue)
                .Select(item => (item.EntityType, item.TargetEntityId!.Value)));
            var zipRowKeys = request.Rows.Select(row => row.RowKey).Distinct().ToArray();
            var pendingZipRows = isZipImport
                ? await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
                    .Where(item => !item.IsDeleted && item.Status == ContentApprovalStatus.PendingReview &&
                        item.BatchId != batchId && types.Contains(item.EntityType) &&
                        zipRowKeys.Contains(item.RowKey))
                    .Select(item => new { item.EntityType, item.RowKey, item.PayloadJson }).ToListAsync(cancellationToken)
                : null;
            var pendingZipKeys = pendingZipRows?.Select(item => (item.EntityType,
                Key: ContentBankKey.From(item.EntityType, item.RowKey, item.PayloadJson))).ToHashSet();

            foreach (var row in request.Rows)
            {
                // Phòng thủ: chỉ nhận New/Modified có payload, dù FE đáng lẽ đã lọc trước khi gửi.
                if (row.Action is not (ImportRowAction.New or ImportRowAction.Modified)) continue;
                if (string.IsNullOrWhiteSpace(row.PayloadJson) || string.IsNullOrWhiteSpace(row.RowKey)) continue;
                if (row.RowKey.Length > 500 || !Enum.IsDefined(row.EntityType))
                    return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: thông tin học liệu không hợp lệ.");
                var zipLessonLink = isZipImport && row.Action == ImportRowAction.Modified &&
                    ZipLessonContentLinks.IsLinkOnly(row.EntityType, row.ChangedFields, row.PayloadJson, row.TargetEntityId);
                var zipLessonUpdate = isZipImport && row.Action == ImportRowAction.Modified &&
                    row.EntityType == ImportEntityType.Lesson && row.TargetEntityId is > 0;
                if (isZipImport)
                {
                    if (row.Action != ImportRowAction.New && !zipLessonLink && !zipLessonUpdate)
                        return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: ZIP chỉ gửi nội dung mới hoặc cập nhật bài học và liên kết học liệu đã có.");
                    var naturalKey = ContentBankKey.From(row.EntityType, row.RowKey, row.PayloadJson);
                    if (pendingZipKeys?.Contains((row.EntityType, naturalKey)) == true)
                        return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: nội dung đã gửi Admin và đang chờ duyệt. Hãy kiểm tra ZIP lại.");
                    if (!zipLessonLink && !zipLessonUpdate && await manualContent.HasPublishedTargetAsync(row.EntityType, row.PayloadJson, cancellationToken))
                        return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: nội dung đã có trong cơ sở dữ liệu. Hãy kiểm tra ZIP lại.");
                    if (zipLessonLink && !await MatchesZipLinkTargetAsync(row.EntityType, row.PayloadJson,
                            row.TargetEntityId!.Value, cancellationToken))
                        return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: học liệu gốc không khớp với nội dung ZIP.");
                    if (zipLessonUpdate && !await MatchesZipLessonTargetAsync(row.PayloadJson,
                            row.TargetEntityId!.Value, cancellationToken))
                        return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: bài học gốc không khớp với nội dung ZIP.");
                }
                var info = ManualContentService.ReadListInfo(row.PayloadJson);
                var levelId = info?.CertificateLevelId ?? 0;
                var allowsNoLevel = row.EntityType == ImportEntityType.Lesson ||
                    row.EntityType is ImportEntityType.Kanji or ImportEntityType.Vocabulary or ImportEntityType.Grammar
                    && !string.IsNullOrWhiteSpace(info?.LessonTitle) ||
                    row.EntityType == ImportEntityType.PracticeExercise
                    && (!string.IsNullOrWhiteSpace(info?.LessonTitle)
                        || PracticeExerciseScopes.Normalize(info?.Scope) == PracticeExerciseScopes.SelfPractice);
                if (levelId > 0 ? !levelCodes.ContainsKey(levelId) : !allowsNoLevel)
                    return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: hãy chọn cấp độ hợp lệ.");
                if (!seen.Add((row.EntityType, row.RowKey, row.EntityType == ImportEntityType.PracticeExercise ? levelId : null))) continue;
                if (row.EntityType == ImportEntityType.MockTest)
                {
                    var validationError = ValidateMockTestPayload(row.PayloadJson, skillNames, levelCodes);
                    if (validationError is not null)
                        return ApiResponse<ImportConfirmResponse>.Fail(
                            $"Dòng {row.SourceRowNumber}: {validationError}");
                }
                var payloadError = await manualContent.ValidateImportPayloadAsync(row.EntityType, row.PayloadJson,
                    cancellationToken, importLevels);
                if (payloadError is not null)
                    return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: {payloadError}");
                if (row.Action == ImportRowAction.Modified)
                {
                    if (row.TargetEntityId is not > 0)
                        return ApiResponse<ImportConfirmResponse>.Fail($"Dòng {row.SourceRowNumber}: thiếu học liệu gốc để cập nhật.");
                    if (!zipLessonLink && !seenTargets.Add((row.EntityType, row.TargetEntityId.Value))) continue;
                }

                drafts.Add(new ContentApprovalRequest
                {
                    BatchId = batchId,
                    EntityType = row.EntityType,
                    Action = row.Action,
                    TargetEntityId = row.Action == ImportRowAction.Modified ? row.TargetEntityId : null,
                    RowKey = row.RowKey,
                    SourceRowNumber = row.SourceRowNumber,
                    SourceFileName = sourceFileName,
                    PayloadJson = row.PayloadJson,
                    // Admin xem được "đổi gì" (vd "Bài 1 (N5) → Bài 2 (N5)") khi duyệt.
                    DiffSummaryJson = row.ChangedFields is { Count: > 0 } ? JsonSerializer.Serialize(row.ChangedFields) : null,
                    Status = ContentApprovalStatus.Draft,
                    SubmittedByUserId = actorUserId,
                    SubmittedAt = now,
                });
            }

            if (drafts.Count == 0 && existingCount > 0)
                return ApiResponse<ImportConfirmResponse>.Success(new ImportConfirmResponse
                {
                    BatchId = batchId,
                    DraftsCreatedCount = existingCount,
                    SkippedCount = request.Rows.Count,
                });
            if (drafts.Count == 0)
                return ApiResponse<ImportConfirmResponse>.Fail(
                    "Không có nội dung mới để lưu. Hãy kiểm tra các bản nháp hoặc nội dung đang chờ duyệt của bạn.");

            await unitOfWork.ContentApprovalRequests.AddRangeAsync(drafts, cancellationToken);
            var bankKeys = drafts.Select(draft => ContentBankKey.From(draft.EntityType, draft.RowKey, draft.PayloadJson))
                .Distinct().ToArray();
            var bankItems = await unitOfWork.ContentBankItems.Query()
                .Where(item => !item.IsDeleted && item.OwnerUserId == actorUserId && bankKeys.Contains(item.NaturalKey))
                .ToListAsync(cancellationToken);
            var bankByKey = bankItems.ToDictionary(item => (item.EntityType, item.NaturalKey));
            var newBankItems = new List<ContentBankItem>();
            foreach (var draft in drafts)
            {
                var naturalKey = ContentBankKey.From(draft.EntityType, draft.RowKey, draft.PayloadJson);
                if (!bankByKey.TryGetValue((draft.EntityType, naturalKey), out var bankItem))
                {
                    bankItem = new ContentBankItem { OwnerUserId = actorUserId, EntityType = draft.EntityType, NaturalKey = naturalKey };
                    newBankItems.Add(bankItem);
                    bankByKey.Add((draft.EntityType, naturalKey), bankItem);
                }
                bankItem.PayloadJson = draft.PayloadJson;
                bankItem.TargetEntityId = draft.TargetEntityId;
                bankItem.Status = ContentApprovalStatus.Draft;
                bankItem.LatestBatchId = batchId;
            }
            await unitOfWork.ContentBankItems.AddRangeAsync(newBankItems, cancellationToken);
            if (audioTranscriptions is not null)
                await audioTranscriptions.QueuePayloadsAsync(
                    drafts.Where(draft => !isZipImport || draft.EntityType is
                            ImportEntityType.MockTest or ImportEntityType.PracticeExercise)
                        .Select(draft => draft.PayloadJson).ToArray(), actorUserId, cancellationToken,
                    skipProvidedTranscripts: isZipImport);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return ApiResponse<ImportConfirmResponse>.Success(new ImportConfirmResponse
            {
                BatchId = batchId,
                DraftsCreatedCount = existingCount + drafts.Count,
                SkippedCount = request.Rows.Count - drafts.Count,
            });
        }

        private async Task<bool> MatchesZipLinkTargetAsync(ImportEntityType type, string payloadJson,
            int targetId, CancellationToken ct)
        {
            try
            {
                return type switch
                {
                    ImportEntityType.Vocabulary => await MatchesVocabularyAsync(),
                    ImportEntityType.Kanji => await MatchesKanjiAsync(),
                    ImportEntityType.Grammar => await MatchesGrammarAsync(),
                    _ => false,
                };
            }
            catch (JsonException) { return false; }

            async Task<bool> MatchesVocabularyAsync()
            {
                var p = JsonSerializer.Deserialize<VocabularyImportPayloadResponse>(payloadJson);
                return p is not null && await unitOfWork.Vocabularies.Query().AnyAsync(v =>
                    !v.IsDeleted && v.Status == ContentStatus.Published && v.Id == targetId &&
                    v.Word == p.Word && v.Reading == p.Reading, ct);
            }

            async Task<bool> MatchesKanjiAsync()
            {
                var p = JsonSerializer.Deserialize<KanjiImportPayloadResponse>(payloadJson);
                return p is not null && await unitOfWork.Kanjis.Query().AnyAsync(k =>
                    !k.IsDeleted && k.Status == ContentStatus.Published && k.Id == targetId &&
                    k.Character == p.Character, ct);
            }

            async Task<bool> MatchesGrammarAsync()
            {
                var p = JsonSerializer.Deserialize<GrammarImportPayloadResponse>(payloadJson);
                return p is not null && await unitOfWork.GrammarPatterns.Query().AnyAsync(g =>
                    !g.IsDeleted && g.Status == ContentStatus.Published && g.Id == targetId &&
                    g.Title == p.Title, ct);
            }
        }

        private async Task<bool> MatchesZipLessonTargetAsync(string payloadJson, int targetId, CancellationToken ct)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<LessonImportPayloadResponse>(payloadJson);
                return payload is not null && await unitOfWork.Lessons.Query().AnyAsync(lesson =>
                    !lesson.IsDeleted && lesson.Id == targetId && lesson.Title == payload.Title &&
                    lesson.CertificateLevelId == payload.CertificateLevelId, ct);
            }
            catch (JsonException) { return false; }
        }

        internal static string? ValidateMockTestPayload(string payloadJson, IReadOnlyDictionary<int, string> skillNames,
            IReadOnlyDictionary<int, string> levelCodes, bool requireFullCoverage = true)
        {
            MockTestImportPayloadResponse? payload;
            try
            {
                payload = JsonSerializer.Deserialize<MockTestImportPayloadResponse>(payloadJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException ex) { return $"Payload MockTest không hợp lệ: {ex.Message}"; }
            if (payload is null || payload.Sections.Count == 0) return "MockTest phải có ít nhất một section.";
            if (!levelCodes.TryGetValue(payload.CertificateLevelId, out var levelCode))
                return "Cấp độ của đề thi không tồn tại hoặc đã bị xóa.";
            foreach (var section in payload.Sections)
            {
            var passageCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var passage in section.Passages)
            {
                if (string.IsNullOrWhiteSpace(passage.PassageCode) || !passageCodes.Add(passage.PassageCode))
                    return $"Phần '{section.Title}' có PassageCode rỗng hoặc trùng.";
                if (string.IsNullOrWhiteSpace(passage.Title))
                    return $"Passage '{passage.PassageCode}' thiếu Title.";
            }
            foreach (var question in section.Questions)
            {
                if (question.PassageCode is { Length: > 0 } code && !passageCodes.Contains(code))
                    return $"Phần '{section.Title}', câu số {question.SortOrder}: PassageCode '{code}' không tồn tại trong phần.";
                var type = JlptMockQuestionFormats.NormalizeQuestionType(question.QuestionType);
                if (type is null) return $"QuestionType '{question.QuestionType}' không được hỗ trợ.";
                var skill = skillNames.GetValueOrDefault(section.LanguageSkillId) ?? section.LanguageSkillName;
                var passageAudio = question.PassageCode is { Length: > 0 }
                    ? section.Passages.FirstOrDefault(passage => passage.PassageCode.Equals(
                        question.PassageCode, StringComparison.OrdinalIgnoreCase))?.AudioUrl
                    : null;
                var audioError = ImportHandlerSupport.ValidateMockListeningAudio(type, question.AudioUrl ?? passageAudio,
                    skill, section.Title, section.CertificateSectionCode);
                if (audioError is not null)
                    return $"Phần '{section.Title}', câu số {question.SortOrder}: {audioError}";
                if (JlptMockQuestionFormats.IsSingleChoice(type))
                {
                    if (question.Options.Count < 2 || question.Options.Count(option => option.IsCorrect) != 1)
                        return $"Câu '{question.QuestionText}' dạng {type} cần ít nhất 2 lựa chọn và đúng 1 đáp án đúng.";
                }
                else if (type.Equals("MultipleChoice", StringComparison.OrdinalIgnoreCase))
                {
                    if (question.Options.Count < 2 || question.Options.All(option => !option.IsCorrect))
                        return $"Câu '{question.QuestionText}' dạng MultipleChoice cần ít nhất 2 lựa chọn và có đáp án đúng.";
                }
                else if (new[] { "Ordering", "FillBlank", "Matching", "ShortAnswer" }
                    .Contains(type, StringComparer.OrdinalIgnoreCase))
                {
                    if (question.Options.Count != 0 || question.InteractionData is null || question.AnswerKey is null)
                        return $"Câu '{question.QuestionText}' dạng {type} cần InteractionDataJson và AnswerKeyJson, không dùng các cột Option.";
                    if (SentenceOrdering.IsType(type) && !SentenceOrdering.TryRead(question.InteractionData, question.AnswerKey, out _, out _))
                        return $"Câu '{question.QuestionText}': {SentenceOrdering.InvalidContentMessage}";
                }
                else return $"QuestionType '{type}' không được hỗ trợ.";
                var formatError = JlptMockQuestionFormats.Validate(question, levelCode, skill);
                if (formatError is not null)
                    return $"Phần '{section.Title}', câu số {question.SortOrder}: {formatError}";
            }
            }
            return requireFullCoverage && !payload.IsPlacementAssessment
                ? ImportHandlerSupport.ValidateMockTestCoverage(levelCode, payload.Sections, skillNames)
                : null;
        }
    }
}
