using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.WebApi.Infrastructure;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses.ClassQuizzes;

namespace RikiPath.WebApi.Controllers;

/// <summary>In-class skill quizzes — Mentor side (Admin read-only).</summary>
[ApiController]
[Authorize(Roles = "Mentor,Admin")]
[Route("api/mentor/class-quizzes")]
public sealed class MentorClassQuizzesController(IClassQuizService quizzes) : ControllerBase
{
    /// <summary>Danh sách bài kiểm tra của Giáo viên (lọc theo lớp nếu có).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? cohortId, CancellationToken ct)
    {
        var r = await quizzes.GetMentorQuizzesAsync(cohortId, ct);
        return StatusCode(r.StatusCode, r);
    }

    /// <summary>Chi tiết bài kiểm tra: cấu trúc đề (kèm đáp án), học viên được giao và kết quả.</summary>
    [HttpGet("{quizId:int}")]
    public async Task<IActionResult> Detail(int quizId, CancellationToken ct)
    {
        var r = await quizzes.GetMentorQuizDetailAsync(quizId, ct);
        return StatusCode(r.StatusCode, r);
    }

    /// <summary>Kho câu hỏi được phép dùng cho lớp (đúng cấp độ lớp, không gồm bộ đề đánh giá được bảo vệ).</summary>
    [HttpGet("bank")]
    public async Task<IActionResult> Bank([FromQuery] int cohortId, CancellationToken ct)
    {
        var r = await quizzes.GetBankAsync(cohortId, ct);
        return StatusCode(r.StatusCode, r);
    }

    /// <summary>Tạo và giao bài kiểm tra cho lớp (đề được chốt phiên bản khi giao).</summary>
    [HttpPost]
    [Authorize(Roles = "Mentor")]
    public async Task<IActionResult> Create([FromQuery] int cohortId, [FromBody] CreateClassQuizRequest request, CancellationToken ct)
    {
        var r = await quizzes.CreateAsync(cohortId, request, ct);
        return StatusCode(r.StatusCode, r);
    }

    /// <summary>Kết quả và bài làm của một học viên.</summary>
    [HttpGet("assignments/{assignmentId:int}/result")]
    public async Task<IActionResult> LearnerResult(int assignmentId, CancellationToken ct)
    {
        var r = await quizzes.GetMentorLearnerResultAsync(assignmentId, ct);
        return StatusCode(r.StatusCode, r);
    }
}

/// <summary>In-class skill quizzes — Learner side. Answers/submit reuse /api/PlacementTest/attempts/{attemptId}.</summary>
[ApiController]
[Authorize(Roles = "Learner")]
[Route("api/class-quizzes")]
public sealed class LearnerClassQuizzesController(IClassQuizService quizzes, IPracticeTestService engine) : ControllerBase
{
    /// <summary>Bài kiểm tra được giao cho học viên (lọc theo lớp nếu có).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? cohortId, CancellationToken ct)
    {
        var r = await quizzes.GetLearnerQuizzesAsync(cohortId, ct);
        return StatusCode(r.StatusCode, r);
    }

    /// <summary>Bắt đầu hoặc tiếp tục bài kiểm tra (không cho bắt đầu sau hạn, một lượt làm).</summary>
    [ClassRecordWrite(ClassRecordSource.QuizAssignment, "assignmentId")]
    [HttpPost("assignments/{assignmentId:int}/start")]
    public async Task<IActionResult> Start(int assignmentId, CancellationToken ct)
    {
        var r = await engine.StartClassQuizAsync(assignmentId, ct);
        return StatusCode((int)r.StatusCode, r);
    }

    /// <summary>Kết quả bài kiểm tra; đáp án chỉ công bố khi cả lớp đã làm xong hoặc đã hết hạn.</summary>
    [HttpGet("assignments/{assignmentId:int}/result")]
    public async Task<IActionResult> Result(int assignmentId, CancellationToken ct)
    {
        var r = await quizzes.GetLearnerResultAsync(assignmentId, ct);
        return StatusCode(r.StatusCode, r);
    }
}
