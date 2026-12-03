using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

/// <summary>
/// One place that resolves the class policy pinned to an enrollment and evaluates JLPT retake-support eligibility,
/// so Learner, Mentor and Admin screens and the request/review endpoints never compute it differently.
/// </summary>
internal static class RetakeEligibilityEvaluator
{
    /// <summary>
    /// Policy that applies to the enrollment: the version pinned on the enrollment, else the version pinned on its class,
    /// else (legacy rows only) the version effective when the course started. Never "the latest" policy.
    /// </summary>
    public static async Task<MentorGroupPolicy?> ResolvePolicyAsync(
        IUnitOfWork uow, IMentorGroupPolicyService? policies, StudyCourse course, CancellationToken ct)
    {
        if (course.GroupPolicy is not null) return course.GroupPolicy;
        if (course.CohortId is int cohortId)
        {
            var pinned = await uow.StudyCohorts.Query().AsNoTracking()
                .Where(x => x.Id == cohortId && x.GroupPolicyId != null)
                .Select(x => x.GroupPolicy)
                .FirstOrDefaultAsync(ct);
            if (pinned is not null) return pinned;
        }
        return policies is null
            ? null
            : await policies.GetEffectiveAsync(course.StartsAt ?? course.Cohort?.StartsAt ?? DateTime.UtcNow, ct);
    }

    public static async Task<CourseEligibility> EvaluateAsync(
        IUnitOfWork uow, IMentorGroupPolicyService? policies, StudyCourse course, CancellationToken ct,
        IReadOnlyCollection<HomeworkAssignment>? assignments = null)
    {
        var policy = await ResolvePolicyAsync(uow, policies, course, ct);
        assignments ??= course.CohortId.HasValue
            ? await uow.HomeworkAssignments.Query().AsNoTracking()
                .Include(h => h.Submission)
                .Where(h => !h.IsDeleted && h.StudyCourseId == course.Id)
                .ToListAsync(ct)
            : [];
        var retaken = await uow.StudyCourses.Query().AsNoTracking().AnyAsync(x => x.RetakeOfId == course.Id, ct);
        return CourseRetakePolicy.Evaluate(course, retaken, policy, assignments);
    }
}

/// <summary>Stores the Mentor retake plan in the existing <c>MentorSupportPlan</c> column (JSON v1 or legacy text).</summary>
internal static class RetakeSupportPlanFormat
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? Normalize(SaveRetakeSupportPlan r)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var goal = Clean(r.Goal);
        var content = Clean(r.Content);
        var structured = goal is not null || content is not null || r.FocusSkills is { Count: > 0 }
            || Clean(r.Materials) is not null || Clean(r.Timeline) is not null || Clean(r.Guidance) is not null;
        if (!structured)
            return Clean(r.SupportPlan);
        if (goal is null || content is null)
            return null;
        var skills = (r.FocusSkills ?? [])
            .Select(s => s?.Trim().ToLowerInvariant())
            .Where(s => s is "vocabulary" or "grammar" or "reading" or "listening")
            .Distinct()
            .ToList();
        return JsonSerializer.Serialize(new
        {
            v = 1,
            goal,
            focusSkills = skills,
            content,
            materials = Clean(r.Materials),
            timeline = Clean(r.Timeline),
            guidance = Clean(r.Guidance),
        }, Json);
    }
}
