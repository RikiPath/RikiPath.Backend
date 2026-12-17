using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/content-snapshot")]
public sealed class AdminContentSnapshotController(IContentSeedSnapshotService snapshotService) : ControllerBase
{
    /// <summary>Thống kê số lượng bản ghi học liệu và URL media (Audio/Image) hiện có trong DB sẽ được đóng gói.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var summary = await snapshotService.GetSummaryAsync(ct);
        return Ok(ApiResponse<ContentSeedSnapshotSummary>.Success(summary));
    }

    /// <summary>Tải toàn bộ dữ liệu học liệu, đề thi và danh mục (giữ nguyên URL Audio/Image S3 &amp; Supabase) dưới dạng file ZIP chứa JSON để auto-seed khi khởi động server.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(CancellationToken ct)
    {
        var result = await snapshotService.ExportZipAsync(ct);
        Response.Headers["X-Snapshot-Total-Tables"] = result.TotalTables.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["X-Snapshot-Total-Rows"] = result.TotalRows.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers.CacheControl = "no-store";
        return File(result.ZipBytes, "application/zip", result.FileName);
    }
}
