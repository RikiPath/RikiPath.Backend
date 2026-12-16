using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RikiPath.Application.Exceptions;
using AiRuntimeSettings = RikiPath.Domain.AiRuntimeSettings;
using OpenAiSettings = RikiPath.Domain.OpenAiSettings;

namespace RikiPath.Infrastructure.Clients;

/// <summary>Shared OpenAI transport. Never falls back to another provider or another API key.</summary>
public sealed class OpenAiClient(
    HttpClient http,
    IOptions<OpenAiSettings> options,
    ILogger<OpenAiClient>? logger = null,
    IOptions<AiRuntimeSettings>? runtimeOptions = null)
{
    public OpenAiSettings Settings => options.Value;
    public AiRuntimeSettings RuntimeSettings => runtimeOptions?.Value ?? new AiRuntimeSettings();

    public HttpRequestMessage CreateRequest(string path, HttpContent content)
    {
        if (string.IsNullOrWhiteSpace(Settings.ApiKey))
            throw new AiServiceException("Thiếu OpenAI API key. Cấu hình OpenAI:ApiKey hoặc OPENAI_API_KEY trên máy chủ.");
        if (!Uri.TryCreate(Settings.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var root) ||
            root.Scheme != Uri.UriSchemeHttps)
            throw new AiServiceException("OpenAI:BaseUrl phải là URL HTTPS hợp lệ.");
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(root, path)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Settings.ApiKey);
        return request;
    }

    public async Task<(string Text, int TotalTokens)> CompleteAsync(
        string model, string systemPrompt, object userContent, bool json, CancellationToken cancellationToken,
        string? reasoningEffort = null, int? maxOutputTokens = null)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userContent }
            },
            ["max_completion_tokens"] = maxOutputTokens ?? Settings.MaxOutputTokens,
            ["store"] = false
        };
        if (json) payload["response_format"] = new { type = "json_object" };
        if (!string.IsNullOrWhiteSpace(reasoningEffort)) payload["reasoning_effort"] = reasoningEffort;
        using var request = CreateRequest("chat/completions", JsonContent.Create(payload));
        logger?.LogInformation("Sending OpenAI completion. Model={Model}", model);
        var raw = await SendAsync(request, cancellationToken);
        try
        {
            using var document = JsonDocument.Parse(raw);
            var choice = document.RootElement.GetProperty("choices")[0];
            if (choice.TryGetProperty("finish_reason", out var finish) && finish.GetString() == "length")
                throw new AiServiceException("OpenAI đã chạm giới hạn token. Tăng OpenAI:MaxOutputTokens hoặc giảm nội dung yêu cầu.");
            var message = choice.GetProperty("message");
            if (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String)
                throw new AiServiceException("OpenAI từ chối xử lý yêu cầu này.");
            var text = message.GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(text)) throw new AiServiceException("OpenAI trả về nội dung rỗng.");
            if (json)
            {
                using var result = JsonDocument.Parse(text);
                if (result.RootElement.ValueKind != JsonValueKind.Object)
                    throw new AiServiceException("OpenAI không trả về JSON object hợp lệ.");
            }
            var tokens = document.RootElement.TryGetProperty("usage", out var usage) &&
                         usage.TryGetProperty("total_tokens", out var total) ? total.GetInt32() : 0;
            return (text, tokens);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AiServiceException("Không đọc được phản hồi OpenAI hợp lệ.", ex);
        }
    }

    public async Task<string> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, Settings.TimeoutSeconds)));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            var requestId = response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null;
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            string? errorCode = null;
            string? errorType = null;
            if (!response.IsSuccessStatusCode)
                (errorCode, errorType) = ReadErrorMetadata(body);
            logger?.Log(response.IsSuccessStatusCode ? LogLevel.Information : LogLevel.Warning,
                "OpenAI HTTP response. Host={Host} Status={Status} OpenAiRequestId={OpenAiRequestId} ErrorCode={ErrorCode} ErrorType={ErrorType} RetryAfter={RetryAfter}",
                request.RequestUri?.Host, (int)response.StatusCode, requestId, errorCode, errorType,
                response.Headers.RetryAfter?.ToString());
            if (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.PaymentRequired)
                throw new AiQuotaExceededException(QuotaErrorMessage(errorCode, errorType));
            if (!response.IsSuccessStatusCode)
                throw new AiServiceException($"OpenAI API trả về lỗi {(int)response.StatusCode}. Kiểm tra API key, quyền truy cập model và cấu hình tài khoản.");
            return body;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiServiceException("OpenAI phản hồi quá thời gian chờ. Có thể điều chỉnh OpenAI:TimeoutSeconds.");
        }
    }

    private static (string? Code, string? Type) ReadErrorMetadata(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
                return (null, null);
            return (ReadSafeField(error, "code"), ReadSafeField(error, "type"));
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? ReadSafeField(JsonElement error, string name)
    {
        if (!error.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        var text = value.GetString();
        return text is { Length: > 0 and <= 80 } && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            ? text : null;
    }

    private static string QuotaErrorMessage(string? code, string? type)
    {
        if (code == "rate_limit_exceeded" || type == "rate_limit_exceeded")
            return "OpenAI đang giới hạn tốc độ yêu cầu hoặc số token. Vui lòng chờ rồi thử lại và kiểm tra giới hạn RPM/TPM của model trong project.";
        if (code == "credit_balance_exhausted")
            return "Số dư OpenAI API của tổ chức dùng API key này đã hết. Kiểm tra số dư API của đúng tổ chức.";
        if (code == "project_spend_limit_exceeded")
            return "Project OpenAI dùng API key này đã chạm giới hạn chi tiêu. Kiểm tra giới hạn chi tiêu của project.";
        if (code == "organization_spend_limit_exceeded" || code == "organization_usage_limit_exceeded")
            return "Tổ chức OpenAI dùng API key này đã chạm hạn mức sử dụng hoặc chi tiêu. Kiểm tra Limits và Billing của tổ chức.";
        if (code == "insufficient_quota" || type == "insufficient_quota")
            return "OpenAI API báo không còn hạn mức khả dụng. Kiểm tra số dư, Billing và giới hạn chi tiêu của đúng project và tổ chức.";
        return "OpenAI trả về lỗi 429 hoặc 402. Kiểm tra giới hạn tốc độ, số dư API và giới hạn chi tiêu của project dùng API key này.";
    }
}
