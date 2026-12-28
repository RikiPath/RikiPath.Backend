using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace RikiPath.WebApi.Hubs;

/// <summary>
/// Ephemeral in-memory store for QR phone-to-desktop handwriting sync sessions.
/// No database entities are created; sessions automatically expire when inactive or when the host disconnects.
/// </summary>
public sealed class HandwritingSyncSessionStore
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(2);

    private readonly ConcurrentDictionary<string, HandwritingSyncSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConnectionBinding> _connections = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public sealed class HandwritingSyncSession
    {
        public required string Token { get; init; }
        public required string HostConnectionId { get; init; }
        public required int HostUserId { get; init; }
        public string? PhoneConnectionId { get; set; }
        public string? PhoneLabel { get; set; }
        public required DateTime CreatedAtUtc { get; init; }
        public DateTime LastActivityUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
    }

    public readonly record struct ConnectionBinding(string Token, bool IsHost);

    public HandwritingSyncSession CreateSession(string hostConnectionId, int hostUserId)
    {
        var now = DateTime.UtcNow;
        CleanupExpired(now);

        lock (_gate)
        {
            // Close any previous session owned by the same SignalR host connection.
            if (_connections.TryRemove(hostConnectionId, out var prev) && prev.IsHost)
            {
                if (_sessions.TryRemove(prev.Token, out var oldSession) && oldSession.PhoneConnectionId is not null)
                {
                    _connections.TryRemove(oldSession.PhoneConnectionId, out _);
                }
            }

            string token;
            do
            {
                token = GenerateUrlSafeToken();
            } while (_sessions.ContainsKey(token));

            var session = new HandwritingSyncSession
            {
                Token = token,
                HostConnectionId = hostConnectionId,
                HostUserId = hostUserId,
                CreatedAtUtc = now,
                LastActivityUtc = now,
                ExpiresAtUtc = now.Add(IdleTimeout),
            };

            _sessions[token] = session;
            _connections[hostConnectionId] = new ConnectionBinding(token, IsHost: true);
            return session;
        }
    }

    public (HandwritingSyncSession? Session, string? ReplacedPhoneConnectionId, string? Error) JoinAsPhone(
        string token,
        string phoneConnectionId,
        string? deviceLabel)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (null, null, "Mã phiên không hợp lệ.");

        var now = DateTime.UtcNow;
        CleanupExpired(now);

        lock (_gate)
        {
            if (!_sessions.TryGetValue(token.Trim(), out var session))
                return (null, null, "Phiên viết tay không tồn tại hoặc đã hết hạn. Hãy tạo mã QR mới trên máy tính.");

            if (IsExpired(session, now))
            {
                RemoveSessionLocked(session.Token);
                return (null, null, "Phiên viết tay đã hết hạn. Hãy tạo mã QR mới trên máy tính.");
            }

            // If this phone connection was already bound elsewhere, detach it first.
            if (_connections.TryRemove(phoneConnectionId, out var prev) && !prev.IsHost && prev.Token != session.Token)
            {
                if (_sessions.TryGetValue(prev.Token, out var prevSession) && prevSession.PhoneConnectionId == phoneConnectionId)
                {
                    prevSession.PhoneConnectionId = null;
                    prevSession.PhoneLabel = null;
                }
            }

            string? replaced = null;
            if (!string.IsNullOrEmpty(session.PhoneConnectionId) && session.PhoneConnectionId != phoneConnectionId)
            {
                replaced = session.PhoneConnectionId;
                _connections.TryRemove(replaced, out _);
            }

            session.PhoneConnectionId = phoneConnectionId;
            session.PhoneLabel = SanitizeLabel(deviceLabel);
            TouchLocked(session, now);
            _connections[phoneConnectionId] = new ConnectionBinding(session.Token, IsHost: false);

            return (session, replaced, null);
        }
    }

    public HandwritingSyncSession? TryValidatePhoneSender(string token, string phoneConnectionId)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(token.Trim(), out var session)) return null;
            if (IsExpired(session, now))
            {
                RemoveSessionLocked(session.Token);
                return null;
            }
            if (!string.Equals(session.PhoneConnectionId, phoneConnectionId, StringComparison.Ordinal))
                return null;

            TouchLocked(session, now);
            return session;
        }
    }

    public HandwritingSyncSession? TryValidateHostSender(string token, string hostConnectionId)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(token.Trim(), out var session)) return null;
            if (IsExpired(session, now))
            {
                RemoveSessionLocked(session.Token);
                return null;
            }
            if (!string.Equals(session.HostConnectionId, hostConnectionId, StringComparison.Ordinal))
                return null;

            TouchLocked(session, now);
            return session;
        }
    }

    public (bool WasHost, string? PeerConnectionId, string? Token) RemoveConnection(string connectionId)
    {
        lock (_gate)
        {
            if (!_connections.TryRemove(connectionId, out var binding))
                return (false, null, null);

            if (!_sessions.TryGetValue(binding.Token, out var session))
                return (binding.IsHost, null, binding.Token);

            if (binding.IsHost)
            {
                var phoneId = session.PhoneConnectionId;
                RemoveSessionLocked(binding.Token);
                return (true, phoneId, binding.Token);
            }

            if (string.Equals(session.PhoneConnectionId, connectionId, StringComparison.Ordinal))
            {
                session.PhoneConnectionId = null;
                session.PhoneLabel = null;
                return (false, session.HostConnectionId, binding.Token);
            }

            return (false, null, binding.Token);
        }
    }

    public (bool ClosedByHost, string? PeerConnectionId) CloseSession(string token, string callerConnectionId)
    {
        if (string.IsNullOrWhiteSpace(token)) return (false, null);
        lock (_gate)
        {
            if (!_sessions.TryGetValue(token.Trim(), out var session))
                return (false, null);

            if (string.Equals(session.HostConnectionId, callerConnectionId, StringComparison.Ordinal))
            {
                var phoneId = session.PhoneConnectionId;
                RemoveSessionLocked(session.Token);
                return (true, phoneId);
            }

            if (string.Equals(session.PhoneConnectionId, callerConnectionId, StringComparison.Ordinal))
            {
                _connections.TryRemove(callerConnectionId, out _);
                session.PhoneConnectionId = null;
                session.PhoneLabel = null;
                return (false, session.HostConnectionId);
            }

            return (false, null);
        }
    }

    private void RemoveSessionLocked(string token)
    {
        if (_sessions.TryRemove(token, out var session))
        {
            _connections.TryRemove(session.HostConnectionId, out _);
            if (!string.IsNullOrEmpty(session.PhoneConnectionId))
            {
                _connections.TryRemove(session.PhoneConnectionId, out _);
            }
        }
    }

    private void CleanupExpired(DateTime now)
    {
        List<string>? expired = null;
        foreach (var pair in _sessions)
        {
            if (IsExpired(pair.Value, now))
            {
                expired ??= [];
                expired.Add(pair.Key);
            }
        }
        if (expired is null) return;

        lock (_gate)
        {
            foreach (var token in expired)
            {
                if (_sessions.TryGetValue(token, out var session) && IsExpired(session, now))
                {
                    RemoveSessionLocked(token);
                }
            }
        }
    }

    private static bool IsExpired(HandwritingSyncSession session, DateTime now)
        => now > session.ExpiresAtUtc || now - session.CreatedAtUtc > MaxLifetime;

    private static void TouchLocked(HandwritingSyncSession session, DateTime now)
    {
        session.LastActivityUtc = now;
        var sliding = now.Add(IdleTimeout);
        var hardCap = session.CreatedAtUtc.Add(MaxLifetime);
        session.ExpiresAtUtc = sliding < hardCap ? sliding : hardCap;
    }

    private static string GenerateUrlSafeToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(18);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static string SanitizeLabel(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return "Điện thoại";
        return trimmed.Length > 48 ? trimmed[..48] : trimmed;
    }
}
