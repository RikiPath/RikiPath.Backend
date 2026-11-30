namespace RikiPath.Application.Responses.MentorMeetings
{
    public sealed class MeetingAccessInfoResponse
    {
        public int Capacity { get; init; } = 5;
        public int? CohortId { get; init; }
        public int? SessionId { get; init; }
        public string? CohortName { get; init; }
        public int? SessionNumber { get; init; }
        public int CompletedSessions { get; init; }
        public int TotalSessions { get; init; }
        public MeetingParticipantResponse Mentor { get; init; } = null!;
        public IReadOnlyList<MeetingParticipantResponse> Learners { get; init; } = [];
    }
}
