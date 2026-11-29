using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services.ContentAuthoring;

/// <summary>Approval requests own publication state; the mock content tables only hold content.</summary>
internal static class MockContentReviewState
{
    internal static IQueryable<int> ApprovedExamIds(IUnitOfWork unitOfWork)
    {
        var requests = unitOfWork.ContentApprovalRequests.Query().AsNoTracking();
        return requests
            .Where(request => !request.IsDeleted && request.Status == ContentApprovalStatus.Approved &&
                (request.EntityType == ImportEntityType.MockTest || request.EntityType == ImportEntityType.PracticeSet) &&
                request.TargetEntityId.HasValue &&
                !requests.Any(later => !later.IsDeleted && later.TargetEntityId == request.TargetEntityId &&
                    (later.EntityType == ImportEntityType.MockTest || later.EntityType == ImportEntityType.PracticeSet) &&
                    later.Id > request.Id && later.Status == ContentApprovalStatus.Unpublished))
            .Select(request => request.TargetEntityId!.Value);
    }

    internal static IQueryable<int> ApprovedQuestionIds(IUnitOfWork unitOfWork) =>
        unitOfWork.QuestionBankItems.Query().AsNoTracking()
            .Where(question => !question.IsDeleted && question.MockTestSection != null &&
                !question.MockTestSection.IsDeleted && !question.MockTestSection.MockTest.IsDeleted &&
                (!question.MockTestSection.MockTest.IsManagedWorkflow ||
                    ApprovedExamIds(unitOfWork).Contains(question.MockTestSection.MockTestId)))
            .Select(question => question.Id);

    internal static IQueryable<int> ApprovedPassageIds(IUnitOfWork unitOfWork) =>
        unitOfWork.ContentPassages.Query().AsNoTracking()
            .Where(passage => !passage.IsDeleted && passage.MockTestSection != null &&
                !passage.MockTestSection.IsDeleted && !passage.MockTestSection.MockTest.IsDeleted &&
                (!passage.MockTestSection.MockTest.IsManagedWorkflow ||
                    ApprovedExamIds(unitOfWork).Contains(passage.MockTestSection.MockTestId)))
            .Select(passage => passage.Id);

    internal static Task<bool> IsApprovedExamAsync(IUnitOfWork unitOfWork, MockTest exam, CancellationToken ct) =>
        !exam.IsManagedWorkflow
            ? Task.FromResult(true)
            : ApprovedExamIds(unitOfWork).ContainsAsync(exam.Id, ct);
}
