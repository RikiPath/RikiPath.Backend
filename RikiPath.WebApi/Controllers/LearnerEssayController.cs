using Microsoft.AspNetCore.Authorization;
using RikiPath.Application.Services;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Helpers;
using RikiPath.Application.Requests.Practice;
using RikiPath.Domain.Enums;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Route("api/learner-essays")]
[Authorize(Roles = "Learner")]
public class LearnerEssayController(ILearnerEssayService essayService,
    IPracticeSubmissionService practiceSubmissionService, SubscriptionAccessService subscriptions) : ControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Create([FromForm] SaveEssayDraftRequest request, CancellationToken cancellationToken)
        => Respond(await essayService.CreateAsync(request.Image, request.ContentText, request.OriginalOcrText, cancellationToken));

    [HttpPut("{id:int}/draft")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SaveDraft(int id, [FromForm] SaveEssayDraftRequest request, CancellationToken cancellationToken)
        => Respond(await essayService.SaveDraftAsync(id, request.Image, request.ContentText, request.OriginalOcrText, cancellationToken));

    [HttpPost("scan")]
    [RequireFeature(FeatureCodes.AiWriting)]
    public async Task<IActionResult> Scan(
        [FromForm] EssayImageRequest request,
        CancellationToken cancellationToken)
        // TEMPORARY AI TEST ACCESS: restore the purchase check after testing.
        // => (await subscriptions.GetAccessAsync(cancellationToken)).Writing
        //     ? Respond(await essayService.ScanAsync(request.Image, cancellationToken))
        //     : StatusCode(403, new { errorCode = "WRITING_PACKAGE_REQUIRED", errorMessage = "Bạn cần gói luyện viết." });
        => Respond(await essayService.ScanAsync(request.Image, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
        => Respond(await essayService.GetAllAsync(cancellationToken));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
        => Respond(await essayService.GetByIdAsync(id, cancellationToken));

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] UpdateEssayRequest request,
        CancellationToken cancellationToken)
        => Respond(await essayService.UpdateAsync(id, request.ContentText, cancellationToken));

    [HttpPost("{id:int}/rescan")]
    [RequireFeature(FeatureCodes.AiWriting)]
    public async Task<IActionResult> Rescan(
        int id,
        [FromForm] EssayImageRequest request,
        CancellationToken cancellationToken)
        // TEMPORARY AI TEST ACCESS: restore the purchase check after testing.
        // => (await subscriptions.GetAccessAsync(cancellationToken)).Writing
        //     ? Respond(await essayService.RescanAsync(id, request.Image, cancellationToken))
        //     : StatusCode(403, new { errorCode = "WRITING_PACKAGE_REQUIRED", errorMessage = "Bạn cần gói luyện viết." });
        => Respond(await essayService.RescanAsync(id, request.Image, cancellationToken));

    /// <summary>
    /// Chấm bản chép đã được người học kiểm tra. FE gọi scan, hiển thị và cho sửa Text,
    /// lưu ContentText bằng POST/PUT draft, rồi gửi chính ContentText đó vào đây.
    /// Chỉ bản chép đã xác nhận được gửi tới AI, không gửi lại ảnh hay văn bản OCR gốc.
    /// </summary>
    [HttpPost("{id:int}/grade")]
    public async Task<IActionResult> GradeConfirmed(int id, [FromBody] GradeConfirmedEssayRequest request,
        CancellationToken cancellationToken)
    {
        var essay = await essayService.GetByIdAsync(id, cancellationToken);
        if (!essay.IsSuccess)
            return StatusCode(essay.StatusCode, essay);

        if (string.IsNullOrWhiteSpace(request.ConfirmedText)
            || !string.Equals(essay.Result!.ContentText, request.ConfirmedText.Trim(), StringComparison.Ordinal))
            return BadRequest(new { errorCode = "ESSAY_CONFIRMATION_MISMATCH",
                errorMessage = "Bản xác nhận không khớp với bài đã lưu. Hãy lưu nội dung đã sửa rồi xác nhận lại." });

        if (HandwritingImageQualityValidator.ContainsUnreadableMarker(essay.Result.ContentText))
            return BadRequest(new { errorCode = "ESSAY_UNREADABLE_TEXT",
                errorMessage = "Hãy sửa các vị trí [không rõ] trước khi chấm bài." });

        var submission = new SubmitPracticeRequest
        {
            Type = SubmissionType.Writing,
            GradeWithAi = true,
            TextContent = essay.Result.ContentText,
            ImageUrl = essay.Result.ImageUrl,
            CertificateLevelId = request.CertificateLevelId,
            Topic = request.Topic,
        };
        var result = await subscriptions.UseAiAsync("writing",
            () => practiceSubmissionService.SubmitAsync(submission, cancellationToken),
            cancellationToken, value => value?.Grading is not null);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
        => Respond(await essayService.DeleteAsync(id, cancellationToken));

    private IActionResult Respond<T>(ApiResponse<T> result) => StatusCode(result.StatusCode, result);
}

public class SaveEssayDraftRequest
{
    public IFormFile? Image { get; set; }
    public string ContentText { get; set; } = string.Empty;
    public string? OriginalOcrText { get; set; }
}

public record UpdateEssayRequest(string ContentText);

public class GradeConfirmedEssayRequest
{
    /// <summary>Nội dung sau khi người học kiểm tra và lưu vào bài viết.</summary>
    public string ConfirmedText { get; set; } = string.Empty;
    public int CertificateLevelId { get; set; }
    public string? Topic { get; set; }
}

public class EssayImageRequest
{
    public IFormFile Image { get; set; } = null!;
}
