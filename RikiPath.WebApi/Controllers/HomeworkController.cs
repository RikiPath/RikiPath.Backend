using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.WebApi.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Text.Json;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Homework;
using RikiPath.Application.Requests.PracticeExercises;
using RikiPath.Application.Responses;
using RikiPath.Application.Services;
using RikiPath.WebApi.Services;

namespace RikiPath.WebApi.Controllers;

// PR #70 integration: các route của teammate là canonical (scan, ai-draft, PUT grade, bookings/*).
// Route Task 02/05 (cohorts, submit-scan, submission-scan, POST grade) giữ làm alias, gọi cùng một method canonical.
[ApiController]
[Route("api/homework")]
[Authorize(Roles = "Learner,Mentor,Admin")]
public sealed class HomeworkController(HomeworkService homework, IPracticeQuizService practice) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? learnerId, [FromQuery] int? cohortId,
        CancellationToken ct)
    {
        if (User.IsInRole("Admin") && learnerId is not > 0 && cohortId is not > 0)
            return BadRequest(ApiResponse<object>.Fail("Chọn lớp học hoặc học viên để xem bài tập."));
        return Ok(ApiResponse<object>.Success(await homework.GetAssignmentsAsync(learnerId, ct, cohortId)));
    }

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/scan"), Authorize(Roles = "Learner"), RequestSizeLimit(11000000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SubmitScan(int assignmentId, IFormFile? file, [FromForm] string? textContent, CancellationToken ct)
        => Send(await homework.SubmitScanAsync(assignmentId, file, ct, textContent));

    // Alias Task 02: form "scan" + "textContent".
    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/submit-scan"), Authorize(Roles = "Learner"), RequestSizeLimit(11000000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SubmitScanLegacy(int assignmentId, [FromForm] string? textContent, IFormFile? scan,
        CancellationToken ct)
        => Send(await homework.SubmitWithScanAsync(assignmentId, textContent, scan, ct));

    // Multi-file submission (ảnh/PDF, tối đa 5 tệp × 10 MB). keepFileKeys = files from the previous version to keep.
    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/submit-files"), Authorize(Roles = "Learner"), RequestSizeLimit(105_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SubmitFiles(int assignmentId, [FromForm] List<IFormFile>? files,
        [FromForm] string? textContent, [FromForm] List<Guid>? keepFileKeys, CancellationToken ct)
        => Send(await homework.SubmitFilesAsync(assignmentId, textContent, files, keepFileKeys, ct));

    [HttpGet("{assignmentId:int}/submission-files/{fileKey:guid}")]
    public async Task<IActionResult> SubmissionFile(int assignmentId, Guid fileKey, [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var file = await homework.ReadSubmissionFileAsync(assignmentId, fileKey, ct);
        return ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(
            this, file?.Content, Path.GetFileNameWithoutExtension(file?.FileName ?? $"bai-nop-{assignmentId}"), download);
    }

    // Mentor attachments (đề bài = Prompt, đáp án nội bộ = AnswerKey) applied to every recipient of the giao bài.
    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/attachments"), Authorize(Roles = "Mentor"), RequestSizeLimit(105_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> AddAttachments(int assignmentId, [FromForm] List<IFormFile>? files,
        [FromForm] string? kind, CancellationToken ct)
        => Send(await homework.AddAttachmentsAsync(assignmentId, files, kind, ct));

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpDelete("{assignmentId:int}/attachments/{fileKey:guid}"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> RemoveAttachment(int assignmentId, Guid fileKey, CancellationToken ct)
        => Send(await homework.RemoveAttachmentAsync(assignmentId, fileKey, ct));

    [HttpGet("{assignmentId:int}/attachments/{fileKey:guid}")]
    public async Task<IActionResult> Attachment(int assignmentId, Guid fileKey, [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var file = await homework.ReadAttachmentAsync(assignmentId, fileKey, ct);
        return ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(
            this, file?.Content, Path.GetFileNameWithoutExtension(file?.FileName ?? $"de-bai-{assignmentId}"), download);
    }

    [HttpGet("{assignmentId:int}/attachments/{fileKey:guid}/preview")]
    public async Task<IActionResult> AttachmentPreview(int assignmentId, Guid fileKey, CancellationToken ct)
    {
        var file = await homework.ReadAttachmentAsync(assignmentId, fileKey, ct);
        return ProposalAttachmentStreamHelper.PreviewPrivateVerificationResult(
            this, file?.Content, file?.FileName ?? $"de-bai-{assignmentId}");
    }

    [HttpGet("{assignmentId:int}/scan")]
    [HttpGet("{assignmentId:int}/submission-scan")]
    public async Task<IActionResult> Scan(int assignmentId, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var file = await homework.ReadScanAsync(assignmentId, ct);
        return ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(
            this, file, $"bai-nop-{assignmentId}", download);
    }

    //[HttpPost("{assignmentId:int}/ai-draft"), Authorize(Roles = "Mentor")]
    //public async Task<IActionResult> Draft(int assignmentId,
    //    [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] HomeworkAiDraftRequest? request, CancellationToken ct)
    //    => Send(await homework.CreateDraftAsync(assignmentId, ct, request?.JlptLevel, request?.MentorPrompt));

    [HttpPost("ai-drafts"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> BatchDraft(HomeworkAiBatchDraftRequest request, CancellationToken ct)
        => Send(await homework.CreateDraftsAsync(request, ct));

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/audio"), Authorize(Roles = "Learner"), RequestSizeLimit(5500000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SubmitAudio(int assignmentId, IFormFile? file, CancellationToken ct)
        => Send(await homework.SubmitAudioAsync(assignmentId, file, ct));

    [HttpGet("{assignmentId:int}/audio")]
    public async Task<IActionResult> Audio(int assignmentId, CancellationToken ct)
    {
        var audio = await homework.ReadAudioAsync(assignmentId, ct);
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return audio is null ? NotFound() : File(audio.Content, audio.ContentType);
    }

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPut("{assignmentId:int}/grade"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> Grade(int assignmentId, PublishHomeworkGradeRequest request, CancellationToken ct)
        => Send(await homework.PublishGradeAsync(assignmentId, request, ct));

    // Alias Task 02: GradeHomeworkAssignmentRequest (Passed/Score/Feedback/PublishAiDraft) → PublishGradeAsync.
    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/grade"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> GradeAndPublish(int assignmentId, GradeHomeworkAssignmentRequest request, CancellationToken ct)
        => Send(await homework.GradeAndPublishAsync(assignmentId, request, ct));

    [HttpGet("learners")]
    [Authorize(Roles = "Mentor")]
    public async Task<IActionResult> Learners(CancellationToken ct, [FromQuery] bool includeAllBookings = false)
        => Ok(ApiResponse<object>.Success(await homework.GetLearnersAsync(ct, includeAllBookings)));

    [HttpGet("catalog")]
    [Authorize(Roles = "Mentor")]
    public async Task<IActionResult> Catalog([FromQuery] string? level, [FromQuery] string? search, CancellationToken ct,
        [FromQuery] int page = 1, [FromQuery] string? skill = null)
        => Ok(ApiResponse<object>.Success(await homework.GetCatalogAsync(level, search, page, ct, skill)));

    [HttpPost]
    [Authorize(Roles = "Mentor")]
    public async Task<IActionResult> Create(CreateHomeworkRequest request, CancellationToken ct)
        => Send(await homework.CreateAsync(request, ct));

    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}")]
    [Authorize(Roles = "Mentor")]
    public async Task<IActionResult> CreateForCohort(int cohortId, CreateHomeworkRequest request, CancellationToken ct)
        => Send(await homework.CreateCohortAssignmentsAsync(cohortId, request, ct));

    // Giao bài: content + deadline + recipients + đề bài files + private đáp án (text and/or files) in one request.
    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/with-files"), Authorize(Roles = "Mentor"), RequestSizeLimit(210_000_000), RequestFormLimits(MultipartBodyLengthLimit = 210_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> CreateForCohortWithFiles(int cohortId,
        [FromForm] string? title, [FromForm] string? instructions, [FromForm] DateTimeOffset? dueAt,
        [FromForm] List<int>? targetLearnerIds, [FromForm] string? answerGuide,
        [FromForm] List<int>? lessonIds, [FromForm] List<int>? practiceExerciseIds,
        [FromForm] List<IFormFile>? promptFiles, [FromForm] List<IFormFile>? answerFiles,
        [FromForm] List<string>? promptDraftTokens, [FromForm] List<string>? answerDraftTokens,
        [FromForm] string? assignmentType, [FromForm] string? jlptLevel, [FromForm] string? questionsJson,
        CancellationToken ct)
    {
        if (title?.Length > 300 || instructions?.Length > 10000)
            return BadRequest(ApiResponse<object>.Fail("Tiêu đề tối đa 300 ký tự, nội dung tối đa 10.000 ký tự."));
        if (lessonIds?.Count > 30 || practiceExerciseIds?.Count > 30)
            return BadRequest(ApiResponse<object>.Fail("Mỗi bài tập chỉ được chọn tối đa 30 bài học và 30 bài luyện tập."));
        HomeworkQuestionRequest[]? questions;
        try
        {
            questions = string.IsNullOrWhiteSpace(questionsJson) ? null :
                JsonSerializer.Deserialize<HomeworkQuestionRequest[]>(questionsJson,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            return BadRequest(ApiResponse<object>.Fail("Bộ câu hỏi không đúng định dạng."));
        }
        var request = new CreateHomeworkRequest(null, title ?? string.Empty, instructions, dueAt,
            lessonIds?.ToArray(), practiceExerciseIds?.ToArray(), cohortId,
            targetLearnerIds is { Count: > 0 } ? targetLearnerIds : null,
            assignmentType, jlptLevel, questions);
        return Send(await homework.CreateCohortAssignmentsWithFilesAsync(cohortId, request, answerGuide, promptFiles, answerFiles, ct,
            promptDraftTokens, answerDraftTokens));
    }

    // Upload to the private Supabase bucket before assigning; a signed URL lets the Mentor review the document.
    [HttpPost("draft-files"), Authorize(Roles = "Mentor"), RequestSizeLimit(11_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadDraftFile(IFormFile? file, [FromForm] string? kind, CancellationToken ct)
        => Send(await homework.UploadDraftFileAsync(file, kind, ct));

    [HttpGet("draft-files/preview-url"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> RefreshDraftPreview([FromQuery] string token, [FromQuery] string? kind, CancellationToken ct)
        => Send(await homework.RefreshDraftPreviewAsync(token, kind, ct));

    [HttpGet("draft-files/preview"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> PreviewDraftFile([FromQuery] string token, [FromQuery] string? kind, CancellationToken ct)
    {
        var file = await homework.ReadDraftFileAsync(token, kind, ct);
        return ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(
            this, file?.Content, Path.GetFileNameWithoutExtension(file?.FileName ?? "tai-lieu-bai-tap"), false);
    }

    [HttpGet("draft-files/preview-content"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> PreviewDraftContent([FromQuery] string token, [FromQuery] string? kind, CancellationToken ct)
    {
        var file = await homework.ReadDraftFileAsync(token, kind, ct);
        return ProposalAttachmentStreamHelper.PreviewPrivateVerificationResult(
            this, file?.Content, file?.FileName ?? "tai-lieu-bai-tap");
    }

    [HttpDelete("draft-files"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> DiscardDraftFile([FromQuery] string token, [FromQuery] string? kind, CancellationToken ct)
        => Send(await homework.DiscardDraftFileAsync(token, kind, ct));

    [HttpGet("{assignmentId:int}/lessons/{lessonId:int}")]
    [Authorize(Roles = "Learner")]
    public async Task<IActionResult> Lesson(int assignmentId, int lessonId, CancellationToken ct)
        => Send(await homework.GetAssignedLessonAsync(assignmentId, lessonId, ct));

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/exercises/{exerciseId:int}/start")]
    [Authorize(Roles = "Learner")]
    public async Task<IActionResult> StartExercise(int assignmentId, int exerciseId, CancellationToken ct)
        => Send(await practice.StartHomeworkAttemptAsync(assignmentId, exerciseId, ct));

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/exercise-attempts/{attemptId:int}/submit")]
    [Authorize(Roles = "Learner")]
    public async Task<IActionResult> SubmitExercise(int assignmentId, int attemptId, SubmitPracticeExerciseAttemptRequest request,
        CancellationToken ct)
        => Send(await practice.SubmitHomeworkAttemptAsync(assignmentId, attemptId, request, ct));

    [ClassRecordWrite(ClassRecordSource.HomeworkAssignment, "assignmentId")]
    [HttpPost("{assignmentId:int}/submit")]
    [HttpPut("{assignmentId:int}/submit")]
    [Authorize(Roles = "Learner")]
    public async Task<IActionResult> Submit(int assignmentId, SubmitHomeworkRequest request, CancellationToken ct)
        => Send(await homework.SubmitAsync(assignmentId, request, ct));

    [HttpGet("report")]
    [Authorize(Roles = "Learner,Mentor")]
    public async Task<IActionResult> Report([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] int? learnerId,
        CancellationToken ct)
        => Send(await homework.GetReportAsync(from, to, learnerId, ct));

    private IActionResult Send<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
}
