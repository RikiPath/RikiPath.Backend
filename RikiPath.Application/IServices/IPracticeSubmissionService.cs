using RikiPath.Application.Requests.Practice;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Practice;

namespace RikiPath.Application.IServices
{
    /// <summary>Lưu bài luyện tập, trả điểm Writing hoặc nhận xét Speaking và cho phép xem/đánh giá lại.</summary>
    public interface IPracticeSubmissionService
    {
        Task<ApiResponse<SubmitPracticeResponse>> SubmitAsync(
            SubmitPracticeRequest request, CancellationToken cancellationToken);

        Task<ApiResponse<PracticeSubmissionDetailResponse>> GetByIdAsync(
            int submissionId, CancellationToken cancellationToken);

        Task<ApiResponse<List<PracticeSubmissionSummaryResponse>>> GetMyHistoryAsync(
            CancellationToken cancellationToken);

        /// <summary>Đánh giá lại bài đã nộp; cập nhật phản hồi hiện tại khi AI tạo kết quả mới.</summary>
        Task<ApiResponse<SubmitPracticeResponse>> RegradeAsync(
            int submissionId, CancellationToken cancellationToken);
    }
}
