using Microsoft.AspNetCore.Http;

namespace RikiPath.Application.Requests.StudyCourses;

public sealed class CreateLearningFeedbackRequest
{
    public string Topic { get; set; } = "Other";
    public string Message { get; set; } = "";
    public int? CourseSessionId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public IFormFile? Evidence { get; set; }
}

public sealed class LearningFeedbackReplyRequest
{
    public string Response { get; set; } = "";
    public int ExpectedRevision { get; set; }
}

public sealed class ComplaintWorkflowRequest
{
    public IFormFile? Evidence { get; set; }
    public string Action { get; set; } = "";
    public string Message { get; set; } = "";
    public int ExpectedRevision { get; set; }
    public bool ShareEvidence { get; set; }
}
