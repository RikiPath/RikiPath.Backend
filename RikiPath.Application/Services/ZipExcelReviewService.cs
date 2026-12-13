using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed record ZipExcelReviewRow(ImportEntityType EntityType, string SheetName, int SourceRowNumber,
    string RowKey, string Decision, string Message);

public sealed record ZipExcelTopicReviewRow(string Title, string? CertificateLevelCode, string? Description,
    string? ExistingDescription, string Decision, string Message, int LessonCount);

public sealed record ZipExcelReviewResult(ImportPreviewResponse Preview, IReadOnlyList<ZipExcelReviewRow> Rows,
    IReadOnlyList<ZipExcelTopicReviewRow> Topics);

/// <summary>ZIP-only review after the author has inspected the workbook and its media.</summary>
public sealed class ZipExcelReviewService(IExcelContentImportService imports, IUnitOfWork unitOfWork)
{
    public async Task<ApiResponse<ZipExcelReviewResult>> CheckAsync(Stream workbook, string fileName,
        int authorId, CancellationToken ct, bool isAdmin = false)
    {
        var preview = await imports.PreviewZipAsync(workbook, fileName, ct);
        if (!preview.IsSuccess || preview.Result is null)
            return ApiResponse<ZipExcelReviewResult>.Fail(preview.ErrorMessage ?? "Không kiểm tra được nội dung ZIP.");

        var sheets = preview.Result.Sheets;
        var types = sheets.Select(sheet => sheet.EntityType).Distinct().ToArray();
        var keys = sheets.SelectMany(sheet => sheet.Rows).Select(row => row.RowKey)
            .Where(key => !string.IsNullOrWhiteSpace(key)).Distinct().ToArray();
        var open = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && types.Contains(item.EntityType) && keys.Contains(item.RowKey) &&
                (item.Status == ContentApprovalStatus.PendingReview ||
                 item.Status == ContentApprovalStatus.Draft && item.SubmittedByUserId == authorId))
            .Select(item => new { item.EntityType, item.RowKey, item.PayloadJson, item.Status })
            .ToListAsync(ct);
        var openKeys = open.ToLookup(item => (item.EntityType,
            NaturalKey: ContentBankKey.From(item.EntityType, item.RowKey, item.PayloadJson)),
            item => item.Status);
        var seen = new HashSet<(ImportEntityType Type, string Key)>();
        var results = new List<ZipExcelReviewRow>();
        foreach (var sheet in sheets)
            foreach (var row in sheet.Rows)
            {
                ct.ThrowIfCancellationRequested();
                string decision;
                string message;
                var naturalKey = string.IsNullOrWhiteSpace(row.PayloadJson)
                    ? row.RowKey : ContentBankKey.From(sheet.EntityType, row.RowKey, row.PayloadJson);
                var matching = openKeys[(sheet.EntityType, naturalKey)];
                if (matching.Contains(ContentApprovalStatus.PendingReview))
                    (decision, message) = ("Pending", "Nội dung đã được gửi và đang chờ Admin duyệt.");
                else if (matching.Any())
                    (decision, message) = ("Draft", "Nội dung đã có trong bản nháp của bạn.");
                else if (row.Action == ImportRowAction.Error)
                    (decision, message) = ("Invalid", "Dòng có lỗi, cần sửa trong Excel rồi tải lại ZIP.");
                else if (row.Action == ImportRowAction.Modified && ZipLessonContentLinks.IsLinkOnly(sheet.EntityType, row.ChangedFields, row.PayloadJson, row.TargetEntityId))
                {
                    if (!seen.Add((sheet.EntityType, naturalKey)))
                        (decision, message) = ("DuplicateInZip", "Nội dung bị lặp trong gói ZIP này.");
                    else
                        (decision, message) = ("Ready", isAdmin
                            ? "Nội dung đã có, sẽ tự động liên kết với bài học khi tải nội dung."
                            : "Nội dung đã có, sẽ liên kết với bài học sau khi Admin duyệt.");
                }
                else if (row.Action == ImportRowAction.Modified && sheet.EntityType == ImportEntityType.Lesson)
                    (decision, message) = ("Ready", isAdmin
                        ? "Bài học có thay đổi, sẵn sàng cập nhật khi tải nội dung."
                        : "Bài học có thay đổi, có thể gửi Admin duyệt.");
                else if (row.Action is ImportRowAction.Modified or ImportRowAction.Unchanged)
                    (decision, message) = ("Exists", "Nội dung đã có trong cơ sở dữ liệu.");
                else if (string.IsNullOrWhiteSpace(row.PayloadJson))
                    (decision, message) = ("Invalid", "Không đọc được nội dung của dòng.");
                else
                {
                    if (!seen.Add((sheet.EntityType, naturalKey)))
                        (decision, message) = ("DuplicateInZip", "Nội dung bị lặp trong gói ZIP này.");
                    else
                        (decision, message) = ("Ready", isAdmin
                            ? "Nội dung mới, sẵn sàng tự động mapping khi tải nội dung."
                            : "Nội dung mới, có thể gửi duyệt.");
                }
                results.Add(new ZipExcelReviewRow(sheet.EntityType, sheet.SheetName, row.SourceRowNumber,
                    row.RowKey, decision, message));
            }
        var topics = await ReviewTopicsAsync(sheets, results, isAdmin, ct);
        return ApiResponse<ZipExcelReviewResult>.Success(new ZipExcelReviewResult(preview.Result, results, topics));
    }

    private async Task<IReadOnlyList<ZipExcelTopicReviewRow>> ReviewTopicsAsync(
        IReadOnlyList<SheetImportResponse> sheets, List<ZipExcelReviewRow> decisions, bool isAdmin, CancellationToken ct)
    {
        var lessonRows = sheets.Where(sheet => sheet.EntityType == ImportEntityType.Lesson)
            .SelectMany(sheet => sheet.Rows.Select(row => new { sheet.SheetName, Row = row }))
            .Where(item => item.Row.ParsedFields.TryGetValue("topicTitle", out var title) &&
                !string.IsNullOrWhiteSpace(title))
            .ToList();
        if (lessonRows.Count == 0) return [];

        var titleKeys = lessonRows.Select(item => item.Row.ParsedFields["topicTitle"]!.Trim().ToUpperInvariant())
            .Distinct().ToArray();
        var existingTopics = await unitOfWork.Topics.Query().AsNoTracking()
            .Where(topic => !topic.IsDeleted && titleKeys.Contains(topic.Title.Trim().ToUpper()))
            .Include(topic => topic.Lessons).ThenInclude(lesson => lesson.CertificateLevel)
            .AsSplitQuery().ToListAsync(ct);
        var decisionByRow = decisions.Where(item => item.EntityType == ImportEntityType.Lesson)
            .ToDictionary(item => (item.SheetName, item.SourceRowNumber), item => item.Decision);
        var result = new List<ZipExcelTopicReviewRow>();
        var groups = lessonRows.GroupBy(item => (
            Title: item.Row.ParsedFields["topicTitle"]!.Trim().ToUpperInvariant(),
            Level: item.Row.ParsedFields.GetValueOrDefault("certificateLevelCode")?.Trim().ToUpperInvariant() ?? string.Empty));
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var title = group.First().Row.ParsedFields["topicTitle"]!.Trim();
            var descriptions = group.Select(item => item.Row.ParsedFields.GetValueOrDefault("topicDescription")?.Trim())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal).ToList();
            var description = descriptions.FirstOrDefault();
            var matches = existingTopics.Where(topic =>
                    string.Equals(topic.Title.Trim().Normalize(), title.Normalize(), StringComparison.OrdinalIgnoreCase))
                .Where(topic => !topic.Lessons.Any(lesson => !lesson.IsDeleted) ||
                    topic.Lessons.Any(lesson => !lesson.IsDeleted &&
                        string.Equals(lesson.CertificateLevel?.Code ?? string.Empty, group.Key.Level, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(topic => topic.Lessons.Any(lesson => !lesson.IsDeleted &&
                    string.Equals(lesson.CertificateLevel?.Code ?? string.Empty, group.Key.Level, StringComparison.OrdinalIgnoreCase)))
                .ThenBy(topic => topic.Id).ToList();
            var existing = matches.FirstOrDefault();
            var rowDecisions = group.Select(item => decisionByRow.GetValueOrDefault(
                (item.SheetName, item.Row.SourceRowNumber))).ToList();
            string decision;
            string message;
            if (descriptions.Count > 1)
            {
                (decision, message) = ("Invalid", "Các bài học cùng chủ đề có mô tả Topic khác nhau trong ZIP.");
                foreach (var item in group)
                {
                    var index = decisions.FindIndex(row => row.EntityType == ImportEntityType.Lesson &&
                        row.SheetName == item.SheetName && row.SourceRowNumber == item.Row.SourceRowNumber);
                    if (index >= 0 && decisions[index].Decision == "Ready")
                        decisions[index] = decisions[index] with { Decision = "Invalid", Message = message };
                }
            }
            else if (existing is null)
                (decision, message) = ("New", isAdmin
                    ? "Chủ đề mới sẽ được tự động tạo và mapping khi tải nội dung bài học liên quan."
                    : "Chủ đề mới sẽ được tạo khi Admin duyệt bài học liên quan.");
            else if (description is not null && existing.Description != description)
                (decision, message) = ("Modified", isAdmin
                    ? "Mô tả chủ đề sẽ được cập nhật khi tải nội dung bài học liên quan."
                    : "Mô tả chủ đề sẽ được cập nhật khi Admin duyệt bài học liên quan.");
            else
                (decision, message) = ("Unchanged", "Chủ đề đã có và không thay đổi.");

            if (decision is "New" or "Modified" && !rowDecisions.Contains("Ready"))
            {
                if (rowDecisions.Contains("Pending"))
                    (decision, message) = ("Pending", isAdmin
                        ? "Bài học liên quan đang chờ xử lý."
                        : "Bài học liên quan đã gửi Admin duyệt.");
                else if (rowDecisions.Contains("Draft"))
                    (decision, message) = ("Draft", "Bài học liên quan đã được lưu nháp.");
                else
                    (decision, message) = ("Invalid", "Cần sửa bài học liên quan trước khi gửi chủ đề.");
            }
            result.Add(new ZipExcelTopicReviewRow(title, group.Key.Level, description, existing?.Description,
                decision, message, group.Count()));
        }
        return result;
    }
}
