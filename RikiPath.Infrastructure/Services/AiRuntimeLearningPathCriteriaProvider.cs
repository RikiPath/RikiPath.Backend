using RikiPath.Application.IServices;

namespace RikiPath.Infrastructure.Services;

public sealed class AiRuntimeLearningPathCriteriaProvider(AiRuntimeConfigurationCache cache) : ILearningPathCriteriaProvider
{
    public RikiPath.Domain.LearningPathCriteriaSet? GetFor(string startingLevelCode, string goalLevelCode)
        => cache.Current.LearningPathCriteria?.FirstOrDefault(criteria =>
            string.Equals(criteria.StartingLevelCode?.Trim(), startingLevelCode, StringComparison.OrdinalIgnoreCase)
            && string.Equals(criteria.GoalLevelCode?.Trim(), goalLevelCode, StringComparison.OrdinalIgnoreCase));
}
