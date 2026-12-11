using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Responses;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed class AdminLearningContentService(IUnitOfWork uow)
{
    public sealed record CatalogItem(
        string EntityType, int EntityId, string Title, string? Subtitle,
        string? Level, ContentStatus? Status, DateTime? UpdatedAtUtc,
        int ChildCount)
    {
        public ContentApprovalStatus? ReviewStatus { get; init; }
        public bool IsManagedWorkflow { get; init; }
    }

    public sealed record CatalogPage(List<CatalogItem> Items, int Total, int Page, int PageSize);

    public async Task<ApiResponse<CatalogPage>> ListAsync(
        string entityType, string? search, int? certificateLevelId,
        ContentStatus? status, int page, int pageSize, CancellationToken ct)
    {
        var type = entityType.Trim();
        if (type is not ("Lesson" or "Vocabulary" or "Kanji" or "Grammar" or "PracticeExercise" or "MockTest"))
            return ApiResponse<CatalogPage>.Fail("Loại nội dung không hợp lệ.");
        if (page < 1 || pageSize is < 1 or > 100)
            return ApiResponse<CatalogPage>.Fail("Trang hoặc số mục mỗi trang không hợp lệ.");
        if (certificateLevelId is <= 0)
            return ApiResponse<CatalogPage>.Fail("Cấp độ không hợp lệ.");
        if (status is not null && type is ("PracticeExercise" or "MockTest"))
            return ApiResponse<CatalogPage>.Fail("Loại nội dung này không hỗ trợ lọc trạng thái xuất bản.");

        var term = search?.Trim().ToLowerInvariant();
        if (term?.Length > 200) return ApiResponse<CatalogPage>.Fail("Từ khóa tìm kiếm quá dài.");
        var offset = (long)(page - 1) * pageSize;
        if (offset > int.MaxValue) return ApiResponse<CatalogPage>.Fail("Số trang quá lớn.");

        IQueryable<CatalogItem> query = type switch
        {
            "Lesson" => uow.Lessons.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && (certificateLevelId == null || x.CertificateLevelId == certificateLevelId)
                    && (status == null || x.Status == status)
                    && (term == null || x.Title.ToLower().Contains(term) || (x.Description != null && x.Description.ToLower().Contains(term))))
                .OrderByDescending(x => x.ModifiedDate ?? x.CreatedDate).ThenByDescending(x => x.Id)
                .Select(x => new CatalogItem(type, x.Id, x.Title, x.Description, x.CertificateLevel == null ? null : x.CertificateLevel.Code,
                    x.Status, x.ModifiedDate ?? x.CreatedDate,
                    x.LessonVocabularies!.Count + x.LessonKanjis!.Count + x.LessonGrammars!.Count)),
            "Vocabulary" => uow.Vocabularies.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && (certificateLevelId == null || x.ContentLevelMappings!.Any(m => !m.IsDeleted && m.CertificateLevelId == certificateLevelId))
                    && (status == null || x.Status == status)
                    && (term == null || x.Word.ToLower().Contains(term) || x.Reading.ToLower().Contains(term) || x.Meaning.ToLower().Contains(term)))
                .OrderByDescending(x => x.ModifiedDate ?? x.CreatedDate).ThenByDescending(x => x.Id)
                .Select(x => new CatalogItem(type, x.Id, x.Word, x.Reading + " · " + x.Meaning,
                    x.ContentLevelMappings!.Where(m => !m.IsDeleted).OrderBy(m => m.Id).Select(m => m.CertificateLevel.Code).FirstOrDefault(),
                    x.Status, x.ModifiedDate ?? x.CreatedDate, x.LessonVocabularies!.Count)),
            "Kanji" => uow.Kanjis.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && (certificateLevelId == null || x.ContentLevelMappings!.Any(m => !m.IsDeleted && m.CertificateLevelId == certificateLevelId))
                    && (status == null || x.Status == status)
                    && (term == null || x.Character.ToLower().Contains(term) || x.Meaning.ToLower().Contains(term)))
                .OrderByDescending(x => x.ModifiedDate ?? x.CreatedDate).ThenByDescending(x => x.Id)
                .Select(x => new CatalogItem(type, x.Id, x.Character, x.Meaning,
                    x.ContentLevelMappings!.Where(m => !m.IsDeleted).OrderBy(m => m.Id).Select(m => m.CertificateLevel.Code).FirstOrDefault(),
                    x.Status, x.ModifiedDate ?? x.CreatedDate, x.LessonKanjis!.Count)),
            "Grammar" => uow.GrammarPatterns.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && (certificateLevelId == null || x.ContentLevelMappings!.Any(m => !m.IsDeleted && m.CertificateLevelId == certificateLevelId))
                    && (status == null || x.Status == status)
                    && (term == null || x.Title.ToLower().Contains(term) || x.Structure.ToLower().Contains(term)))
                .OrderByDescending(x => x.ModifiedDate ?? x.CreatedDate).ThenByDescending(x => x.Id)
                .Select(x => new CatalogItem(type, x.Id, x.Title, x.Structure,
                    x.ContentLevelMappings!.Where(m => !m.IsDeleted).OrderBy(m => m.Id).Select(m => m.CertificateLevel.Code).FirstOrDefault(),
                    x.Status, x.ModifiedDate ?? x.CreatedDate, x.LessonGrammars!.Count)),
            "PracticeExercise" => uow.PracticeExercises.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && (certificateLevelId == null || x.CertificateLevelId == certificateLevelId
                    || x.Lesson != null && x.Lesson.CertificateLevelId == certificateLevelId)
                    && (term == null || x.Title.ToLower().Contains(term) || (x.Description != null && x.Description.ToLower().Contains(term))))
                .OrderByDescending(x => x.ModifiedDate ?? x.CreatedDate).ThenByDescending(x => x.Id)
                .Select(x => new CatalogItem(type, x.Id, x.Title, x.Description,
                    x.CertificateLevel != null ? x.CertificateLevel.Code : x.Lesson == null ? null : x.Lesson.CertificateLevel.Code,
                    null, x.ModifiedDate ?? x.CreatedDate, x.Questions!.Count)),
            _ => uow.MockTests.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && !x.IsArchivedVersion && (certificateLevelId == null || x.CertificateLevelId == certificateLevelId)
                    && (term == null || x.Title.ToLower().Contains(term) || (x.Description != null && x.Description.ToLower().Contains(term))))
                .OrderByDescending(x => x.ModifiedDate ?? x.CreatedDate).ThenByDescending(x => x.Id)
                .Select(x => new CatalogItem(type, x.Id, x.Title, x.Description, x.CertificateLevel.Code,
                    null, x.ModifiedDate ?? x.CreatedDate, x.Sections!.Count)
                { IsManagedWorkflow = x.IsManagedWorkflow }),
        };

        var total = await query.CountAsync(ct);
        var items = await query.Skip((int)offset).Take(pageSize).ToListAsync(ct);
        if (items.Count > 0 && type is ("MockTest" or "PracticeExercise"))
        {
            var ids = items.Select(x => x.EntityId).ToArray();
            var reviews = await uow.ContentApprovalRequests.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && x.TargetEntityId.HasValue && ids.Contains(x.TargetEntityId.Value)
                    && (type == "MockTest"
                        ? x.EntityType == ImportEntityType.MockTest || x.EntityType == ImportEntityType.PracticeSet
                        : x.EntityType == ImportEntityType.PracticeExercise))
                .OrderByDescending(x => x.Id)
                .Select(x => new { x.TargetEntityId, x.Status }).ToListAsync(ct);
            var latest = reviews.GroupBy(x => x.TargetEntityId!.Value)
                .ToDictionary(group => group.Key, group => group.First().Status);
            items = items.Select(item => item with
            {
                ReviewStatus = latest.TryGetValue(item.EntityId, out var reviewStatus) ? reviewStatus : null
            }).ToList();
        }
        return ApiResponse<CatalogPage>.Success(new CatalogPage(items, total, page, pageSize));
    }

    public async Task<ApiResponse<object>> GetDetailAsync(string entityType, int id, CancellationToken ct)
    {
        if (id < 1) return ApiResponse<object>.Fail("Mã nội dung không hợp lệ.");
        object? detail = entityType switch
        {
            "Lesson" => await uow.Lessons.Query().AsNoTracking().Where(x => !x.IsDeleted && x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Title, x.Description, x.ImageUrl, x.AudioUrl, x.SortOrder, x.EstimatedMinutes,
                    x.LearningObjectives, x.SourceProvenance, x.CertificateLevelId,
                    CertificateLevelCode = x.CertificateLevel == null ? null : x.CertificateLevel.Code, x.LanguageSkillId,
                    x.TopicId, TopicTitle = x.Topic == null ? null : x.Topic.Title,
                    PrerequisiteLessonTitle = x.PrerequisiteLesson == null ? null : x.PrerequisiteLesson.Title,
                    x.Status, x.Version,
                    Vocabularies = x.LessonVocabularies!.Select(v => new { v.VocabularyId, v.Vocabulary.Word }).ToList(),
                    Kanjis = x.LessonKanjis!.Select(k => new { k.KanjiId, k.Kanji.Character }).ToList(),
                    Grammars = x.LessonGrammars!.Select(g => new { g.GrammarPatternId, g.GrammarPattern.Title }).ToList(),
                }).FirstOrDefaultAsync(ct),
            "Vocabulary" => await uow.Vocabularies.Query().AsNoTracking().Where(x => !x.IsDeleted && x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Word, x.Reading, x.Meaning, x.ExampleSentence, x.ExampleSentenceMeaning,
                    x.ImageUrl, x.AudioUrl, x.Status, x.Version,
                    Levels = x.ContentLevelMappings!.Where(m => !m.IsDeleted).Select(m => new { m.CertificateLevelId, m.CertificateLevel.Code }).ToList(),
                    Lessons = x.LessonVocabularies!.Select(l => new { l.LessonId, l.Lesson.Title }).ToList(),
                }).FirstOrDefaultAsync(ct),
            "Kanji" => await uow.Kanjis.Query().AsNoTracking().Where(x => !x.IsDeleted && x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Character, x.Meaning, x.SinoVietnamese, x.OnYomi, x.KunYomi,
                    x.StrokeCount, x.StrokeOrderImageUrl, x.ImageUrl, x.AudioUrl, x.Status, x.Version,
                    Levels = x.ContentLevelMappings!.Where(m => !m.IsDeleted).Select(m => new { m.CertificateLevelId, m.CertificateLevel.Code }).ToList(),
                    Lessons = x.LessonKanjis!.Select(l => new { l.LessonId, l.Lesson.Title }).ToList(),
                }).FirstOrDefaultAsync(ct),
            "Grammar" => await uow.GrammarPatterns.Query().AsNoTracking().Where(x => !x.IsDeleted && x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Title, x.Structure, x.UsageNotes, x.ExampleSentence, x.ExampleSentenceMeaning,
                    x.ImageUrl, x.Status, x.Version,
                    Levels = x.ContentLevelMappings!.Where(m => !m.IsDeleted).Select(m => new { m.CertificateLevelId, m.CertificateLevel.Code }).ToList(),
                    Lessons = x.LessonGrammars!.Select(l => new { l.LessonId, l.Lesson.Title }).ToList(),
                }).FirstOrDefaultAsync(ct),
            "PracticeExercise" => await uow.PracticeExercises.Query().AsNoTracking().Where(x => !x.IsDeleted && x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Title, x.Description, x.ImageUrl, x.Scope, x.SortOrder, x.PassingScorePercent,
                    CertificateLevelId = x.CertificateLevelId ?? (x.Lesson == null ? null : x.Lesson.CertificateLevelId),
                    CertificateLevelCode = x.CertificateLevel != null ? x.CertificateLevel.Code : x.Lesson == null ? null : x.Lesson.CertificateLevel.Code,
                    x.LanguageSkillId, x.LessonId, LessonTitle = x.Lesson == null ? null : x.Lesson.Title,
                    x.TopicId, TopicTitle = x.Topic == null ? null : x.Topic.Title,
                    Passages = x.Passages!.Where(p => !p.IsDeleted).OrderBy(p => p.SortOrder)
                        .Select(p => new { p.Id, p.PassageCode, p.Title, p.PassageText, p.Instructions,
                            p.AudioUrl, p.AudioTranscript, p.ImageUrl, p.SortOrder }).ToList(),
                    Questions = x.Questions!.Where(q => !q.IsDeleted).OrderBy(q => q.SortOrder)
                        .Select(q => new { q.Id, q.QuestionText, q.Explanation, q.ImageUrl, q.SortOrder,
                            q.Points, PassageCode = q.ContentPassage == null ? null : q.ContentPassage.PassageCode,
                            Options = q.Options!.Where(o => !o.IsDeleted).OrderBy(o => o.SortOrder)
                                .Select(o => new { o.Id, o.OptionText, o.ImageUrl, o.IsCorrect, o.SortOrder }).ToList() }).ToList(),
                }).FirstOrDefaultAsync(ct),
            "MockTest" => await uow.MockTests.Query().AsNoTracking().AsSplitQuery().Where(x => !x.IsDeleted && x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Title, x.Description, x.TimeLimitMinutes, x.ExamKind, x.Version,
                    IsPlacementAssessment = x.ExamKind == ExamKind.Placement,
                    x.IsManagedWorkflow, x.CertificateLevelId, CertificateLevelCode = x.CertificateLevel.Code,
                    Sections = x.Sections!.Where(s => !s.IsDeleted).OrderBy(s => s.SortOrder)
                        .Select(s => new { s.Id, s.Title, s.SortOrder, s.LanguageSkillId, s.CertificateSectionId,
                            LanguageSkillName = s.LanguageSkill.Name,
                            CertificateSectionCode = s.CertificateSection.Code, s.DurationMinutes, s.Instructions,
                            QuestionCount = s.Questions!.Count(q => !q.IsDeleted),
                            PassageCount = s.Passages!.Count(p => !p.IsDeleted),
                            Passages = s.Passages!.Where(p => !p.IsDeleted && !p.IsArchivedVersion).OrderBy(p => p.SortOrder)
                                .Select(p => new { p.Id, p.PassageCode, p.Title, p.PassageText, p.Instructions,
                                    p.ListeningSection, p.AudioUrl, p.AudioTranscript, p.ImageUrl, p.SortOrder, p.SourceReference }).ToList(),
                            Questions = s.Questions!.Where(q => !q.IsDeleted && !q.IsArchivedVersion).OrderBy(q => q.SortOrder)
                                .Select(q => new { q.Id, q.QuestionText, q.QuestionType, q.InteractionDataJson,
                                    q.AnswerKeyJson, q.AudioUrl, q.AudioTranscript, q.ImageUrl, q.Explanation,
                                    q.SortOrder, q.GroupSortOrder, PassageCode = q.Passage == null ? null : q.Passage.PassageCode,
                                    Options = q.Options!.Where(o => !o.IsDeleted).OrderBy(o => o.SortOrder)
                                        .Select(o => new { o.Id, o.OptionText, o.ImageUrl, o.Explanation, o.IsCorrect, o.SortOrder }).ToList(),
                                }).ToList(),
                        }).ToList(),
                }).FirstOrDefaultAsync(ct),
            _ => null,
        };
        return detail is null
            ? ApiResponse<object>.NotFound("Không tìm thấy nội dung.")
            : ApiResponse<object>.Success(detail);
    }
}
