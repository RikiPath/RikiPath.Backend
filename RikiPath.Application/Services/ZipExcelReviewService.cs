using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed record ZipExcelReviewRow(ImportEntityType EntityType, string SheetName, int SourceRowNumber,
    string RowKey, string Decision, string Message);

public sealed record ZipExcelReviewResult(ImportPreviewResponse Preview, IReadOnlyList<ZipExcelReviewRow> Rows);

/// <summary>ZIP-only review after the author has inspected the workbook and its media.</summary>
public sealed class ZipExcelReviewService(IExcelContentImportService imports, IUnitOfWork unitOfWork)
{
    public async Task<ApiResponse<ZipExcelReviewResult>> CheckAsync(Stream workbook, string fileName,
        int authorId, CancellationToken ct)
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
                    (decision, message) = ("Ready", "Nội dung đã có, sẽ liên kết với bài học sau khi Admin duyệt.");
            }
            else if (row.Action is ImportRowAction.Modified or ImportRowAction.Unchanged)
                (decision, message) = ("Exists", "Nội dung đã có trong cơ sở dữ liệu.");
            else if (string.IsNullOrWhiteSpace(row.PayloadJson))
                (decision, message) = ("Invalid", "Không đọc được nội dung của dòng.");
            else
            {
                if (!seen.Add((sheet.EntityType, naturalKey)))
                    (decision, message) = ("DuplicateInZip", "Nội dung bị lặp trong gói ZIP này.");
                else
                    (decision, message) = ("Ready", "Nội dung mới, có thể gửi duyệt.");
            }
            results.Add(new ZipExcelReviewRow(sheet.EntityType, sheet.SheetName, row.SourceRowNumber,
                row.RowKey, decision, message));
        }
        return ApiResponse<ZipExcelReviewResult>.Success(new ZipExcelReviewResult(preview.Result, results));
    }
}
