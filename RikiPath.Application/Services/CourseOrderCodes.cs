using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RikiPath.Application.Services;

/// <summary>PayOS order codes for cohort enrollment. The snapshot binds a random code to one course without a schema change.</summary>
public static class CourseOrderCodes
{
    public const long LegacyPrefix = 700_000_000;
    // Above every possible self-study V2 code (purchaseId is an Int32), still below PayOS's 2^53−1 limit.
    public const long V2Base = 5_000_000_000_000_000;
    private const long NonceSpace = 100_000;
    private const string SnapshotKey = "payOsOrderCode";

    public static long Create(int courseId)
    {
        if (courseId <= 0) throw new ArgumentOutOfRangeException(nameof(courseId));
        return V2Base + courseId * NonceSpace + RandomNumberGenerator.GetInt32(1, (int)NonceSpace);
    }

    public static bool TryGetCourseId(long orderCode, out int courseId)
    {
        courseId = 0;
        if (orderCode < V2Base) return false;
        var offset = orderCode - V2Base;
        var id = offset / NonceSpace;
        if (id <= 0 || id > int.MaxValue || offset % NonceSpace == 0) return false;
        courseId = (int)id;
        return true;
    }

    public static long FromSnapshot(int courseId, string? snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot)) return LegacyPrefix + courseId;
        using var document = JsonDocument.Parse(snapshot);
        if (!document.RootElement.TryGetProperty(SnapshotKey, out var property)) return LegacyPrefix + courseId;
        if (!property.TryGetInt64(out var code) || !TryGetCourseId(code, out var decodedId) || decodedId != courseId)
            throw new InvalidOperationException("Stored PayOS course order code is invalid.");
        return code;
    }

    public static string Bind(string snapshot, int courseId, long orderCode)
    {
        if (!TryGetCourseId(orderCode, out var decodedId) || decodedId != courseId)
            throw new ArgumentOutOfRangeException(nameof(orderCode));
        var json = JsonNode.Parse(snapshot) as JsonObject
            ?? throw new InvalidOperationException("Course order snapshot is invalid.");
        json[SnapshotKey] = orderCode;
        return json.ToJsonString();
    }
}
