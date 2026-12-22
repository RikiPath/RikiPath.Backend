using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.MentorMeetings;
using RikiPath.Application.Responses.MentorMeetings;
using RikiPath.Application.Services;

namespace RikiPath.WebApi.Hubs;

[Authorize]
public sealed class MentorMeetingHub(
    IMentorMeetingAccessService meetingAccessService,
    IClassSessionLifecycleService classSessionLifecycle,
    IMeetingNoteService meetingNoteService,
    IMentorAttendanceService? attendanceService = null,
    ILogger<MentorMeetingHub>? logger = null) : Hub
{


    // Trạng thái nội bộ của hub phục vụ WebRTC mesh
    private sealed record Joined(Guid RoomId, int UserId, bool IsMentor, string Name);

    private static readonly ConcurrentDictionary<string, Joined> JoinedRooms = new();
    private static readonly Dictionary<Guid, string> Presenters = new();
    private static readonly object RoomLock = new();

    // ===================== JOIN / LEAVE =====================

    public async Task<JoinMeetingRoomResponse> JoinRoom(Guid roomId, string displayName, string role)
    {
        // 1. Xác thực quyền truy cập phòng tư vấn từ Backend
        var meeting = await meetingAccessService.GetMeetingAsync(roomId, Context.ConnectionAborted)
            ?? throw new HubException("Không tìm thấy phòng học trực tuyến hợp lệ hoặc buổi học đã hết hạn.");

        var userId = GetUserId();
        var isMentor = meeting.Mentor.UserId == userId;
        var learner = meeting.Learners.FirstOrDefault(l => l.UserId == userId);
        if (!isMentor && learner is null) throw new HubException("Bạn không có quyền vào phòng này.");
        var name = isMentor ? meeting.Mentor.Name : learner!.Name;

        // Rời phòng trước nếu connection này đang ở phòng khác
        if (JoinedRooms.TryGetValue(Context.ConnectionId, out var prev) && prev.RoomId != roomId)
            await RemoveConnectionAsync(Context.ConnectionId);

        var me = new Joined(roomId, userId, isMentor, name);
        bool isNewConnection;
        lock (RoomLock)
        {
            var activeLearners = JoinedRooms
                .Where(x => x.Value.RoomId == roomId && !x.Value.IsMentor && x.Key != Context.ConnectionId)
                .Select(x => x.Value.UserId)
                .ToHashSet();
            // Một học viên kết nối lại trên thiết bị khác vẫn chỉ chiếm một chỗ của lớp.
            if (!isMentor && !activeLearners.Contains(userId) && activeLearners.Count >= meeting.Capacity)
                throw new HubException($"Phòng đã đủ {meeting.Capacity} học viên.");
            isNewConnection = !JoinedRooms.ContainsKey(Context.ConnectionId);
            JoinedRooms[Context.ConnectionId] = me;
        }

        var group = Group(roomId);
        await Groups.AddToGroupAsync(Context.ConnectionId, group);

        if (isMentor && meeting.CohortId is int cohortId && meeting.SessionId is int sessionId)
        {
            var started = await classSessionLifecycle.StartFromMeetingAsync(cohortId, sessionId, userId, Context.ConnectionAborted);
            if (!started.IsSuccess)
            {
                await RemoveConnectionAsync(Context.ConnectionId);
                throw new HubException(started.ErrorMessage ?? "Không thể bắt đầu buổi học hợp lệ.");
            }
        }

        if (isNewConnection) meetingAccessService.TrackChatParticipantJoined(roomId);

        // Lịch sử tham gia phòng chỉ là thông tin; điểm danh nghiệp vụ vẫn do Mentor chốt riêng.
        MentorAttendanceResponse? attendanceRecord = null;
        if (attendanceService is not null)
        {
            var recordResult = await attendanceService.RecordJoinAsync(roomId, userId, Context.ConnectionId, Context.ConnectionAborted);
            if (recordResult.IsSuccess)
            {
                attendanceRecord = recordResult.Result;
            }
        }

        var self = ToPeer(Context.ConnectionId, me);

        // 3. Phát sự kiện tới các client khác trong nhóm phòng tư vấn
        // Sự kiện WebRTC cũ để tương thích ngược
        await Clients.OthersInGroup(group).SendAsync("UserJoined", self);

        // Sự kiện thời gian thực chuẩn hóa (Stage 09 Contracts)
        var joinedEvent = new ParticipantJoinedEvent
        {
            RoomId = roomId,
            UserId = userId,
            Name = name,
            Role = isMentor ? "Mentor" : "Learner",
            Status = "Joined",
            ConnectionId = Context.ConnectionId,
            TimestampUtc = DateTime.UtcNow
        };
        await Clients.OthersInGroup(group).SendAsync("ParticipantJoined", joinedEvent);

        if (attendanceRecord is not null && attendanceRecord.ReconnectionCount > 0)
        {
            var reconnectedEvent = new ParticipantReconnectedEvent
            {
                RoomId = roomId,
                UserId = userId,
                Role = isMentor ? "Mentor" : "Learner",
                ReconnectionCount = attendanceRecord.ReconnectionCount,
                ConnectionId = Context.ConnectionId,
                TimestampUtc = DateTime.UtcNow
            };
            await Clients.OthersInGroup(group).SendAsync("ParticipantReconnected", reconnectedEvent);
        }

        var presenceEvent = new PresenceChangedEvent
        {
            RoomId = roomId,
            UserId = userId,
            Role = isMentor ? "Mentor" : "Learner",
            IsOnline = true,
            ActiveConnections = 1,
            TimestampUtc = DateTime.UtcNow
        };
        await Clients.OthersInGroup(group).SendAsync("PresenceChanged", presenceEvent);

        if (attendanceRecord is not null)
        {
            var attUpdatedEvent = new AttendanceUpdatedEvent
            {
                RoomId = roomId,
                UserId = userId,
                Role = isMentor ? "Mentor" : "Learner",
                Status = attendanceRecord.Status,
                ReconnectionCount = attendanceRecord.ReconnectionCount,
                TotalDurationSeconds = attendanceRecord.TotalDurationSeconds,
                TimestampUtc = DateTime.UtcNow
            };
            await Clients.OthersInGroup(group).SendAsync("AttendanceUpdated", attUpdatedEvent);
        }

        // Phát hiện phòng sẵn sàng (Cả Mentor và ít nhất 1 Learner trực tuyến)
        if (attendanceService is not null && attendanceService.IsRoomReady(roomId))
        {
            var readyEvent = new RoomReadyEvent
            {
                RoomId = roomId,
                IsReady = true,
                IsMentorOnline = true,
                OnlineLearnersCount = 1,
                TimestampUtc = DateTime.UtcNow
            };
            await Clients.Group(group).SendAsync("RoomReady", readyEvent);
        }

        var others = JoinedRooms
            .Where(x => x.Value.RoomId == roomId && x.Key != Context.ConnectionId)
            .Select(x => ToPeer(x.Key, x.Value))
            .ToList();

        var presentLearners = isMentor
            ? others.Where(peer => peer.Role == "Learner").Select(peer => peer.Id).Distinct().ToArray()
            : others.Any(peer => peer.Id == meeting.Mentor.UserId && peer.Role == "Mentor") ? [userId] : [];
        if (presentLearners.Length > 0)
        {
            try
            {
                await meetingAccessService.RecordAttendanceAsync(roomId, meeting.Mentor.UserId, presentLearners,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không thể ghi nhận tham gia phòng mentor {RoomId}.", roomId);
            }
        }

        return new JoinMeetingRoomResponse
        {
            Self = self,
            Participants = others,
            CohortId = meeting.CohortId,
            SessionId = meeting.SessionId,
            ClassName = meeting.CohortName,
            SessionNumber = meeting.SessionNumber,
            CompletedSessions = meeting.CompletedSessions,
            TotalSessions = meeting.TotalSessions,
            ReturnPath = meeting.CohortId is int cid
                ? (isMentor ? $"/mentor-study-courses/{cid}/" : learner?.CourseId is int courseId ? $"/my-courses/{courseId}/" : "/my-courses/")
                : null,
        };
    }

    public async Task LeaveRoom(Guid roomId)
    {
        if (JoinedRooms.TryGetValue(Context.ConnectionId, out var joined) && joined.RoomId == roomId)
        {
            var userId = GetUserId();
            if (attendanceService is not null)
            {
                await attendanceService.RecordLeaveAsync(roomId, userId, Context.ConnectionId, Context.ConnectionAborted);
            }

            await RemoveConnectionAsync(Context.ConnectionId);
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (attendanceService is not null)
        {
            var discResult = await attendanceService.RecordDisconnectAsync(Context.ConnectionId);
            if (discResult.IsSuccess && discResult.Result != null && !discResult.Result.IsOnline)
            {
                var group = Group(discResult.Result.RoomId);
                var presenceEvent = new PresenceChangedEvent
                {
                    RoomId = discResult.Result.RoomId,
                    UserId = discResult.Result.UserId,
                    Role = discResult.Result.Role,
                    IsOnline = false,
                    ActiveConnections = 0,
                    TimestampUtc = DateTime.UtcNow
                };
                await Clients.Group(group).SendAsync("PresenceChanged", presenceEvent);
            }
        }

        await RemoveConnectionAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    // ===================== WEBRTC SIGNALING =====================

    public Task SendOffer(Guid roomId, string targetConnectionId, string sdp)
    {
        var me = GetJoined(roomId);
        return SendToPeerAsync(roomId, targetConnectionId, "ReceiveOffer",
            Context.ConnectionId, sdp, ToPeer(Context.ConnectionId, me));
    }

    public Task SendAnswer(Guid roomId, string targetConnectionId, string sdp)
    {
        GetJoined(roomId);
        return SendToPeerAsync(roomId, targetConnectionId, "ReceiveAnswer", Context.ConnectionId, sdp);
    }

    public Task SendIceCandidate(Guid roomId, string targetConnectionId, System.Text.Json.JsonElement candidate)
    {
        GetJoined(roomId);
        return SendToPeerAsync(roomId, targetConnectionId, "ReceiveIceCandidate", Context.ConnectionId, candidate);
    }

    // ===================== CHAT / HAND / MEDIA STATE =====================

    public async Task<MeetingChatMessageResponse?> SendChatMessage(Guid roomId, SendMeetingChatRequest request)
    {
        var me = GetJoined(roomId);
        var message = meetingAccessService.AddChatMessage(roomId, me.UserId, me.Name, me.IsMentor ? "Mentor" : "Learner", request.Text);

        if (message is null) return null;

        await Clients.OthersInGroup(Group(roomId)).SendAsync("ReceiveChatMessage", message);
        return message;
    }

    public IReadOnlyList<MeetingChatMessageResponse> GetChatHistory(Guid roomId)
    {
        GetJoined(roomId);
        return meetingAccessService.GetChatHistory(roomId);
    }

    public async Task RaiseHand(Guid roomId, bool isRaised)
    {
        GetJoined(roomId);
        await Clients.OthersInGroup(Group(roomId)).SendAsync("ReceiveHandRaised", Context.ConnectionId, isRaised);
    }

    public async Task ToggleMediaState(Guid roomId, MeetingMediaStateRequest state)
    {
        GetJoined(roomId);
        await Clients.OthersInGroup(Group(roomId)).SendAsync("ReceiveMediaState", Context.ConnectionId, state);
    }

    public async Task SetRecordingState(Guid roomId, bool isRecording)
    {
        var me = GetJoined(roomId);
        if (!me.IsMentor)
            throw new HubException("Chỉ Mentor phụ trách buổi học mới được thay đổi trạng thái ghi hình.");

        var meeting = await meetingAccessService.GetMeetingAsync(roomId, Context.ConnectionAborted);
        if (meeting is null || meeting.Mentor.UserId != me.UserId || meeting.SessionId is not int sessionId)
            throw new HubException("Bạn không được phân công phụ trách buổi học này.");

        await Clients.Group(Group(roomId)).SendAsync(
            "RecordingStateChanged",
            new { sessionId, isRecording },
            Context.ConnectionAborted);
    }

    // ===================== CHIA SẺ MÀN HÌNH =====================

    public async Task StartPresenting(Guid roomId)
    {
        var me = GetJoined(roomId);
        string? previous = null;
        lock (RoomLock)
        {
            if (Presenters.TryGetValue(roomId, out var current) && current != Context.ConnectionId)
            {
                if (!me.IsMentor) throw new HubException("Đang có người khác chia sẻ màn hình.");
                previous = current;
            }
            Presenters[roomId] = Context.ConnectionId;
        }

        if (previous is not null)
            await Clients.Client(previous).SendAsync("PresentationForceStopped");
    }

    public Task StopPresenting(Guid roomId)
    {
        GetJoined(roomId);
        lock (RoomLock)
        {
            if (Presenters.TryGetValue(roomId, out var current) && current == Context.ConnectionId)
                Presenters.Remove(roomId);
        }
        return Task.CompletedTask;
    }

    // ===================== QUYỀN MENTOR =====================

    public async Task MuteParticipant(Guid roomId, string targetConnectionId)
    {
        var me = GetJoined(roomId);
        if (!me.IsMentor) throw new HubException("Chỉ Giáo viên mới có quyền tắt micro của người khác.");
        if (IsPeerInRoom(roomId, targetConnectionId))
            await Clients.Client(targetConnectionId).SendAsync("ForceMuted");
    }

    // ===================== HELPERS =====================

    private async Task RemoveConnectionAsync(string connectionId)
    {
        if (!JoinedRooms.TryRemove(connectionId, out var j)) return;

        lock (RoomLock)
        {
            if (Presenters.TryGetValue(j.RoomId, out var p) && p == connectionId)
                Presenters.Remove(j.RoomId);
        }

        var group = Group(j.RoomId);
        await Groups.RemoveFromGroupAsync(connectionId, group);

        // Sự kiện WebRTC cũ
        await Clients.Group(group).SendAsync("UserLeft", connectionId);

        // Sự kiện thời gian thực chuẩn hóa
        var leftEvent = new ParticipantLeftEvent
        {
            RoomId = j.RoomId,
            UserId = j.UserId,
            Name = j.Name,
            Role = j.IsMentor ? "Mentor" : "Learner",
            Status = "Left",
            ConnectionId = connectionId,
            TimestampUtc = DateTime.UtcNow
        };
        await Clients.Group(group).SendAsync("ParticipantLeft", leftEvent);
    }

    private Joined GetJoined(Guid roomId)
        => JoinedRooms.TryGetValue(Context.ConnectionId, out var j) && j.RoomId == roomId
            ? j
            : throw new HubException("Bạn chưa tham gia phòng học trực tuyến này.");

    private static bool IsPeerInRoom(Guid roomId, string connectionId)
        => JoinedRooms.TryGetValue(connectionId, out var t) && t.RoomId == roomId;

    private Task SendToPeerAsync(Guid roomId, string targetConnectionId, string method, params object?[] args)
        => targetConnectionId != Context.ConnectionId && IsPeerInRoom(roomId, targetConnectionId)
            ? Clients.Client(targetConnectionId).SendCoreAsync(method, args)
            : Task.CompletedTask;

    private static MeetingPeerResponse ToPeer(string connectionId, Joined j) => new()
    {
        ConnectionId = connectionId,
        Id = j.UserId,
        Name = j.Name,
        Role = j.IsMentor ? "Mentor" : "Learner",
    };

    private int GetUserId()
        => TryGetUserId() is int userId && userId > 0
            ? userId
            : throw new HubException("Không tìm thấy UserId trong access token.");

    private int? TryGetUserId()
    {
        var raw = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? Context.User?.FindFirstValue("sub")
            ?? Context.User?.FindFirstValue("userId")
            ?? Context.User?.FindFirstValue("id");
        return int.TryParse(raw, out var id) ? id : null;
    }

    private static string Group(Guid roomId) => $"mentor-meeting:{roomId:N}";

    /// <summary>SignalR group of a meeting room (used by the API to close a room after "Kết thúc buổi học").</summary>
    public static string GroupName(Guid roomId) => Group(roomId);
}
