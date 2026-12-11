using RikiPath.Application.IClients;
using RikiPath.Application.IServices;

namespace RikiPath.Infrastructure.Clients;

public sealed class OpenAiLearningPathClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiLearningPathClient
{
    private const int ShortPathMaxOutputTokens = 6000;

    public async Task<string> GenerateLearningPathJsonAsync(int userId, string prompt, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.LearningPath, cancellationToken);
        var result = await client.CompleteAsync(client.Settings.LearningPathModel,
            "Bạn là cố vấn ôn luyện JLPT cho người Việt. Phân tích riêng từ vựng, Kanji, ngữ pháp, đọc hiểu và nghe hiểu theo bằng chứng từng cấp độ được cung cấp. " +
            "Kanji là một kỹ năng riêng. Không tự nâng cấp độ hoặc suy từ điểm tổng. " +
            "Chỉ dùng dữ liệu hồ sơ, kết quả đánh giá, tiêu chí admin và số lượng bài khả dụng được cung cấp. Không tạo tên bài hay lesson ID; backend sẽ chọn bài cụ thể. " +
            "Phân bổ số bài cho từng kỹ năng theo từng ngày dựa trên khoảng cách tới mục tiêu, tiêu chí admin, thời lượng học và số bài khả dụng. " +
            "Chỉ trả về JSON object gồm lịch theo ngày và số lượng bài theo năm kỹ năng đúng schema trong yêu cầu. Không trả nhận xét hay nội dung văn xuôi; backend sẽ tạo phần hiển thị và chọn bài cụ thể.", prompt, true, cancellationToken,
            reasoningEffort: SupportsReasoning(client.Settings.LearningPathModel) ? client.Settings.LearningPathReasoningEffort : null,
            maxOutputTokens: Math.Min(client.Settings.LearningPathMaxOutputTokens, ShortPathMaxOutputTokens));
        await quota.RecordUsageAsync(userId, AiFeature.LearningPath, result.TotalTokens, cancellationToken);
        return result.Text;
    }

    private static bool SupportsReasoning(string model) => model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("gpt-6", StringComparison.OrdinalIgnoreCase) || model.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("o4", StringComparison.OrdinalIgnoreCase);
}

public sealed class OpenAiGradingClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiGradingClient
{
    public async Task<string> GradeSubmissionJsonAsync(int userId, string promptText, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var result = await client.CompleteAsync(client.Settings.GradingModel,
            "Bạn là giám khảo tiếng Nhật theo rubric JLPT. Chỉ trả JSON object hợp lệ đúng schema được yêu cầu.",
            promptText, true, cancellationToken);
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken);
        return result.Text;
    }
}

public sealed class OpenAiContentAuthoringClient(OpenAiClient client) : IAiContentAuthoringClient
{
    public async Task<string> GenerateContentJsonAsync(int userId, string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        => (await client.CompleteAsync(client.Settings.ContentModel, systemPrompt + "\nChỉ trả JSON object hợp lệ.", userPrompt, true, cancellationToken)).Text;
}

public sealed class OpenAiEssayGradingClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiEssayGradingClient
{
    public async Task<string> GenerateGradingJsonAsync(int userId, string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var result = await client.CompleteAsync(client.Settings.GradingModel,
            systemPrompt + "\nChỉ trả JSON object hợp lệ.", userPrompt, true, cancellationToken);
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken);
        return result.Text;
    }

    public async Task<string> GenerateGradingJsonAsync(int userId, string systemPrompt, string userPrompt,
        CancellationToken cancellationToken, int maxOutputTokens)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var result = await client.CompleteAsync(client.Settings.GradingModel,
            systemPrompt + "\nChỉ trả JSON object hợp lệ.", userPrompt, true,
            cancellationToken, maxOutputTokens: Math.Clamp(maxOutputTokens, 1, 8000));
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken);
        return result.Text;
    }
}

public sealed class OpenAiContentReviewClient(OpenAiClient client) : IAiContentReviewClient
{
    public async Task<string> ReviewContentJsonAsync(int userId, string prompt, CancellationToken cancellationToken)
        => (await client.CompleteAsync(client.Settings.ReviewModel,
            "Kiểm tra nội dung học tiếng Nhật theo yêu cầu. Chỉ trả JSON object hợp lệ đúng schema được cung cấp.", prompt, true, cancellationToken)).Text;
}

// Retain the existing application interface so essay upload callers stay compatible.
public sealed class OpenAiOcrClient(OpenAiClient client) : IAiOcrClient
{
    public async Task<string?> ScanHandwritingAsync(string prompt, string base64Image, string mimeType, CancellationToken cancellationToken = default)
    {
        if (mimeType is not ("image/png" or "image/jpeg" or "image/webp" or "image/gif"))
            throw new ArgumentException("Ảnh OCR phải là PNG, JPEG, WEBP hoặc GIF.", nameof(mimeType));
        return (await client.CompleteAsync(client.Settings.OcrModel,
            "Bạn đọc chữ viết tay tiếng Nhật. Thực hiện đúng định dạng đầu ra được yêu cầu. Không tự sửa hoặc bịa văn bản trong ảnh.",
            new object[]
            {
                new { type = "text", text = prompt },
                new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64Image}" } }
            }, false, cancellationToken)).Text;
    }
}
