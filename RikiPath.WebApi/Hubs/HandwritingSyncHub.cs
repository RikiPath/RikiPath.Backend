using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace RikiPath.WebApi.Hubs;

/// <summary>
/// Realtime SignalR hub for pairing a phone browser handwriting pad (via QR code)
/// to an authenticated learner's writing box on desktop.
/// </summary>
[AllowAnonymous]
public sealed class HandwritingSyncHub(HandwritingSyncSessionStore sessionStore) : Hub
{
    private static readonly HashSet<string> AllowedCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "backspace",
        "newline",
        "space",
    };

    [Authorize]
    public Task<object> CreateSession()
    {
        var rawUserId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? Context.User?.FindFirstValue("sub")
            ?? Context.User?.FindFirstValue("userId");

        if (!int.TryParse(rawUserId, out var userId))
            throw new HubException("Phiên đăng nhập không hợp lệ. Vui lòng đăng nhập lại.");

        var session = sessionStore.CreateSession(Context.ConnectionId, userId);

        return Task.FromResult<object>(new
        {
            token = session.Token,
            expiresAtUtc = session.ExpiresAtUtc,
        });
    }

    public async Task<object> JoinAsPhone(string token, string? deviceLabel = null)
    {
        var (session, replacedPhoneId, error) = sessionStore.JoinAsPhone(token, Context.ConnectionId, deviceLabel);
        if (session is null || !string.IsNullOrEmpty(error))
            throw new HubException(error ?? "Không thể kết nối vào phiên viết tay.");

        if (!string.IsNullOrEmpty(replacedPhoneId))
        {
            await Clients.Client(replacedPhoneId).SendAsync("SessionClosed", new
            {
                reason = "replaced",
                message = "Một điện thoại khác đã kết nối vào phiên này.",
            });
        }

        await Clients.Client(session.HostConnectionId).SendAsync("PhoneConnected", new
        {
            deviceLabel = session.PhoneLabel ?? "Điện thoại",
            connectedAtUtc = DateTime.UtcNow,
        });

        return new
        {
            connected = true,
            expiresAtUtc = session.ExpiresAtUtc,
        };
    }

    public async Task SendText(string token, string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        if (text.Length > 64)
            throw new HubException("Đoạn chữ gửi lên quá dài (tối đa 64 ký tự mỗi lần).");

        var session = sessionStore.TryValidatePhoneSender(token, Context.ConnectionId)
            ?? throw new HubException("Phiên kết nối đã hết hạn hoặc bị ngắt. Hãy quét lại mã QR.");

        await Clients.Client(session.HostConnectionId).SendAsync("ReceiveText", new
        {
            text,
            sentAtUtc = DateTime.UtcNow,
        });
    }

    public async Task SendCommand(string token, string command)
    {
        var normalized = (command ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedCommands.Contains(normalized))
            throw new HubException("Lệnh điều khiển không hợp lệ.");

        var session = sessionStore.TryValidatePhoneSender(token, Context.ConnectionId)
            ?? throw new HubException("Phiên kết nối đã hết hạn hoặc bị ngắt. Hãy quét lại mã QR.");

        await Clients.Client(session.HostConnectionId).SendAsync("ReceiveCommand", new
        {
            command = normalized,
            sentAtUtc = DateTime.UtcNow,
        });
    }

    [Authorize]
    public async Task SendHostPreview(string token, string previewText)
    {
        var session = sessionStore.TryValidateHostSender(token, Context.ConnectionId);
        if (session is null || string.IsNullOrEmpty(session.PhoneConnectionId))
            return;

        var safeText = previewText ?? string.Empty;
        if (safeText.Length > 120)
        {
            safeText = "…" + safeText[^120..];
        }

        await Clients.Client(session.PhoneConnectionId).SendAsync("HostPreviewUpdated", new
        {
            tailText = safeText,
            updatedAtUtc = DateTime.UtcNow,
        });
    }

    public async Task CloseSession(string token)
    {
        var (closedByHost, peerConnectionId) = sessionStore.CloseSession(token, Context.ConnectionId);
        if (string.IsNullOrEmpty(peerConnectionId)) return;

        if (closedByHost)
        {
            await Clients.Client(peerConnectionId).SendAsync("SessionClosed", new
            {
                reason = "host_closed",
                message = "Máy tính đã đóng phiên viết tay.",
            });
        }
        else
        {
            await Clients.Client(peerConnectionId).SendAsync("PhoneDisconnected", new
            {
                disconnectedAtUtc = DateTime.UtcNow,
            });
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (wasHost, peerConnectionId, _) = sessionStore.RemoveConnection(Context.ConnectionId);
        if (!string.IsNullOrEmpty(peerConnectionId))
        {
            if (wasHost)
            {
                await Clients.Client(peerConnectionId).SendAsync("SessionClosed", new
                {
                    reason = "host_disconnected",
                    message = "Máy tính đã rời khỏi trang viết bài.",
                });
            }
            else
            {
                await Clients.Client(peerConnectionId).SendAsync("PhoneDisconnected", new
                {
                    disconnectedAtUtc = DateTime.UtcNow,
                });
            }
        }

        await base.OnDisconnectedAsync(exception);
    }
}
