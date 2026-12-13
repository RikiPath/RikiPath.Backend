using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Content;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;
using RikiPath.Domain.Enums;
using RikiPath.Application.Services;
using RikiPath.WebApi.Services;

namespace RikiPath.Api.Controllers
{
    [ApiController]
    [Route("api/content-import")]
    [Authorize(Roles = "ContentAuthor,Admin")]
    public class ContentImportController(IExcelContentImportService importService, IFileStorageService fileStorage,
        IContentAudioTranscriptionService? transcriptions = null,
        ILogger<ContentImportController>? logger = null,
        IAwsAudioFileStorageService? awsAudio = null,
        ZipExcelImportService? zipExcel = null,
        ZipExcelReviewService? zipReview = null,
        ManualContentService? manualContent = null,
        IContentApprovalService? approvalService = null,
        ISidebarCounterNotifier? sidebarNotifier = null) : ControllerBase
    {
        private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        private static readonly JsonSerializerOptions WorkbookJson = new(JsonSerializerDefaults.Web);

        [HttpPost("zip-excel/prepare")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(260L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 260L * 1024 * 1024)]
        public async Task<IActionResult> PrepareZipExcel(IFormFile? file,
            [FromQuery] double? passingScorePercent, [FromQuery] double? questionPoints, CancellationToken ct)
        {
            if (zipExcel is null)
                return StatusCode(503, ApiResponse<object>.Fail("Dịch vụ nhập ZIP chưa sẵn sàng."));
            if (file is null || file.Length < 4 || file.Length > 250L * 1024 * 1024 ||
                !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<object>.Fail("Chọn gói ZIP hợp lệ, tối đa 250 MB."));
            try
            {
                await using var stream = file.OpenReadStream();
                var result = await zipExcel.PrepareAsync(stream, GetCurrentUserId() ?? 0, ct,
                    passingScorePercent, questionPoints);
                return Ok(ApiResponse<PreparedZipExcelImport>.Success(result));
            }
            catch (InvalidDataException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
            catch (Amazon.Runtime.AmazonServiceException ex)
            {
                var failure = AwsAudioUploadErrors.Create<object>(ex, logger);
                return StatusCode(failure.StatusCode, failure);
            }
            catch (InvalidOperationException)
            {
                return StatusCode(503, ApiResponse<object>.Fail("Kho media hoặc dịch vụ nhận dạng MP3 chưa sẵn sàng."));
            }
        }

        [HttpPost("zip-excel/transcripts")]
        [RequestSizeLimit(40L * 1024 * 1024)]
        public async Task<IActionResult> CompleteZipExcelTranscripts([FromBody] ZipExcelTranscriptRequest request, CancellationToken ct)
        {
            if (zipExcel is null)
                return StatusCode(503, ApiResponse<object>.Fail("Dịch vụ nhập ZIP chưa sẵn sàng."));
            try
            {
                var result = await zipExcel.CompleteTranscriptsAsync(request, GetCurrentUserId() ?? 0, ct);
                return Ok(ApiResponse<ZipExcelTranscriptResult>.Success(result));
            }
            catch (InvalidDataException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
        }

        [HttpPost("zip-excel/check")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(45L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 45L * 1024 * 1024)]
        public async Task<IActionResult> CheckZipExcel(IFormFile? file, CancellationToken ct)
        {
            if (zipReview is null)
                return StatusCode(503, ApiResponse<object>.Fail("Dịch vụ kiểm tra ZIP chưa sẵn sàng."));
            var authorId = GetCurrentUserId();
            if (authorId is null)
                return Unauthorized(ApiResponse<object>.Fail("Không xác định được tài khoản nhập nội dung."));
            if (file is null || file.Length == 0 || file.Length > 40L * 1024 * 1024 ||
                !Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<object>.Fail("Excel trong ZIP không hợp lệ hoặc vượt quá 40 MB."));
            await using var stream = file.OpenReadStream();
            var result = await zipReview.CheckAsync(stream, file.FileName, authorId.Value, ct, User.IsInRole("Admin"));
            return StatusCode(result.StatusCode, result);
        }

        [HttpPost("zip-excel/admin-import")]
        [Authorize(Roles = "Admin")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(260L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 260L * 1024 * 1024)]
        public async Task<IActionResult> AdminImportZipExcel(IFormFile? file,
            [FromQuery] double? passingScorePercent, [FromQuery] double? questionPoints, CancellationToken ct)
        {
            if (zipExcel is null || zipReview is null || manualContent is null || approvalService is null)
                return StatusCode(503, ApiResponse<object>.Fail("Dịch vụ nhập và tự động mapping ZIP chưa sẵn sàng."));
            var adminId = GetCurrentUserId();
            if (adminId is null)
                return Unauthorized(ApiResponse<object>.Fail("Không xác định được tài khoản Quản trị viên."));
            if (file is null || file.Length < 4 || file.Length > 250L * 1024 * 1024 ||
                !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<object>.Fail("Chọn gói ZIP hợp lệ, tối đa 250 MB."));

            PreparedZipExcelImport prepared;
            try
            {
                await using var stream = file.OpenReadStream();
                prepared = await zipExcel.PrepareAsync(stream, adminId.Value, ct, passingScorePercent, questionPoints);
            }
            catch (InvalidDataException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
            catch (Amazon.Runtime.AmazonServiceException ex)
            {
                var failure = AwsAudioUploadErrors.Create<object>(ex, logger);
                return StatusCode(failure.StatusCode, failure);
            }
            catch (InvalidOperationException)
            {
                return StatusCode(503, ApiResponse<object>.Fail("Kho media hoặc dịch vụ nhận dạng MP3 chưa sẵn sàng."));
            }

            var workbookBase64 = prepared.WorkbookBase64;
            try
            {
                var transcriptCheck = await zipExcel.CompleteTranscriptsAsync(
                    new ZipExcelTranscriptRequest(prepared.WorkbookBase64, prepared.TranscriptToken), adminId.Value, ct);
                if (transcriptCheck.Ready && !string.IsNullOrWhiteSpace(transcriptCheck.WorkbookBase64))
                    workbookBase64 = transcriptCheck.WorkbookBase64;
            }
            catch (InvalidDataException) { /* Keep prepared workbook when transcript enrichment is not ready yet. */ }

            var workbookBytes = Convert.FromBase64String(workbookBase64);
            await using var workbookStream = new MemoryStream(workbookBytes, writable: false);
            var reviewResult = await zipReview.CheckAsync(workbookStream, prepared.WorkbookFileName, adminId.Value, ct, isAdmin: true);
            if (!reviewResult.IsSuccess || reviewResult.Result is null)
                return StatusCode(reviewResult.StatusCode, reviewResult);

            var review = reviewResult.Result;
            var reviewByRow = review.Rows.ToDictionary(r => (r.EntityType, r.SheetName, r.SourceRowNumber));
            var actionableRows = new List<ConfirmImportRowRequest>();
            foreach (var sheet in review.Preview.Sheets)
            {
                foreach (var row in sheet.Rows)
                {
                    if (!reviewByRow.TryGetValue((sheet.EntityType, sheet.SheetName, row.SourceRowNumber), out var rowReview))
                        continue;
                    if (rowReview.Decision is not ("Ready" or "New" or "Updated" or "Modified")) continue;
                    var action = row.Action == ImportRowAction.New || rowReview.Decision == "New"
                        ? ImportRowAction.New
                        : ImportRowAction.Modified;
                    if (string.IsNullOrWhiteSpace(row.PayloadJson)) continue;
                    actionableRows.Add(new ConfirmImportRowRequest
                    {
                        EntityType = sheet.EntityType,
                        Action = action,
                        TargetEntityId = row.TargetEntityId,
                        RowKey = row.RowKey,
                        SourceRowNumber = row.SourceRowNumber,
                        PayloadJson = row.PayloadJson,
                        ChangedFields = row.ChangedFields,
                    });
                }
            }

            var invalidCount = review.Rows.Count(r => r.Decision is "Invalid" or "DuplicateInZip");
            if (actionableRows.Count == 0)
            {
                if (invalidCount > 0)
                    return BadRequest(ApiResponse<AdminZipDirectImportResponse>.Fail(
                        $"Gói ZIP có {invalidCount} dòng lỗi hoặc trùng lặp và không có dòng hợp lệ để mapping."));

                return Ok(ApiResponse<AdminZipDirectImportResponse>.Success(new AdminZipDirectImportResponse
                {
                    WorkbookFileName = prepared.WorkbookFileName,
                    BatchId = Guid.Empty,
                    MediaCount = prepared.Media.Count,
                    ActionableCount = 0,
                    SkippedCount = review.Rows.Count,
                    InvalidCount = invalidCount,
                    Rows = review.Rows,
                    Topics = review.Topics,
                }));
            }

            var batchId = Guid.NewGuid();
            var confirmResult = await importService.ConfirmAsync(new ConfirmImportRequest
            {
                BatchId = batchId,
                SourceFileName = file.FileName,
                SubmitForReview = false,
                Rows = actionableRows,
            }, adminId.Value, ct);
            if (!confirmResult.IsSuccess || confirmResult.Result is null)
                return StatusCode(confirmResult.StatusCode, confirmResult);

            var publishResult = await PublishBatchCoreAsync(confirmResult.Result.BatchId, adminId.Value, ct);
            if (!publishResult.IsSuccess || publishResult.Result is null)
                return StatusCode(publishResult.StatusCode, publishResult);

            return Ok(ApiResponse<AdminZipDirectImportResponse>.Success(new AdminZipDirectImportResponse
            {
                WorkbookFileName = prepared.WorkbookFileName,
                BatchId = publishResult.Result.BatchId,
                MediaCount = prepared.Media.Count,
                ActionableCount = actionableRows.Count,
                PublishedCount = publishResult.Result.PublishedCount,
                AlreadyApprovedCount = publishResult.Result.AlreadyApprovedCount,
                SkippedCount = Math.Max(0, review.Rows.Count - actionableRows.Count) + confirmResult.Result.SkippedCount,
                InvalidCount = invalidCount,
                Failures = publishResult.Result.Failures,
                Rows = review.Rows,
                Topics = review.Topics,
            }));
        }

        [HttpPost("listening-audio")]
        [Authorize(Roles = "ContentAuthor,Admin")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(ListeningAudioFilePolicy.MaxBytes + 4L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = ListeningAudioFilePolicy.MaxBytes + 4L * 1024 * 1024)]
        public async Task<IActionResult> UploadListeningAudio(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length < 4 || !string.Equals(Path.GetExtension(file.FileName), ".mp3", StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<UploadedFileResult>.Fail("Vui lòng chọn file nghe .mp3."));

            await using var stream = file.OpenReadStream();
            if (!await HasMp3HeaderAsync(stream, cancellationToken))
                return BadRequest(ApiResponse<UploadedFileResult>.Fail("File nghe không có định dạng MP3 hợp lệ."));

            if (file.Length > ListeningAudioFilePolicy.MaxBytes)
                return BadRequest(ApiResponse<UploadedFileResult>.Fail("File MP3 không được vượt quá 500 MB."));

            await using var audio = file.OpenReadStream();
            if (transcriptions is not null)
            {
                try
                {
                    var result = await transcriptions.UploadAsync(audio, file.FileName, GetCurrentUserId() ?? 0, cancellationToken);
                    result = result with { Url = NormalizeLocalMediaUrl(result.Url) };
                    return Ok(ApiResponse<ListeningAudioUploadResponse>.Success(result));
                }
                catch (ArgumentException ex)
                {
                    return BadRequest(ApiResponse<ListeningAudioUploadResponse>.Fail(ex.Message));
                }
                catch (System.Data.Common.DbException ex) when (ex.SqlState is "42P01" or "42703")
                {
                    return StatusCode(503, ApiResponse<ListeningAudioUploadResponse>.Fail(
                        "Cần cập nhật database cho chức năng nhận dạng audio.", System.Net.HttpStatusCode.ServiceUnavailable,
                        "AUDIO_TRANSCRIPTION_SCHEMA_REQUIRED"));
                }
                catch (InvalidOperationException)
                {
                    return StatusCode(503, ApiResponse<ListeningAudioUploadResponse>.Fail(
                        "Dịch vụ lưu audio chưa được cấu hình đầy đủ.", System.Net.HttpStatusCode.ServiceUnavailable,
                        "AUDIO_STORAGE_NOT_CONFIGURED"));
                }
                catch (Amazon.Runtime.AmazonServiceException ex)
                {
                    var failure = AwsAudioUploadErrors.Create<ListeningAudioUploadResponse>(ex, logger);
                    return StatusCode(failure.StatusCode, failure);
                }
            }
            var uploaded = await fileStorage.UploadAsync(audio, file.FileName, "audio/mpeg", "jlpt-listening", cancellationToken);
            uploaded = uploaded with { Url = NormalizeLocalMediaUrl(uploaded.Url) };
            return Ok(ApiResponse<UploadedFileResult>.Success(uploaded));
        }

        [HttpPost("content-image")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(11L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 11L * 1024 * 1024)]
        public async Task<IActionResult> UploadContentImage(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length < 12)
                return BadRequest(ApiResponse<UploadedFileResult>.Fail("Vui lòng chọn một hình ảnh."));
            if (file.Length > ImportImageFiles.MaxImageBytes)
                return BadRequest(ApiResponse<UploadedFileResult>.Fail("Hình ảnh không được vượt quá 10 MB."));

            await using var stream = file.OpenReadStream();
            var header = new byte[12];
            var read = await stream.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
            string contentType;
            try
            {
                contentType = ImportImageFiles.DetectContentType(header, read, file.FileName);
            }
            catch (InvalidDataException ex)
            {
                return BadRequest(ApiResponse<UploadedFileResult>.Fail(ex.Message));
            }
            await using var uploadStream = file.OpenReadStream();
            var uploaded = await fileStorage.UploadAsync(uploadStream, file.FileName, contentType, "jlpt-images", cancellationToken);
            uploaded = uploaded with { Url = NormalizeLocalMediaUrl(uploaded.Url) };
            return Ok(ApiResponse<UploadedFileResult>.Success(uploaded));
        }

        private string NormalizeLocalMediaUrl(string url) =>
            fileStorage is LocalDevMediaStorageService &&
            url.StartsWith('/') &&
            (Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
             Request.Host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
                ? $"{Request.Scheme}://{Request.Host}{url}"
                : url;

        /// <summary>
        /// Upload file Excel để xem trước (Preview) sự thay đổi và kiểm tra lỗi trước khi nhập chính thức.
        /// </summary>
        /// <param name="file">File Excel (.xlsx, .xls)</param>
        /// <param name="entityType">Tùy chọn: Chọn loại nội dung cụ thể nếu chỉ muốn đọc 1 sheet duy nhất</param>
        /// <param name="audioFiles">Không sử dụng trong Preview; tải media bằng endpoint riêng trước.</param>
        /// <param name="imageFiles">Không sử dụng trong Preview; tải media bằng endpoint riêng trước.</param>
        /// <param name="cancellationToken"></param>
        [HttpPost("preview")]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(typeof(ApiResponse<ImportPreviewResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<ImportPreviewResponse>), StatusCodes.Status400BadRequest)]
        [RequestSizeLimit(270L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 270L * 1024 * 1024)]
        public async Task<IActionResult> Preview(
            IFormFile file,
            [FromQuery] ImportEntityType? entityType,
            CancellationToken cancellationToken,
            [FromForm] List<IFormFile>? audioFiles = null,
            [FromForm] List<IFormFile>? imageFiles = null)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest(ApiResponse<ImportPreviewResponse>.Fail("Vui lòng chọn file Excel để tải lên."));
            }

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (extension is not (".xlsx" or ".xls"))
            {
                return BadRequest(ApiResponse<ImportPreviewResponse>.Fail("Định dạng file không hỗ trợ. Vui lòng tải lên file .xlsx hoặc .xls."));
            }

            if (audioFiles is { Count: > 0 } || imageFiles is { Count: > 0 })
                return BadRequest(ApiResponse<ImportPreviewResponse>.Fail(
                    "Preview không tải media. Hãy tải audio/ảnh bằng endpoint riêng và dùng URL storage trong Excel."));

            await using var stream = file.OpenReadStream();
            var result = await importService.PreviewAsync(stream, file.FileName, entityType, cancellationToken);

            if (!result.IsSuccess)
            {
                return BadRequest(result);
            }

            return Ok(result);
        }

        [HttpPost("workbook-preview")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> PreviewWorkbook(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length == 0 || !string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<WorkbookPreviewResponse>.Fail("Vui lòng chọn file Excel .xlsx."));

            await using var stream = file.OpenReadStream();
            var result = importService.PreviewWorkbook(stream, file.FileName, cancellationToken);
            return StatusCode(result.StatusCode, result);
        }

        [HttpPost("workbook-edit")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> EditWorkbook(IFormFile? file, [FromForm] string? edits, CancellationToken cancellationToken)
        {
            if (file is null || file.Length == 0 || !string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
                return BadRequest(ApiResponse<byte[]>.Fail("Vui lòng chọn file Excel .xlsx."));

            List<WorkbookCellEdit>? changes;
            try
            {
                changes = string.IsNullOrWhiteSpace(edits) ? null : JsonSerializer.Deserialize<List<WorkbookCellEdit>>(edits, WorkbookJson);
            }
            catch (JsonException)
            {
                return BadRequest(ApiResponse<byte[]>.Fail("Danh sách ô Excel đã sửa không hợp lệ."));
            }
            if (changes is not { Count: > 0 })
                return BadRequest(ApiResponse<byte[]>.Fail("Chưa có ô Excel nào được sửa."));

            await using var stream = file.OpenReadStream();
            var result = importService.EditWorkbook(stream, changes, cancellationToken);
            return result.IsSuccess ? File(result.Result!, ExcelContentType, Path.GetFileName(file.FileName))
                : StatusCode(result.StatusCode, result);
        }

        private async Task<string> ResolveImportAudioAsync(ImportAudioFiles resolver, string source, CancellationToken ct)
        {
            try { return await resolver.ResolveAsync(source, ct); }
            catch (Amazon.Runtime.AmazonServiceException ex)
            {
                var failure = AwsAudioUploadErrors.Create<object>(ex, logger);
                throw new InvalidDataException(failure.ErrorMessage);
            }
            catch (ArgumentException ex) { throw new InvalidDataException(ex.Message); }
            catch (InvalidOperationException)
            {
                throw new InvalidDataException("Dịch vụ lưu và nhận dạng audio chưa được cấu hình đầy đủ.");
            }
            catch (HttpRequestException)
            {
                throw new InvalidDataException("Không kết nối được kho audio. Vui lòng thử lại.");
            }
        }

        private async Task<string> UploadLocalMediaAsync(string path, bool isAudio, CancellationToken cancellationToken)
        {
            if (!User.IsInRole("ContentAuthor") && !User.IsInRole("Admin"))
                throw new InvalidDataException("Chỉ Quản lý nội dung hoặc Quản trị viên mới được nhập hình ảnh hoặc âm thanh từ máy chủ.");

            var audioRoot = Environment.GetEnvironmentVariable(isAudio ? "RIKIPATH_IMPORT_AUDIO_ROOT" : "RIKIPATH_IMPORT_IMAGE_ROOT")
                ?? (!isAudio ? Environment.GetEnvironmentVariable("RIKIPATH_IMPORT_AUDIO_ROOT") : null);
            if (string.IsNullOrWhiteSpace(audioRoot) || !Path.IsPathFullyQualified(audioRoot))
                throw new InvalidDataException(isAudio
                    ? "Không tìm thấy MP3. Hãy chọn thư mục hoặc các file MP3 trên web cùng với file Excel."
                    : "Không tìm thấy ảnh. Hãy chọn thư mục hoặc các file ảnh trên web cùng với file Excel.");

            try
            {
                var fullPath = Path.GetFullPath(path, Path.GetFullPath(audioRoot));
                var relative = Path.GetRelativePath(Path.GetFullPath(audioRoot), fullPath);
                if (Path.IsPathRooted(relative) || relative == ".." ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || relative.Contains(':'))
                    throw new InvalidDataException("Đường dẫn file phải nằm trong thư mục import được phép.");
                var extension = Path.GetExtension(fullPath).ToLowerInvariant();
                var contentType = isAudio
                    ? (extension == ".mp3" ? "audio/mpeg" : null)
                    : extension switch { ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", ".gif" => "image/gif", _ => null };
                if (contentType is null)
                    throw new InvalidDataException(isAudio ? "Đường dẫn audio phải trỏ tới file .mp3." : "Ảnh phải là JPG, PNG, WebP hoặc GIF.");

                for (string? entry = fullPath; entry is not null; entry = Path.GetDirectoryName(entry))
                {
                    if ((System.IO.File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Đường dẫn import không được đi qua thư mục hoặc file liên kết.");
                }

                await using var audio = System.IO.File.OpenRead(fullPath);
                if (audio.Length > (isAudio ? 25 * 1024 * 1024 : ImportImageFiles.MaxImageBytes))
                    throw new InvalidDataException(isAudio ? "MP3 tối đa 25 MB." : "Ảnh tối đa 10 MB.");
                if (isAudio && !await HasMp3HeaderAsync(audio, cancellationToken))
                    throw new InvalidDataException("File nghe không có định dạng MP3 hợp lệ.");
                audio.Position = 0;
                if (!isAudio)
                {
                    var header = new byte[12];
                    var read = await audio.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
                    contentType = ImportImageFiles.DetectContentType(header, read, fullPath);
                    audio.Position = 0;
                }

                try
                {
                    if (isAudio && transcriptions is not null)
                        return (await transcriptions.UploadAsync(audio, Path.GetFileName(fullPath),
                            GetCurrentUserId() ?? 0, cancellationToken)).Url;
                    var uploaded = await fileStorage.UploadAsync(audio, Path.GetFileName(fullPath), contentType, isAudio ? "jlpt-listening" : "jlpt-images", cancellationToken);
                    return uploaded.Url;
                }
                catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
                {
                    throw new InvalidDataException("Không tải được file lên kho lưu trữ. Vui lòng thử lại.");
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new InvalidDataException("Không tìm thấy tệp trên máy chủ.");
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                throw new InvalidDataException("Không thể đọc tệp trên máy chủ.");
            }
        }

        private static async Task<bool> HasMp3HeaderAsync(Stream audio, CancellationToken cancellationToken)
        {
            var header = new byte[4];
            if (await audio.ReadAtLeastAsync(header, header.Length, false, cancellationToken) < header.Length)
                return false;

            var hasId3 = header[0] == 'I' && header[1] == 'D' && header[2] == '3' && header[3] is >= 2 and <= 4;
            var hasMp3Frame = header[0] == 0xff && (header[1] & 0xe6) == 0xe2 &&
                (header[1] & 0x18) != 0x08 && (header[2] & 0xf0) != 0xf0 && (header[2] & 0x0c) != 0x0c;
            return hasId3 || hasMp3Frame;
        }

        /// <summary>
        /// Lưu các dòng hợp lệ từ bản xem trước thành bản nháp của tác giả. Với file lớn,
        /// gửi các nhóm dòng tuần tự cùng BatchId; chỉ gửi duyệt khi mọi nhóm đã lưu xong.
        /// </summary>
        /// <param name="request">Danh sách dòng New/Modified do Frontend gửi lên</param>
        /// <param name="cancellationToken"></param>
        [HttpPost("confirm")]
        [RequestSizeLimit(64L * 1024 * 1024)]
        [ProducesResponseType(typeof(ApiResponse<ImportConfirmResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<ImportConfirmResponse>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> Confirm(
            [FromBody] ConfirmImportRequest request,
            CancellationToken cancellationToken)
        {
            var actorUserId = GetCurrentUserId();
            if (actorUserId is null)
            {
                return Unauthorized(ApiResponse<ImportConfirmResponse>.Fail("Không xác định được thông tin người dùng."));
            }

            if (request.AutoApprove)
            {
                if (!User.IsInRole("Admin"))
                    return Forbid();
                request.SubmitForReview = false;
            }

            var result = await importService.ConfirmAsync(request, actorUserId.Value, cancellationToken);

            if (!result.IsSuccess || result.Result is null)
            {
                return BadRequest(result);
            }

            if (request.AutoApprove)
            {
                var publishResult = await PublishBatchCoreAsync(result.Result.BatchId, actorUserId.Value, cancellationToken);
                if (!publishResult.IsSuccess || publishResult.Result is null)
                {
                    return StatusCode(publishResult.StatusCode, ApiResponse<ImportConfirmResponse>.Fail(
                        publishResult.ErrorMessage ?? "Đã lưu dữ liệu nhưng chưa tự động mapping được.",
                        (System.Net.HttpStatusCode)publishResult.StatusCode));
                }

                result.Result.PublishedCount = publishResult.Result.PublishedCount;
                result.Result.AlreadyApprovedCount = publishResult.Result.AlreadyApprovedCount;
                result.Result.PublishFailures = publishResult.Result.Failures;
            }

            return Ok(result);
        }

        /// <summary>
        /// Admin tự động duyệt và mapping toàn bộ một lô nhập liệu (ZIP / Excel) thay vì gửi chờ duyệt.
        /// Hỗ trợ truyền maxItems + excludeIds để xử lý theo từng đợt nhỏ, tránh timeout với lô hàng trăm dòng.
        /// </summary>
        [HttpPost("admin/publish-batch/{batchId:guid}")]
        [Authorize(Roles = "Admin")]
        [ProducesResponseType(typeof(ApiResponse<AdminPublishImportBatchResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<AdminPublishImportBatchResponse>), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> PublishBatch(
            [FromRoute] Guid batchId,
            [FromQuery] int? maxItems = null,
            [FromQuery] string? excludeIds = null,
            CancellationToken cancellationToken = default)
        {
            var adminId = GetCurrentUserId();
            if (adminId is null)
                return Unauthorized(ApiResponse<AdminPublishImportBatchResponse>.Fail("Không xác định được tài khoản Quản trị viên."));

            var excluded = ParseExcludeIds(excludeIds);
            var result = await PublishBatchCoreAsync(batchId, adminId.Value, cancellationToken, maxItems, excluded);
            return StatusCode(result.StatusCode, result);
        }

        private static HashSet<int> ParseExcludeIds(string? excludeIds)
        {
            var result = new HashSet<int>();
            if (string.IsNullOrWhiteSpace(excludeIds)) return result;
            foreach (var part in excludeIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out var id) && id > 0)
                    result.Add(id);
            }
            return result;
        }

        private async Task<ApiResponse<AdminPublishImportBatchResponse>> PublishBatchCoreAsync(
            Guid batchId,
            int adminUserId,
            CancellationToken cancellationToken,
            int? maxItems = null,
            HashSet<int>? excludedIds = null)
        {
            if (manualContent is null || approvalService is null)
                return ApiResponse<AdminPublishImportBatchResponse>.Fail(
                    "Dịch vụ tự động mapping chưa sẵn sàng.", System.Net.HttpStatusCode.ServiceUnavailable);

            var prepared = await manualContent.PrepareBatchForAdminPublishAsync(batchId, cancellationToken);
            if (!prepared.IsSuccess || prepared.Result is null)
                return ApiResponse<AdminPublishImportBatchResponse>.Fail(
                    prepared.ErrorMessage ?? "Không thể chuẩn bị lô nội dung.",
                    (System.Net.HttpStatusCode)prepared.StatusCode);

            var eligibleIds = excludedIds is { Count: > 0 }
                ? prepared.Result.PendingRequestIds.Where(id => !excludedIds.Contains(id)).ToArray()
                : prepared.Result.PendingRequestIds;

            var selectedIds = maxItems is > 0 && eligibleIds.Count > maxItems.Value
                ? eligibleIds.Take(maxItems.Value).ToArray()
                : eligibleIds;

            var published = await approvalService.PublishBatchForAdminAsync(
                batchId,
                selectedIds,
                prepared.Result.TotalCount,
                prepared.Result.AlreadyApprovedCount,
                cancellationToken);

            if (!published.IsSuccess || published.Result is null)
                return published;

            var allExcluded = excludedIds is { Count: > 0 } ? new HashSet<int>(excludedIds) : new HashSet<int>();
            foreach (var failure in published.Result.Failures)
            {
                if (failure.RequestId > 0) allExcluded.Add(failure.RequestId);
            }

            var counts = await manualContent.GetBatchPublishCountsAsync(batchId, allExcluded, cancellationToken);
            published.Result.TotalCount = counts.TotalCount;
            published.Result.RemainingCount = counts.RemainingPendingCount;
            var approvedDelta = Math.Max(0, counts.ApprovedCount - prepared.Result.AlreadyApprovedCount);
            if (approvedDelta > published.Result.PublishedCount)
                published.Result.PublishedCount = approvedDelta;

            if (published.Result.PublishedCount == 0
                && published.Result.AlreadyApprovedCount == 0
                && published.Result.RemainingCount == 0
                && published.Result.Failures.Count > 0)
            {
                return ApiResponse<AdminPublishImportBatchResponse>.Fail(
                    string.Join("; ", published.Result.Failures.Select(f => $"#{f.RequestId}: {f.Reason}")));
            }

            if (counts.RemainingPendingCount == 0 && sidebarNotifier is not null)
            {
                await sidebarNotifier.NotifyUsersAsync([adminUserId], "admin_content_published", cancellationToken);
                await sidebarNotifier.NotifyAdminsAsync("admin_content_published", cancellationToken);
            }

            return published;
        }

        /// <summary>
        /// Trích xuất UserId của người dùng hiện tại từ Claims/Token JWT
        /// </summary>
        private int? GetCurrentUserId()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier) ?? User.FindFirst("sub");
            return int.TryParse(userIdClaim?.Value, out var userId) ? userId : null;
        }
    }
}
