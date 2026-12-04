using System.Collections.Concurrent;
using RikiPath.Application.Responses.LearningPaths;

namespace RikiPath.Application.Services
{
    /// <summary>
    /// Process-local, per-learner record of the AI learning-path generation the server is executing.
    /// Registered as a singleton. Only the request that owns the generation writes to it, so the
    /// status endpoint reports real stages and real batch counts, never a simulated progress.
    /// </summary>
    public sealed class LearningPathGenerationTracker
    {
        /// <summary>Finished results stay readable this long so a reloaded page can still recover them.</summary>
        private static readonly TimeSpan FinishedRetention = TimeSpan.FromMinutes(30);

        /// <summary>A running entry with no update for this long can no longer be trusted (owner vanished).</summary>
        private static readonly TimeSpan StaleRunning = TimeSpan.FromMinutes(15);

        private readonly ConcurrentDictionary<int, LearningPathGenerationStatusResponse> states = new();

        public Func<DateTime> UtcNowProvider { get; init; } = static () => DateTime.UtcNow;

        public LearningPathGenerationStatusResponse Get(int userId)
        {
            if (!states.TryGetValue(userId, out var current))
                return new LearningPathGenerationStatusResponse();

            var now = UtcNowProvider();
            var expired = current.State == LearningPathGenerationStates.Running
                ? now - (current.UpdatedAt ?? now) > StaleRunning
                : now - (current.FinishedAt ?? now) > FinishedRetention;
            if (!expired)
                return Clone(current);

            states.TryRemove(new KeyValuePair<int, LearningPathGenerationStatusResponse>(userId, current));
            return new LearningPathGenerationStatusResponse();
        }

        public void Start(int userId, string kind, bool continuesWhenClientLeaves)
        {
            var now = UtcNowProvider();
            states[userId] = new LearningPathGenerationStatusResponse
            {
                State = LearningPathGenerationStates.Running,
                Kind = kind,
                Stage = LearningPathGenerationStages.Preparing,
                ContinuesWhenClientLeaves = continuesWhenClientLeaves,
                StartedAt = now,
                UpdatedAt = now,
            };
        }

        /// <summary>Records the stage the server just entered. Ignored when no run is active for the learner.</summary>
        public void ReportStage(int userId, string stage, int? completedBatches = null, int? totalBatches = null,
            int? planDurationDays = null)
        {
            Update(userId, current =>
            {
                if (current.State != LearningPathGenerationStates.Running) return null;
                var next = Clone(current);
                next.Stage = stage;
                next.CompletedBatches = completedBatches ?? current.CompletedBatches;
                next.TotalBatches = totalBatches ?? current.TotalBatches;
                next.PlanDurationDays = planDurationDays ?? current.PlanDurationDays;
                next.UpdatedAt = UtcNowProvider();
                return next;
            });
        }

        public void Succeed(int userId, int? pathId)
        {
            Update(userId, current =>
            {
                var next = Clone(current);
                var now = UtcNowProvider();
                next.State = LearningPathGenerationStates.Succeeded;
                next.Stage = null;
                next.PathId = pathId;
                if (next.TotalBatches.HasValue) next.CompletedBatches = next.TotalBatches;
                next.UpdatedAt = now;
                next.FinishedAt = now;
                return next;
            });
        }

        public void Fail(int userId, string? errorCode, string? errorMessage, bool? creditsPreserved)
        {
            Update(userId, current =>
            {
                var next = Clone(current);
                var now = UtcNowProvider();
                next.State = LearningPathGenerationStates.Failed;
                next.Stage = null;
                next.ErrorCode = errorCode;
                next.ErrorMessage = errorMessage;
                next.CreditsPreserved = creditsPreserved;
                next.UpdatedAt = now;
                next.FinishedAt = now;
                return next;
            });
        }

        private void Update(int userId, Func<LearningPathGenerationStatusResponse, LearningPathGenerationStatusResponse?> change)
        {
            while (states.TryGetValue(userId, out var current))
            {
                var next = change(current);
                if (next is null || states.TryUpdate(userId, next, current)) return;
            }
        }

        private static LearningPathGenerationStatusResponse Clone(LearningPathGenerationStatusResponse source) => new()
        {
            State = source.State,
            Kind = source.Kind,
            Stage = source.Stage,
            CompletedBatches = source.CompletedBatches,
            TotalBatches = source.TotalBatches,
            PlanDurationDays = source.PlanDurationDays,
            ContinuesWhenClientLeaves = source.ContinuesWhenClientLeaves,
            StartedAt = source.StartedAt,
            UpdatedAt = source.UpdatedAt,
            FinishedAt = source.FinishedAt,
            PathId = source.PathId,
            ErrorCode = source.ErrorCode,
            ErrorMessage = source.ErrorMessage,
            CreditsPreserved = source.CreditsPreserved,
        };
    }
}
