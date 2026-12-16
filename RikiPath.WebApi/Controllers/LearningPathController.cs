using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using RikiPath.Application.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.LearningPath;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.LearningPaths;

namespace RikiPath.WebApi.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Learner")]
    public class LearningPathController(
        ILearningPathService learningPathService,
        SubscriptionAccessService subscriptions,
        IClaimService claimService,
        ILearnerSetupStateService setupStateService,
        LearningPathGenerationTracker generationTracker) : ControllerBase
    {
        private static readonly ConcurrentDictionary<int, Task<ApiResponse<LearningPathResponse>>> InFlightGenerations = new();

        /// <summary>
        /// Server-owned budget for one generation. A plan needs one AI call per 30 days (up to 25 for a
        /// 730-day plan, each bounded by the provider timeout), so the old fixed 3 minutes cancelled
        /// most multi-month plans. Leaving the page never shortens this budget.
        /// </summary>
        private static readonly TimeSpan GenerationBudget = TimeSpan.FromMinutes(10);

        private async Task<IActionResult?> ValidateAiPrerequisiteAsync(
            int userId,
            int? requestedTargetLevelId,
            CancellationToken cancellationToken)
        {
            var setupState = await setupStateService.ResolveForUserAsync(userId, includeProgress: false, cancellationToken);
            if (setupState is null)
                return StatusCode(StatusCodes.Status404NotFound, ApiResponse<LearningPathResponse>.NotFound("Không tìm thấy người dùng."));

            var missing = new List<(string Label, string ErrorCode, System.Net.HttpStatusCode StatusCode)>();

            // Never allow request body level IDs to bypass confirmed Learning Goal prerequisite.
            if (!setupState.HasConfirmedGoal)
            {
                missing.Add((
                    "mục tiêu học tập JLPT (cấp độ bắt đầu và mục tiêu N5–N2)",
                    "LEARNING_PATH_GOAL_REQUIRED",
                    System.Net.HttpStatusCode.BadRequest));
            }

            if (requestedTargetLevelId.HasValue && requestedTargetLevelId != setupState.TargetJlptLevelId)
            {
                var hasPlacementForTarget = await setupStateService.HasValidCompletedPlacementForTargetAsync(
                    userId, requestedTargetLevelId.Value, cancellationToken);
                if (!hasPlacementForTarget)
                {
                    missing.Add((
                        "kết quả bài đánh giá năng lực (Placement) hợp lệ cho cấp độ mục tiêu đã chọn",
                        "LEARNING_PATH_PLACEMENT_REQUIRED",
                        System.Net.HttpStatusCode.Conflict));
                }
            }
            else if (!setupState.AiRoadmapEligible)
            {
                var errorCode = setupState.PlacementCompatibilityStatus == "INSUFFICIENT_FOR_TARGET"
                    ? "PLACEMENT_INSUFFICIENT_FOR_TARGET"
                    : "LEARNING_PATH_PLACEMENT_REQUIRED";
                var label = setupState.PlacementCompatibilityStatus == "INSUFFICIENT_FOR_TARGET"
                    ? "dữ liệu bài đánh giá năng lực đủ cho cấp độ mục tiêu (cần làm thêm bài đánh giá bổ sung)"
                    : !string.IsNullOrWhiteSpace(setupState.TargetJlptLevelName)
                        ? $"kết quả bài đánh giá năng lực (Placement) hợp lệ cho mục tiêu {setupState.TargetJlptLevelName}"
                        : "kết quả bài đánh giá năng lực (Placement) hợp lệ";
                missing.Add((label, errorCode, System.Net.HttpStatusCode.Conflict));
            }

            if (missing.Count == 0)
                return null;

            var labels = missing.Select(item => item.Label).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var primary = missing[0];
            var fail = ApiResponse<LearningPathResponse>.Fail(
                LearningPathService.FormatMissingInputsMessage(labels),
                labels.Count == 1 ? primary.StatusCode : System.Net.HttpStatusCode.BadRequest,
                errorCode: labels.Count == 1 ? primary.ErrorCode : "LEARNING_PATH_MISSING_INPUTS",
                errors: labels);
            return StatusCode((int)fail.StatusCode, fail);
        }
        /// <summary>Lấy lộ trình học gần nhất đã được tạo cho Learner hiện tại.</summary>
        /// <remarks>Không tự gọi AI. Result là null khi người học chưa từng tạo lộ trình.</remarks>
        [HttpGet("latest")]
        public async Task<IActionResult> GetLatest(CancellationToken cancellationToken)
        {
            var response = await learningPathService.GetLatestLearningPathAsync(cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>Lấy lộ trình ACTIVE; tương đương GET /latest.</summary>
        [HttpGet("active")]
        public async Task<IActionResult> GetActive(CancellationToken cancellationToken)
        {
            var response = await learningPathService.GetLatestLearningPathAsync(cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>Bắt đầu hoặc tiếp tục một ngày đang được mở trong lộ trình ACTIVE.</summary>
        [HttpPost("active/days/{day:int}/start")]
        public async Task<IActionResult> StartActiveDay(int day, CancellationToken cancellationToken)
        {
            var response = await learningPathService.StartActiveDayAsync(day, cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>Đánh dấu ngày học hoàn thành để mở ngày tiếp theo.</summary>
        [HttpPost("active/days/{day:int}/complete")]
        public async Task<IActionResult> CompleteActiveDay(int day, CancellationToken cancellationToken)
        {
            var response = await learningPathService.CompleteActiveDayAsync(day, cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>Lịch sử lộ trình của Learner, gồm ACTIVE và SUPERSEDED.</summary>
        [HttpGet("history")]
        public async Task<IActionResult> GetHistory(CancellationToken cancellationToken)
        {
            var response = await learningPathService.GetHistoryAsync(cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>Xem trước thay đổi cấp độ mà không thay thế lộ trình đang ACTIVE.</summary>
        [HttpPost("preview")]
        public async Task<IActionResult> Preview([FromBody] PreviewLearningPathRequest request, CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var prereqError = await ValidateAiPrerequisiteAsync(
                userId, request?.TargetCertificateLevelId ?? request?.TargetJlptLevelId, cancellationToken);
            if (prereqError is not null) return prereqError;

            if (InFlightGenerations.ContainsKey(userId) ||
                generationTracker.Get(userId).State == LearningPathGenerationStates.Running)
            {
                var busy = ApiResponse<LearningPathResponse>.Fail(
                    "Riki đang tạo lộ trình cho bạn. Vui lòng đợi lần tạo hiện tại hoàn tất.",
                    System.Net.HttpStatusCode.Conflict, errorCode: "LEARNING_PATH_GENERATION_IN_PROGRESS", retryable: true);
                return StatusCode((int)busy.StatusCode, busy);
            }

            // Preview stays bound to the caller's request: leaving the page cancels it and refunds the credit.
            generationTracker.Start(userId, "preview", continuesWhenClientLeaves: false);
            var operationStarted = false;
            try
            {
                var response = await subscriptions.UseAiAsync("learning_path",
                    () =>
                    {
                        operationStarted = true;
                        return learningPathService.PreviewLearningPathAsync(request!, cancellationToken);
                    },
                    cancellationToken);
                RecordOutcome(userId, response, operationStarted);
                return StatusCode((int)response.StatusCode, response);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // UseAiAsync's refund ran before this exception reached us.
                generationTracker.Fail(userId, "LEARNING_PATH_CANCELLED",
                    "Yêu cầu xem trước đã dừng vì bạn rời trang.", creditsPreserved: true);
                throw;
            }
            catch (Exception)
            {
                generationTracker.Fail(userId, "LEARNING_PATH_UNEXPECTED_ERROR", UnexpectedErrorMessage, creditsPreserved: null);
                throw;
            }
        }

        /// <summary>Trạng thái thật của lần tạo lộ trình AI gần nhất trên server (dùng để hiển thị tiến trình và khôi phục sau khi tải lại trang).</summary>
        /// <remarks>
        /// Chỉ phản ánh công việc server đã thực sự làm: bước hiện tại và số đợt 30 ngày AI đã hoàn tất.
        /// Trạng thái nằm trong bộ nhớ của API: khởi động lại server sẽ trả về "idle".
        /// </remarks>
        [HttpGet("generation-status")]
        public IActionResult GetGenerationStatus()
        {
            var userId = claimService.GetUserClaim().Id;
            return Ok(ApiResponse<LearningPathGenerationStatusResponse>.Success(generationTracker.Get(userId)));
        }

        /// <summary>Xác nhận preview và kích hoạt atomically; retry cùng ID trả lại bản ACTIVE.</summary>
        [HttpPost("previews/{previewId:int}/confirm")]
        public async Task<IActionResult> Confirm(int previewId, CancellationToken cancellationToken)
        {
            var response = await learningPathService.ConfirmPreviewAsync(previewId, cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>Hủy preview; không thay đổi lộ trình hiện tại.</summary>
        [HttpDelete("previews/{previewId:int}")]
        public async Task<IActionResult> Cancel(int previewId, CancellationToken cancellationToken)
        {
            var response = await learningPathService.CancelPreviewAsync(previewId, cancellationToken);
            return StatusCode((int)response.StatusCode, response);
        }

        /// <summary>
        /// Tạo đề xuất lộ trình học cá nhân hóa bằng AI cho người dùng.
        /// </summary>
        /// <remarks>
        /// Màn hình sử dụng: Màn hình tạo lộ trình học cá nhân (Learning Path) trên app Learner.
        /// 
        /// Luồng xử lý: API gọi dịch vụ AI ngầm để sinh đề xuất dựa trên trình độ/mục tiêu của người học (theo ngày, tích hợp tùy chọn từ vựng, kanji, ngữ pháp), lưu vào CSDL và trả về kết quả.
        /// 
        /// Lưu ý cho FE: Yêu cầu Bearer Token (Role = Learner). AI lập một chặng ôn tối đa 7 ngày; FE cần hiển thị trạng thái đang tạo.
        /// </remarks>
        /// <param name="request">Loại chứng chỉ/cấp độ, ngày thi, số phút cố định hoặc min/max và horizon; trường bỏ trống dùng hồ sơ hiện tại.</param>
        /// <param name="cancellationToken">Token hủy request (Optional).</param>
        /// <response code="200">Thành công: Trả về lộ trình học tập được thiết kế bởi AI.</response>
        /// <response code="400">Yêu cầu không hợp lệ: Thiếu thông tin profile hoặc định dạng JSON không đúng.</response>
        /// <response code="401">Chưa xác thực: Thiếu Bearer Token.</response>
        /// <response code="403">Không có quyền: Token không có role Learner.</response>
        /// <response code="429">Bị từ chối do vượt quá hạn ngạch gọi AI (Too Many Requests / Quota Exceeded).</response>
        /// <response code="500">Lỗi server hoặc dịch vụ AI không phản hồi.</response>
        [HttpPost("generate")]
        public async Task<IActionResult> Generate(
            [FromBody] GenerateLearningPathRequest request,
            CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var prereqError = await ValidateAiPrerequisiteAsync(
                userId, request?.TargetCertificateLevelId ?? request?.TargetJlptLevelId, cancellationToken);
            if (prereqError is not null) return prereqError;

            if (InFlightGenerations.TryGetValue(userId, out var existingTask))
            {
                var sharedResponse = await existingTask.WaitAsync(cancellationToken);
                return StatusCode((int)sharedResponse.StatusCode, sharedResponse);
            }

            var tcs = new TaskCompletionSource<ApiResponse<LearningPathResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!InFlightGenerations.TryAdd(userId, tcs.Task))
            {
                if (InFlightGenerations.TryGetValue(userId, out var racedTask))
                {
                    var sharedResponse = await racedTask.WaitAsync(cancellationToken);
                    return StatusCode((int)sharedResponse.StatusCode, sharedResponse);
                }
            }

            generationTracker.Start(userId, "generate", continuesWhenClientLeaves: true);
            var operationStarted = false;
            // Detach the AI work from the caller's token: closing the tab, a client timeout or a second
            // coalesced caller never aborts it. The server-owned budget is the only cancellation source.
            using var serverBudgetCts = new CancellationTokenSource(GenerationBudget);
            ApiResponse<LearningPathResponse> response;
            try
            {
                response = await subscriptions.UseAiAsync("learning_path",
                    () =>
                    {
                        operationStarted = true;
                        return learningPathService.GenerateLearningPathAsync(request!, serverBudgetCts.Token);
                    },
                    serverBudgetCts.Token);
                RecordOutcome(userId, response, operationStarted);
            }
            catch (OperationCanceledException) when (serverBudgetCts.IsCancellationRequested)
            {
                // UseAiAsync refunds the reservation in its finally block before this exception reaches us;
                // a refund failure would have surfaced as a different exception instead.
                response = ApiResponse<LearningPathResponse>.Fail(
                    "Riki cần nhiều thời gian hơn dự kiến nên đã dừng lần tạo này. Lộ trình chưa được lưu. Vui lòng thử lại sau ít phút.",
                    System.Net.HttpStatusCode.GatewayTimeout, errorCode: "LEARNING_PATH_AI_TIMEOUT", retryable: true);
                generationTracker.Fail(userId, response.ErrorCode, response.ErrorMessage, creditsPreserved: true);
            }
            catch (Exception ex)
            {
                generationTracker.Fail(userId, "LEARNING_PATH_UNEXPECTED_ERROR", UnexpectedErrorMessage, creditsPreserved: null);
                tcs.TrySetException(ex);
                InFlightGenerations.TryRemove(new KeyValuePair<int, Task<ApiResponse<LearningPathResponse>>>(userId, tcs.Task));
                throw;
            }

            tcs.TrySetResult(response);
            InFlightGenerations.TryRemove(new KeyValuePair<int, Task<ApiResponse<LearningPathResponse>>>(userId, tcs.Task));
            return StatusCode((int)response.StatusCode, response);
        }

        private const string UnexpectedErrorMessage = "Đã xảy ra lỗi ngoài dự kiến khi tạo lộ trình. Vui lòng thử lại sau.";

        private void RecordOutcome(int userId, ApiResponse<LearningPathResponse> response, bool operationStarted)
        {
            if (response.IsSuccess)
            {
                generationTracker.Succeed(userId, response.Result?.PathId);
                return;
            }

            // operationStarted: a credit was reserved (or the feature is free) and UseAiAsync has already
            // refunded it before returning this failure. Otherwise no credit was ever taken.
            generationTracker.Fail(userId, response.ErrorCode, response.ErrorMessage,
                creditsPreserved: operationStarted ? true : null);
        }
    }
}
