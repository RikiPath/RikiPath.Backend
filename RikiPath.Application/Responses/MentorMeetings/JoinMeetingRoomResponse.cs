namespace RikiPath.Application.Responses.MentorMeetings
{
    public sealed class JoinMeetingRoomResponse
    {
        public MeetingPeerResponse Self { get; init; } = null!;
        public IReadOnlyList<MeetingPeerResponse> Participants { get; init; } = [];
        // Class context for the "Phòng học RikiPath" header and the completion screen (null for 1:1 consultations).
        public int? CohortId { get; init; }
        public int? SessionId { get; init; }
        public string? ClassName { get; init; }
        public int? SessionNumber { get; init; }
        public int CompletedSessions { get; init; }
        public int TotalSessions { get; init; }
        /// <summary>Role-correct workspace to return to (Mentor workspace or the learner's own enrollment).</summary>
        public string? ReturnPath { get; init; }
    }
}
