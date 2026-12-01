using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Responses;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed partial class StudyCourseService
{
    public Task<ApiResponse<object>> MentorAssignmentsAsync(int cohortId, CancellationToken ct) => Run(async () =>
    {
        var cohort = await uow.StudyCohorts.Query().AsNoTracking().SingleOrDefaultAsync(x => x.Id == cohortId, ct);
        Rule(cohort is not null, "REPLACEMENT_COHORT_NOT_FOUND", "Không tìm thấy lớp.", HttpStatusCode.NotFound);
        var rows = await uow.StudyCohortMentorAssignments.Query().AsNoTracking()
            .Where(x => x.CohortId == cohortId).OrderBy(x => x.Id).ToListAsync(ct);
        if (Actor.Role != Role.Admin && !(Actor.Role == Role.Mentor
            && (cohort!.MentorId == Actor.Id || rows.Any(x => x.MentorId == Actor.Id || x.PreviousMentorId == Actor.Id))))
            throw new UnauthorizedAccessException();
        return rows.Select(history => new
        {
            history.Id,
            history.PreviousMentorId,
            history.MentorId,
            history.EffectiveFromSessionNumber,
            history.EffectiveFromUtc,
            history.AffectedSessionCount,
            Reason = Actor.Role == Role.Admin ? history.Reason : null,
            history.AssignedById,
            history.PolicyVersionSnapshot,
            history.CreatedAtUtc,
        }).ToList();
    });
}
