namespace RikiPath.Application.Responses.MentorMeetings
{
    public sealed class MeetingParticipantResponse
    {
        public int UserId { get; init; }
        public string Name { get; init; } = string.Empty;
        public bool IsMentor { get; init; }
        /// <summary>Learner's own enrollment (StudyCourse) id, used only for the learner's return link.</summary>
        public int? CourseId { get; init; }
    }
}
