namespace RikiPath.Application.Responses.MentorMeetings;

public sealed record SessionRecordingResponse(
    string RecordingKey,
    string RecordingUrl,
    int RecordingDurationSeconds,
    DateTime RecordedAt);
