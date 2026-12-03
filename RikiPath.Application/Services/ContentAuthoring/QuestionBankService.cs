using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.DTOs.ContentAuthoring;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services.ContentAuthoring;

/// <summary>Read section-bound questions. Authors edit questions through the exam builder.</summary>
public sealed class QuestionBankService(IUnitOfWork unitOfWork) : IQuestionBankService
{
    internal static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static ApiResponse<T> SectionOnly<T>() => ApiResponse<T>.Fail(
        "Hãy soạn câu hỏi trong một MockTestSection của đề thi.", HttpStatusCode.Gone);

    public async Task<ApiResponse<PagedResult<CanonicalQuestionDto>>> SearchAsync(
        QuestionBankQueryFilter filter, int actorUserId, bool isAdmin, CancellationToken ct)
    {
        if (filter.PublishStatus.HasValue && filter.PublishStatus.Value != ContentStatus.Published)
            return ApiResponse<PagedResult<CanonicalQuestionDto>>.Success(new PagedResult<CanonicalQuestionDto>
            {
                Page = Math.Max(1, filter.Page), PageSize = Math.Clamp(filter.PageSize, 1, 100),
                TotalCount = 0, Items = []
            });
        var ownedExams = ContentBankOwnership.TargetIds(unitOfWork, actorUserId, ImportEntityType.MockTest);
        var publishedExams = MockContentReviewState.ApprovedExamIds(unitOfWork);
        var query = unitOfWork.QuestionBankItems.Query().AsNoTracking()
            .Include(q => q.MockTestSection!).ThenInclude(section => section.MockTest).ThenInclude(test => test.CertificateLevel)
            .Include(q => q.MockTestSection!).ThenInclude(section => section.LanguageSkill)
            .Include(q => q.Passage)
            .Include(q => q.Options)
            .Where(q => !q.IsDeleted && q.MockTestSectionId.HasValue &&
                !q.MockTestSection!.IsDeleted && !q.MockTestSection.MockTest.IsDeleted);
        if (!filter.IncludeArchived) query = query.Where(q => !q.IsArchivedVersion);
        if (!isAdmin)
            query = filter.OnlyMine
                ? query.Where(q => ownedExams.Contains(q.MockTestSection!.MockTestId))
                : query.Where(q => ownedExams.Contains(q.MockTestSection!.MockTestId) ||
                    !q.MockTestSection!.MockTest.IsManagedWorkflow || publishedExams.Contains(q.MockTestSection.MockTestId));
        if (filter.CertificateLevelId.HasValue)
            query = query.Where(q => q.MockTestSection!.MockTest.CertificateLevelId == filter.CertificateLevelId.Value);
        if (filter.LanguageSkillId.HasValue)
            query = query.Where(q => q.MockTestSection!.LanguageSkillId == filter.LanguageSkillId.Value);
        if (!string.IsNullOrWhiteSpace(filter.QuestionType)) query = query.Where(q => q.QuestionType == filter.QuestionType.Trim());
        if (!string.IsNullOrWhiteSpace(filter.TemplateKind)) query = query.Where(q => q.TemplateKind == filter.TemplateKind.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim().ToLower();
            query = query.Where(q => q.QuestionText.ToLower().Contains(keyword));
        }
        if (filter.PassageId.HasValue) query = query.Where(q => q.PassageId == filter.PassageId.Value);
        if (filter.HasMedia.HasValue)
            query = filter.HasMedia.Value ? query.Where(q => q.AudioUrl != null || q.ImageUrl != null)
                : query.Where(q => q.AudioUrl == null && q.ImageUrl == null);
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(q => q.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ownedExamIds = (await ownedExams.ToListAsync(ct)).ToHashSet();
        return ApiResponse<PagedResult<CanonicalQuestionDto>>.Success(new PagedResult<CanonicalQuestionDto>
        {
            Page = page, PageSize = pageSize, TotalCount = total,
            Items = rows.Select(q => MapToDto(q, includeTranscript: isAdmin ||
                (q.MockTestSection is not null && ownedExamIds.Contains(q.MockTestSection.MockTestId)))).ToList()
        });
    }

    public async Task<ApiResponse<CanonicalQuestionDto>> GetDetailAsync(int id, int actorUserId, bool isAdmin, CancellationToken ct)
    {
        var question = await unitOfWork.QuestionBankItems.Query().AsNoTracking()
            .Include(q => q.MockTestSection!).ThenInclude(section => section.MockTest).ThenInclude(test => test.CertificateLevel)
            .Include(q => q.MockTestSection!).ThenInclude(section => section.LanguageSkill)
            .Include(q => q.Passage)
            .Include(q => q.Options)
            .FirstOrDefaultAsync(q => q.Id == id && !q.IsDeleted && q.MockTestSectionId.HasValue &&
                !q.MockTestSection!.IsDeleted && !q.MockTestSection.MockTest.IsDeleted, ct);
        if (question is null) return ApiResponse<CanonicalQuestionDto>.NotFound("Không tìm thấy câu hỏi trong đề thi.");
        var owner = await ContentBankOwnership.OwnsAsync(unitOfWork, actorUserId, ImportEntityType.MockTest,
            question.MockTestSection!.MockTestId, ct);
        if (!isAdmin && !owner && !await MockContentReviewState.IsApprovedExamAsync(unitOfWork,
            question.MockTestSection.MockTest, ct))
            return ApiResponse<CanonicalQuestionDto>.Forbidden("Bạn không có quyền xem câu hỏi này.");
        return ApiResponse<CanonicalQuestionDto>.Success(MapToDto(question, isAdmin || owner));
    }

    public Task<ApiResponse<CanonicalQuestionDto>> SaveDraftAsync(CanonicalQuestionDto request, int actorUserId, CancellationToken ct) =>
        Task.FromResult(SectionOnly<CanonicalQuestionDto>());
    public Task<ApiResponse<CanonicalQuestionDto>> CreateNewVersionAsync(int sourceQuestionId, CanonicalQuestionDto? updates, int actorUserId, CancellationToken ct) =>
        Task.FromResult(SectionOnly<CanonicalQuestionDto>());
    public Task<ApiResponse<CanonicalQuestionDto>> SubmitQuestionAsync(int id, int actorUserId, CancellationToken ct) =>
        Task.FromResult(SectionOnly<CanonicalQuestionDto>());
    public Task<ApiResponse> DeleteDraftAsync(int id, int actorUserId, bool isAdmin, CancellationToken ct) =>
        Task.FromResult(ApiResponse.Fail("Hãy sửa câu hỏi qua đề thi chứa section.", HttpStatusCode.Gone));

    public async Task<ApiResponse<DuplicateCheckResponseDto>> CheckDuplicatesAsync(CanonicalQuestionDto candidate,
        int? excludeId, CancellationToken ct)
    {
        var fingerprint = CanonicalQuestionValidator.ComputeQuestionFingerprint(candidate);
        var matches = await unitOfWork.QuestionBankItems.Query().AsNoTracking()
            .Where(q => !q.IsDeleted && q.MockTestSectionId.HasValue && q.Id != excludeId &&
                q.ContentFingerprint == fingerprint)
            .Select(q => new DuplicateMatchDto
            {
                QuestionId = q.Id, QuestionIdentity = q.QuestionIdentity, Version = q.QuestionVersion,
                MatchKind = "ExactFingerprint", SimilarityScore = 1.0, QuestionText = q.QuestionText,
                PublishStatus = ContentStatus.Published
            }).Take(10).ToListAsync(ct);
        return ApiResponse<DuplicateCheckResponseDto>.Success(new DuplicateCheckResponseDto
        { Fingerprint = fingerprint, Matches = matches });
    }

    public async Task<ApiResponse<List<CanonicalPassageDto>>> ListPassagesAsync(int? levelId, int? skillId,
        ContentStatus? status, string? keyword, int actorUserId, bool isAdmin, CancellationToken ct)
    {
        if (status.HasValue && status.Value != ContentStatus.Published)
            return ApiResponse<List<CanonicalPassageDto>>.Success([]);
        var published = MockContentReviewState.ApprovedExamIds(unitOfWork);
        var query = unitOfWork.ContentPassages.Query().AsNoTracking()
            .Include(p => p.MockTestSection!).ThenInclude(section => section.MockTest).ThenInclude(test => test.CertificateLevel)
            .Include(p => p.MockTestSection!).ThenInclude(section => section.LanguageSkill)
            .Include(p => p.Questions)
            .Where(p => !p.IsDeleted && p.MockTestSectionId.HasValue &&
                !p.MockTestSection!.IsDeleted && !p.MockTestSection.MockTest.IsDeleted);
        if (!isAdmin)
            query = query.Where(p => !p.MockTestSection!.MockTest.IsManagedWorkflow ||
                published.Contains(p.MockTestSection.MockTestId) ||
                ContentBankOwnership.TargetIds(unitOfWork, actorUserId, ImportEntityType.MockTest)
                    .Contains(p.MockTestSection.MockTestId));
        if (levelId.HasValue) query = query.Where(p => p.MockTestSection!.MockTest.CertificateLevelId == levelId.Value);
        if (skillId.HasValue) query = query.Where(p => p.MockTestSection!.LanguageSkillId == skillId.Value);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLower();
            query = query.Where(p => p.Title.ToLower().Contains(term));
        }
        var rows = await query.OrderBy(p => p.Id).Take(100).ToListAsync(ct);
        HashSet<int> ownedExamIds = isAdmin ? [] : (await ContentBankOwnership.TargetIds(unitOfWork,
            actorUserId, ImportEntityType.MockTest).ToListAsync(ct)).ToHashSet();
        return ApiResponse<List<CanonicalPassageDto>>.Success(rows.Select(p =>
            MapPassageToDto(p, isAdmin || (p.MockTestSection is not null &&
                ownedExamIds.Contains(p.MockTestSection.MockTestId)))).ToList());
    }

    public async Task<ApiResponse<CanonicalPassageWithQuestionsDto>> GetPassageGroupDetailAsync(int passageId,
        int actorUserId, bool isAdmin, CancellationToken ct)
    {
        var passage = await unitOfWork.ContentPassages.Query().AsNoTracking()
            .Include(p => p.MockTestSection!).ThenInclude(section => section.MockTest).ThenInclude(test => test.CertificateLevel)
            .Include(p => p.MockTestSection!).ThenInclude(section => section.LanguageSkill)
            .Include(p => p.Questions!).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(p => p.Id == passageId && !p.IsDeleted && p.MockTestSectionId.HasValue &&
                !p.MockTestSection!.IsDeleted && !p.MockTestSection.MockTest.IsDeleted, ct);
        if (passage is null) return ApiResponse<CanonicalPassageWithQuestionsDto>.NotFound("Không tìm thấy passage trong đề thi.");
        var owner = await ContentBankOwnership.OwnsAsync(unitOfWork, actorUserId, ImportEntityType.MockTest,
            passage.MockTestSection!.MockTestId, ct);
        if (!isAdmin && !owner && !await MockContentReviewState.IsApprovedExamAsync(unitOfWork,
            passage.MockTestSection.MockTest, ct))
            return ApiResponse<CanonicalPassageWithQuestionsDto>.Forbidden("Bạn không có quyền xem passage này.");
        return ApiResponse<CanonicalPassageWithQuestionsDto>.Success(new CanonicalPassageWithQuestionsDto
        {
            Passage = MapPassageToDto(passage, isAdmin || owner),
            Questions = (passage.Questions ?? []).Where(q => !q.IsDeleted).OrderBy(q => q.GroupSortOrder)
                .Select(q => { q.MockTestSection = passage.MockTestSection; return MapToDto(q, isAdmin || owner); }).ToList()
        });
    }

    public Task<ApiResponse<CanonicalPassageWithQuestionsDto>> SavePassageGroupDraftAsync(
        CanonicalPassageWithQuestionsDto request, int actorUserId, CancellationToken ct) =>
        Task.FromResult(SectionOnly<CanonicalPassageWithQuestionsDto>());
    public Task<ApiResponse<CanonicalPassageWithQuestionsDto>> SubmitPassageGroupAsync(
        int passageId, int actorUserId, CancellationToken ct) =>
        Task.FromResult(SectionOnly<CanonicalPassageWithQuestionsDto>());

    internal static CanonicalQuestionDto MapToDto(QuestionBankItem e, bool includeTranscript)
    {
        var meta = DeserializeOrDefault<CanonicalSkillMetadataDto>(e.SkillMetadataJson);
        var options = DeserializeOrDefault<List<CanonicalOptionDto>>(e.OptionsJson) ??
            (e.Options ?? []).Where(option => !option.IsDeleted).OrderBy(option => option.SortOrder)
                .Select(option => new CanonicalOptionDto
                {
                    SortOrder = option.SortOrder,
                    OptionText = option.OptionText,
                    ImageUrl = option.ImageUrl,
                    IsCorrect = option.IsCorrect,
                    Explanation = option.Explanation
                }).ToList();
        var playback = DeserializeOrDefault<ListeningPlaybackPolicyDto>(e.PlaybackPolicyJson);
        var aiProv = DeserializeOrDefault<AiProvenanceDto>(e.AiProvenanceJson);
        var tags = DeserializeOrDefault<List<string>>(e.TagsJson) ?? [];

        return new CanonicalQuestionDto
        {
            Id = e.Id,
            MockTestSectionId = e.MockTestSectionId,
            MockTestId = e.MockTestSection?.MockTestId,
            MockTestTitle = e.MockTestSection?.MockTest?.Title,
            MockTestExamKind = e.MockTestSection?.MockTest?.ExamKind.ToString(),
            SectionTitle = e.MockTestSection?.Title,
            QuestionIdentity = e.QuestionIdentity,
            Version = e.Version,
            ParentQuestionId = e.ParentQuestionId,
            IsArchivedVersion = e.IsArchivedVersion,
            CertificateLevelId = e.MockTestSection?.MockTest.CertificateLevelId ?? 0,
            CertificateLevelCode = e.MockTestSection?.MockTest.CertificateLevel?.Code ?? string.Empty,
            LanguageSkillId = e.MockTestSection?.LanguageSkillId ?? 0,
            SkillName = e.MockTestSection?.LanguageSkill?.Name ?? string.Empty,
            PassageId = e.PassageId,
            PassageCode = e.Passage?.PassageCode,
            Passage = e.Passage is null ? null : MapPassageToDto(e.Passage, includeTranscript),
            QuestionGroupTitle = e.QuestionGroupTitle,
            GroupSortOrder = e.GroupSortOrder,
            TemplateKind = e.TemplateKind,
            QuestionType = e.QuestionType,
            QuestionText = e.QuestionText,
            SkillMetadata = meta,
            Options = options,
            AudioUrl = e.AudioUrl ?? e.Passage?.AudioUrl,
            AudioTranscript = includeTranscript ? (e.AudioTranscript ?? e.Passage?.AudioTranscript) : null,
            PlaybackPolicy = playback ?? DeserializeOrDefault<ListeningPlaybackPolicyDto>(e.Passage?.PlaybackPolicyJson),
            ImageUrl = e.ImageUrl ?? e.Passage?.ImageUrl,
            Explanation = e.Explanation,
            Difficulty = e.Difficulty,
            Topic = e.Topic,
            Tags = tags,
            SourceType = e.SourceType,
            SourceReference = e.SourceReference,
            AiProvenance = aiProv,
            PublishStatus = ContentStatus.Published,
            ContentFingerprint = e.ContentFingerprint,
        };
    }

    internal static CanonicalPassageDto MapPassageToDto(ContentPassage p, bool includeTranscript) => new()
    {
        Id = p.Id,
        MockTestSectionId = p.MockTestSectionId,
        MockTestId = p.MockTestSection?.MockTestId,
        MockTestTitle = p.MockTestSection?.MockTest?.Title,
        MockTestExamKind = p.MockTestSection?.MockTest?.ExamKind.ToString(),
        SectionTitle = p.MockTestSection?.Title,
        QuestionCount = p.Questions?.Count(q => !q.IsDeleted) ?? 0,
        PassageIdentity = p.PassageIdentity,
        PassageCode = p.PassageCode,
        CertificateLevelId = p.MockTestSection?.MockTest.CertificateLevelId ?? 0,
        CertificateLevelCode = p.MockTestSection?.MockTest.CertificateLevel?.Code ?? string.Empty,
        LanguageSkillId = p.MockTestSection?.LanguageSkillId ?? 0,
        SkillName = p.MockTestSection?.LanguageSkill?.Name ?? string.Empty,
        Title = p.Title,
        PassageText = p.PassageText,
        Instructions = p.Instructions,
        ListeningSection = p.ListeningSection,
        AudioUrl = p.AudioUrl,
        AudioTranscript = includeTranscript ? p.AudioTranscript : null,
        ImageUrl = p.ImageUrl,
        PlaybackPolicy = DeserializeOrDefault<ListeningPlaybackPolicyDto>(p.PlaybackPolicyJson),
        SourceReference = p.SourceReference,
        AiProvenance = DeserializeOrDefault<AiProvenanceDto>(p.AiProvenanceJson),
        PublishStatus = ContentStatus.Published,
        Version = p.Version,
    };

    private async Task<(string? Error, HttpStatusCode StatusCode)> ResolveLevelAndSkillAsync(
        CanonicalQuestionDto dto, CancellationToken ct)
    {
        var levels = await unitOfWork.CertificateLevels.Query().Where(l => !l.IsDeleted).ToListAsync(ct);
        var level = dto.CertificateLevelId > 0
            ? levels.FirstOrDefault(l => l.Id == dto.CertificateLevelId)
            : levels.FirstOrDefault(l => l.Code.Equals(dto.CertificateLevelCode?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (level is null)
            return ("Không tìm thấy cấp độ JLPT hợp lệ.", HttpStatusCode.BadRequest);

        dto.CertificateLevelId = level.Id;
        dto.CertificateLevelCode = level.Code;

        var skills = await unitOfWork.LanguageSkills.Query().Where(s => !s.IsDeleted).ToListAsync(ct);
        var normalizedSkill = CanonicalQuestionValidator.NormalizeSkillName(dto.SkillName);
        var skill = dto.LanguageSkillId > 0
            ? skills.FirstOrDefault(s => s.Id == dto.LanguageSkillId)
            : skills.FirstOrDefault(s => CanonicalQuestionValidator.NormalizeSkillName(s.Name).Equals(normalizedSkill, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
            return ("Không tìm thấy kỹ năng JLPT hợp lệ.", HttpStatusCode.BadRequest);

        dto.LanguageSkillId = skill.Id;
        dto.SkillName = skill.Name;
        return (null, HttpStatusCode.OK);
    }

    private async Task<(string? Error, HttpStatusCode StatusCode)> ResolvePassageLevelAndSkillAsync(
        CanonicalPassageDto dto, CancellationToken ct)
    {
        var temp = new CanonicalQuestionDto
        {
            CertificateLevelId = dto.CertificateLevelId,
            CertificateLevelCode = dto.CertificateLevelCode,
            LanguageSkillId = dto.LanguageSkillId,
            SkillName = dto.SkillName,
        };
        var res = await ResolveLevelAndSkillAsync(temp, ct);
        dto.CertificateLevelId = temp.CertificateLevelId;
        dto.CertificateLevelCode = temp.CertificateLevelCode;
        dto.LanguageSkillId = temp.LanguageSkillId;
        dto.SkillName = temp.SkillName;
        return res;
    }

    private async Task<HashSet<string>> LoadAllowedLevelCodesAsync(CancellationToken ct)
    {
        var codes = await unitOfWork.CertificateLevels.Query()
            .AsNoTracking()
            .Where(l => !l.IsDeleted && l.Code != null)
            .Select(l => l.Code.Trim().ToUpper())
            .ToListAsync(ct);
        return codes.Where(c => CanonicalQuestionValidator.SupportedJlptLevelCodes.Contains(c))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static void ApplyQuestionDtoToEntity(
        QuestionBankItem e, CanonicalQuestionDto dto, string fingerprint, int? passageId)
    {
        e.MockTestSectionId = dto.MockTestSectionId;
        e.PassageId = passageId ?? dto.PassageId;
        e.QuestionGroupTitle = dto.QuestionGroupTitle?.Trim();
        e.GroupSortOrder = dto.GroupSortOrder;
        e.TemplateKind = string.IsNullOrWhiteSpace(dto.TemplateKind)
            ? CanonicalQuestionValidator.InferDefaultTemplateKind(dto.SkillName, dto.QuestionType)
            : dto.TemplateKind.Trim();
        e.QuestionType = dto.QuestionType.Trim();
        e.QuestionText = dto.QuestionText.Trim();
        e.SkillMetadataJson = dto.SkillMetadata is null ? null : JsonSerializer.Serialize(dto.SkillMetadata, JsonOpts);
        e.InteractionDataJson = BuildInteractionDataJson(dto);
        e.AnswerKeyJson = BuildAnswerKeyJson(dto);
        e.OptionsJson = dto.Options is { Count: > 0 }
            ? JsonSerializer.Serialize(dto.Options.Select((o, idx) => new CanonicalOptionDto
            {
                SortOrder = o.SortOrder > 0 ? o.SortOrder : idx + 1,
                OptionText = o.OptionText.Trim(),
                ImageUrl = o.ImageUrl?.Trim(),
                Explanation = o.Explanation?.Trim(),
                IsCorrect = o.IsCorrect,
            }), JsonOpts)
            : null;
        e.AudioUrl = dto.AudioUrl?.Trim();
        e.AudioTranscript = dto.AudioTranscript?.Trim();
        e.PlaybackPolicyJson = dto.PlaybackPolicy is null ? null : JsonSerializer.Serialize(dto.PlaybackPolicy, JsonOpts);
        e.ImageUrl = dto.ImageUrl?.Trim();
        e.Explanation = dto.Explanation?.Trim();
        e.Difficulty = dto.Difficulty?.Trim();
        e.Topic = dto.Topic?.Trim();
        e.TagsJson = dto.Tags is { Count: > 0 } ? JsonSerializer.Serialize(dto.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct().ToList(), JsonOpts) : null;
        e.SourceType = string.IsNullOrWhiteSpace(dto.SourceType) ? "Manual" : dto.SourceType.Trim();
        e.SourceReference = dto.SourceReference?.Trim();
        e.AiProvenanceJson = dto.AiProvenance is null ? null : JsonSerializer.Serialize(dto.AiProvenance, JsonOpts);
        e.ContentFingerprint = fingerprint;
    }

    internal static string? BuildInteractionDataJson(CanonicalQuestionDto dto)
    {
        if (dto.QuestionType.Equals(CanonicalQuestionTypes.Ordering, StringComparison.OrdinalIgnoreCase) &&
            dto.SkillMetadata?.OrderingTokens is { Count: > 0 })
        {
            return JsonSerializer.Serialize(new
            {
                tokens = dto.SkillMetadata.OrderingTokens,
                starIndex = dto.SkillMetadata.StarIndexZeroBased,
            }, JsonOpts);
        }
        if (dto.QuestionType.Equals(CanonicalQuestionTypes.FillBlank, StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(new
            {
                caseSensitive = dto.SkillMetadata?.CaseSensitive ?? false,
                normalizeKana = dto.SkillMetadata?.NormalizeKana ?? true,
            }, JsonOpts);
        }
        return dto.PlaybackPolicy is not null ? JsonSerializer.Serialize(new { playbackPolicy = dto.PlaybackPolicy }, JsonOpts) : null;
    }

    internal static string? BuildAnswerKeyJson(CanonicalQuestionDto dto)
    {
        if (dto.QuestionType.Equals(CanonicalQuestionTypes.Ordering, StringComparison.OrdinalIgnoreCase) &&
            dto.SkillMetadata?.OrderingAnswer is { Count: > 0 })
        {
            return JsonSerializer.Serialize(dto.SkillMetadata.OrderingAnswer, JsonOpts);
        }
        if (dto.QuestionType.Equals(CanonicalQuestionTypes.FillBlank, StringComparison.OrdinalIgnoreCase) &&
            dto.SkillMetadata?.AcceptedAnswers is { Count: > 0 })
        {
            return JsonSerializer.Serialize(new { acceptedAnswers = dto.SkillMetadata.AcceptedAnswers }, JsonOpts);
        }
        if (dto.QuestionType.Equals(CanonicalQuestionTypes.MultipleChoice, StringComparison.OrdinalIgnoreCase))
        {
            var correctIdx = dto.Options.Select((o, idx) => (o, idx)).Where(x => x.o.IsCorrect).Select(x => x.idx).ToList();
            return JsonSerializer.Serialize(new { correctOptionIndexes = correctIdx }, JsonOpts);
        }
        return null;
    }

    internal static ContentPassage BuildPassageEntity(CanonicalPassageDto dto, string fingerprint, int authorId) => new()
    {
        PassageIdentity = Guid.NewGuid(),
        MockTestSectionId = dto.MockTestSectionId,
        PassageCode = string.IsNullOrWhiteSpace(dto.PassageCode) ? $"PSG-{Guid.NewGuid():N}"[..12] : dto.PassageCode.Trim(),
        Title = dto.Title.Trim(),
        PassageText = dto.PassageText?.Trim(),
        Instructions = dto.Instructions?.Trim(),
        ListeningSection = dto.ListeningSection?.Trim(),
        AudioUrl = dto.AudioUrl?.Trim(),
        AudioTranscript = dto.AudioTranscript?.Trim(),
        ImageUrl = dto.ImageUrl?.Trim(),
        PlaybackPolicyJson = dto.PlaybackPolicy is null ? null : JsonSerializer.Serialize(dto.PlaybackPolicy, JsonOpts),
        SourceReference = dto.SourceReference?.Trim(),
        AiProvenanceJson = dto.AiProvenance is null ? null : JsonSerializer.Serialize(dto.AiProvenance, JsonOpts),
        ContentFingerprint = fingerprint,
    };

    private static void UpdatePassageEntity(ContentPassage e, CanonicalPassageDto dto, string fingerprint)
    {
        e.Title = dto.Title.Trim();
        e.PassageText = dto.PassageText?.Trim();
        e.Instructions = dto.Instructions?.Trim();
        e.ListeningSection = dto.ListeningSection?.Trim();
        e.AudioUrl = dto.AudioUrl?.Trim();
        e.AudioTranscript = dto.AudioTranscript?.Trim();
        e.ImageUrl = dto.ImageUrl?.Trim();
        e.PlaybackPolicyJson = dto.PlaybackPolicy is null ? null : JsonSerializer.Serialize(dto.PlaybackPolicy, JsonOpts);
        e.SourceReference = dto.SourceReference?.Trim();
        e.ContentFingerprint = fingerprint;
    }

    private static T? DeserializeOrDefault<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
        catch (JsonException) { return default; }
    }
}
