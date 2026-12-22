using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;

namespace RikiPath.Application.IServices;

public interface IClassSessionRecordingService
{
    Task<ApiResponse<SessionRecordingResponse>> UploadAsync(
        int sessionId, Stream recording, long contentLength, int durationSeconds, CancellationToken ct);

    Task<ApiResponse<SessionRecordingResponse>> GetAsync(
        int sessionId, CancellationToken ct, bool download = false);
}
