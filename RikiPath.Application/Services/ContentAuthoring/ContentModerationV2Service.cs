using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.DTOs.ContentAuthoring;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Content;
using RikiPath.Application.Responses;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services.ContentAuthoring;

/// <summary>Review state lives in ContentApprovalRequest; approved payload is mapped by ContentApprovalService.</summary>
public sealed class ContentModerationV2Service(
    IUnitOfWork unitOfWork,
    IContentApprovalService approvals,
    ISidebarCounterNotifier? sidebarNotifier = null) : IContentModerationV2Service
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<ApiResponse<PagedResult<ModerationQueueItemDto>>> ListQueueAsync(
        ContentApprovalStatus? status, ImportEntityType? entityType, string? keyword,
        int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = unitOfWork.ContentApprovalRequests.Query().AsNoTracking().Include(r => r.SubmittedBy)
            .Where(r => !r.IsDeleted && r.Status != ContentApprovalStatus.Draft);
        if (status.HasValue) query = query.Where(r => r.Status == status.Value);
        if (entityType.HasValue) query = query.Where(r => r.EntityType == entityType.Value);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLower();
            query = query.Where(r => r.RowKey.ToLower().Contains(term));
        }
        var levels = await unitOfWork.CertificateLevels.Query().AsNoTracking().Where(l => !l.IsDeleted)
            .ToDictionaryAsync(l => l.Id, l => l.Code, ct);
        var skills = await unitOfWork.LanguageSkills.Query().AsNoTracking().Where(s => !s.IsDeleted)
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.SubmittedAt).ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return ApiResponse<PagedResult<ModerationQueueItemDto>>.Success(new PagedResult<ModerationQueueItemDto>
        {
            Page = page, PageSize = pageSize, TotalCount = total,
            Items = rows.Select(r => MapQueueItem(r, levels, skills)).ToList()
        });
    }

    public async Task<ApiResponse<ModerationDetailDto>> GetDetailAsync(int requestId, CancellationToken ct)
    {
        var request = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking().Include(r => r.SubmittedBy)
            .FirstOrDefaultAsync(r => r.Id == requestId && !r.IsDeleted, ct);
        if (request is null) return ApiResponse<ModerationDetailDto>.NotFound("Không tìm thấy yêu cầu kiểm duyệt.");
        var levels = await unitOfWork.CertificateLevels.Query().AsNoTracking().Where(l => !l.IsDeleted)
            .ToDictionaryAsync(l => l.Id, l => l.Code, ct);
        var skills = await unitOfWork.LanguageSkills.Query().AsNoTracking().Where(s => !s.IsDeleted)
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        object? preview = null;
        if (!string.IsNullOrWhiteSpace(request.PayloadJson))
        {
            try { preview = JsonSerializer.Deserialize<object>(request.PayloadJson, JsonOpts); }
            catch (JsonException) { }
        }
        var version = request.TargetEntityId.HasValue &&
            (request.EntityType is ImportEntityType.MockTest or ImportEntityType.PracticeSet)
            ? await unitOfWork.MockTests.Query().AsNoTracking()
                .Where(test => test.Id == request.TargetEntityId.Value).Select(test => (int?)test.Version)
                .FirstOrDefaultAsync(ct)
            : null;
        ContentStatus? entityPublishStatus = request.Status == ContentApprovalStatus.Approved
            ? ContentStatus.Published
            : (request.Status == ContentApprovalStatus.Unpublished ? ContentStatus.Unpublished : null);
        if (request.TargetEntityId.HasValue &&
            (request.EntityType is ImportEntityType.MockTest or ImportEntityType.PracticeSet))
        {
            var targetExam = await unitOfWork.MockTests.Query().AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == request.TargetEntityId.Value && !t.IsDeleted, ct);
            if (targetExam is not null)
            {
                entityPublishStatus = await MockContentReviewState.IsApprovedExamAsync(unitOfWork, targetExam, ct)
                    ? ContentStatus.Published
                    : (request.Status == ContentApprovalStatus.Approved || request.Status == ContentApprovalStatus.Unpublished
                        ? ContentStatus.Unpublished
                        : entityPublishStatus);
            }
        }
        return ApiResponse<ModerationDetailDto>.Success(new ModerationDetailDto
        {
            Summary = MapQueueItem(request, levels, skills),
            PayloadJson = request.PayloadJson,
            StructuredPreview = preview,
            ValidationSummaryJson = request.ValidationSummaryJson,
            ReviewHistory = ReviewHistoryHelper.Parse(request.ReviewHistoryJson),
            CurrentEntityPublishStatus = entityPublishStatus,
            CurrentEntityVersion = version
        });
    }

    public async Task<ApiResponse<ModerationDetailDto>> ModerateAsync(int requestId,
        ModerateContentV2Request decision, int adminUserId, string adminName, CancellationToken ct)
    {
        var request = await unitOfWork.ContentApprovalRequests.Query()
            .FirstOrDefaultAsync(r => r.Id == requestId && !r.IsDeleted, ct);
        if (request is null) return ApiResponse<ModerationDetailDto>.NotFound("Không tìm thấy yêu cầu kiểm duyệt.");
        if (request.Status != ContentApprovalStatus.PendingReview &&
            !(decision.Decision == ModerationDecision.Publish && request.Status == ContentApprovalStatus.Approved))
            return ApiResponse<ModerationDetailDto>.Fail("Yêu cầu đã được xử lý.", HttpStatusCode.Conflict);
        if (decision.Decision is ModerationDecision.RequestChanges or ModerationDecision.Reject &&
            string.IsNullOrWhiteSpace(decision.ReviewNote))
            return ApiResponse<ModerationDetailDto>.Fail("Vui lòng nhập lý do/ghi chú.", HttpStatusCode.BadRequest);
        var approving = decision.Decision is ModerationDecision.Approve or ModerationDecision.ApproveAndPublish or ModerationDecision.Publish;
        if (decision.Decision == ModerationDecision.Publish && request.Status == ContentApprovalStatus.Approved)
            return await GetDetailAsync(requestId, ct);

        if (decision.Decision == ModerationDecision.RequestChanges)
        {
            var priorStatus = request.Status;
            var now = DateTime.UtcNow;
            request.Status = ContentApprovalStatus.ChangesRequested;
            request.ReviewNote = decision.ReviewNote?.Trim();
            request.ReviewedAt = now;
            request.ReviewedByName = adminName;
            ReviewHistoryHelper.Append(
                request,
                "ChangesRequested",
                priorStatus,
                ContentApprovalStatus.ChangesRequested,
                adminUserId,
                adminName,
                now,
                decision.ReviewNote);
            var bank = await unitOfWork.ContentBankItems.Query().FirstOrDefaultAsync(item =>
                !item.IsDeleted && item.OwnerUserId == request.SubmittedByUserId &&
                item.EntityType == request.EntityType && item.LatestBatchId == request.BatchId, ct);
            if (bank is not null) bank.Status = request.Status;
            await unitOfWork.AdminAuditLogs.AddAsync(new AdminAuditLog
            {
                ActorUserId = adminUserId,
                EntityType = nameof(ContentApprovalRequest),
                EntityId = request.Id,
                Action = "ChangesRequested",
                AfterJson = JsonSerializer.Serialize(new { request.Id, Status = request.Status.ToString() }, JsonOpts),
                Reason = request.ReviewNote,
                CreatedAtUtc = now
            }, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }
        else
        {
            var reviewed = await approvals.ReviewRequestAsync(requestId, new ReviewContentRequest
            {
                Approve = approving,
                RequestChanges = !approving && decision.Decision == ModerationDecision.RequestChanges,
                ReviewNote = decision.ReviewNote
            }, ct);
            if (!reviewed.IsSuccess)
                return ApiResponse<ModerationDetailDto>.Fail(reviewed.ErrorMessage ?? "Không thể duyệt nội dung.",
                    (HttpStatusCode)reviewed.StatusCode);
        }
        if (sidebarNotifier is not null)
        {
            await sidebarNotifier.NotifyUsersAsync([request.SubmittedByUserId], "content_moderated", ct);
            await sidebarNotifier.NotifyAdminsAsync("content_moderated", ct);
        }
        return await GetDetailAsync(requestId, ct);
    }

    public async Task<ApiResponse> UnpublishAsync(UnpublishContentRequest request, int adminUserId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason)) return ApiResponse.Fail("Vui lòng nhập lý do ngừng xuất bản.");
        if (!string.Equals(request.TargetType, "Exam", StringComparison.OrdinalIgnoreCase))
            return ApiResponse.Fail("Câu hỏi và passage thuộc đề; hãy ngừng xuất bản đề thi chứa chúng.", HttpStatusCode.BadRequest);
        var exam = await unitOfWork.MockTests.Query().FirstOrDefaultAsync(t => t.Id == request.TargetId && !t.IsDeleted, ct);
        if (exam is null) return ApiResponse.NotFound("Không tìm thấy đề thi.");
        var approved = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .Where(r => !r.IsDeleted && r.TargetEntityId == exam.Id && r.Status == ContentApprovalStatus.Approved &&
                (r.EntityType == ImportEntityType.MockTest || r.EntityType == ImportEntityType.PracticeSet))
            .OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        if (approved is null && exam.IsManagedWorkflow)
            return ApiResponse.Fail("Đề thi chưa được duyệt.", HttpStatusCode.Conflict);
        if (!await MockContentReviewState.IsApprovedExamAsync(unitOfWork, exam, ct))
            return ApiResponse.Fail("Đề thi đã ngừng xuất bản.", HttpStatusCode.Conflict);
        var now = DateTime.UtcNow;
        var reason = request.Reason.Trim();
        exam.IsManagedWorkflow = true;
        var entry = new ContentApprovalRequest
        {
            BatchId = Guid.NewGuid(),
            EntityType = approved?.EntityType ?? ImportEntityType.MockTest,
            Action = ImportRowAction.Modified,
            TargetEntityId = exam.Id,
            RowKey = exam.Title,
            PayloadJson = approved?.PayloadJson ?? "{}",
            SourceRowNumber = 1,
            SourceFileName = "Admin",
            Status = ContentApprovalStatus.Unpublished,
            SubmittedByUserId = adminUserId,
            SubmittedAt = now,
            ReviewedAt = now,
            ReviewedByName = "Admin",
            ReviewNote = reason,
            SourceType = "Admin"
        };
        ReviewHistoryHelper.Append(entry, "Unpublished", ContentApprovalStatus.Approved, ContentApprovalStatus.Unpublished, adminUserId, "Admin", now, reason);
        await unitOfWork.ContentApprovalRequests.AddAsync(entry, ct);
        await unitOfWork.AdminAuditLogs.AddAsync(new AdminAuditLog
        {
            ActorUserId = adminUserId,
            EntityType = "Exam",
            EntityId = exam.Id,
            Action = "Unpublish",
            AfterJson = JsonSerializer.Serialize(new { status = "Unpublished" }),
            Reason = reason,
            CreatedAtUtc = now
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);
        if (sidebarNotifier is not null) await sidebarNotifier.NotifyAdminsAsync("content_unpublished", ct);
        return ApiResponse.Success();
    }

    public async Task<ApiResponse> RepublishAsync(UnpublishContentRequest request, int adminUserId, string adminName, CancellationToken ct)
    {
        if (!string.Equals(request.TargetType, "Exam", StringComparison.OrdinalIgnoreCase))
            return ApiResponse.Fail("Chỉ hỗ trợ xuất bản lại đề thi hoặc bộ luyện tập.", HttpStatusCode.BadRequest);
        var exam = await unitOfWork.MockTests.Query().FirstOrDefaultAsync(t => t.Id == request.TargetId && !t.IsDeleted, ct);
        if (exam is null) return ApiResponse.NotFound("Không tìm thấy đề thi.");
        if (await MockContentReviewState.IsApprovedExamAsync(unitOfWork, exam, ct))
            return ApiResponse.Fail("Đề thi đang được sử dụng.", HttpStatusCode.Conflict);

        var latest = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .Where(r => !r.IsDeleted && r.TargetEntityId == exam.Id &&
                (r.EntityType == ImportEntityType.MockTest || r.EntityType == ImportEntityType.PracticeSet))
            .OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? "Xuất bản lại" : request.Reason.Trim();
        var entry = new ContentApprovalRequest
        {
            BatchId = Guid.NewGuid(),
            EntityType = latest?.EntityType ?? (exam.ExamKind == ExamKind.FullMockTest ? ImportEntityType.MockTest : ImportEntityType.PracticeSet),
            Action = ImportRowAction.Modified,
            TargetEntityId = exam.Id,
            RowKey = exam.Title,
            PayloadJson = latest?.PayloadJson ?? "{}",
            SourceRowNumber = 1,
            SourceFileName = "Admin",
            Status = ContentApprovalStatus.Approved,
            SubmittedByUserId = adminUserId,
            SubmittedAt = now,
            ReviewedAt = now,
            ReviewedByName = adminName,
            ReviewNote = reason,
            SourceType = "Admin"
        };
        ReviewHistoryHelper.Append(entry, "Republished", ContentApprovalStatus.Unpublished, ContentApprovalStatus.Approved, adminUserId, adminName, now, reason);
        await unitOfWork.ContentApprovalRequests.AddAsync(entry, ct);
        await unitOfWork.AdminAuditLogs.AddAsync(new AdminAuditLog
        {
            ActorUserId = adminUserId,
            EntityType = "Exam",
            EntityId = exam.Id,
            Action = "Republish",
            AfterJson = JsonSerializer.Serialize(new { status = "Published" }),
            Reason = reason,
            CreatedAtUtc = now
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);
        if (sidebarNotifier is not null) await sidebarNotifier.NotifyAdminsAsync("content_republished", ct);
        return ApiResponse.Success();
    }

    private static ModerationQueueItemDto MapQueueItem(ContentApprovalRequest request,
        Dictionary<int, string> levels, Dictionary<int, string> skills) => new()
    {
        RequestId = request.Id,
        BatchId = request.BatchId,
        EntityType = request.EntityType,
        RowKey = request.RowKey,
        TargetEntityId = request.TargetEntityId,
        Status = request.Status,
        AuthorUserId = request.SubmittedByUserId,
        AuthorName = request.SubmittedBy is null ? $"User #{request.SubmittedByUserId}"
            : $"{request.SubmittedBy.FirstName} {request.SubmittedBy.LastName}".Trim(),
        SourceType = request.SourceType,
        SourceReference = request.SourceReference,
        LevelCode = request.CertificateLevelId.HasValue && levels.TryGetValue(request.CertificateLevelId.Value, out var code) ? code : null,
        SkillName = request.LanguageSkillId.HasValue && skills.TryGetValue(request.LanguageSkillId.Value, out var name) ? name : null,
        AiProvenance = DeserializeOrDefault<AiProvenanceDto>(request.AiProvenanceJson),
        SubmittedAt = request.SubmittedAt,
        ReviewedByName = request.ReviewedByName,
        ReviewedAt = request.ReviewedAt,
        ReviewNote = request.ReviewNote
    };

    private static T? DeserializeOrDefault<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
        catch (JsonException) { return default; }
    }
}
