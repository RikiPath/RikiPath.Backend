using Microsoft.EntityFrameworkCore;
using RikiPath.Domain.Entities;
using RikiPath.Application.Common;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.SharedBanks;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.SharedBanks;
using System.Net;

namespace RikiPath.Application.Services
{
    // NOTE: cần thêm cột Vocabulary.AudioUrl (string?), Kanji.SinoVietnamese (string?),
    // Kanji.StrokeOrderUrl (string?), Kanji.AudioUrl (string?) nếu chưa có.
    // Cần các hàm repo paged-search (filter + keyword, trả về (items, totalCount)):
    //   IVocabularyRepository.SearchAsync(jlptLevelId, keyword, page, pageSize)
    //   IKanjiRepository.SearchAsync(jlptLevelId, keyword, minStroke, maxStroke, page, pageSize)
    //   IGrammarPatternRepository.SearchAsync(jlptLevelId, keyword, page, pageSize)
    public class SharedBankSearchService(IUnitOfWork unitOfWork) : ISharedBankSearchService
    {
        private const int MaxPageSize = 100;

        public async Task<ApiResponse<PagedResult<VocabularyCardResponse>>> SearchVocabularyAsync(
            VocabularySearchFilter filter, CancellationToken cancellationToken)
        {
            try
            {
                Normalize(filter);

                // SharedBank Vocabulary luôn dùng truy vấn công khai; client không tự quyết định trạng thái hiển thị.
                var (items, total) = await unitOfWork.Vocabularies.SearchPublicAsync(
                    filter.JlptLevelId, filter.Keyword, filter.Page, filter.PageSize, cancellationToken);

                var result = new PagedResult<VocabularyCardResponse>
                {
                    Page = filter.Page,
                    PageSize = filter.PageSize,
                    TotalCount = total,
                    Items = items.Select(MapVocabulary).ToList(),
                };

                return ApiResponse<PagedResult<VocabularyCardResponse>>.Success(result);
            }
            catch (Exception ex)
            {
                return ApiResponse<PagedResult<VocabularyCardResponse>>.Fail(
                    "Không thể tìm kiếm từ vựng.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<VocabularyCardResponse>> GetVocabularyDetailAsync(int id, CancellationToken cancellationToken)
        {
            try
            {
                // Dùng cùng quy tắc với danh sách để không thể đoán ID và truy cập Vocabulary ẩn.
                var entry = await unitOfWork.Vocabularies.GetPublicByIdAsync(id, cancellationToken);
                if (entry is null)
                    return ApiResponse<VocabularyCardResponse>.NotFound($"Không tìm thấy từ vựng Id = {id}.");

                return ApiResponse<VocabularyCardResponse>.Success(MapVocabulary(entry));
            }
            catch (Exception ex)
            {
                return ApiResponse<VocabularyCardResponse>.Fail(
                    "Không thể tải chi tiết từ vựng.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<PagedResult<KanjiCardResponse>>> SearchKanjiAsync(
            KanjiSearchFilter filter, CancellationToken cancellationToken)
        {
            try
            {
                Normalize(filter);

                // SharedBank Kanji dùng truy vấn công khai riêng để không ảnh hưởng luồng luyện viết.
                var (items, total) = await unitOfWork.Kanjis.SearchPublicAsync(
                    filter.JlptLevelId, filter.Keyword, filter.MinStrokeCount, filter.MaxStrokeCount,
                    filter.Page, filter.PageSize, cancellationToken);

                var result = new PagedResult<KanjiCardResponse>
                {
                    Page = filter.Page,
                    PageSize = filter.PageSize,
                    TotalCount = total,
                    Items = items.Select(MapKanji).ToList(),
                };

                return ApiResponse<PagedResult<KanjiCardResponse>>.Success(result);
            }
            catch (Exception ex)
            {
                return ApiResponse<PagedResult<KanjiCardResponse>>.Fail(
                    "Không thể tìm kiếm Kanji.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<KanjiCardResponse>> GetKanjiDetailAsync(int id, CancellationToken cancellationToken)
        {
            try
            {
                // Dùng cùng quy tắc với danh sách để không thể đoán ID và truy cập Kanji ẩn.
                var entry = await unitOfWork.Kanjis.GetPublicByIdAsync(id, cancellationToken);
                if (entry is null)
                    return ApiResponse<KanjiCardResponse>.NotFound($"Không tìm thấy Kanji Id = {id}.");

                return ApiResponse<KanjiCardResponse>.Success(MapKanji(entry));
            }
            catch (Exception ex)
            {
                return ApiResponse<KanjiCardResponse>.Fail(
                    "Không thể tải chi tiết Kanji.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<PagedResult<GrammarCardResponse>>> SearchGrammarAsync(
            GrammarSearchFilter filter, CancellationToken cancellationToken)
        {
            try
            {
                Normalize(filter);

                // SharedBank Grammar luôn dùng truy vấn công khai; client không tự quyết định trạng thái hiển thị.
                var (items, total) = await unitOfWork.GrammarPatterns.SearchPublicAsync(
                    filter.JlptLevelId, filter.Keyword, filter.Page, filter.PageSize, cancellationToken);

                var result = new PagedResult<GrammarCardResponse>
                {
                    Page = filter.Page,
                    PageSize = filter.PageSize,
                    TotalCount = total,
                    Items = items.Select(MapGrammar).ToList(),
                };

                return ApiResponse<PagedResult<GrammarCardResponse>>.Success(result);
            }
            catch (Exception ex)
            {
                return ApiResponse<PagedResult<GrammarCardResponse>>.Fail(
                    "Không thể tìm kiếm ngữ pháp.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<GrammarCardResponse>> GetGrammarDetailAsync(int id, CancellationToken cancellationToken)
        {
            try
            {
                // Dùng cùng quy tắc với danh sách để không thể đoán ID và truy cập Grammar ẩn.
                var entry = await unitOfWork.GrammarPatterns.GetPublicByIdAsync(id, cancellationToken);
                if (entry is null)
                    return ApiResponse<GrammarCardResponse>.NotFound($"Không tìm thấy ngữ pháp Id = {id}.");

                return ApiResponse<GrammarCardResponse>.Success(MapGrammar(entry));
            }
            catch (Exception ex)
            {
                return ApiResponse<GrammarCardResponse>.Fail(
                    "Không thể tải chi tiết ngữ pháp.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<PagedResult<QuestionBankCardResponse>>> SearchQuestionsAsync(
            QuestionBankSearchFilter filter, CancellationToken cancellationToken)
        {
            try
            {
                Normalize(filter);
                var approved = unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
                    .Where(r => !r.IsDeleted && r.Status == Domain.Enums.ContentApprovalStatus.Approved &&
                        (r.EntityType == Domain.Enums.ImportEntityType.MockTest || r.EntityType == Domain.Enums.ImportEntityType.PracticeSet) &&
                        r.TargetEntityId.HasValue &&
                        !unitOfWork.ContentApprovalRequests.Query().Any(later => !later.IsDeleted &&
                            later.TargetEntityId == r.TargetEntityId && later.Id > r.Id &&
                            later.Status == Domain.Enums.ContentApprovalStatus.Unpublished))
                    .Select(r => r.TargetEntityId!.Value);
                var query = unitOfWork.MockQuestions.Query().AsNoTracking()
                    .Include(q => q.Options)
                    .Include(q => q.Passage)
                    .Include(q => q.MockTestSection).ThenInclude(s => s.LanguageSkill)
                    .Include(q => q.MockTestSection).ThenInclude(s => s.MockTest).ThenInclude(t => t.CertificateLevel)
                    .Where(q => !q.IsDeleted && q.MockTestSectionId.HasValue &&
                        !q.MockTestSection!.IsDeleted && !q.MockTestSection.MockTest.IsDeleted &&
                        !q.MockTestSection.MockTest.IsArchivedVersion &&
                        (!q.MockTestSection.MockTest.IsManagedWorkflow || approved.Contains(q.MockTestSection.MockTestId)));
                if (filter.JlptLevelId.HasValue)
                    query = query.Where(q => q.MockTestSection!.MockTest.CertificateLevelId == filter.JlptLevelId.Value);
                if (filter.LanguageSkillId.HasValue)
                    query = query.Where(q => q.MockTestSection!.LanguageSkillId == filter.LanguageSkillId.Value);
                if (!string.IsNullOrWhiteSpace(filter.QuestionType))
                    query = query.Where(q => q.QuestionType == filter.QuestionType.Trim());
                if (!string.IsNullOrWhiteSpace(filter.TemplateKind))
                    query = query.Where(q => q.TemplateKind == filter.TemplateKind.Trim());
                if (!string.IsNullOrWhiteSpace(filter.SourceType))
                    query = query.Where(q => q.SourceType == filter.SourceType.Trim());
                if (filter.PassageId.HasValue)
                    query = query.Where(q => q.PassageId == filter.PassageId.Value);
                if (!string.IsNullOrWhiteSpace(filter.Keyword))
                {
                    var term = filter.Keyword.Trim().ToLower();
                    query = query.Where(q => q.QuestionText.ToLower().Contains(term) ||
                        (q.Explanation != null && q.Explanation.ToLower().Contains(term)));
                }
                var total = await query.CountAsync(cancellationToken);
                var rows = await query.OrderByDescending(q => q.Id)
                    .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
                    .ToListAsync(cancellationToken);
                return ApiResponse<PagedResult<QuestionBankCardResponse>>.Success(new PagedResult<QuestionBankCardResponse>
                {
                    Page = filter.Page, PageSize = filter.PageSize, TotalCount = total,
                    Items = rows.Select(MapQuestion).ToList()
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<PagedResult<QuestionBankCardResponse>>.Fail(
                    "Không thể tải ngân hàng câu hỏi.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<QuestionBankCardResponse>> GetQuestionDetailAsync(int id, CancellationToken cancellationToken)
        {
            try
            {
                var approved = unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
                    .Where(r => !r.IsDeleted && r.Status == Domain.Enums.ContentApprovalStatus.Approved &&
                        (r.EntityType == Domain.Enums.ImportEntityType.MockTest || r.EntityType == Domain.Enums.ImportEntityType.PracticeSet) &&
                        r.TargetEntityId.HasValue &&
                        !unitOfWork.ContentApprovalRequests.Query().Any(later => !later.IsDeleted &&
                            later.TargetEntityId == r.TargetEntityId && later.Id > r.Id &&
                            later.Status == Domain.Enums.ContentApprovalStatus.Unpublished))
                    .Select(r => r.TargetEntityId!.Value);
                var question = await unitOfWork.MockQuestions.Query().AsNoTracking()
                    .Include(q => q.Options)
                    .Include(q => q.Passage)
                    .Include(q => q.MockTestSection).ThenInclude(s => s.LanguageSkill)
                    .Include(q => q.MockTestSection).ThenInclude(s => s.MockTest).ThenInclude(t => t.CertificateLevel)
                    .FirstOrDefaultAsync(q => q.Id == id && !q.IsDeleted && q.MockTestSectionId.HasValue &&
                        !q.MockTestSection!.IsDeleted && !q.MockTestSection.MockTest.IsDeleted &&
                        (!q.MockTestSection.MockTest.IsManagedWorkflow || approved.Contains(q.MockTestSection.MockTestId)),
                        cancellationToken);
                return question is null
                    ? ApiResponse<QuestionBankCardResponse>.NotFound("Không tìm thấy câu hỏi đã duyệt.")
                    : ApiResponse<QuestionBankCardResponse>.Success(MapQuestion(question));
            }
            catch (Exception ex)
            {
                return ApiResponse<QuestionBankCardResponse>.Fail(
                    "Không thể tải chi tiết câu hỏi.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        private static void Normalize(Requests.SharedBanks.PagedFilterBase filter)
        {
            if (filter.Page < 1) filter.Page = 1;
            if (filter.PageSize < 1) filter.PageSize = 20;
            if (filter.PageSize > MaxPageSize) filter.PageSize = MaxPageSize;
        }

        private static int LevelSortRank(string code) => code.Trim().ToUpperInvariant() switch
        {
            "N5" => 10,
            "N4" => 11,
            "N3" => 12,
            "N2" => 13,
            "N1" => 14,
            "10-KYU" => 20,
            "9-KYU" => 21,
            "8-KYU" => 22,
            "7-KYU" => 23,
            "6-KYU" => 24,
            "5-KYU" => 25,
            "4-KYU" => 26,
            "3-KYU" => 27,
            "PRE-2-KYU" => 28,
            "2-KYU" => 29,
            "PRE-1-KYU" => 30,
            "1-KYU" => 31,
            "LV1-3" => 40,
            "LV4-6" => 41,
            "LV7-8" => 42,
            "LV9-10" => 43,
            _ => 99,
        };

        private static List<string> GetSortedLevelCodes(IEnumerable<ContentLevelMapping>? mappings)
        {
            if (mappings == null) return [];

            return mappings
                .Where(m => !m.IsDeleted && m.CertificateLevel != null && !string.IsNullOrWhiteSpace(m.CertificateLevel.Code))
                .Select(m => m.CertificateLevel.Code.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(LevelSortRank)
                .ThenBy(code => code, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string GetLevelNames(IEnumerable<ContentLevelMapping>? mappings)
        {
            var levelCodes = GetSortedLevelCodes(mappings);
            return levelCodes.Count == 0 ? string.Empty : string.Join(", ", levelCodes);
        }

        private static VocabularyCardResponse MapVocabulary(Vocabulary e)
        {
            var levels = GetSortedLevelCodes(e.ContentLevelMappings);
            return new()
            {
                Id = e.Id,
                Word = e.Word,
                Reading = e.Reading,
                Meaning = e.Meaning,
                ExampleSentence = e.ExampleSentence ?? string.Empty,
                AudioUrl = e.AudioUrl,
                JlptLevelName = string.Join(", ", levels),
                JlptLevels = levels,
            };
        }

        private static KanjiCardResponse MapKanji(Kanji k)
        {
            var levels = GetSortedLevelCodes(k.ContentLevelMappings);
            return new()
            {
                Id = k.Id,
                Character = k.Character,
                OnYomi = k.OnYomi ?? string.Empty,
                KunYomi = k.KunYomi,
                SinoVietnamese = k.SinoVietnamese,
                Meaning = k.Meaning,
                StrokeCount = k.StrokeCount,
                StrokeOrderUrl = k.StrokeOrderImageUrl,
                AudioUrl = k.AudioUrl,
                JlptLevelName = string.Join(", ", levels),
                JlptLevels = levels,
            };
        }

        private static GrammarCardResponse MapGrammar(GrammarPattern g) => new()
        {
            Id = g.Id,
            Title = g.Title,
            Structure = g.Structure,
            Explanation = g.UsageNotes,
            ExampleSentence = g.ExampleSentence,
            ExampleSentenceMeaning = string.IsNullOrWhiteSpace(g.ExampleSentenceMeaning) ? null : g.ExampleSentenceMeaning,
            JlptLevelName = GetLevelNames(g.ContentLevelMappings)
        };

        private static QuestionBankCardResponse MapQuestion(MockQuestion q)
        {
            var options = (q.Options ?? [])
                .Where(o => !o.IsDeleted)
                .OrderBy(o => o.SortOrder)
                .ThenBy(o => o.Id)
                .Select(o => new QuestionBankOptionResponse
                {
                    Id = o.Id,
                    OptionText = o.OptionText,
                    ImageUrl = o.ImageUrl,
                    IsCorrect = o.IsCorrect,
                    SortOrder = o.SortOrder,
                })
                .ToList();

            var correctTexts = options.Where(o => o.IsCorrect && !string.IsNullOrWhiteSpace(o.OptionText))
                .Select(o => o.OptionText)
                .ToList();

            var summary = correctTexts.Count > 0
                ? string.Join(", ", correctTexts)
                : (!string.IsNullOrWhiteSpace(q.AnswerKeyJson) ? q.AnswerKeyJson : null);

            return new QuestionBankCardResponse
            {
                Id = q.Id,
                QuestionText = q.QuestionText,
                QuestionType = q.QuestionType,
                Explanation = q.Explanation,
                AudioUrl = q.AudioUrl,
                ImageUrl = q.ImageUrl,
                JlptLevelName = q.MockTestSection?.MockTest?.CertificateLevel?.Code ?? string.Empty,
                CertificateLevelId = q.MockTestSection?.MockTest?.CertificateLevelId,
                SkillName = q.MockTestSection?.LanguageSkill?.Name ?? string.Empty,
                LanguageSkillId = q.MockTestSection?.LanguageSkillId,
                MockTestTitle = q.MockTestSection?.MockTest?.Title ?? string.Empty,
                MockTestId = q.MockTestSection?.MockTestId ?? 0,
                SectionTitle = q.MockTestSection?.Title ?? string.Empty,
                AnswerSummary = summary,
                QuestionBankItemId = null,
                Version = q.QuestionVersion,
                PublishStatus = "Published",
                TemplateKind = q.TemplateKind,
                PassageId = q.PassageId,
                PassageTitle = q.Passage?.Title,
                SourceType = q.MockTestSection?.MockTest?.SourceType,
                Options = options,
            };
        }

        public async Task<ApiResponse<PagedResult<LessonCardResponse>>> SearchLessonsAsync(
            LessonSearchFilter filter, CancellationToken cancellationToken)
        {
            try
            {
                Normalize(filter);
                var query = unitOfWork.Lessons.Query().AsNoTracking()
                    .Include(l => l.CertificateLevel)
                    .Include(l => l.LanguageSkill)
                    .Include(l => l.Topic)
                    .Include(l => l.LessonVocabularies)
                    .Include(l => l.LessonKanjis)
                    .Include(l => l.LessonGrammars)
                    .Where(l => !l.IsDeleted && l.Status == Domain.Enums.ContentStatus.Published);

                if (filter.JlptLevelId.HasValue)
                    query = query.Where(l => l.CertificateLevelId == filter.JlptLevelId.Value);

                if (!string.IsNullOrWhiteSpace(filter.Keyword))
                {
                    var term = filter.Keyword.Trim().ToLower();
                    query = query.Where(l => l.Title.ToLower().Contains(term) ||
                        (l.Description != null && l.Description.ToLower().Contains(term)));
                }

                var total = await query.CountAsync(cancellationToken);
                var rows = await query
                    .OrderBy(l => l.CertificateLevelId)
                    .ThenBy(l => l.SortOrder)
                    .ThenBy(l => l.Id)
                    .Skip((filter.Page - 1) * filter.PageSize)
                    .Take(filter.PageSize)
                    .ToListAsync(cancellationToken);

                return ApiResponse<PagedResult<LessonCardResponse>>.Success(new PagedResult<LessonCardResponse>
                {
                    Page = filter.Page,
                    PageSize = filter.PageSize,
                    TotalCount = total,
                    Items = rows.Select(MapLesson).ToList(),
                });
            }
            catch (Exception ex)
            {
                return ApiResponse<PagedResult<LessonCardResponse>>.Fail(
                    "Không thể tải thư viện bài học.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<LessonCardResponse>> GetLessonDetailAsync(int id, CancellationToken cancellationToken)
        {
            try
            {
                var lesson = await unitOfWork.Lessons.Query().AsNoTracking()
                    .Include(l => l.CertificateLevel)
                    .Include(l => l.LanguageSkill)
                    .Include(l => l.Topic)
                    .Include(l => l.LessonVocabularies)
                    .Include(l => l.LessonKanjis)
                    .Include(l => l.LessonGrammars)
                    .FirstOrDefaultAsync(l => l.Id == id && !l.IsDeleted && l.Status == Domain.Enums.ContentStatus.Published, cancellationToken);

                return lesson is null
                    ? ApiResponse<LessonCardResponse>.NotFound("Không tìm thấy bài học đã duyệt.")
                    : ApiResponse<LessonCardResponse>.Success(MapLesson(lesson));
            }
            catch (Exception ex)
            {
                return ApiResponse<LessonCardResponse>.Fail(
                    "Không thể tải chi tiết bài học.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        private static LessonCardResponse MapLesson(Lesson lesson) => new()
        {
            Id = lesson.Id,
            Title = lesson.Title,
            Description = lesson.Description,
            SortOrder = lesson.SortOrder,
            EstimatedMinutes = lesson.EstimatedMinutes,
            CertificateLevelId = lesson.CertificateLevelId,
            JlptLevelName = lesson.CertificateLevel?.Code ?? string.Empty,
            LanguageSkillId = lesson.LanguageSkillId,
            SkillName = lesson.LanguageSkill?.Name ?? string.Empty,
            TopicTitle = lesson.Topic?.Title,
            LearningObjectives = lesson.LearningObjectives,
            VocabularyCount = lesson.LessonVocabularies?.Count ?? 0,
            KanjiCount = lesson.LessonKanjis?.Count ?? 0,
            GrammarCount = lesson.LessonGrammars?.Count ?? 0,
        };

        private static List<string> BuildDebugErrors(Exception ex)
        {
            var errors = new List<string> { $"{ex.GetType().Name}: {ex.Message}" };
            if (ex.InnerException is not null)
                errors.Add($"Inner: {ex.InnerException.Message}");
#if DEBUG
            if (!string.IsNullOrEmpty(ex.StackTrace))
                errors.Add(ex.StackTrace);
#endif
            return errors;
        }
    }
}
