using RikiPath.Domain;

namespace RikiPath.Application.IServices;

public interface ILearningPathCriteriaProvider
{
    LearningPathCriteriaSet? GetFor(string startingLevelCode, string goalLevelCode);
}
