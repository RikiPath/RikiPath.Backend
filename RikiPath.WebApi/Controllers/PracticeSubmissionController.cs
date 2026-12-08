using Microsoft.AspNetCore.Authorization;
using RikiPath.Application.Services;
using RikiPath.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Practice;


namespace RikiPath.WebApi.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PracticeSubmissionController(IPracticeSubmissionService practiceSubmissionService, SubscriptionAccessService subscriptions) : ControllerBase
    {
        /// <summary>
        /// Nộp bài luyện tập (bài tự luận hoặc ảnh) để lưu và (nếu có) yêu cầu chấm tự động.
        /// </summary>
        /// <remarks>
        /// - Màn hình sử dụng: Màn hình nộp bài luyện tập (Practice / Submission) trong ứng dụng Learner.
        /// - Luồng nghiệp vụ: API lưu bài nộp rồi có thể gọi AI. Writing trả điểm và nhận xét; Speaking chỉ trả nhận xét phát âm, ngữ pháp, từ vựng khi có dữ liệu tương ứng.
        /// - Lưu ý cho FE: Yêu cầu Bearer Token. Đặt gradeWithAi=false để lưu Writing/Speaking trước; dùng submissionId để xem hoặc đánh giá lại sau.
        /// </remarks>
        /// <param name="request">Yêu cầu nộp bài Writing/Speaking/Kanji theo SubmitPracticeRequest.</param>
        /// <param name="cancellationToken">Token hủy request (Optional).</param>
        /// <response code="200">Thành công: Trả về kết quả nộp bài và (nếu có) kết quả chấm/feedback.</response>
        /// <response code="400">Dữ liệu không hợp lệ: Thiếu PracticeId hoặc không có nội dung nộp.</response>
        /// <response code="401">Chưa xác thực: Thiếu hoặc sai Bearer Token.</response>
        /// <response code="403">Không có quyền: Tài khoản không có role Learner.</response>
        /// <response code="422">Bị từ chối do giới hạn (ví dụ hết quota AI cho ngày hôm nay).</response>
        /// <response code="500">Lỗi server hoặc lỗi dịch vụ chấm (AI) bên thứ ba.</response>
        [HttpPost("submit")]
        [Authorize(Roles = "Learner,Mentor")]
        public async Task<IActionResult> Submit([FromBody] SubmitPracticeRequest request, CancellationToken cancellationToken)
        {

            var result = request.GradeWithAi && (request.Type == SubmissionType.Writing ||
                request.Type == SubmissionType.Speaking && !string.IsNullOrWhiteSpace(request.TextContent))
                ? await subscriptions.UseAiAsync(request.Type == SubmissionType.Speaking ? "speaking" : "writing", () => practiceSubmissionService.SubmitAsync(request, cancellationToken),
                    cancellationToken, value => value?.Grading is not null)
                : await practiceSubmissionService.SubmitAsync(request, cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        /// <summary>
        /// Lấy chi tiết một bài nộp theo ID.
        /// </summary>
        /// <remarks>
        /// - Màn hình sử dụng: Màn hình xem chi tiết nộp bài hoặc modal chi tiết kết quả chấm.
        /// - Luồng nghiệp vụ: Trả về nội dung đã lưu, đề bài/câu mẫu, điểm Writing hoặc nhận xét Speaking hiện tại. Không gọi AI nữa.
        /// - Lưu ý cho FE: Yêu cầu Bearer Token. Nếu bài không thuộc người dùng và user không phải admin, trả 403/404 tuỳ chính sách.
        /// </remarks>
        /// <param name="submissionId">ID của bài nộp (Required).</param>
        /// <param name="cancellationToken">Token hủy request (Optional).</param>
        /// <response code="200">Thành công: Trả về chi tiết bài nộp (including grading, feedback).</response>
        /// <response code="401">Chưa xác thực: Thiếu Bearer Token.</response>
        /// <response code="403">Không có quyền truy cập bài này (nếu bài thuộc user khác).</response>
        /// <response code="404">Không tìm thấy bài nộp với submissionId này.</response>
        /// <response code="500">Lỗi server khi đọc dữ liệu.</response>
        [HttpGet("{submissionId:int}")]
        [Authorize]
        public async Task<IActionResult> GetById(int submissionId, CancellationToken cancellationToken)
        {

            var result = await practiceSubmissionService.GetByIdAsync(submissionId, cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        /// <summary>
        /// Lấy lịch sử nộp bài của người dùng hiện tại.
        /// </summary>
        /// <remarks>
        /// - Màn hình sử dụng: Màn hình Lịch sử luyện tập / My Submissions.
        /// - Luồng nghiệp vụ: Truy vấn các bài đã lưu của người dùng hiện tại, mới nhất trước.
        /// - Lưu ý cho FE: Yêu cầu Bearer Token. Dùng ID trong danh sách để gọi API chi tiết.
        /// </remarks>
        /// <param name="cancellationToken">Token hủy request (Optional).</param>
        /// <response code="200">Thành công: Trả về danh sách nộp bài (có thể kèm metadata phân trang).</response>
        /// <response code="401">Chưa xác thực: Thiếu Bearer Token.</response>
        /// <response code="500">Lỗi server khi truy vấn lịch sử.</response>
        [HttpGet("my-history")]
        [Authorize(Roles = "Learner,Mentor")]
        public async Task<IActionResult> GetMyHistory(CancellationToken cancellationToken)
        {

            var result = await practiceSubmissionService.GetMyHistoryAsync(cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        /// <summary>
        /// Yêu cầu chấm lại một nộp bài (regrade) bởi hệ thống/AI.
        /// </summary>
        /// <remarks>
        /// - Màn hình sử dụng: Tính năng Regrade trên chi tiết nộp bài (Learner).
        /// - Luồng nghiệp vụ: Gọi AI đánh giá lại bài đã lưu, dùng ngữ cảnh đề bài/câu mẫu nếu có và cập nhật phản hồi hiện tại khi thành công.
        /// - Lưu ý cho FE: Yêu cầu Bearer Token (Role = Learner). Thao tác có thể mất vài giây (nếu chấm đồng bộ) hoặc trả nhanh + gửi thông báo khi hoàn tất (nếu chấm bất đồng bộ). FE nên hiển thị trạng thái "Đang chấm lại" sau khi gọi.
        /// </remarks>
        /// <param name="submissionId">ID của bài nộp cần chấm lại (Required).</param>
        /// <param name="cancellationToken">Token hủy request (Optional).</param>
        /// <response code="200">Yêu cầu chấm lại đã được nhận/hoàn tất: Trả về trạng thái mới hoặc kết quả.</response>
        /// <response code="400">Dữ liệu không hợp lệ: submissionId không hợp lệ hoặc bài chưa trong trạng thái cho phép regrade.</response>
        /// <response code="401">Chưa xác thực: Thiếu Bearer Token.</response>
        /// <response code="403">Không có quyền: Người dùng không sở hữu bài hoặc không được phép regrade.</response>
        /// <response code="404">Không tìm thấy bài nộp tương ứng.</response>
        /// <response code="429">Bị giới hạn: Regrade bị chặn do quota hoặc giới hạn tốc độ.</response>
        /// <response code="500">Lỗi server hoặc lỗi dịch vụ chấm (AI) bên thứ ba.</response>
        [HttpPost("{submissionId:int}/regrade")]
        [Authorize(Roles = "Learner,Mentor")]
        public async Task<IActionResult> Regrade(int submissionId, CancellationToken cancellationToken)
        {

            var submission = await practiceSubmissionService.GetByIdAsync(submissionId, cancellationToken);
            if (!submission.IsSuccess)
                return StatusCode(submission.StatusCode, submission);
            var feature = submission.Result?.Type == SubmissionType.Speaking ? "speaking" : "writing";
            var result = await subscriptions.UseAiAsync(feature, () => practiceSubmissionService.RegradeAsync(submissionId, cancellationToken),
                cancellationToken, value => value?.Grading is not null);
            return StatusCode((int)result.StatusCode, result);
        }
    }
}
