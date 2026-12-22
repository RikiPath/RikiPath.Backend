using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;
using RikiPath.Application.Responses.PlacementTests;

namespace RikiPath.Application.IServices
{
    public interface IPlacementAssessmentConfigService
    {
        Task<ApiResponse<PlacementAssessmentWorkspaceResponse>> GetWorkspaceAsync(CancellationToken cancellationToken = default);
        Task<ApiResponse<PlacementAssessmentConfigResponse>> GetByIdAsync(int id, CancellationToken cancellationToken = default);
        Task<ApiResponse<PlacementAssessmentConfigResponse>> CreateAsync(SavePlacementAssessmentConfigRequest request, int adminId, CancellationToken cancellationToken = default);
        Task<ApiResponse<PlacementAssessmentConfigResponse>> UpdateAsync(int id, SavePlacementAssessmentConfigRequest request, int adminId, CancellationToken cancellationToken = default);
        Task<ApiResponse<object>> DeleteAsync(int id, int adminId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves the effective active placement config for a JLPT level (level override if active, else global default,
        /// else built-in fallback). Used by Placement and CourseFinal assessment generation and chart presentation.
        /// </summary>
        Task<EffectivePlacementAssessmentConfig> ResolveEffectiveConfigAsync(int? certificateLevelId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Builds the learner-facing chart configuration payload from an effective placement assessment config.
        /// </summary>
        PlacementResultChartConfigResponse BuildChartConfigResponse(EffectivePlacementAssessmentConfig config);
    }

    public sealed class EffectivePlacementAssessmentConfig
    {
        public int? ConfigId { get; init; }
        public int? CertificateLevelId { get; init; }
        public int TimeLimitMinutes { get; init; } = 30;
        public int MinSkillsForRadarChart { get; init; } = 3;
        public IReadOnlyList<EffectivePlacementSkillRule> Skills { get; init; } = [];
    }

    public sealed class EffectivePlacementSkillRule
    {
        public int LanguageSkillId { get; init; }
        public string LanguageSkillName { get; init; } = string.Empty;
        public string? LanguageSkillCode { get; init; }
        public string NormalizedSkillCode { get; init; } = string.Empty;
        public string DisplayLabel { get; init; } = string.Empty;
        public bool IsPassageBased { get; init; }
        public bool IncludeInAssessment { get; init; }
        public int QuestionCount { get; init; }
        public int? PassageCount { get; init; }
        public int? QuestionsPerPassage { get; init; }
        public bool IsOptional { get; init; }
        public int MinimumQuestionsRequired { get; init; } = 3;
        public double MinimumScorePercent { get; init; } = 60d;
        public int AssessmentOrder { get; init; } = 1;
        public bool ShowOnResultChart { get; init; }
        public bool ShowAsZeroWhenMissing { get; init; }
        public int ChartDisplayOrder { get; init; } = 1;
    }
}
