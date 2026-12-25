using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;
using RikiPath.Domain;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

public sealed class CertificateGradingRubricService(IUnitOfWork unitOfWork) : ICertificateGradingRubricService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        CertificateGradingRubric.ScopeMockTest,
        CertificateGradingRubric.ScopePracticeWriting,
        CertificateGradingRubric.ScopePracticeSpeaking,
    };

    private static readonly HashSet<string> AllowedSources = new(StringComparer.OrdinalIgnoreCase)
    {
        CertificateGradingCriterion.SourceObjective,
        CertificateGradingCriterion.SourceText,
        CertificateGradingCriterion.SourceTranscript,
        CertificateGradingCriterion.SourceAudio,
    };

    public async Task<ApiResponse<CertificateGradingRubricWorkspaceResponse>> GetWorkspaceAsync(
        CancellationToken cancellationToken = default)
    {
        var rubrics = await unitOfWork.CertificateGradingRubrics.Query()
            .AsNoTracking()
            .Where(r => !r.IsDeleted)
            .Include(r => r.CertificateType)
            .Include(r => r.CertificateLevel)
            .Include(r => r.LanguageSkill)
            .Include(r => r.Criteria!.Where(c => !c.IsDeleted))
                .ThenInclude(c => c.CertificateSection)
            .OrderBy(r => r.CertificateType.SortOrder)
            .ThenBy(r => r.SortOrder)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var certTypes = await unitOfWork.CertificateTypes.Query()
            .AsNoTracking()
            .Where(c => !c.IsDeleted && c.IsActive)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Id)
            .Select(c => new RubricCertificateTypeOption
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
            })
            .ToListAsync(cancellationToken);

        var certLevels = await unitOfWork.CertificateLevels.Query()
            .AsNoTracking()
            .Where(l => !l.IsDeleted && !l.CertificateType.IsDeleted && l.CertificateType.IsActive)
            .OrderBy(l => l.CertificateType.SortOrder)
            .ThenBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .Select(l => new RubricCertificateLevelOption
            {
                Id = l.Id,
                CertificateTypeId = l.CertificateTypeId,
                CertificateTypeName = l.CertificateType.Name,
                Code = l.Code,
                Description = l.Description,
            })
            .ToListAsync(cancellationToken);

        var certSections = await unitOfWork.CertificateSections.Query()
            .AsNoTracking()
            .Where(s => !s.IsDeleted && !s.CertificateLevel.IsDeleted)
            .OrderBy(s => s.CertificateLevelId)
            .ThenBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .Select(s => new RubricCertificateSectionOption
            {
                Id = s.Id,
                CertificateLevelId = s.CertificateLevelId,
                Code = s.Code,
                Name = s.Name,
                MaxScore = s.MaxScore,
                PassingScore = s.PassingScore,
            })
            .ToListAsync(cancellationToken);

        var skills = await unitOfWork.LanguageSkills.Query()
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .OrderBy(s => s.Id)
            .Select(s => new RubricLanguageSkillOption
            {
                Id = s.Id,
                Name = s.Name,
                Code = s.Code,
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<CertificateGradingRubricWorkspaceResponse>.Success(
            new CertificateGradingRubricWorkspaceResponse
            {
                Rubrics = rubrics.Select(MapRubric).ToList(),
                CertificateTypes = certTypes,
                CertificateLevels = certLevels,
                CertificateSections = certSections,
                LanguageSkills = skills,
            });
    }

    public async Task<ApiResponse<CertificateGradingRubricResponse>> CreateAsync(
        SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationError = await ValidateRequestAsync(request, cancellationToken);
        if (validationError is not null)
            return ApiResponse<CertificateGradingRubricResponse>.Fail(validationError, HttpStatusCode.BadRequest);

        var scope = NormalizeScope(request.EvaluationScope);
        var rubric = new CertificateGradingRubric
        {
            CertificateTypeId = request.CertificateTypeId,
            CertificateLevelId = request.CertificateLevelId,
            LanguageSkillId = request.LanguageSkillId,
            EvaluationScope = scope,
            Name = request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            ReferenceStandard = string.IsNullOrWhiteSpace(request.ReferenceStandard) ? null : request.ReferenceStandard.Trim(),
            MaxTotalScore = request.MaxTotalScore,
            PassingScore = request.PassingScore,
            SystemPromptOverride = string.IsNullOrWhiteSpace(request.SystemPromptOverride) ? null : request.SystemPromptOverride.Trim(),
            ScoringBandsJson = SerializeBands(request.ScoringBands),
            IsActive = request.IsActive,
            SortOrder = Math.Max(1, request.SortOrder),
            CreatedDate = DateTime.UtcNow,
            Criteria = request.Criteria
                .Select((c, idx) => new CertificateGradingCriterion
                {
                    CertificateSectionId = c.CertificateSectionId,
                    Code = c.Code.Trim().ToUpperInvariant(),
                    Name = c.Name.Trim(),
                    Description = string.IsNullOrWhiteSpace(c.Description) ? null : c.Description.Trim(),
                    MaxScore = c.MaxScore,
                    PassingScore = c.PassingScore,
                    WeightPercent = c.WeightPercent,
                    EvaluationSource = NormalizeSource(c.EvaluationSource, scope),
                    IsRequired = c.IsRequired,
                    SortOrder = c.SortOrder > 0 ? c.SortOrder : idx + 1,
                    CreatedDate = DateTime.UtcNow,
                })
                .ToList(),
        };

        await unitOfWork.CertificateGradingRubrics.AddAsync(rubric, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var loaded = await LoadRubricByIdAsync(rubric.Id, cancellationToken);
        return ApiResponse<CertificateGradingRubricResponse>.Success(MapRubric(loaded!));
    }

    public async Task<ApiResponse<CertificateGradingRubricResponse>> UpdateAsync(
        int id,
        SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken = default)
    {
        var rubric = await unitOfWork.CertificateGradingRubrics.Query()
            .Include(r => r.Criteria)
            .FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted, cancellationToken);
        if (rubric is null)
            return ApiResponse<CertificateGradingRubricResponse>.NotFound("Không tìm thấy bộ tiêu chí chấm điểm.");

        var validationError = await ValidateRequestAsync(request, cancellationToken);
        if (validationError is not null)
            return ApiResponse<CertificateGradingRubricResponse>.Fail(validationError, HttpStatusCode.BadRequest);

        var scope = NormalizeScope(request.EvaluationScope);
        var now = DateTime.UtcNow;

        rubric.CertificateTypeId = request.CertificateTypeId;
        rubric.CertificateLevelId = request.CertificateLevelId;
        rubric.LanguageSkillId = request.LanguageSkillId;
        rubric.EvaluationScope = scope;
        rubric.Name = request.Name.Trim();
        rubric.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        rubric.ReferenceStandard = string.IsNullOrWhiteSpace(request.ReferenceStandard) ? null : request.ReferenceStandard.Trim();
        rubric.MaxTotalScore = request.MaxTotalScore;
        rubric.PassingScore = request.PassingScore;
        rubric.SystemPromptOverride = string.IsNullOrWhiteSpace(request.SystemPromptOverride) ? null : request.SystemPromptOverride.Trim();
        rubric.ScoringBandsJson = SerializeBands(request.ScoringBands);
        rubric.IsActive = request.IsActive;
        rubric.SortOrder = Math.Max(1, request.SortOrder);
        rubric.ModifiedDate = now;

        var existingCriteria = (rubric.Criteria ?? []).Where(c => !c.IsDeleted).ToList();
        var incomingIds = request.Criteria.Where(c => c.Id is > 0).Select(c => c.Id!.Value).ToHashSet();

        foreach (var stale in existingCriteria.Where(c => !incomingIds.Contains(c.Id)))
        {
            stale.IsDeleted = true;
            stale.ModifiedDate = now;
        }

        for (var i = 0; i < request.Criteria.Count; i++)
        {
            var item = request.Criteria[i];
            var normalizedCode = item.Code.Trim().ToUpperInvariant();
            var normalizedSource = NormalizeSource(item.EvaluationSource, scope);
            var existing = item.Id is > 0 ? existingCriteria.FirstOrDefault(c => c.Id == item.Id.Value) : null;

            if (existing is not null)
            {
                existing.CertificateSectionId = item.CertificateSectionId;
                existing.Code = normalizedCode;
                existing.Name = item.Name.Trim();
                existing.Description = string.IsNullOrWhiteSpace(item.Description) ? null : item.Description.Trim();
                existing.MaxScore = item.MaxScore;
                existing.PassingScore = item.PassingScore;
                existing.WeightPercent = item.WeightPercent;
                existing.EvaluationSource = normalizedSource;
                existing.IsRequired = item.IsRequired;
                existing.SortOrder = item.SortOrder > 0 ? item.SortOrder : i + 1;
                existing.ModifiedDate = now;
            }
            else
            {
                rubric.Criteria ??= [];
                rubric.Criteria.Add(new CertificateGradingCriterion
                {
                    RubricId = rubric.Id,
                    CertificateSectionId = item.CertificateSectionId,
                    Code = normalizedCode,
                    Name = item.Name.Trim(),
                    Description = string.IsNullOrWhiteSpace(item.Description) ? null : item.Description.Trim(),
                    MaxScore = item.MaxScore,
                    PassingScore = item.PassingScore,
                    WeightPercent = item.WeightPercent,
                    EvaluationSource = normalizedSource,
                    IsRequired = item.IsRequired,
                    SortOrder = item.SortOrder > 0 ? item.SortOrder : i + 1,
                    CreatedDate = now,
                });
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        var loaded = await LoadRubricByIdAsync(rubric.Id, cancellationToken);
        return ApiResponse<CertificateGradingRubricResponse>.Success(MapRubric(loaded!));
    }

    public async Task<ApiResponse<bool>> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var rubric = await unitOfWork.CertificateGradingRubrics.Query()
            .FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted, cancellationToken);
        if (rubric is null)
            return ApiResponse<bool>.NotFound("Không tìm thấy bộ tiêu chí chấm điểm.");

        rubric.IsDeleted = true;
        rubric.IsActive = false;
        rubric.ModifiedDate = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<bool>.Success(true);
    }

    public async Task<CertificateGradingRubric?> ResolveEffectiveRubricAsync(
        string evaluationScope,
        int? certificateLevelId = null,
        int? certificateTypeId = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedScope = NormalizeScope(evaluationScope);
        var resolvedTypeId = certificateTypeId;

        if (!resolvedTypeId.HasValue && certificateLevelId is > 0)
        {
            resolvedTypeId = await unitOfWork.CertificateLevels.Query()
                .AsNoTracking()
                .Where(l => l.Id == certificateLevelId.Value && !l.IsDeleted)
                .Select(l => (int?)l.CertificateTypeId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var candidates = await unitOfWork.CertificateGradingRubrics.Query()
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.IsActive && r.EvaluationScope == normalizedScope)
            .Include(r => r.CertificateType)
            .Include(r => r.CertificateLevel)
            .Include(r => r.Criteria!.Where(c => !c.IsDeleted))
                .ThenInclude(c => c.CertificateSection)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
            return null;

        // 1. Khớp chính xác cấp độ chứng chỉ
        if (certificateLevelId is > 0)
        {
            var levelMatch = candidates.FirstOrDefault(r => r.CertificateLevelId == certificateLevelId.Value);
            if (levelMatch is not null) return levelMatch;
        }

        // 2. Khớp mặc định của cùng loại chứng chỉ (CertificateLevelId == null)
        if (resolvedTypeId is > 0)
        {
            var certDefault = candidates.FirstOrDefault(r =>
                r.CertificateTypeId == resolvedTypeId.Value && !r.CertificateLevelId.HasValue);
            if (certDefault is not null) return certDefault;

            var anyCertMatch = candidates.FirstOrDefault(r => r.CertificateTypeId == resolvedTypeId.Value);
            if (anyCertMatch is not null) return anyCertMatch;
        }

        // 3. Cho PracticeSpeaking / PracticeWriting khi học viên luyện tự do (chưa chọn chứng chỉ cụ thể):
        //    Ưu tiên bộ rubric mặc định đang active (JSST cho Speaking, Kanken cho Writing).
        if (normalizedScope == CertificateGradingRubric.ScopePracticeSpeaking)
        {
            return candidates.FirstOrDefault(r =>
                       string.Equals(r.CertificateType?.Name, "JSST", StringComparison.OrdinalIgnoreCase))
                   ?? candidates.FirstOrDefault();
        }

        if (normalizedScope == CertificateGradingRubric.ScopePracticeWriting)
        {
            return candidates.FirstOrDefault(r =>
                       string.Equals(r.CertificateType?.Name, "Kanken", StringComparison.OrdinalIgnoreCase))
                   ?? candidates.FirstOrDefault();
        }

        return null;
    }

    public AiPromptTemplatesSettings ApplyRubricToPrompts(
        AiPromptTemplatesSettings basePrompts,
        CertificateGradingRubric? rubric)
    {
        if (rubric is null || rubric.Criteria is not { Count: > 0 })
            return basePrompts;

        var cloned = new AiPromptTemplatesSettings
        {
            LearningPathSystemPrompt = basePrompts.LearningPathSystemPrompt,
            EssayGradingSystemPrompt = basePrompts.EssayGradingSystemPrompt,
            SpeakingTranscriptSystemPrompt = basePrompts.SpeakingTranscriptSystemPrompt,
            SpeakingAudioSystemPrompt = basePrompts.SpeakingAudioSystemPrompt,
            HomeworkGradingSystemPrompt = basePrompts.HomeworkGradingSystemPrompt,
            MockTestExplanationSystemPrompt = basePrompts.MockTestExplanationSystemPrompt,
            ContentReviewSystemPrompt = basePrompts.ContentReviewSystemPrompt,
            OcrHandwritingSystemPrompt = basePrompts.OcrHandwritingSystemPrompt,
            HomeworkLevelRubrics = new Dictionary<string, string>(basePrompts.HomeworkLevelRubrics, StringComparer.OrdinalIgnoreCase),
            WritingReferenceStandard = basePrompts.WritingReferenceStandard,
            EssayScoringCriteria = [.. basePrompts.EssayScoringCriteria],
            WritingScoringBands = [.. basePrompts.WritingScoringBands],
            SpeakingReferenceStandard = basePrompts.SpeakingReferenceStandard,
            SpeakingScoringCriteria = [.. basePrompts.SpeakingScoringCriteria],
            SpeakingScoringBands = [.. basePrompts.SpeakingScoringBands],
        };

        var activeCriteria = rubric.Criteria
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Id)
            .ToList();
        var bands = ParseBands(rubric.ScoringBandsJson);
        var standard = !string.IsNullOrWhiteSpace(rubric.ReferenceStandard)
            ? rubric.ReferenceStandard.Trim()
            : rubric.Name.Trim();

        if (string.Equals(rubric.EvaluationScope, CertificateGradingRubric.ScopePracticeWriting, StringComparison.OrdinalIgnoreCase))
        {
            cloned.WritingReferenceStandard = standard;
            cloned.EssayScoringCriteria = activeCriteria.Select(c => new EssayCriterionConfig
            {
                Name = c.Name.Trim(),
                Description = c.Description?.Trim() ?? string.Empty,
                MaxScore = c.MaxScore > 0 ? c.MaxScore : 10d,
                WeightPercent = c.WeightPercent > 0 ? c.WeightPercent : 25,
            }).ToList();

            if (bands.Count > 0)
                cloned.WritingScoringBands = bands;

            if (!string.IsNullOrWhiteSpace(rubric.SystemPromptOverride))
                cloned.EssayGradingSystemPrompt = rubric.SystemPromptOverride.Trim();
        }
        else if (string.Equals(rubric.EvaluationScope, CertificateGradingRubric.ScopePracticeSpeaking, StringComparison.OrdinalIgnoreCase))
        {
            cloned.SpeakingReferenceStandard = standard;
            cloned.SpeakingScoringCriteria = activeCriteria.Select(c => new SpeakingCriterionConfig
            {
                Name = c.Name.Trim(),
                Description = c.Description?.Trim() ?? string.Empty,
                MaxScore = c.MaxScore > 0 ? c.MaxScore : 10d,
                WeightPercent = c.WeightPercent > 0 ? c.WeightPercent : 20,
                EvaluationSource = string.Equals(c.EvaluationSource, CertificateGradingCriterion.SourceAudio, StringComparison.OrdinalIgnoreCase)
                    ? SpeakingCriterionConfig.SourceAudio
                    : SpeakingCriterionConfig.SourceTranscript,
            }).ToList();

            if (bands.Count > 0)
                cloned.SpeakingScoringBands = bands;

            if (!string.IsNullOrWhiteSpace(rubric.SystemPromptOverride))
                cloned.SpeakingTranscriptSystemPrompt = rubric.SystemPromptOverride.Trim();
        }

        return cloned;
    }

    public static List<GradingBandConfig> ParseBands(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<GradingBandConfig>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task<string?> ValidateRequestAsync(
        SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null) return "Dữ liệu bộ tiêu chí không hợp lệ.";
        if (string.IsNullOrWhiteSpace(request.Name)) return "Vui lòng nhập tên bộ tiêu chí chấm điểm.";
        if (!AllowedScopes.Contains(request.EvaluationScope?.Trim() ?? string.Empty))
            return "Phạm vi chấm phải là MockTest, PracticeWriting hoặc PracticeSpeaking.";
        if (request.MaxTotalScore <= 0 || request.MaxTotalScore > 10000)
            return "Tổng điểm tối đa phải lớn hơn 0 và không vượt quá 10000.";
        if (request.PassingScore.HasValue && (request.PassingScore.Value < 0 || request.PassingScore.Value > request.MaxTotalScore))
            return "Điểm đạt tổng phải nằm trong khoảng 0 đến tổng điểm tối đa.";
        if (request.Criteria is not { Count: > 0 })
            return "Bộ tiêu chí phải có ít nhất 1 tiêu chí chấm điểm.";

        var certExists = await unitOfWork.CertificateTypes.Query()
            .AsNoTracking()
            .AnyAsync(c => c.Id == request.CertificateTypeId && !c.IsDeleted, cancellationToken);
        if (!certExists) return "Chứng chỉ được chọn không tồn tại.";

        if (request.CertificateLevelId is > 0)
        {
            var levelValid = await unitOfWork.CertificateLevels.Query()
                .AsNoTracking()
                .AnyAsync(l => l.Id == request.CertificateLevelId.Value
                    && l.CertificateTypeId == request.CertificateTypeId
                    && !l.IsDeleted, cancellationToken);
            if (!levelValid) return "Cấp độ được chọn không thuộc chứng chỉ tương ứng.";
        }

        var scope = NormalizeScope(request.EvaluationScope);
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var totalWeight = 0;

        foreach (var c in request.Criteria)
        {
            if (string.IsNullOrWhiteSpace(c.Code) || string.IsNullOrWhiteSpace(c.Name))
                return "Mỗi tiêu chí phải có đầy đủ Mã tiêu chí và Tên tiêu chí.";
            if (!seenCodes.Add(c.Code.Trim()))
                return $"Mã tiêu chí '{c.Code.Trim()}' bị trùng trong cùng bộ tiêu chí.";
            if (c.MaxScore <= 0 || c.MaxScore > 10000)
                return $"Điểm tối đa của tiêu chí '{c.Name.Trim()}' phải lớn hơn 0.";
            if (c.PassingScore.HasValue && (c.PassingScore.Value < 0 || c.PassingScore.Value > c.MaxScore))
                return $"Điểm liệt của tiêu chí '{c.Name.Trim()}' không được vượt quá điểm tối đa.";
            if (!string.IsNullOrWhiteSpace(c.EvaluationSource) && !AllowedSources.Contains(c.EvaluationSource.Trim()))
                return $"Nguồn đánh giá của tiêu chí '{c.Name.Trim()}' không hợp lệ.";
            totalWeight += Math.Max(0, c.WeightPercent);
        }

        if (scope is CertificateGradingRubric.ScopePracticeWriting or CertificateGradingRubric.ScopePracticeSpeaking
            && totalWeight != 100)
        {
            return $"Tổng trọng số (%) của các tiêu chí AI chấm {scope} phải bằng đúng 100% (hiện tại: {totalWeight}%).";
        }

        return null;
    }

    private async Task<CertificateGradingRubric?> LoadRubricByIdAsync(int id, CancellationToken cancellationToken) =>
        await unitOfWork.CertificateGradingRubrics.Query()
            .AsNoTracking()
            .Where(r => r.Id == id && !r.IsDeleted)
            .Include(r => r.CertificateType)
            .Include(r => r.CertificateLevel)
            .Include(r => r.LanguageSkill)
            .Include(r => r.Criteria!.Where(c => !c.IsDeleted))
                .ThenInclude(c => c.CertificateSection)
            .FirstOrDefaultAsync(cancellationToken);

    private static string NormalizeScope(string? scope)
    {
        if (string.Equals(scope?.Trim(), CertificateGradingRubric.ScopePracticeWriting, StringComparison.OrdinalIgnoreCase))
            return CertificateGradingRubric.ScopePracticeWriting;
        if (string.Equals(scope?.Trim(), CertificateGradingRubric.ScopePracticeSpeaking, StringComparison.OrdinalIgnoreCase))
            return CertificateGradingRubric.ScopePracticeSpeaking;
        return CertificateGradingRubric.ScopeMockTest;
    }

    private static string NormalizeSource(string? source, string scope)
    {
        if (string.Equals(source?.Trim(), CertificateGradingCriterion.SourceAudio, StringComparison.OrdinalIgnoreCase))
            return CertificateGradingCriterion.SourceAudio;
        if (string.Equals(source?.Trim(), CertificateGradingCriterion.SourceTranscript, StringComparison.OrdinalIgnoreCase))
            return CertificateGradingCriterion.SourceTranscript;
        if (string.Equals(source?.Trim(), CertificateGradingCriterion.SourceObjective, StringComparison.OrdinalIgnoreCase))
            return CertificateGradingCriterion.SourceObjective;
        if (string.Equals(source?.Trim(), CertificateGradingCriterion.SourceText, StringComparison.OrdinalIgnoreCase))
            return CertificateGradingCriterion.SourceText;

        return scope switch
        {
            CertificateGradingRubric.ScopePracticeSpeaking => CertificateGradingCriterion.SourceTranscript,
            CertificateGradingRubric.ScopePracticeWriting => CertificateGradingCriterion.SourceText,
            _ => CertificateGradingCriterion.SourceObjective,
        };
    }

    private static string? SerializeBands(List<GradingBandConfig>? bands)
    {
        if (bands is not { Count: > 0 }) return null;
        var clean = bands
            .Where(b => b is not null && !string.IsNullOrWhiteSpace(b.Code) && !string.IsNullOrWhiteSpace(b.Label))
            .OrderBy(b => b.MinScore)
            .Select(b => new GradingBandConfig
            {
                Code = b.Code.Trim(),
                Label = b.Label.Trim(),
                MinScore = b.MinScore,
                MaxScore = b.MaxScore,
                Descriptor = b.Descriptor?.Trim() ?? string.Empty,
            })
            .ToList();
        return clean.Count > 0 ? JsonSerializer.Serialize(clean, JsonOptions) : null;
    }

    private static CertificateGradingRubricResponse MapRubric(CertificateGradingRubric r)
    {
        var criteria = (r.Criteria ?? [])
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Id)
            .Select(c => new CertificateGradingCriterionResponse
            {
                Id = c.Id,
                RubricId = c.RubricId,
                CertificateSectionId = c.CertificateSectionId,
                CertificateSectionCode = c.CertificateSection?.Code,
                CertificateSectionName = c.CertificateSection?.Name,
                Code = c.Code,
                Name = c.Name,
                Description = c.Description,
                MaxScore = c.MaxScore,
                PassingScore = c.PassingScore,
                WeightPercent = c.WeightPercent,
                EvaluationSource = c.EvaluationSource,
                IsRequired = c.IsRequired,
                SortOrder = c.SortOrder,
            })
            .ToList();

        return new CertificateGradingRubricResponse
        {
            Id = r.Id,
            CertificateTypeId = r.CertificateTypeId,
            CertificateTypeName = r.CertificateType?.Name ?? string.Empty,
            CertificateLevelId = r.CertificateLevelId,
            CertificateLevelCode = r.CertificateLevel?.Code,
            LanguageSkillId = r.LanguageSkillId,
            LanguageSkillName = r.LanguageSkill?.Name,
            EvaluationScope = r.EvaluationScope,
            Name = r.Name,
            Description = r.Description,
            ReferenceStandard = r.ReferenceStandard,
            MaxTotalScore = r.MaxTotalScore,
            PassingScore = r.PassingScore,
            SystemPromptOverride = r.SystemPromptOverride,
            ScoringBands = ParseBands(r.ScoringBandsJson),
            IsActive = r.IsActive,
            SortOrder = r.SortOrder,
            TotalWeightPercent = criteria.Sum(c => c.WeightPercent),
            Criteria = criteria,
        };
    }
}
