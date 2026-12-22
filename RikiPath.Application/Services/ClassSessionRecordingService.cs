using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed class ClassSessionRecordingService(
    IUnitOfWork uow,
    IClaimService claims,
    IAwsAudioFileStorageService storage,
    ILogger<ClassSessionRecordingService> logger) : IClassSessionRecordingService
{
    private sealed record RecordingMetadata(
        int SessionId,
        int MentorId,
        string? RecordingKey,
        int? RecordingDurationSeconds,
        DateTime? RecordedAtUtc);

    private Task<RecordingMetadata?> FindRecordingAsync(int sessionId, CancellationToken ct)
        => uow.StudyCohorts.Query().AsNoTracking()
            .SelectMany(cohort => cohort.Sessions.Where(session => session.Id == sessionId)
                .Select(session => new RecordingMetadata(
                    session.Id,
                    session.Availability.MentorId,
                    session.RecordingKey,
                    session.RecordingDurationSeconds,
                    session.RecordedAtUtc)))
            .SingleOrDefaultAsync(ct);

    public async Task<ApiResponse<SessionRecordingResponse>> UploadAsync(
        int sessionId, Stream recording, long contentLength, int durationSeconds, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<SessionRecordingResponse>.Forbidden();
        if (durationSeconds <= 0)
            return ApiResponse<SessionRecordingResponse>.Fail("Thời lượng bản ghi phải lớn hơn 0 giây.");
        if (contentLength <= 0 || contentLength > SessionRecordingFilePolicy.MaxBytes)
            return ApiResponse<SessionRecordingResponse>.Fail("Bản ghi phải có dung lượng tối đa 200 MB.");

        var session = await uow.StudyCohorts.Query()
            .Where(cohort => cohort.Sessions.Any(item => item.Id == sessionId))
            .SelectMany(cohort => cohort.Sessions.Where(item => item.Id == sessionId))
            .Include(item => item.Availability)
            .SingleOrDefaultAsync(ct);
        if (session is null)
            return ApiResponse<SessionRecordingResponse>.NotFound("Không tìm thấy buổi học.");
        if (session.Availability.MentorId != actor.Id)
            return ApiResponse<SessionRecordingResponse>.Forbidden("Bạn không phụ trách buổi học này.");
        if (!string.IsNullOrEmpty(session.RecordingKey))
            return ApiResponse<SessionRecordingResponse>.Conflict("Buổi học này đã có bản ghi.");

        var recordedAt = DateTime.UtcNow;
        var objectKey = await storage.UploadSessionRecordingAsync(recording, sessionId, contentLength, ct);
        session.RecordingKey = objectKey;
        session.RecordingDurationSeconds = durationSeconds;
        session.RecordedAtUtc = recordedAt;
        session.HasRecording = true;
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await DeleteUnattachedRecordingAsync(objectKey, sessionId);
            return ApiResponse<SessionRecordingResponse>.Conflict("Buổi học đã có bản ghi khác.");
        }
        catch
        {
            await DeleteUnattachedRecordingAsync(objectKey, sessionId);
            throw;
        }

        var recordingUrl = await storage.CreateSignedSessionRecordingReadUrlAsync(objectKey, sessionId, ct);
        return ApiResponse<SessionRecordingResponse>.Created(new(
            objectKey, recordingUrl, durationSeconds, recordedAt));
    }

    public async Task<ApiResponse<SessionRecordingResponse>> GetAsync(
        int sessionId, CancellationToken ct, bool download = false)
    {
        var actor = claims.GetUserClaim();
        var session = await FindRecordingAsync(sessionId, ct);
        if (session is null)
            return ApiResponse<SessionRecordingResponse>.NotFound("Không tìm thấy buổi học.");

        if (actor.Role == Role.Mentor)
        {
            if (session.MentorId != actor.Id)
                return ApiResponse<SessionRecordingResponse>.Forbidden("Bạn không phụ trách buổi học này.");
        }
        else if (actor.Role == Role.Learner)
        {
            var enrolled = await uow.StudyCourses.Query().AsNoTracking().AnyAsync(course =>
                course.Cohort!.Sessions.Any(item => item.Id == sessionId)
                && course.LearnerId == actor.Id
                && (course.PaymentStatus == "Paid" || course.PaymentStatus == "PartiallyRefunded")
                && (course.Status == "Active" || course.Status == "Ready" || course.Status == "Completed"), ct);
            if (!enrolled)
                return ApiResponse<SessionRecordingResponse>.Forbidden("Bạn chưa ghi danh lớp này.");
        }
        else if (actor.Role != Role.Admin)
        {
            return ApiResponse<SessionRecordingResponse>.Forbidden();
        }

        if (string.IsNullOrWhiteSpace(session.RecordingKey)
            || session.RecordingDurationSeconds is null
            || session.RecordedAtUtc is null)
            return ApiResponse<SessionRecordingResponse>.NotFound("Buổi học chưa có bản ghi.");

        var recordingUrl = await storage.CreateSignedSessionRecordingReadUrlAsync(
            session.RecordingKey, sessionId, ct, download);
        return ApiResponse<SessionRecordingResponse>.Success(new(
            session.RecordingKey,
            recordingUrl,
            session.RecordingDurationSeconds.Value,
            session.RecordedAtUtc.Value));
    }

    private async Task DeleteUnattachedRecordingAsync(string objectKey, int sessionId)
    {
        try
        {
            await storage.DeleteSessionRecordingAsync(objectKey, sessionId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError("Failed to clean up an unlinked class session recording. ExceptionType={ExceptionType}",
                ex.GetType().FullName);
        }
    }
}
