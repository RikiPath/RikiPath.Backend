using RikiPath.Application.Responses;

namespace RikiPath.Application.IServices;

public interface IClassSessionLifecycleService
{
    Task<ApiResponse<object>> CloseEnrollmentAsync(int cohortId, CancellationToken ct);
    Task<ApiResponse<object>> StartFromMeetingAsync(int cohortId, int sessionId, int mentorUserId, CancellationToken ct);
    Task<ApiResponse<object>> EndAsync(
        int cohortId, int sessionId, CancellationToken ct, string? missingRecordingReason = null);
    Task<ApiResponse<object>> SaveAttendanceAsync(int cohortId, int sessionId,
        RikiPath.Application.Requests.StudyCourses.SaveClassAttendance request, CancellationToken ct);
}
