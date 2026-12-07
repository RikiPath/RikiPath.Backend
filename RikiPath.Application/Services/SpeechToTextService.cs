using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.SpeechToText;
using RikiPath.Domain;
using System;
using System.Net;

namespace RikiPath.Application.Services
{
    public class SpeechToTextService(IAzureSpeechClient azureSpeechClient, AppSettings appSettings, ILogger<SpeechToTextService> logger,
        ITranscribeSpeechClient transcribeClient, ISpeechRecognitionClient? speechClient = null,
        IFileStorageService? fileStorage = null, IClaimService? claims = null) : ISpeechToTextService
    {
        private const int TokenLifetimeSeconds = 600;

        public async Task<string> ConvertAudioToTextAsync(IFormFile audioFile, CancellationToken cancellationToken = default)
            => (await ConvertAndSaveAudioAsync(audioFile, cancellationToken)).Transcript;

        public async Task<RecordedSpeechResult> ConvertAndSaveAudioAsync(
            IFormFile audioFile, CancellationToken cancellationToken = default)
        {
            if (speechClient is null)
                throw new InvalidOperationException("Dịch vụ nhận dạng âm thanh chưa được cấu hình.");

            var contentType = await DetectAudioContentTypeAsync(audioFile, cancellationToken);
            var audioUrl = await SaveAudioAsync(audioFile, contentType, cancellationToken);
            if (audioUrl.StartsWith("s3://", StringComparison.Ordinal))
            {
                var result = await speechClient.TranscribeFromUrlAsync(audioUrl, cancellationToken);
                return new(result.TranscribedText, audioUrl);
            }

            var extension = HomeworkAudioFormat.Extension(contentType);
            if (string.IsNullOrWhiteSpace(extension))
            {
                var fileExt = Path.GetExtension(audioFile.FileName)?.ToLowerInvariant();
                extension = fileExt is ".wav" or ".mp3" or ".m4a" or ".mp4" or ".webm" ? fileExt : ".wav";
            }

            await using var stream = audioFile.OpenReadStream();
            var transcript = await speechClient.TranscribeAsync(stream, "recording" + extension, cancellationToken);
            return new(transcript, audioUrl);
        }

        public async Task<string> SaveAudioAsync(IFormFile audioFile, CancellationToken cancellationToken = default)
        {
            var contentType = await DetectAudioContentTypeAsync(audioFile, cancellationToken);
            return await SaveAudioAsync(audioFile, contentType, cancellationToken);
        }

        private async Task<string> SaveAudioAsync(
            IFormFile audioFile, string? contentType, CancellationToken cancellationToken)
        {
            if (audioFile.Length == 0 || audioFile.Length > 25 * 1024 * 1024)
                throw new ArgumentException("File audio phải có dữ liệu và không vượt quá 25MB.");
            if (fileStorage is null || claims is null)
                throw new InvalidOperationException("Dịch vụ lưu audio chưa được cấu hình.");
            if (contentType is null) throw new ArgumentException("Nội dung file ghi âm không hợp lệ.");
            await using var stream = audioFile.OpenReadStream();
            var uploaded = await fileStorage.UploadPrivateVerificationAsync(
                stream, contentType, claims.GetUserClaim().Id, cancellationToken);
            return uploaded.Url;
        }

        private static async Task<string?> DetectAudioContentTypeAsync(
            IFormFile audioFile, CancellationToken cancellationToken)
        {
            await using var input = audioFile.OpenReadStream();
            var header = new byte[12];
            var read = await input.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
            return HomeworkAudioFormat.Detect(header.AsSpan(0, read));
        }


        public async Task<ApiResponse<SpeechStreamingSessionResponse>> CreateStreamingSessionAsync(CancellationToken cancellationToken)
        {
            try
            {
                return ApiResponse<SpeechStreamingSessionResponse>.Success(
                    await transcribeClient.CreateStreamingSessionAsync(cancellationToken));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch
            {
                // Credential errors can contain provider details. Do not expose keys or signed URLs.
                logger.LogWarning("Could not create an Amazon Transcribe streaming session. Check AWS IAM credentials and region.");
                return ApiResponse<SpeechStreamingSessionResponse>.Fail(
                    "Không thể mở phiên nhận dạng. Hãy kiểm tra cấu hình AWS và quyền Amazon Transcribe.", HttpStatusCode.ServiceUnavailable);
            }
        }

        public async Task<ApiResponse<SpeechTokenResponse>> GetTokenAsync(CancellationToken cancellationToken)
        {
            try
            {
                var token = await azureSpeechClient.IssueTokenAsync(cancellationToken);
                var settings = appSettings.AzureSpeechSettings;

                return ApiResponse<SpeechTokenResponse>.Success(new SpeechTokenResponse
                {
                    Token = token,
                    Region = settings.Region.Trim(),
                    Language = settings.Language,
                    ExpiresInSeconds = TokenLifetimeSeconds
                }, message: "Lấy token Azure Speech thành công.");
            }
            catch (InvalidOperationException ex)
            {
                logger.LogError(ex, "Cấu hình AzureSpeech không hợp lệ.");
                return ApiResponse<SpeechTokenResponse>.Fail(message: "Hệ thống chưa cấu hình dịch vụ nhận diện giọng nói.",
                    HttpStatusCode.InternalServerError);
            }
            catch (HttpRequestException ex)
            {
                logger.LogError(ex, "Azure Speech từ chối cấp token. Status: {Status}", ex.StatusCode);
                return ApiResponse<SpeechTokenResponse>.Fail(message: "Không thể lấy token từ Azure Speech.",
                    HttpStatusCode.BadGateway);
            }
        }
    }
}
