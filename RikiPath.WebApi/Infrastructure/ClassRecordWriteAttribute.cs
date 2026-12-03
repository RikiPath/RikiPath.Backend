using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RikiPath.Application;
using RikiPath.Application.Responses;
using RikiPath.Application.Services;

namespace RikiPath.WebApi.Infrastructure;

/// <summary>Which route value identifies the class whose learning records an action writes.</summary>
public enum ClassRecordSource
{
    Cohort,
    HomeworkAssignment,
    Enrollment,
    QuizAssignment,
}

/// <summary>
/// Refuses learning-record writes (homework, quiz, attendance, schedule) for a completed class, for every role,
/// whatever client sent the request. Critical write paths also re-check under the class lock in their transaction.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ClassRecordWriteAttribute(ClassRecordSource source, string routeKey) : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.RouteData.Values.TryGetValue(routeKey, out var raw) && int.TryParse(raw?.ToString(), out var id))
        {
            var uow = context.HttpContext.RequestServices.GetRequiredService<IUnitOfWork>();
            var ct = context.HttpContext.RequestAborted;
            var cohortId = source switch
            {
                ClassRecordSource.Cohort => id,
                ClassRecordSource.HomeworkAssignment => await ClassRecordLock.CohortOfHomeworkAsync(uow, id, ct),
                ClassRecordSource.Enrollment => await ClassRecordLock.CohortOfEnrollmentAsync(uow, id, ct),
                ClassRecordSource.QuizAssignment => await ClassRecordLock.CohortOfQuizAssignmentAsync(uow, id, ct),
                _ => null,
            };
            if (await ClassRecordLock.IsCompletedAsync(uow, cohortId, ct))
            {
                context.Result = new ObjectResult(ApiResponse<object>.Fail(
                    ClassRecordLock.Message, HttpStatusCode.Conflict, errorCode: ClassRecordLock.ErrorCode, retryable: false))
                { StatusCode = StatusCodes.Status409Conflict };
                return;
            }
        }
        await next();
    }
}
