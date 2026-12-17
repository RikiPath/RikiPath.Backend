using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.DTOs.ContentAuthoring;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services.ContentAuthoring;

/// <summary>Dịch vụ lắp ráp Bộ đề luyện tập, Luyện tập hỗn hợp và Đề thi thử JLPT từ Ngân hàng câu hỏi thống nhất.</summary>
public sealed class ExamBuilderService(
    IUnitOfWork unitOfWork,
    ISidebarCounterNotifier? sidebarNotifier = null) : IExamBuilderService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private static ContentStatus ToContentStatus(ContentApprovalStatus status) => status switch
    {
        ContentApprovalStatus.PendingReview => ContentStatus.PendingReview,
        ContentApprovalStatus.Approved => ContentStatus.Published,
        ContentApprovalStatus.ChangesRequested => ContentStatus.ChangesRequested,
        ContentApprovalStatus.Rejected => ContentStatus.Rejected,
        ContentApprovalStatus.Unpublished => ContentStatus.Unpublished,
        _ => ContentStatus.Draft
    };

    private IQueryable<ContentBankItem> Drafts(int actorUserId) =>
        unitOfWork.ContentBankItems.Query().Where(item => !item.IsDeleted &&
            item.OwnerUserId == actorUserId &&
            (item.EntityType == ImportEntityType.MockTest || item.EntityType == ImportEntityType.PracticeSet) &&
            item.Status != ContentApprovalStatus.Approved);

    public async Task<ApiResponse<PagedResult<ExamBuilderDto>>> ListAuthorExamsAsync(
        ExamKind? examKind, int? levelId, ContentStatus? status, string? keyword,
        int page, int pageSize, int actorUserId, bool isAdmin, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        var approved = MockContentReviewState.ApprovedExamIds(unitOfWork);
        var query = unitOfWork.MockTests.Query().AsNoTracking()
            .Include(test => test.CertificateLevel)
            .Include(test => test.Sections!.Where(section => !section.IsDeleted))
                .ThenInclude(section => section.Questions!.Where(question => !question.IsDeleted))
            .Where(test => !test.IsDeleted && test.ExamKind != ExamKind.Placement &&
                (!test.IsManagedWorkflow || approved.Contains(test.Id)));
        if (!isAdmin)
        {
            var owned = ContentBankOwnership.TargetIds(unitOfWork, actorUserId, ImportEntityType.MockTest)
                .Concat(ContentBankOwnership.TargetIds(unitOfWork, actorUserId, ImportEntityType.PracticeSet));
            query = query.Where(test => owned.Contains(test.Id));
        }
        if (examKind.HasValue) query = query.Where(test => test.ExamKind == examKind.Value);
        if (levelId.HasValue) query = query.Where(test => test.CertificateLevelId == levelId.Value);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLower();
            query = query.Where(test => test.Title.ToLower().Contains(term));
        }
        var mainRows = await query.OrderByDescending(test => test.Id).Take(500).ToListAsync(ct);
        var skills = await unitOfWork.LanguageSkills.Query().AsNoTracking().Where(skill => !skill.IsDeleted)
            .ToDictionaryAsync(skill => skill.Id, ct);
        var sections = await unitOfWork.CertificateSections.Query().AsNoTracking().Where(section => !section.IsDeleted)
            .ToDictionaryAsync(section => section.Id, ct);
        var items = mainRows.Select(test => MapSummaryDto(test, skills, sections)).ToList();
        if (actorUserId > 0)
        {
            var draftRows = await Drafts(actorUserId).AsNoTracking().ToListAsync(ct);
            foreach (var draft in draftRows)
            {
                var dto = TryDeserialize<ExamBuilderDto>(draft.PayloadJson);
                if (dto is null) continue;
                dto.Id = -draft.Id;
                dto.PublishStatus = ToContentStatus(draft.Status);
                if (examKind.HasValue && dto.ExamKind != examKind.Value) continue;
                if (levelId.HasValue && dto.CertificateLevelId != levelId.Value) continue;
                if (!string.IsNullOrWhiteSpace(keyword) &&
                    !dto.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(dto);
            }
        }
        if (status.HasValue) items = items.Where(item => item.PublishStatus == status.Value).ToList();
        var total = items.Count;
        items = items.OrderByDescending(item => item.Id).Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return ApiResponse<PagedResult<ExamBuilderDto>>.Success(new PagedResult<ExamBuilderDto>
        { Page = page, PageSize = pageSize, TotalCount = total, Items = items });
    }

    public async Task<ApiResponse<ExamBuilderDto>> GetDetailAsync(int examId, int actorUserId, bool isAdmin, CancellationToken ct)
    {
        if (examId < 0)
        {
            var bank = await unitOfWork.ContentBankItems.Query().AsNoTracking().FirstOrDefaultAsync(item =>
                item.Id == -examId && !item.IsDeleted &&
                (item.EntityType == ImportEntityType.MockTest || item.EntityType == ImportEntityType.PracticeSet), ct);
            if (bank is null) return ApiResponse<ExamBuilderDto>.NotFound("Không tìm thấy bản nháp đề thi.");
            if (!isAdmin && bank.OwnerUserId != actorUserId)
                return ApiResponse<ExamBuilderDto>.Forbidden("Bạn không có quyền xem bản nháp này.");
            if (bank.Status == ContentApprovalStatus.Approved && bank.TargetEntityId is int approvedId)
                return await GetDetailAsync(approvedId, actorUserId, isAdmin, ct);
            var draft = TryDeserialize<ExamBuilderDto>(bank.PayloadJson);
            if (draft is null) return ApiResponse<ExamBuilderDto>.Fail("Bản nháp đề thi không hợp lệ.");
            draft.Id = examId;
            draft.PublishStatus = ToContentStatus(bank.Status);
            return ApiResponse<ExamBuilderDto>.Success(draft);
        }
        var exam = await unitOfWork.MockTests.Query().AsNoTracking()
            .Include(test => test.CertificateLevel)
            .Include(test => test.Sections!.Where(section => !section.IsDeleted)).ThenInclude(section => section.LanguageSkill)
            .Include(test => test.Sections!.Where(section => !section.IsDeleted)).ThenInclude(section => section.CertificateSection)
            .Include(test => test.Sections!.Where(section => !section.IsDeleted)).ThenInclude(section => section.Questions!.Where(question => !question.IsDeleted)).ThenInclude(question => question.Options!.Where(option => !option.IsDeleted))
            .Include(test => test.Sections!.Where(section => !section.IsDeleted)).ThenInclude(section => section.Questions!.Where(question => !question.IsDeleted)).ThenInclude(question => question.Passage)
            .AsSplitQuery().FirstOrDefaultAsync(test => test.Id == examId && !test.IsDeleted, ct);
        if (exam is null) return ApiResponse<ExamBuilderDto>.NotFound("Không tìm thấy đề thi.");
        var owner = await ContentBankOwnership.OwnsAsync(unitOfWork, actorUserId,
            exam.ExamKind == ExamKind.FullMockTest ? ImportEntityType.MockTest : ImportEntityType.PracticeSet,
            exam.Id, ct);
        if (!isAdmin && !owner && !await MockContentReviewState.IsApprovedExamAsync(unitOfWork, exam, ct))
            return ApiResponse<ExamBuilderDto>.Forbidden("Bạn không có quyền xem đề thi này.");
        var result = MapFullDto(exam, isAdmin || owner);
        var review = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .Where(request => !request.IsDeleted && request.TargetEntityId == exam.Id &&
                (request.EntityType == ImportEntityType.MockTest || request.EntityType == ImportEntityType.PracticeSet))
            .OrderByDescending(request => request.Id).FirstOrDefaultAsync(ct);
        result.ReviewNote = review?.ReviewNote;
        result.ReviewedByName = review?.ReviewedByName;
        result.ReviewedAt = review?.ReviewedAt;
        result.PublishedAt = review?.ReviewedAt ?? exam.CreatedDate;
        return ApiResponse<ExamBuilderDto>.Success(result);
    }

    public async Task<ApiResponse<ExamBuilderDto>> SaveDraftAsync(ExamBuilderDto request, int actorUserId, CancellationToken ct)
    {
        if (actorUserId <= 0) return ApiResponse<ExamBuilderDto>.Unauthorized();
        if (string.IsNullOrWhiteSpace(request.Title) || request.TimeLimitMinutes <= 0)
            return ApiResponse<ExamBuilderDto>.Fail("Đề thi cần tiêu đề và thời gian làm bài hợp lệ.");
        if (request.Sections.Count == 0)
            return ApiResponse<ExamBuilderDto>.Fail("Đề thi cần ít nhất một section.");
        if (request.Sections.SelectMany(section => section.Questions).Any(slot => slot.InlineQuestion is null))
            return ApiResponse<ExamBuilderDto>.Fail("Hãy soạn câu hỏi trực tiếp trong section; QuestionBankItemId không còn được hỗ trợ.");
        var level = await unitOfWork.CertificateLevels.Query().AsNoTracking().FirstOrDefaultAsync(item =>
            !item.IsDeleted && item.Id == request.CertificateLevelId, ct);
        if (level is null) return ApiResponse<ExamBuilderDto>.Fail("Cấp độ JLPT không tồn tại.");
        request.CertificateLevelCode = level.Code;
        request.PublishStatus = ContentStatus.Draft;
        var type = request.ExamKind == ExamKind.FullMockTest || request.ExamKind == ExamKind.Placement
            ? ImportEntityType.MockTest : ImportEntityType.PracticeSet;
        ContentBankItem? bank = null;
        if (request.Id is < 0)
        {
            bank = await Drafts(actorUserId).FirstOrDefaultAsync(item => item.Id == -request.Id.Value, ct);
            if (bank is null) return ApiResponse<ExamBuilderDto>.NotFound("Không tìm thấy bản nháp của bạn.");
        }
        if (request.Id is > 0)
        {
            if (!await ContentBankOwnership.OwnsAsync(unitOfWork, actorUserId, type, request.Id.Value, ct))
                return ApiResponse<ExamBuilderDto>.Forbidden("Bạn không có quyền tạo phiên bản mới của đề này.");
            request.ParentExamId = request.Id;
            request.Id = null;
            request.Version++;
        }
        if (bank is not null && bank.Status == ContentApprovalStatus.PendingReview)
            return ApiResponse<ExamBuilderDto>.Conflict("Đề thi đang chờ admin duyệt.");
        if (bank is null)
        {
            bank = new ContentBankItem
            {
                OwnerUserId = actorUserId, EntityType = type,
                NaturalKey = $"exam-draft:{Guid.NewGuid():N}"
            };
            await unitOfWork.ContentBankItems.AddAsync(bank, ct);
        }
        if (request.ParentExamId is > 0)
            bank.TargetEntityId = request.ParentExamId;
        request.Id = null;
        bank.PayloadJson = JsonSerializer.Serialize(request, JsonOpts);
        bank.Status = ContentApprovalStatus.Draft;
        await unitOfWork.SaveChangesAsync(ct);
        request.Id = -bank.Id;
        return ApiResponse<ExamBuilderDto>.Success(request);
    }

    public async Task<ApiResponse<ExamBuilderDto>> SaveAndSubmitAsync(ExamBuilderDto request, int actorUserId, CancellationToken ct)
    {
        if (actorUserId <= 0) return ApiResponse<ExamBuilderDto>.Unauthorized();
        ApiResponse<ExamBuilderDto> result = ApiResponse<ExamBuilderDto>.Fail("Không thể gửi duyệt đề thi.");
        ApiResponse<ExamBuilderDto>? failedSubmit = null;
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                var saved = await SaveDraftAsync(request, actorUserId, token);
                if (!saved.IsSuccess || saved.Result?.Id is not int draftId)
                {
                    failedSubmit = saved;
                    throw new InvalidOperationException(saved.ErrorMessage ?? "Không thể lưu đề thi.");
                }
                var submitted = await SubmitExamInternalAsync(draftId, actorUserId, notify: false, token);
                if (!submitted.IsSuccess)
                {
                    failedSubmit = submitted;
                    throw new InvalidOperationException(submitted.ErrorMessage ?? "Đề thi chưa đủ điều kiện gửi duyệt.");
                }
                result = submitted;
            }, ct);
        }
        catch (InvalidOperationException) when (failedSubmit is not null)
        {
            return failedSubmit;
        }
        if (result.IsSuccess && sidebarNotifier is not null)
        {
            await sidebarNotifier.NotifyAdminsAsync("exam_submitted", ct);
            await sidebarNotifier.NotifyUsersAsync([actorUserId], "exam_submitted", ct);
        }
        return result;
    }

    public async Task<ApiResponse<ExamBuilderDto>> CreateNewVersionAsync(int sourceExamId, int actorUserId, CancellationToken ct)
    {
        var source = await GetDetailAsync(sourceExamId, actorUserId, false, ct);
        if (!source.IsSuccess || source.Result is null) return source;
        var draft = source.Result;
        draft.ParentExamId = sourceExamId > 0 ? sourceExamId : draft.ParentExamId;
        draft.Id = null;
        draft.Version++;
        draft.PublishStatus = ContentStatus.Draft;
        return await SaveDraftAsync(draft, actorUserId, ct);
    }

    public async Task<ApiResponse<ExamBlueprintValidationResponse>> ValidateExamAsync(int examId, CancellationToken ct)
    {
        if (examId < 0)
        {
            var bank = await unitOfWork.ContentBankItems.Query().AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == -examId && !item.IsDeleted, ct);
            var draft = TryDeserialize<ExamBuilderDto>(bank?.PayloadJson);
            if (draft is null) return ApiResponse<ExamBlueprintValidationResponse>.NotFound("Không tìm thấy bản nháp.");
            return await ValidateDraftAsync(draft, ct);
        }
        var test = await unitOfWork.MockTests.Query().AsNoTracking()
            .Include(t => t.CertificateLevel)
            .Include(t => t.Sections!.Where(s => !s.IsDeleted)).ThenInclude(s => s.LanguageSkill)
            .Include(t => t.Sections!.Where(s => !s.IsDeleted)).ThenInclude(s => s.CertificateSection)
            .Include(t => t.Sections!.Where(s => !s.IsDeleted)).ThenInclude(s => s.Questions!.Where(q => !q.IsDeleted)).ThenInclude(q => q.Options!.Where(o => !o.IsDeleted))
            .AsSplitQuery().FirstOrDefaultAsync(t => t.Id == examId && !t.IsDeleted, ct);
        if (test is null) return ApiResponse<ExamBlueprintValidationResponse>.NotFound("Không tìm thấy đề thi.");
        var allowed = await unitOfWork.CertificateLevels.Query().AsNoTracking().Where(l => !l.IsDeleted)
            .Select(l => l.Code.ToUpper()).ToListAsync(ct);
        return ApiResponse<ExamBlueprintValidationResponse>.Success(ValidateLoadedExam(test,
            allowed.Where(CanonicalQuestionValidator.SupportedJlptLevelCodes.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase)));
    }

    public async Task<ApiResponse<ExamBlueprintValidationResponse>> ValidateDraftAsync(ExamBuilderDto draft, CancellationToken ct)
    {
        if (draft is null)
            return ApiResponse<ExamBlueprintValidationResponse>.Fail("Dữ liệu bản nháp đề thi không hợp lệ.");

        var sections = draft.Sections ?? [];
        var result = new ExamBlueprintValidationResponse
        {
            TotalQuestions = sections.Sum(section => section.Questions?.Count ?? 0),
            CoveredSkills = sections
                .Select(section => section.SkillName ?? section.Title)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        if (string.IsNullOrWhiteSpace(draft.Title))
            result.Issues.Add(new("title", null, "Error", "TITLE_REQUIRED", "Vui lòng nhập tiêu đề đề thi."));
        if (draft.TimeLimitMinutes <= 0)
            result.Issues.Add(new("timeLimitMinutes", null, "Error", "TIME_LIMIT_INVALID", "Thời lượng làm bài cần lớn hơn 0 phút."));
        if (sections.Count == 0)
            result.Issues.Add(new("sections", null, "Error", "NO_SECTIONS", "Đề chưa có phần thi (section)."));

        var level = await unitOfWork.CertificateLevels.Query().AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == draft.CertificateLevelId && !item.IsDeleted, ct);
        if (level is null)
        {
            result.Issues.Add(new("certificateLevelId", null, "Error", "LEVEL_INVALID", "Cấp độ JLPT không hợp lệ."));
        }
        else
        {
            var skills = await unitOfWork.LanguageSkills.Query().AsNoTracking()
                .Where(item => !item.IsDeleted)
                .ToListAsync(ct);
            var certificateSections = await unitOfWork.CertificateSections.Query().AsNoTracking()
                .Where(item => !item.IsDeleted && item.CertificateLevelId == level.Id)
                .ToListAsync(ct);

            var payload = new RikiPath.Application.Responses.Content.MockTestImportPayloadResponse
            {
                Title = draft.Title,
                Description = draft.Description,
                TimeLimitMinutes = draft.TimeLimitMinutes,
                CertificateLevelId = level.Id,
                CertificateLevelCode = level.Code,
                IsPlacementAssessment = draft.ExamKind == ExamKind.Placement
            };

            var order = 0;
            var canBuildPayload = true;

            foreach (var section in sections.OrderBy(item => item.SortOrder))
            {
                var sectionLabel = string.IsNullOrWhiteSpace(section.Title) ? $"Phần {section.SortOrder}" : section.Title.Trim();
                var qList = section.Questions ?? [];
                if (qList.Count == 0)
                {
                    result.Issues.Add(new("sections", null, "Error", "EMPTY_SECTION", $"Phần '{sectionLabel}' chưa có câu hỏi."));
                    canBuildPayload = false;
                }

                var skill = skills.FirstOrDefault(item => item.Id == section.LanguageSkillId);
                var certificateSection = certificateSections.FirstOrDefault(item => item.Id == section.CertificateSectionId);
                if (skill is null || certificateSection is null)
                {
                    result.Issues.Add(new("sections", null, "Error", "SECTION_MAPPING_INVALID",
                        $"Phần '{sectionLabel}' thiếu kỹ năng hoặc mục thi hợp lệ."));
                    canBuildPayload = false;
                    continue;
                }

                var mapped = new RikiPath.Application.Responses.Content.MockTestSectionPayloadResponse
                {
                    Title = section.Title,
                    SortOrder = section.SortOrder,
                    LanguageSkillId = skill.Id,
                    LanguageSkillName = skill.Name,
                    CertificateSectionCode = certificateSection.Code,
                    DurationMinutes = section.DurationMinutes,
                    Instructions = section.Instructions
                };

                var slotIndex = 0;
                foreach (var slot in qList.OrderBy(item => item.SortOrder))
                {
                    slotIndex++;
                    var question = slot.InlineQuestion;
                    if (question is null || string.IsNullOrWhiteSpace(question.QuestionText))
                    {
                        result.Issues.Add(new("questions", null, "Error", "QUESTION_MISSING",
                            $"Phần '{sectionLabel}' · Câu {slotIndex}: thiếu nội dung câu hỏi."));
                        canBuildPayload = false;
                        continue;
                    }

                    var passage = question.Passage;
                    if (passage is null && question.PassageId is > 0)
                    {
                        var row = await unitOfWork.ContentPassages.Query().AsNoTracking()
                            .FirstOrDefaultAsync(item => item.Id == question.PassageId.Value && !item.IsDeleted, ct);
                        if (row is not null) passage = QuestionBankService.MapPassageToDto(row, true);
                    }

                    string? passageCode = null;
                    if (passage is not null)
                    {
                        passageCode = string.IsNullOrWhiteSpace(passage.PassageCode)
                            ? $"PASSAGE-{section.SortOrder}-{slot.SortOrder}"
                            : passage.PassageCode;
                        if (mapped.Passages.All(item => item.PassageCode != passageCode))
                        {
                            mapped.Passages.Add(new RikiPath.Application.Responses.Content.MockPassageImportPayloadResponse
                            {
                                PassageCode = passageCode,
                                Title = passage.Title,
                                PassageText = passage.PassageText,
                                Instructions = passage.Instructions,
                                ListeningSection = passage.ListeningSection,
                                AudioUrl = passage.AudioUrl,
                                AudioTranscript = passage.AudioTranscript,
                                ImageUrl = passage.ImageUrl,
                                SortOrder = mapped.Passages.Count + 1,
                                SourceReference = passage.SourceReference
                            });
                        }
                    }

                    var resolvedAudio = question.AudioUrl ?? passage?.AudioUrl;
                    if (JlptSkillAssessmentPolicy.Classify(skill.Name) == JlptStudySkill.Listening &&
                        string.IsNullOrWhiteSpace(resolvedAudio))
                    {
                        result.MissingAudioCount++;
                    }

                    var interaction = QuestionBankService.BuildInteractionDataJson(question);
                    var answer = QuestionBankService.BuildAnswerKeyJson(question);
                    mapped.Questions.Add(new RikiPath.Application.Responses.Content.MockQuestionPayloadResponse
                    {
                        SortOrder = ++order,
                        GroupSortOrder = question.GroupSortOrder,
                        QuestionText = question.QuestionText,
                        QuestionType = question.QuestionType,
                        InteractionData = string.IsNullOrWhiteSpace(interaction) ? null : JsonSerializer.Deserialize<JsonElement>(interaction),
                        AnswerKey = string.IsNullOrWhiteSpace(answer) ? null : JsonSerializer.Deserialize<JsonElement>(answer),
                        AudioUrl = resolvedAudio,
                        AudioTranscript = question.AudioTranscript ?? passage?.AudioTranscript,
                        ImageUrl = question.ImageUrl,
                        Explanation = question.Explanation,
                        PassageCode = passageCode,
                        Options = (question.Options ?? []).Select((option, index) => new RikiPath.Application.Responses.Content.ImportOptionPayloadResponse
                        {
                            SortOrder = option.SortOrder > 0 ? option.SortOrder : index + 1,
                            OptionText = option.OptionText,
                            ImageUrl = option.ImageUrl,
                            IsCorrect = option.IsCorrect,
                            Explanation = option.Explanation
                        }).ToList()
                    });
                }

                payload.Sections.Add(mapped);
            }

            if (canBuildPayload && payload.Sections.Count > 0)
            {
                var payloadJson = JsonSerializer.Serialize(payload, JsonOpts);
                var requireFullCoverage = draft.ExamKind == ExamKind.FullMockTest || draft.ExamKind == ExamKind.Placement;
                var validationError = ExcelContentImportService.ValidateMockTestPayload(
                    payloadJson,
                    skills.ToDictionary(item => item.Id, item => item.Name),
                    new Dictionary<int, string> { [level.Id] = level.Code },
                    requireFullCoverage: requireFullCoverage);
                if (validationError is not null)
                    result.Issues.Add(new("blueprint", null, "Error", "BLUEPRINT_INVALID", validationError));
            }
        }

        result.CanPublish = result.Issues.All(issue => issue.Severity != "Error") && result.TotalQuestions > 0;
        result.IsValid = result.CanPublish;
        return ApiResponse<ExamBlueprintValidationResponse>.Success(result);
    }

    public Task<ApiResponse<ExamBuilderDto>> SubmitExamAsync(int examId, int actorUserId, CancellationToken ct) =>
        SubmitExamInternalAsync(examId, actorUserId, notify: true, ct);

    private async Task<ApiResponse<ExamBuilderDto>> SubmitExamInternalAsync(
        int examId, int actorUserId, bool notify, CancellationToken ct)
    {
        if (examId >= 0)
            return ApiResponse<ExamBuilderDto>.Fail("Hãy tạo đề mới hoặc đề xuất chỉnh sửa trước khi gửi duyệt.");
        var bank = await Drafts(actorUserId).FirstOrDefaultAsync(item => item.Id == -examId, ct);
        if (bank is null) return ApiResponse<ExamBuilderDto>.NotFound("Không tìm thấy bản nháp của bạn.");
        if (bank.Status == ContentApprovalStatus.PendingReview)
            return ApiResponse<ExamBuilderDto>.Conflict("Đề thi đã được gửi duyệt.");
        var draft = TryDeserialize<ExamBuilderDto>(bank.PayloadJson);
        if (draft is null) return ApiResponse<ExamBuilderDto>.Fail("Bản nháp không hợp lệ.");
        var validation = await ValidateExamAsync(examId, ct);
        if (!validation.IsSuccess || validation.Result?.CanPublish != true)
        {
            var firstError = validation.Result?.Issues
                .FirstOrDefault(issue => string.Equals(issue.Severity, "Error", StringComparison.OrdinalIgnoreCase))?.Message;
            return ApiResponse<ExamBuilderDto>.Fail(firstError ?? "Đề thi chưa đủ cấu trúc để gửi duyệt.");
        }
        var level = await unitOfWork.CertificateLevels.Query().AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == draft.CertificateLevelId && !item.IsDeleted, ct);
        if (level is null) return ApiResponse<ExamBuilderDto>.Fail("Cấp độ JLPT không hợp lệ.");
        var skills = await unitOfWork.LanguageSkills.Query().AsNoTracking().Where(item => !item.IsDeleted).ToListAsync(ct);
        var certificateSections = await unitOfWork.CertificateSections.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && item.CertificateLevelId == level.Id).ToListAsync(ct);
        var payload = new RikiPath.Application.Responses.Content.MockTestImportPayloadResponse
        {
            Title = draft.Title, Description = draft.Description, TimeLimitMinutes = draft.TimeLimitMinutes,
            CertificateLevelId = level.Id, CertificateLevelCode = level.Code,
            IsPlacementAssessment = draft.ExamKind == ExamKind.Placement
        };
        var order = 0;
        foreach (var section in draft.Sections.OrderBy(item => item.SortOrder))
        {
            var skill = skills.FirstOrDefault(item => item.Id == section.LanguageSkillId);
            var certificateSection = certificateSections.FirstOrDefault(item => item.Id == section.CertificateSectionId);
            if (skill is null || certificateSection is null)
                return ApiResponse<ExamBuilderDto>.Fail($"Section '{section.Title}' thiếu kỹ năng hoặc mục thi hợp lệ.");
            var mapped = new RikiPath.Application.Responses.Content.MockTestSectionPayloadResponse
            {
                Title = section.Title, SortOrder = section.SortOrder,
                LanguageSkillId = skill.Id, LanguageSkillName = skill.Name,
                CertificateSectionCode = certificateSection.Code,
                DurationMinutes = section.DurationMinutes,
                Instructions = section.Instructions
            };
            foreach (var slot in section.Questions.OrderBy(item => item.SortOrder))
            {
                var question = slot.InlineQuestion!;
                question.CertificateLevelId = level.Id;
                question.CertificateLevelCode = level.Code;
                question.LanguageSkillId = skill.Id;
                question.SkillName = skill.Name;
                var passage = question.Passage;
                if (passage is null && question.PassageId is > 0)
                {
                    var row = await unitOfWork.ContentPassages.Query().AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == question.PassageId.Value && !item.IsDeleted, ct);
                    if (row is not null) passage = QuestionBankService.MapPassageToDto(row, true);
                }
                if (passage is not null)
                {
                    var code = string.IsNullOrWhiteSpace(passage.PassageCode)
                        ? $"PASSAGE-{section.SortOrder}-{slot.SortOrder}" : passage.PassageCode;
                    question.PassageCode = code;
                    if (mapped.Passages.All(item => item.PassageCode != code))
                        mapped.Passages.Add(new RikiPath.Application.Responses.Content.MockPassageImportPayloadResponse
                        {
                            PassageCode = code, Title = passage.Title,
                            PassageText = passage.PassageText, Instructions = passage.Instructions,
                            ListeningSection = passage.ListeningSection, AudioUrl = passage.AudioUrl,
                            AudioTranscript = passage.AudioTranscript, ImageUrl = passage.ImageUrl,
                            SortOrder = mapped.Passages.Count + 1, SourceReference = passage.SourceReference
                        });
                }
                var interaction = QuestionBankService.BuildInteractionDataJson(question);
                var answer = QuestionBankService.BuildAnswerKeyJson(question);
                mapped.Questions.Add(new RikiPath.Application.Responses.Content.MockQuestionPayloadResponse
                {
                    SortOrder = ++order, GroupSortOrder = question.GroupSortOrder,
                    QuestionText = question.QuestionText, QuestionType = question.QuestionType,
                    InteractionData = string.IsNullOrWhiteSpace(interaction) ? null : JsonSerializer.Deserialize<JsonElement>(interaction),
                    AnswerKey = string.IsNullOrWhiteSpace(answer) ? null : JsonSerializer.Deserialize<JsonElement>(answer),
                    AudioUrl = question.AudioUrl ?? passage?.AudioUrl,
                    AudioTranscript = question.AudioTranscript ?? passage?.AudioTranscript,
                    ImageUrl = question.ImageUrl, Explanation = question.Explanation,
                    PassageCode = question.PassageCode,
                    Options = question.Options.Select((option, index) => new RikiPath.Application.Responses.Content.ImportOptionPayloadResponse
                    {
                        SortOrder = option.SortOrder > 0 ? option.SortOrder : index + 1,
                        OptionText = option.OptionText, ImageUrl = option.ImageUrl,
                        IsCorrect = option.IsCorrect, Explanation = option.Explanation
                    }).ToList()
                });
            }
            payload.Sections.Add(mapped);
        }
        var payloadJson = JsonSerializer.Serialize(payload, JsonOpts);
        var validationError = ExcelContentImportService.ValidateMockTestPayload(payloadJson,
            skills.ToDictionary(item => item.Id, item => item.Name),
            new Dictionary<int, string> { [level.Id] = level.Code },
            requireFullCoverage: bank.EntityType == ImportEntityType.MockTest);
        if (validationError is not null) return ApiResponse<ExamBuilderDto>.Fail(validationError);
        var now = DateTime.UtcNow;
        var targetId = bank.TargetEntityId ?? draft.ParentExamId;
        var rowKey = $"{draft.Title} / {level.Code}";
        var actor = await unitOfWork.UserAccounts.Query().AsNoTracking()
            .Where(u => u.Id == actorUserId)
            .Select(u => new { u.FirstName, u.LastName })
            .FirstOrDefaultAsync(ct);
        var actorName = actor is null ? $"User #{actorUserId}" : UserNameHelper.FormatFullName(actor.FirstName, actor.LastName);

        ContentApprovalRequest? existingApproval = null;
        if (bank.LatestBatchId.HasValue)
        {
            existingApproval = await unitOfWork.ContentApprovalRequests.Query()
                .FirstOrDefaultAsync(r => !r.IsDeleted && r.BatchId == bank.LatestBatchId.Value &&
                    r.SubmittedByUserId == actorUserId &&
                    (r.EntityType == ImportEntityType.MockTest || r.EntityType == ImportEntityType.PracticeSet) &&
                    (r.Status == ContentApprovalStatus.Draft ||
                     r.Status == ContentApprovalStatus.Rejected ||
                     r.Status == ContentApprovalStatus.ChangesRequested), ct);
        }

        if (existingApproval is not null)
        {
            ReviewHistoryHelper.EnsurePreviousDecisionRecorded(existingApproval);
            var prev = existingApproval.Status;
            existingApproval.EntityType = bank.EntityType;
            existingApproval.Action = targetId.HasValue ? ImportRowAction.Modified : ImportRowAction.New;
            existingApproval.TargetEntityId = targetId;
            existingApproval.RowKey = rowKey;
            existingApproval.PayloadJson = payloadJson;
            existingApproval.Status = ContentApprovalStatus.PendingReview;
            existingApproval.SubmittedAt = now;
            existingApproval.ModifiedDate = now;
            existingApproval.ReviewedAt = null;
            existingApproval.ReviewedByName = null;
            existingApproval.ReviewNote = null;
            existingApproval.CertificateLevelId = level.Id;
            existingApproval.SourceType = draft.SourceType;
            existingApproval.SourceReference = draft.SourceReference;
            existingApproval.AiProvenanceJson = draft.AiProvenance is null ? null : JsonSerializer.Serialize(draft.AiProvenance, JsonOpts);
            existingApproval.ValidationSummaryJson = JsonSerializer.Serialize(validation.Result, JsonOpts);
            ReviewHistoryHelper.Append(existingApproval, "Resubmitted", prev, ContentApprovalStatus.PendingReview, actorUserId, actorName, now);
            bank.LatestBatchId = existingApproval.BatchId;
        }
        else
        {
            var approval = new ContentApprovalRequest
            {
                BatchId = Guid.NewGuid(), EntityType = bank.EntityType,
                Action = targetId.HasValue ? ImportRowAction.Modified : ImportRowAction.New,
                TargetEntityId = targetId,
                RowKey = rowKey,
                PayloadJson = payloadJson, SourceRowNumber = 1,
                SourceFileName = "Exam Builder", Status = ContentApprovalStatus.PendingReview,
                SubmittedByUserId = actorUserId, SubmittedAt = now,
                SourceType = draft.SourceType, SourceReference = draft.SourceReference,
                CertificateLevelId = level.Id,
                AiProvenanceJson = draft.AiProvenance is null ? null : JsonSerializer.Serialize(draft.AiProvenance, JsonOpts),
                ValidationSummaryJson = JsonSerializer.Serialize(validation.Result, JsonOpts)
            };
            ReviewHistoryHelper.Append(approval, "Submitted", ContentApprovalStatus.Draft, ContentApprovalStatus.PendingReview, actorUserId, actorName, now);
            await unitOfWork.ContentApprovalRequests.AddAsync(approval, ct);
            bank.LatestBatchId = approval.BatchId;
        }

        bank.TargetEntityId = targetId;
        bank.Status = ContentApprovalStatus.PendingReview;
        await unitOfWork.SaveChangesAsync(ct);
        if (notify && sidebarNotifier is not null)
        {
            await sidebarNotifier.NotifyAdminsAsync("exam_submitted", ct);
            await sidebarNotifier.NotifyUsersAsync([actorUserId], "exam_submitted", ct);
        }
        draft.Id = examId;
        draft.PublishStatus = ContentStatus.PendingReview;
        return ApiResponse<ExamBuilderDto>.Success(draft);
    }

    public async Task<ApiResponse> DeleteDraftExamAsync(int examId, int actorUserId, bool isAdmin, CancellationToken ct)
    {
        if (examId >= 0) return ApiResponse.Conflict("Đề đã duyệt không thể xóa qua API bản nháp.");
        var bank = await unitOfWork.ContentBankItems.Query().FirstOrDefaultAsync(item =>
            item.Id == -examId && !item.IsDeleted &&
            (item.EntityType == ImportEntityType.MockTest || item.EntityType == ImportEntityType.PracticeSet), ct);
        if (bank is null) return ApiResponse.NotFound("Không tìm thấy bản nháp.");
        if (!isAdmin && bank.OwnerUserId != actorUserId) return ApiResponse.Forbidden("Bạn không có quyền xóa bản nháp.");
        if (bank.Status == ContentApprovalStatus.PendingReview)
            return ApiResponse.Conflict("Bản nháp đang chờ admin duyệt.");
        bank.IsDeleted = true;
        await unitOfWork.SaveChangesAsync(ct);
        return ApiResponse.Success();
    }

    internal static ExamBlueprintValidationResponse ValidateLoadedExam(MockTest test, HashSet<string> allowedLevels)
    {
        var res = new ExamBlueprintValidationResponse();
        var levelCode = test.CertificateLevel?.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!allowedLevels.Contains(levelCode))
            res.Issues.Add(new("certificateLevelCode", null, "Error", "LEVEL_UNSUPPORTED", $"Cấp độ '{levelCode}' không hợp lệ (N5, N4, N3, N2)."));

        if (test.TimeLimitMinutes <= 0)
            res.Issues.Add(new("timeLimitMinutes", null, "Error", "DURATION_INVALID", "Thời gian làm bài phải lớn hơn 0."));

        var sections = (test.Sections ?? []).Where(s => !s.IsDeleted).OrderBy(s => s.SortOrder).ToList();
        if (sections.Count == 0)
            res.Issues.Add(new("sections", null, "Error", "NO_SECTIONS", "Đề chưa có phần thi nào."));

        var coveredSkills = new HashSet<JlptStudySkill>();
        var coveredLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sec in sections)
        {
            var skillName = CanonicalQuestionValidator.NormalizeSkillName(sec.LanguageSkill?.Name);
            coveredLabels.Add(skillName);
            if (JlptSkillAssessmentPolicy.Classify(skillName) is { } studySkill)
                coveredSkills.Add(studySkill);

            var qs = (sec.Questions ?? []).Where(q => !q.IsDeleted).OrderBy(q => q.SortOrder).ToList();
            if (qs.Count == 0)
            {
                res.Issues.Add(new("sections", null, "Error", "EMPTY_SECTION", $"Phần '{sec.Title}' chưa có câu hỏi nào."));
                continue;
            }

            foreach (var q in qs)
            {
                res.TotalQuestions++;
                var qDto = MapMockQuestionToCanonical(test, sec, q, includeTranscript: true);
                var qVal = CanonicalQuestionValidator.ValidateQuestion(qDto, forSubmitOrPublish: true, allowedLevels, res.TotalQuestions);
                res.Issues.AddRange(qVal.Errors);
                res.Issues.AddRange(qVal.Warnings);
                if (qVal.IncompleteMedia) res.MissingAudioCount++;
            }
        }

        if (test.ExamKind == ExamKind.FullMockTest)
        {
            // Đề thi thử JLPT chuẩn cần phủ đầy đủ Từ vựng/Chữ viết, Ngữ pháp, Đọc hiểu và Nghe hiểu
            foreach (var required in JlptSkillAssessmentPolicy.RequiredJlptExamSkills)
            {
                if (!coveredSkills.Contains(required))
                {
                    res.Issues.Add(new("blueprint", null, "Error", "BLUEPRINT_MISSING_SKILL",
                        $"Đề thi thử JLPT {levelCode} thiếu phần kỹ năng bắt buộc: {JlptSkillAssessmentPolicy.Label(required)}."));
                }
            }
        }
        else if (test.ExamKind == ExamKindCompatibility.LegacyMixedPractice && coveredLabels.Count < 2)
        {
            res.Issues.Add(new("blueprint", null, "Warning", "MIXED_SINGLE_SKILL",
                "Bộ đề Luyện tập hỗn hợp nên kết hợp từ 2 kỹ năng trở lên (nếu 1 kỹ năng hãy đặt loại PracticeSet)."));
        }

        res.CoveredSkills = coveredLabels.ToList();
        res.IsValid = res.Issues.All(i => i.Severity != "Error");
        res.CanPublish = res.IsValid && res.MissingAudioCount == 0 && res.TotalQuestions > 0;
        return res;
    }

    internal static CanonicalQuestionDto MapMockQuestionToCanonical(
        MockTest test, MockTestSection sec, MockQuestion q, bool includeTranscript)
    {
        var skillName = CanonicalQuestionValidator.NormalizeSkillName(sec.LanguageSkill?.Name);
        var meta = !string.IsNullOrWhiteSpace(q.SkillMetadataJson)
            ? TryDeserialize<CanonicalSkillMetadataDto>(q.SkillMetadataJson)
            : new CanonicalSkillMetadataDto();
        meta ??= new CanonicalSkillMetadataDto();

        if (SentenceOrdering.IsType(q.QuestionType) &&
            SentenceOrdering.TryRead(q.InteractionDataJson, q.AnswerKeyJson, out var tokens, out var answer))
        {
            meta.OrderingTokens = tokens.ToList();
            meta.OrderingAnswer = answer.ToList();
        }
        else if (q.QuestionType.Equals(CanonicalQuestionTypes.FillBlank, StringComparison.OrdinalIgnoreCase) &&
                 !string.IsNullOrWhiteSpace(q.AnswerKeyJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(q.AnswerKeyJson);
                if (doc.RootElement.TryGetProperty("acceptedAnswers", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    meta.AcceptedAnswers = arr.EnumerateArray().Select(e => e.GetString() ?? "").Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            }
            catch (JsonException) { }
        }

        var playback = TryDeserialize<ListeningPlaybackPolicyDto>(q.PlaybackPolicyJson)
            ?? TryDeserialize<ListeningPlaybackPolicyDto>(q.Passage?.PlaybackPolicyJson);

        return new CanonicalQuestionDto
        {
            Id = q.Id,
            MockTestSectionId = sec.Id,
            Version = q.QuestionVersion,
            CertificateLevelId = test.CertificateLevelId,
            CertificateLevelCode = test.CertificateLevel?.Code ?? string.Empty,
            LanguageSkillId = sec.LanguageSkillId,
            SkillName = skillName,
            PassageId = q.PassageId,
            PassageCode = q.Passage?.PassageCode,
            Passage = q.Passage is null ? null : QuestionBankService.MapPassageToDto(q.Passage, includeTranscript),
            QuestionGroupTitle = q.QuestionGroupTitle,
            TemplateKind = string.IsNullOrWhiteSpace(q.TemplateKind)
                ? CanonicalQuestionValidator.InferDefaultTemplateKind(skillName, q.QuestionType)
                : q.TemplateKind,
            QuestionType = q.QuestionType,
            QuestionText = q.QuestionText,
            SkillMetadata = meta,
            AudioUrl = q.AudioUrl ?? q.Passage?.AudioUrl,
            AudioTranscript = includeTranscript ? (q.AudioTranscript ?? q.Passage?.AudioTranscript) : null,
            PlaybackPolicy = playback,
            ImageUrl = q.ImageUrl ?? q.Passage?.ImageUrl,
            Explanation = q.Explanation,
            SourceReference = q.Passage?.SourceReference ?? test.SourceReference,
            Options = (q.Options ?? [])
                .Where(o => !o.IsDeleted)
                .OrderBy(o => o.SortOrder).ThenBy(o => o.Id)
                .Select(o => new CanonicalOptionDto
                {
                    SortOrder = o.SortOrder,
                    OptionText = o.OptionText,
                    ImageUrl = o.ImageUrl,
                    Explanation = o.Explanation,
                    IsCorrect = o.IsCorrect,
                })
                .ToList(),
        };
    }

    internal static MockQuestion BuildLinkedMockQuestion(CanonicalQuestionDto dto, int sortOrder) => new()
    {
        QuestionVersion = dto.Version,
        PassageId = dto.PassageId,
        TemplateKind = dto.TemplateKind,
        QuestionGroupTitle = dto.QuestionGroupTitle,
        PlaybackPolicyJson = dto.PlaybackPolicy is null ? null : JsonSerializer.Serialize(dto.PlaybackPolicy, JsonOpts),
        SkillMetadataJson = dto.SkillMetadata is null ? null : JsonSerializer.Serialize(dto.SkillMetadata, JsonOpts),
        QuestionText = dto.QuestionText.Trim(),
        QuestionType = dto.QuestionType.Trim(),
        InteractionDataJson = QuestionBankService.BuildInteractionDataJson(dto),
        AnswerKeyJson = QuestionBankService.BuildAnswerKeyJson(dto),
        AudioUrl = dto.AudioUrl,
        AudioTranscript = dto.AudioTranscript,
        ImageUrl = dto.ImageUrl,
        Explanation = dto.Explanation,
        SortOrder = sortOrder,
        Options = dto.Options.Select((o, idx) => new MockQuestionOption
        {
            SortOrder = o.SortOrder > 0 ? o.SortOrder : idx + 1,
            OptionText = o.OptionText.Trim(),
            ImageUrl = o.ImageUrl?.Trim(),
            IsCorrect = o.IsCorrect,
        }).ToList(),
    };

    private static ExamBuilderDto MapSummaryDto(
        MockTest t, Dictionary<int, LanguageSkill> skills, Dictionary<int, CertificateSection> certSections) => new()
        {
            Id = t.Id,
            ExamKind = t.ExamKind,
            PublishStatus = ContentStatus.Published,
            Version = t.Version,
            ParentExamId = t.ParentExamId,
            IsArchivedVersion = t.IsArchivedVersion,
            Title = t.Title,
            Description = t.Description,
            CertificateLevelId = t.CertificateLevelId,
            CertificateLevelCode = t.CertificateLevel?.Code,
            TimeLimitMinutes = t.TimeLimitMinutes,
            FocusSkillId = t.FocusSkillId,
            IncludedSkills = TryDeserialize<List<string>>(t.IncludedSkillsJson) ?? [],
            Tags = TryDeserialize<List<string>>(t.TagsJson) ?? [],
            SourceType = t.SourceType ?? "Manual",
            SourceReference = t.SourceReference,
            BlueprintPolicy = TryDeserialize<ExamBlueprintPolicyDto>(t.BlueprintPolicyJson),
            AiProvenance = TryDeserialize<AiProvenanceDto>(t.AiProvenanceJson),
            PublishedAt = t.CreatedDate,
            Sections = (t.Sections ?? []).OrderBy(s => s.SortOrder).Select(s => new ExamSectionBuilderDto
            {
                Id = s.Id,
                SortOrder = s.SortOrder,
                Title = s.Title,
                LanguageSkillId = s.LanguageSkillId,
                SkillName = skills.TryGetValue(s.LanguageSkillId, out var sk) ? sk.Name : null,
                CertificateSectionId = s.CertificateSectionId,
                CertificateSectionCode = certSections.TryGetValue(s.CertificateSectionId, out var cs) ? cs.Code : null,
                DurationMinutes = s.DurationMinutes,
                Instructions = s.Instructions,
                Questions = (s.Questions ?? []).OrderBy(q => q.SortOrder).Select(q => new ExamQuestionSlotDto
                {
                    MockQuestionId = q.Id,
                    QuestionBankItemId = null,
                    SortOrder = q.SortOrder,
                }).ToList(),
            }).ToList(),
        };

    private static ExamBuilderDto MapFullDto(MockTest t, bool includeProtectedTranscript) => new()
    {
        Id = t.Id,
        ExamKind = t.ExamKind,
        PublishStatus = ContentStatus.Published,
        Version = t.Version,
        ParentExamId = t.ParentExamId,
        IsArchivedVersion = t.IsArchivedVersion,
        Title = t.Title,
        Description = t.Description,
        CertificateLevelId = t.CertificateLevelId,
        CertificateLevelCode = t.CertificateLevel?.Code,
        TimeLimitMinutes = t.TimeLimitMinutes,
        FocusSkillId = t.FocusSkillId,
        IncludedSkills = TryDeserialize<List<string>>(t.IncludedSkillsJson) ?? [],
        Tags = TryDeserialize<List<string>>(t.TagsJson) ?? [],
        SourceType = t.SourceType ?? "Manual",
        SourceReference = t.SourceReference,
        BlueprintPolicy = TryDeserialize<ExamBlueprintPolicyDto>(t.BlueprintPolicyJson),
        AiProvenance = TryDeserialize<AiProvenanceDto>(t.AiProvenanceJson),
        PublishedAt = t.CreatedDate,
        Sections = (t.Sections ?? []).Where(s => !s.IsDeleted).OrderBy(s => s.SortOrder).Select(s => new ExamSectionBuilderDto
        {
            Id = s.Id,
            SortOrder = s.SortOrder,
            Title = s.Title,
            LanguageSkillId = s.LanguageSkillId,
            SkillName = s.LanguageSkill?.Name,
            CertificateSectionId = s.CertificateSectionId,
            CertificateSectionCode = s.CertificateSection?.Code,
            DurationMinutes = s.DurationMinutes,
            Instructions = s.Instructions,
            Questions = (s.Questions ?? []).Where(q => !q.IsDeleted).OrderBy(q => q.SortOrder).ThenBy(q => q.Id).Select(q => new ExamQuestionSlotDto
            {
                MockQuestionId = q.Id,
                QuestionBankItemId = null,
                SortOrder = q.SortOrder,
                InlineQuestion = MapMockQuestionToCanonical(t, s, q, includeProtectedTranscript),
            }).ToList(),
        }).ToList(),
    };

    private static T? TryDeserialize<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
        catch (JsonException) { return default; }
    }
}
