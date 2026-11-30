using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Homework;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Homework;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

// Homework files on the existing private-verification storage (JPG/PNG/PDF + Word DOCX, 10 MB each = existing scan limit):
//  - Mentor attachments (đề bài / đáp án) shared by every recipient row of one giao bài (same FileKey).
//  - Multi-file learner submissions. Legacy single-file PrivateScanReference stays readable via /scan.
public sealed partial class HomeworkService
{
    // Count limits only protect the request size (10 files × 10 MB per request); they are not a business rule.
    public const int MaxHomeworkAttachmentFiles = 10;
    public const int MaxHomeworkSubmissionFiles = 10;

    public sealed record HomeworkFileStream(PrivateVerificationReadResult Content, string FileName);

    /// <summary>Validated files of a new giao bài plus the Mentor's private answer guide.</summary>
    public sealed record HomeworkCreateExtras(
        string? AnswerGuide,
        List<(IFormFile File, string ContentType)> PromptFiles,
        List<(IFormFile File, string ContentType)> AnswerFiles);

    private static readonly HashSet<string> DocumentTypes =
        ["image/jpeg", "image/png", "application/pdf", HomeworkDocumentFormat.DocxMediaType];

    /// <summary>Detects JPG/PNG/PDF/DOCX from the real content (declared Content-Type and extension are not trusted).</summary>
    private static async Task<string?> DetectDocumentTypeAsync(IFormFile file, CancellationToken ct)
    {
        if (file is not { Length: >= 8 and <= ScanLimit }) return null;
        var signature = new byte[8];
        await using var stream = file.OpenReadStream();
        await stream.ReadExactlyAsync(signature, ct);
        if (signature.AsSpan(0, 3).SequenceEqual(new byte[] { 255, 216, 255 })) return "image/jpeg";
        if (signature.AsSpan().SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (signature.AsSpan(0, 4).SequenceEqual(new byte[] { 37, 80, 68, 70 })) return "application/pdf";
        if (HomeworkDocumentFormat.HasZipSignature(signature))
        {
            await using var package = file.OpenReadStream();
            using var buffer = new MemoryStream();
            await package.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            return HomeworkDocumentFormat.IsSafeDocx(buffer) ? HomeworkDocumentFormat.DocxMediaType : null;
        }
        return null;
    }

    private static string SafeFileName(string? raw, string contentType)
    {
        var name = Path.GetFileName(raw ?? string.Empty);
        name = new string(name.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = contentType switch
            {
                "application/pdf" => "tai-lieu.pdf",
                "image/png" => "anh.png",
                HomeworkDocumentFormat.DocxMediaType => "tai-lieu.docx",
                _ => "anh.jpg",
            };
        return name.Length > 255 ? name[^255..] : name;
    }

    private async Task<(List<(IFormFile File, string ContentType)> Files, string? Error)> ValidateDocumentsAsync(
        IReadOnlyList<IFormFile>? files, int maxCount, CancellationToken ct)
    {
        var list = (files ?? []).Where(f => f is not null).ToList();
        if (list.Count > maxCount)
            return (new(), $"Chỉ được tải tối đa {maxCount} tệp.");
        var accepted = new List<(IFormFile, string)>(list.Count);
        foreach (var file in list)
        {
            var type = await DetectDocumentTypeAsync(file, ct);
            if (type is null || !DocumentTypes.Contains(type))
                return (new(), $"Tệp \"{SafeFileName(file.FileName, "application/pdf")}\" phải là ảnh JPG/PNG, PDF hoặc Word DOCX tối đa 10 MB.");
            accepted.Add((file, type));
        }
        return (accepted, null);
    }

    private static HomeworkFileView ToFileView(HomeworkAssignmentAttachment a)
        => new(a.FileKey, a.FileName, a.ContentType, a.SizeBytes, a.Kind);

    private static HomeworkFileView ToFileView(HomeworkSubmissionFile f)
        => new(f.FileKey, f.FileName, f.ContentType, f.SizeBytes);

    /// <summary>Learners only ever see "Prompt" attachments; Mentor/Admin also see the internal answer key.</summary>
    private static IReadOnlyList<HomeworkFileView> VisibleAttachments(HomeworkAssignment assignment, Role role)
        => assignment.Attachments
            .Where(a => !a.IsDeleted && (role is Role.Mentor or Role.Admin || a.Kind == HomeworkAssignmentAttachment.PromptKind))
            .OrderBy(a => a.Kind == HomeworkAssignmentAttachment.PromptKind ? 0 : 1).ThenBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(ToFileView).ToList();

    /// <summary>All rows of the same giao bài the Mentor may manage (rows of one request share a group key).</summary>
    private IQueryable<HomeworkAssignment> GroupRowsFor(ClaimDTO actor, int assignmentId, Guid? groupKey)
        => groupKey is Guid key
            ? AssignmentsFor(actor, null).Where(a => a.CohortAssignmentGroupKey == key)
            : AssignmentsFor(actor, null).Where(a => a.Id == assignmentId);

    /// <summary>
    /// Best-effort compensation for private objects uploaded during a request that then failed before saving.
    /// Uses CancellationToken.None so an aborted request still cleans up; a cleanup failure never hides the original error.
    /// </summary>
    private async Task DiscardUnsavedUploadsAsync(IEnumerable<string> references)
    {
        if (storage is null) return;
        foreach (var reference in references.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct())
        {
            try
            {
                await storage.DeletePrivateVerificationAsync(reference, CancellationToken.None);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException
                                           or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Leave it: the object is private, unreferenced and unreachable through any API.
            }
        }
    }

    private async Task SaveOrDiscardUploadsAsync(List<string> uploadedReferences, CancellationToken ct)
    {
        try
        {
            await unit.SaveChangesAsync(ct);
        }
        catch
        {
            await DiscardUnsavedUploadsAsync(uploadedReferences);
            throw;
        }
    }

    /// <summary>Giao bài with content, private answer guide and files in one request (multipart).</summary>
    public async Task<ApiResponse<List<int>>> CreateCohortAssignmentsWithFilesAsync(int cohortId, CreateHomeworkRequest request,
        string? answerGuide, IReadOnlyList<IFormFile>? promptFiles, IReadOnlyList<IFormFile>? answerFiles, CancellationToken ct)
    {
        var (prompt, promptError) = await ValidateDocumentsAsync(promptFiles, MaxHomeworkAttachmentFiles, ct);
        if (promptError is not null) return ApiResponse<List<int>>.Fail(promptError);
        var (answers, answerError) = await ValidateDocumentsAsync(answerFiles, MaxHomeworkAttachmentFiles, ct);
        if (answerError is not null) return ApiResponse<List<int>>.Fail(answerError);
        return await CreateCohortAssignmentsAsync(cohortId, request, ct, new HomeworkCreateExtras(answerGuide, prompt, answers));
    }

    public async Task<ApiResponse<List<HomeworkFileView>>> AddAttachmentsAsync(int assignmentId, IReadOnlyList<IFormFile>? files,
        string? kind, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<List<HomeworkFileView>>.Fail("Chỉ Giáo viên mới được đính kèm tài liệu bài tập.", HttpStatusCode.Forbidden);
        if (storage is null)
            return ApiResponse<List<HomeworkFileView>>.Fail("Kho tài liệu chưa sẵn sàng.", HttpStatusCode.ServiceUnavailable);
        var normalizedKind = string.Equals(kind?.Trim(), HomeworkAssignmentAttachment.AnswerKeyKind, StringComparison.OrdinalIgnoreCase)
            ? HomeworkAssignmentAttachment.AnswerKeyKind
            : HomeworkAssignmentAttachment.PromptKind;
        var (accepted, error) = await ValidateDocumentsAsync(files, MaxHomeworkAttachmentFiles, ct);
        if (error is not null) return ApiResponse<List<HomeworkFileView>>.Fail(error);
        if (accepted.Count == 0) return ApiResponse<List<HomeworkFileView>>.Fail("Chọn ít nhất một tệp đính kèm.");

        var anchor = await AssignmentsFor(actor, null).AsNoTracking().Where(a => a.Id == assignmentId)
            .Select(a => new { a.Id, a.CohortAssignmentGroupKey }).SingleOrDefaultAsync(ct);
        if (anchor is null)
            return ApiResponse<List<HomeworkFileView>>.NotFound("Không tìm thấy bài tập của Giáo viên.");

        var rows = await GroupRowsFor(actor, assignmentId, anchor.CohortAssignmentGroupKey).AsTracking()
            .Include(a => a.Attachments).ToListAsync(ct);
        var existingKeys = rows.SelectMany(r => r.Attachments).Where(a => !a.IsDeleted).Select(a => a.FileKey).Distinct().Count();
        if (existingKeys + accepted.Count > MaxHomeworkAttachmentFiles * 2)
            return ApiResponse<List<HomeworkFileView>>.Fail("Bài tập đã đủ số tệp đính kèm tối đa.", HttpStatusCode.Conflict);

        var nextOrder = rows.SelectMany(r => r.Attachments).Select(a => a.SortOrder).DefaultIfEmpty(0).Max() + 1;
        var uploadedReferences = new List<string>();
        try
        {
            foreach (var (file, contentType) in accepted)
            {
                // Upload once; every recipient row references the same private object.
                await using var stream = file.OpenReadStream();
                var stored = await storage.UploadPrivateVerificationAsync(stream, contentType, actor.Id, ct);
                uploadedReferences.Add(stored.Url);
                var fileKey = Guid.NewGuid();
                var fileName = SafeFileName(file.FileName, contentType);
                foreach (var row in rows)
                {
                    row.Attachments.Add(new HomeworkAssignmentAttachment
                    {
                        FileKey = fileKey,
                        Kind = normalizedKind,
                        StorageReference = stored.Url,
                        FileName = fileName,
                        ContentType = contentType,
                        SizeBytes = file.Length,
                        SortOrder = nextOrder,
                    });
                }
                nextOrder++;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException
                                       or IOException or OperationCanceledException)
        {
            await DiscardUnsavedUploadsAsync(uploadedReferences);
            if (ex is OperationCanceledException) throw;
            return ApiResponse<List<HomeworkFileView>>.Fail("Chưa lưu được tệp đính kèm. Hãy thử lại.", HttpStatusCode.BadGateway);
        }
        try
        {
            await unit.SaveChangesAsync(ct);
        }
        catch
        {
            await DiscardUnsavedUploadsAsync(uploadedReferences);
            throw;
        }
        var anchorRow = rows.First(r => r.Id == assignmentId);
        return ApiResponse<List<HomeworkFileView>>.Created(VisibleAttachments(anchorRow, actor.Role).ToList());
    }

    public async Task<ApiResponse<bool>> RemoveAttachmentAsync(int assignmentId, Guid fileKey, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<bool>.Fail("Chỉ Giáo viên mới được gỡ tài liệu bài tập.", HttpStatusCode.Forbidden);
        var anchor = await AssignmentsFor(actor, null).AsNoTracking().Where(a => a.Id == assignmentId)
            .Select(a => new { a.Id, a.CohortAssignmentGroupKey }).SingleOrDefaultAsync(ct);
        if (anchor is null) return ApiResponse<bool>.NotFound("Không tìm thấy bài tập của Giáo viên.");
        var groupIds = await GroupRowsFor(actor, assignmentId, anchor.CohortAssignmentGroupKey).Select(a => a.Id).ToListAsync(ct);
        var targets = await unit.HomeworkAssignments.Query().AsTracking()
            .Where(a => groupIds.Contains(a.Id))
            .SelectMany(a => a.Attachments.Where(x => x.FileKey == fileKey && !x.IsDeleted))
            .ToListAsync(ct);
        if (targets.Count == 0) return ApiResponse<bool>.NotFound("Không tìm thấy tệp đính kèm.");
        // Soft delete only: learner work already submitted is never touched by editing the prompt.
        foreach (var target in targets)
        {
            target.IsDeleted = true;
            target.ModifiedDate = DateTime.UtcNow;
        }
        await unit.SaveChangesAsync(ct);
        return ApiResponse<bool>.Success(true);
    }

    public async Task<HomeworkFileStream?> ReadAttachmentAsync(int assignmentId, Guid fileKey, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        var learnerOnly = actor.Role is not (Role.Mentor or Role.Admin);
        var file = await AssignmentsFor(actor, null).AsNoTracking().Where(a => a.Id == assignmentId)
            .SelectMany(a => a.Attachments.Where(x => x.FileKey == fileKey && !x.IsDeleted
                && (!learnerOnly || x.Kind == HomeworkAssignmentAttachment.PromptKind)))
            .Select(x => new { x.StorageReference, x.FileName }).FirstOrDefaultAsync(ct);
        if (file is null || storage is null) return null;
        return new HomeworkFileStream(await storage.OpenPrivateVerificationAsync(file.StorageReference, ct), file.FileName);
    }

    public async Task<HomeworkFileStream?> ReadSubmissionFileAsync(int assignmentId, Guid fileKey, CancellationToken ct)
    {
        var file = await AssignmentsFor(claims.GetUserClaim(), null).AsNoTracking()
            .Where(a => a.Id == assignmentId && a.Submission != null && !a.Submission.IsDeleted)
            .SelectMany(a => a.Submission!.Files.Where(x => x.FileKey == fileKey && !x.IsDeleted))
            .Select(x => new { x.StorageReference, x.FileName }).FirstOrDefaultAsync(ct);
        if (file is null || storage is null) return null;
        return new HomeworkFileStream(await storage.OpenPrivateVerificationAsync(file.StorageReference, ct), file.FileName);
    }

    /// <summary>
    /// Multi-file submission. <paramref name="keepFileKeys"/> lists already-submitted files to keep (edit before the
    /// deadline); others are soft-deleted, <paramref name="files"/> are added. Same deadline/grade rules as every submit.
    /// </summary>
    public async Task<ApiResponse<HomeworkSubmissionDetail>> SubmitFilesAsync(int assignmentId, string? textContent,
        IReadOnlyList<IFormFile>? files, IReadOnlyList<Guid>? keepFileKeys, CancellationToken ct)
    {
        if (storage is null)
            return ApiResponse<HomeworkSubmissionDetail>.Fail("Kho bài nộp chưa sẵn sàng.", HttpStatusCode.ServiceUnavailable);
        var (accepted, error) = await ValidateDocumentsAsync(files, MaxHomeworkSubmissionFiles, ct);
        if (error is not null) return ApiResponse<HomeworkSubmissionDetail>.Fail(error);
        try
        {
            return await SubmitInternalAsync(assignmentId, new(textContent, null), null, ct,
                fileSet: (accepted, (keepFileKeys ?? []).ToHashSet()));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException)
        {
            return ApiResponse<HomeworkSubmissionDetail>.Fail("Chưa lưu được tệp bài làm. Hãy thử lại.", HttpStatusCode.BadGateway);
        }
    }
}
