using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed class CohortSessionLearningMaterialsService(
    IUnitOfWork uow,
    IClaimService claims) : ICohortSessionLearningMaterialsService
{
    private const int MaxLessons = 10;
    private static string PlanAction(int sessionId) => $"CohortSessionLessons:{sessionId}";
    private sealed record SavedPlan(string Detail, int ActorId);

    private Task<SavedPlan?> LatestPlanAsync(int cohortId, int sessionId, CancellationToken ct)
        => uow.StudyCourses.Query().AsNoTracking()
            .Where(c => c.CohortId == cohortId)
            .SelectMany(c => c.Audit.Where(a => a.Action == PlanAction(sessionId)))
            .OrderByDescending(a => a.Id).Select(a => new SavedPlan(a.Detail, a.ActorId)).FirstOrDefaultAsync(ct);

    public async Task<bool> HasPreparedAsync(int cohortId, int sessionId, CancellationToken ct = default)
    {
        var plan = await LatestPlanAsync(cohortId, sessionId, ct);
        if (string.IsNullOrWhiteSpace(plan?.Detail)) return false;
        var ids = plan.Detail.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var id) ? id : 0).Where(id => id > 0).ToArray();
        if (ids.Length is < 1 or > MaxLessons || ids.Distinct().Count() != ids.Length) return false;
        var cohort = await uow.StudyCohorts.Query().AsNoTracking().Where(c => c.Id == cohortId)
            .Select(c => new
            {
                c.Level,
                c.MentorId,
                SessionMentorId = c.Sessions.Where(s => s.Id == sessionId)
                    .Select(s => (int?)s.Availability.MentorId).FirstOrDefault()
            }).FirstOrDefaultAsync(ct);
        if (cohort is null || (cohort.MentorId != plan.ActorId && cohort.SessionMentorId != plan.ActorId)) return false;
        var levels = await uow.CertificateLevels.GetLearnerVisibleJlptLevelsAsync(ct);
        var level = levels.FirstOrDefault(x => string.Equals(x.Code, cohort.Level, StringComparison.OrdinalIgnoreCase));
        if (level is null) return false;
        var count = await uow.Lessons.Query().AsNoTracking().CountAsync(l => ids.Contains(l.Id)
            && l.CertificateLevelId == level.Id && !l.IsDeleted && l.Status == ContentStatus.Published
            && (l.LanguageSkillId == null || !l.LanguageSkill!.IsDeleted), ct);
        return count == ids.Length;
    }

    public async Task<ApiResponse<CohortSessionLearningMaterialsResponse>> PrepareAsync(
        int cohortId, int sessionId, IReadOnlyList<int> lessonIds, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor) return ApiResponse<CohortSessionLearningMaterialsResponse>.Forbidden();
        if (lessonIds.Count is < 1 or > MaxLessons || lessonIds.Any(id => id <= 0)
            || lessonIds.Distinct().Count() != lessonIds.Count)
            return ApiResponse<CohortSessionLearningMaterialsResponse>.Fail(
                $"Chọn từ 1 đến {MaxLessons} bài học khác nhau.", HttpStatusCode.BadRequest);

        ApiResponse<CohortSessionLearningMaterialsResponse>? failure = null;
        await uow.ExecuteInTransactionAsync(async token =>
        {
            // The class lock serializes edits and the meeting start transition.
            await uow.StudyCourses.LockCohortAsync(cohortId, token);
            var cohort = await uow.StudyCohorts.Query().AsNoTracking()
                .Where(c => c.Id == cohortId)
                .Select(c => new { c.MentorId, c.Level, c.Status,
                    Session = c.Sessions.Where(s => s.Id == sessionId)
                        .Select(s => new { s.Status, s.ActualStartedAtUtc,
                            MentorId = s.Availability.MentorId, s.Availability.IsDeleted,
                            s.Availability.IsApproved, s.Availability.RejectedAt }).FirstOrDefault() })
                .FirstOrDefaultAsync(token);
            if (cohort?.Session is null)
            {
                failure = ApiResponse<CohortSessionLearningMaterialsResponse>.NotFound("Không tìm thấy buổi học trong lớp.");
                return;
            }
            if (cohort.Session.MentorId != actor.Id)
            {
                failure = ApiResponse<CohortSessionLearningMaterialsResponse>.Forbidden("Bạn không phụ trách buổi học này.");
                return;
            }
            if (cohort.Status is "Draft" or "Cancelled" or "Completed"
                || cohort.Session.Status is "Cancelled" or "Rescheduled" or "Completed"
                || cohort.Session.ActualStartedAtUtc.HasValue || cohort.Session.IsDeleted
                || !cohort.Session.IsApproved || cohort.Session.RejectedAt.HasValue)
            {
                failure = ApiResponse<CohortSessionLearningMaterialsResponse>.Conflict("Buổi học đã bắt đầu hoặc không còn hợp lệ để sửa bài.");
                return;
            }
            var levels = await uow.CertificateLevels.GetLearnerVisibleJlptLevelsAsync(token);
            var level = levels.FirstOrDefault(x => string.Equals(x.Code, cohort.Level, StringComparison.OrdinalIgnoreCase));
            if (level is null)
            {
                failure = ApiResponse<CohortSessionLearningMaterialsResponse>.Conflict("Level của lớp chưa khớp với chương trình JLPT.");
                return;
            }
            var allowed = await uow.Lessons.Query().AsNoTracking().Where(l =>
                lessonIds.Contains(l.Id) && l.CertificateLevelId == level.Id && !l.IsDeleted
                && l.Status == ContentStatus.Published && (l.LanguageSkillId == null || !l.LanguageSkill!.IsDeleted))
                .Select(l => l.Id).ToListAsync(token);
            if (allowed.Count != lessonIds.Count)
            {
                failure = ApiResponse<CohortSessionLearningMaterialsResponse>.Fail(
                    "Có bài học không thuộc level của lớp hoặc chưa được xuất bản.", HttpStatusCode.BadRequest);
                return;
            }
            var detail = string.Join(',', lessonIds);
            var existing = await LatestPlanAsync(cohortId, sessionId, token);
            if (existing?.ActorId == actor.Id && string.Equals(existing.Detail, detail, StringComparison.Ordinal)) return;
            var course = await uow.StudyCourses.Query()
                .Where(c => c.CohortId == cohortId && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                    && (c.Status == "Active" || c.Status == "Ready"))
                .OrderBy(c => c.Id).FirstOrDefaultAsync(token);
            if (course is null)
            {
                failure = ApiResponse<CohortSessionLearningMaterialsResponse>.Conflict("Lớp cần có học viên đã ghi danh để lưu bài học.");
                return;
            }
            // Append-only course audit is existing persistent storage; no entity/schema change.
            course.Audit.Add(new CourseAuditEntry { CourseId = course.Id, ActorId = actor.Id,
                Action = PlanAction(sessionId), Detail = detail, At = DateTime.UtcNow });
            await uow.SaveChangesAsync(token);
        }, ct);
        return failure ?? await GetAsync(cohortId, sessionId, ct);
    }

    public async Task<ApiResponse<CohortSessionLearningMaterialsResponse>> GetAsync(
        int cohortId, int sessionId, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(x => x.Id == cohortId)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Level,
                x.MentorId,
                x.Status,
                Session = x.Sessions.Where(s => s.Id == sessionId)
                    .Select(s => new { s.Id, s.Number, s.Status, s.ActualStartedAtUtc,
                        MentorId = s.Availability.MentorId })
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync(ct);

        if (cohort is null || cohort.Session is null)
            return ApiResponse<CohortSessionLearningMaterialsResponse>.NotFound("Không tìm thấy buổi học trong lớp.");

        if (actor.Role == Role.Mentor && cohort.MentorId != actor.Id && cohort.Session.MentorId != actor.Id)
            return ApiResponse<CohortSessionLearningMaterialsResponse>.Forbidden("Bạn không phải Giáo viên của lớp này.");

        if (actor.Role == Role.Learner)
        {
            var isEnrolled = await uow.StudyCourses.Query().AsNoTracking().AnyAsync(c =>
                c.CohortId == cohortId
                && c.LearnerId == actor.Id
                && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                && (c.Status == "Active" || c.Status == "Ready" || c.Status == "Completed"), ct);
            if (!isEnrolled)
                return ApiResponse<CohortSessionLearningMaterialsResponse>.Forbidden("Bạn chưa ghi danh lớp này.");
        }
        else if (actor.Role is not (Role.Admin or Role.Mentor))
        {
            return ApiResponse<CohortSessionLearningMaterialsResponse>.Forbidden();
        }

        if (cohort.Session.Number < 1)
            return ApiResponse<CohortSessionLearningMaterialsResponse>.Conflict("Số thứ tự buổi học không hợp lệ.");

        if (cohort.Status is "Draft" or "Cancelled"
            || cohort.Session.Status is "Cancelled" or "Rescheduled")
            return ApiResponse<CohortSessionLearningMaterialsResponse>.Conflict("Buổi học không còn hợp lệ.");

        var levels = await uow.CertificateLevels.GetLearnerVisibleJlptLevelsAsync(ct);
        var level = levels.FirstOrDefault(x => string.Equals(x.Code, cohort.Level, StringComparison.OrdinalIgnoreCase));
        if (level is null)
            return ApiResponse<CohortSessionLearningMaterialsResponse>.Conflict("Level của lớp chưa khớp với chương trình JLPT.");

        var visible = uow.Lessons.Query().AsNoTracking().Where(l =>
            l.CertificateLevelId == level.Id && !l.IsDeleted && l.Status == ContentStatus.Published
            && !l.CertificateLevel.IsDeleted && !l.CertificateLevel.CertificateType.IsDeleted
            && l.CertificateLevel.CertificateType.IsActive && l.CertificateLevel.CertificateType.Name == "JLPT"
            && (l.LanguageSkillId == null || !l.LanguageSkill!.IsDeleted));
        var suggested = actor.Role == Role.Mentor
            ? await visible.OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
                .Select(l => new CohortLessonSuggestionResponse(l.Id, l.Title, l.Description, l.SortOrder,
                    l.EstimatedMinutes, l.LanguageSkill == null ? string.Empty : l.LanguageSkill.Name,
                    l.Topic != null && !l.Topic.IsDeleted ? l.Topic.Title : null,
                    l.LessonKanjis!.Count(k => !k.Kanji.IsDeleted && k.Kanji.Status == ContentStatus.Published),
                    l.LessonVocabularies!.Count(v => !v.Vocabulary.IsDeleted && v.Vocabulary.Status == ContentStatus.Published),
                    l.LessonGrammars!.Count(g => !g.GrammarPattern.IsDeleted && g.GrammarPattern.Status == ContentStatus.Published)))
                .ToListAsync(ct)
            : [];
        var lessonCount = actor.Role == Role.Mentor ? suggested.Count : await visible.CountAsync(ct);
        var plan = await LatestPlanAsync(cohortId, sessionId, ct);
        var selectedIds = (plan?.Detail ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var id) ? id : 0).Where(id => id > 0).Take(MaxLessons).ToList();
        var reveal = actor.Role != Role.Learner || cohort.Session.ActualStartedAtUtc.HasValue
            || cohort.Session.Status == "Completed";
        var selected = new List<CohortLessonLearningMaterialResponse>();
        if (reveal && selectedIds.Count > 0)
        {
            var lessons = await uow.Lessons.GetLearnerVisibleByIdsAsync(selectedIds, ct);
            var byId = lessons.Where(l => l.CertificateLevelId == level.Id).ToDictionary(l => l.Id);
            foreach (var id in selectedIds)
            {
                if (!byId.TryGetValue(id, out var lesson)) continue;
                selected.Add(ToMaterial(lesson));
            }
        }
        var canEdit = actor.Role == Role.Mentor && cohort.Session.MentorId == actor.Id
            && cohort.Session.ActualStartedAtUtc is null && cohort.Session.Status is not "Completed";
        return ApiResponse<CohortSessionLearningMaterialsResponse>.Success(new(
            cohort.Id, cohort.Name, cohort.Level, cohort.Session.Id, cohort.Session.Number,
            cohort.Session.Number, lessonCount, selected.FirstOrDefault(), suggested, selected,
            reveal && (plan?.ActorId == cohort.MentorId || plan?.ActorId == cohort.Session.MentorId) && selected.Count > 0 && selected.Count == selectedIds.Count, canEdit));
    }

    private static CohortLessonLearningMaterialResponse ToMaterial(Lesson lesson) => new(
            lesson.Id,
            lesson.Title,
            lesson.Description,
            lesson.LearningObjectives,
            lesson.EstimatedMinutes,
            lesson.SortOrder,
            lesson.LanguageSkill?.Name ?? string.Empty,
            lesson.Topic is { IsDeleted: false } ? lesson.Topic.Title : null,
            (lesson.LessonKanjis ?? []).Where(x => x.Kanji is not null && !x.Kanji.IsDeleted)
                .OrderBy(x => x.Kanji.Character)
                .Select(x => new CohortLessonKanjiResponse(x.Kanji.Id, x.Kanji.Character, x.Kanji.Meaning,
                    x.Kanji.SinoVietnamese, x.Kanji.OnYomi, x.Kanji.KunYomi, x.Kanji.StrokeCount)).ToList(),
            (lesson.LessonVocabularies ?? []).Where(x => x.Vocabulary is not null && !x.Vocabulary.IsDeleted)
                .OrderBy(x => x.Vocabulary.Word)
                .Select(x => new CohortLessonVocabularyResponse(x.Vocabulary.Id, x.Vocabulary.Word,
                    x.Vocabulary.Reading, x.Vocabulary.Meaning, x.Vocabulary.ExampleSentence,
                    x.Vocabulary.ExampleSentenceMeaning)).ToList(),
            (lesson.LessonGrammars ?? []).Where(x => x.GrammarPattern is not null && !x.GrammarPattern.IsDeleted)
                .OrderBy(x => x.GrammarPattern.Title)
                .Select(x => new CohortLessonGrammarResponse(x.GrammarPattern.Id, x.GrammarPattern.Title,
                    x.GrammarPattern.Structure, x.GrammarPattern.UsageNotes,
                    x.GrammarPattern.ExampleSentence, x.GrammarPattern.ExampleSentenceMeaning)).ToList());
}
