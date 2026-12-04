using RikiPath.Application.IServices;
using RikiPath.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace RikiPath.Application.Services
{
    public class SupabaseFileStorageService(HttpClient httpClient, AppSettings appSettings) : IFileStorageService
    {
        private readonly string? _supabaseUrl = TryConfigure(httpClient, appSettings);
        private readonly string? _bucket = appSettings.Supabase?.Bucket;

        private void EnsureConfigured()
        {
            if (string.IsNullOrWhiteSpace(_supabaseUrl) || string.IsNullOrWhiteSpace(_bucket))
                throw new InvalidOperationException("Supabase chưa được cấu hình trong appsettings.");
        }

        private string VerificationBucket => !string.IsNullOrWhiteSpace(appSettings.Supabase?.VerificationBucket)
            ? appSettings.Supabase.VerificationBucket
            : throw new InvalidOperationException("Supabase:VerificationBucket chưa được cấu hình.");

        private async Task<string> RequirePrivateVerificationBucketAsync(CancellationToken cancellationToken)
        {
            var bucket = VerificationBucket;
            var bucketPath = $"/storage/v1/bucket/{Uri.EscapeDataString(bucket)}";
            using var response = await httpClient.GetAsync(bucketPath, cancellationToken);
            if (await IsMissingBucketAsync(response, cancellationToken))
            {
                // Bootstrap a configured bucket in a new project. Existing public buckets stay untouched.
                using var body = new StringContent(JsonSerializer.Serialize(new { id = bucket, name = bucket, @public = false }),
                    Encoding.UTF8, "application/json");
                using var create = await httpClient.PostAsync("/storage/v1/bucket", body, cancellationToken);
                using var created = await httpClient.GetAsync(bucketPath, cancellationToken);
                // A concurrent request may have created the same bucket after our initial GET.
                if (!create.IsSuccessStatusCode && !created.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Không thể tạo bucket tài liệu riêng tư (HTTP {(int)create.StatusCode}).");
                return await ValidatePrivateBucketAsync(created, bucket, cancellationToken);
            }
            return await ValidatePrivateBucketAsync(response, bucket, cancellationToken);
        }

        private static async Task<bool> IsMissingBucketAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return true;
            if (response.StatusCode != System.Net.HttpStatusCode.BadRequest) return false;
            try
            {
                using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                return error.RootElement.TryGetProperty("code", out var code) && code.GetString() == "NoSuchBucket";
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static async Task<string> ValidatePrivateBucketAsync(HttpResponseMessage response, string bucket,
            CancellationToken cancellationToken)
        {
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể xác minh bucket tài liệu riêng tư (HTTP {(int)response.StatusCode}).");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (!document.RootElement.TryGetProperty("id", out var id) || id.GetString() != bucket ||
                !document.RootElement.TryGetProperty("public", out var isPublic) ||
                isPublic.ValueKind != JsonValueKind.False)
                throw new InvalidOperationException("Bucket tài liệu xác minh phải ở chế độ private.");
            return bucket;
        }

        public async Task<UploadedFileResult> UploadPrivateVerificationAsync(
            Stream fileStream, string contentType, int ownerId, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            if (ownerId <= 0) throw new ArgumentOutOfRangeException(nameof(ownerId));
            var extension = contentType switch
            {
                "application/pdf" => ".pdf",
                "image/jpeg" => ".jpg",
                "image/png" => ".png",
                _ => HomeworkAudioFormat.Extension(contentType)
                    ?? HomeworkDocumentFormat.Extension(contentType)
                    ?? throw new ArgumentException("Loại tài liệu không được hỗ trợ.", nameof(contentType))
            };
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            var objectPath = $"mentor/{ownerId}/{Guid.NewGuid():N}{extension}";
            using var content = new StreamContent(fileStream);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            using var response = await httpClient.PostAsync(
                $"/storage/v1/object/{Uri.EscapeDataString(bucket)}/{objectPath}", content, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể tải tài liệu xác minh lên kho riêng tư (HTTP {(int)response.StatusCode}).");
            var reference = $"{_supabaseUrl}/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{objectPath}";
            return new UploadedFileResult(reference, objectPath, fileStream.CanSeek ? fileStream.Length : 0);
        }

        private static string? TryConfigure(HttpClient httpClient, AppSettings appSettings)
        {
            var supabase = appSettings.Supabase;
            var url = supabase?.Url?.TrimEnd('/');
            var storageKey = supabase?.ServiceRoleKey?.Trim().Trim('<', '>');
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(storageKey))
                return null;

            httpClient.BaseAddress ??= new Uri(url);
            httpClient.DefaultRequestHeaders.Remove("apikey");
            httpClient.DefaultRequestHeaders.Add("apikey", storageKey);
            httpClient.DefaultRequestHeaders.Remove("Authorization");

            // Legacy service_role keys are JWTs and must be sent as Bearer.
            // New Supabase secret keys (sb_secret_...) are accepted through apikey,
            // but are not JWTs and must not be sent as Bearer.
            if (storageKey.StartsWith("eyJ", StringComparison.Ordinal))
                httpClient.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", storageKey);

            return url;
        }

        public async Task<UploadedFileResult> UploadAsync(
            Stream fileStream,
            string fileName,
            string contentType,
            string folder,
            CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var extension = Path.GetExtension(fileName);
            var storedFileName = $"{Guid.NewGuid():N}{extension}";
            var objectPath = string.IsNullOrWhiteSpace(folder)
                ? storedFileName
                : $"{folder.Trim('/')}/{storedFileName}";

            long sizeBytes = fileStream.CanSeek ? fileStream.Length : 0;

            using var content = new StreamContent(fileStream);
            content.Headers.ContentType = new MediaTypeHeaderValue(
                string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

            // POST /storage/v1/object/{bucket}/{path} -> tạo object mới trên Supabase Storage
            var requestUrl = $"/storage/v1/object/{_bucket}/{objectPath}";
            using var response = await httpClient.PostAsync(requestUrl, content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException(
                    $"Upload lên Supabase thất bại ({(int)response.StatusCode}): {error}");
            }

            if (sizeBytes == 0)
            {
                sizeBytes = content.Headers.ContentLength ?? 0;
            }

            // URL public (chỉ dùng được nếu bucket được set Public trên Supabase Dashboard)
            var publicUrl = $"{_supabaseUrl}/storage/v1/object/public/{_bucket}/{objectPath}";
            var resolvedContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType;

            return new UploadedFileResult(
                publicUrl,
                objectPath,
                sizeBytes,
                Path.GetFileName(fileName),
                resolvedContentType);
        }

        public async Task DeleteAsync(string storedFileName, string folder, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            // storedFileName chính là objectPath đã trả về lúc Upload (UploadedFileResult.StoredFileName),
            // thường đã bao gồm folder bên trong.
            var objectPath = storedFileName.Contains('/')
                ? storedFileName
                : (string.IsNullOrWhiteSpace(folder) ? storedFileName : $"{folder.Trim('/')}/{storedFileName}");

            var payload = new { prefixes = new[] { objectPath } };
            var json = JsonSerializer.Serialize(payload);

            // DELETE /storage/v1/object/{bucket} với body { "prefixes": [...] } -> API xóa hàng loạt của Supabase
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/storage/v1/object/{_bucket}")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException(
                    $"Xóa file trên Supabase thất bại ({(int)response.StatusCode}): {error}");
            }
        }

        // Ký URL đọc ngắn hạn cho cả kho chung (_bucket) và kho xác minh riêng tư (VerificationBucket);
        // chỉ chấp nhận URL thuộc đúng Supabase project đã cấu hình.
        public async Task<string> CreateSignedReadUrlAsync(string storedUrl, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            if (!Uri.TryCreate(storedUrl, UriKind.Absolute, out var uri) ||
                !Uri.TryCreate(_supabaseUrl, UriKind.Absolute, out var configuredUri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.GetLeftPart(UriPartial.Authority) != configuredUri.GetLeftPart(UriPartial.Authority) ||
                !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("Tài liệu không thuộc kho lưu trữ được cấu hình.", nameof(storedUrl));

            var generalBucket = _bucket!;
            var generalPublicPrefix = $"/storage/v1/object/public/{Uri.EscapeDataString(generalBucket)}/";
            var generalAuthPrefix = $"/storage/v1/object/authenticated/{Uri.EscapeDataString(generalBucket)}/";
            var rawGeneralPublicPrefix = $"/storage/v1/object/public/{generalBucket}/";
            var rawGeneralAuthPrefix = $"/storage/v1/object/authenticated/{generalBucket}/";

            string? targetBucket = null;
            string? objectPath = null;

            if (uri.AbsolutePath.StartsWith(generalPublicPrefix, StringComparison.Ordinal))
            {
                targetBucket = generalBucket;
                objectPath = Uri.UnescapeDataString(uri.AbsolutePath[generalPublicPrefix.Length..]);
            }
            else if (uri.AbsolutePath.StartsWith(rawGeneralPublicPrefix, StringComparison.Ordinal))
            {
                targetBucket = generalBucket;
                objectPath = Uri.UnescapeDataString(uri.AbsolutePath[rawGeneralPublicPrefix.Length..]);
            }
            else if (uri.AbsolutePath.StartsWith(generalAuthPrefix, StringComparison.Ordinal))
            {
                targetBucket = generalBucket;
                objectPath = Uri.UnescapeDataString(uri.AbsolutePath[generalAuthPrefix.Length..]);
            }
            else if (uri.AbsolutePath.StartsWith(rawGeneralAuthPrefix, StringComparison.Ordinal))
            {
                targetBucket = generalBucket;
                objectPath = Uri.UnescapeDataString(uri.AbsolutePath[rawGeneralAuthPrefix.Length..]);
            }

            if (targetBucket is null)
            {
                var verificationBucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
                var verificationPrefix = $"/storage/v1/object/authenticated/{Uri.EscapeDataString(verificationBucket)}/";
                if (!uri.AbsolutePath.StartsWith(verificationPrefix, StringComparison.Ordinal))
                    throw new ArgumentException("Tài liệu không thuộc bucket được cấu hình.", nameof(storedUrl));
                targetBucket = verificationBucket;
                objectPath = Uri.UnescapeDataString(uri.AbsolutePath[verificationPrefix.Length..]);
            }

            if (string.IsNullOrWhiteSpace(objectPath) || objectPath.Split('/').Any(segment => segment is "." or ".." or ""))
                throw new ArgumentException("Đường dẫn tài liệu không hợp lệ.", nameof(storedUrl));

            return await SignObjectAsync(targetBucket, objectPath, cancellationToken);
        }

        private async Task<string> SignPrivateVerificationUrlAsync(string storedUrl, CancellationToken cancellationToken)
        {
            var (bucket, objectPath) = await ResolvePrivateVerificationObjectAsync(storedUrl, cancellationToken);
            return await SignObjectAsync(bucket, objectPath, cancellationToken);
        }

        public async Task DeletePrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken)
        {
            var (bucket, objectPath) = await ResolvePrivateVerificationObjectAsync(storedUrl, cancellationToken);
            var json = JsonSerializer.Serialize(new { prefixes = new[] { objectPath } });
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/storage/v1/object/{Uri.EscapeDataString(bucket)}")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không xóa được tài liệu riêng tư ({(int)response.StatusCode}).");
        }

        // Validates that a private reference belongs to the configured project + private bucket and returns its object path.
        private async Task<(string Bucket, string ObjectPath)> ResolvePrivateVerificationObjectAsync(
            string storedUrl, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            if (!Uri.TryCreate(storedUrl, UriKind.Absolute, out var uri) ||
                !Uri.TryCreate(_supabaseUrl, UriKind.Absolute, out var configuredUri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.GetLeftPart(UriPartial.Authority) != configuredUri.GetLeftPart(UriPartial.Authority) ||
                !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("Tài liệu xác minh không thuộc kho lưu trữ được cấu hình.", nameof(storedUrl));

            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            var prefix = $"/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/";
            if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
                throw new ArgumentException("Tài liệu xác minh không thuộc bucket được cấu hình.", nameof(storedUrl));
            var objectPath = Uri.UnescapeDataString(uri.AbsolutePath[prefix.Length..]);
            if (string.IsNullOrWhiteSpace(objectPath) || objectPath.Split('/').Any(segment => segment is "." or ".." or ""))
                throw new ArgumentException("Đường dẫn tài liệu xác minh không hợp lệ.", nameof(storedUrl));

            return (bucket, objectPath);
        }

        private async Task<string> SignObjectAsync(string bucket, string objectPath, CancellationToken cancellationToken)
        {
            var escapedPath = string.Join('/', objectPath.Split('/').Select(Uri.EscapeDataString));
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/storage/v1/object/sign/{Uri.EscapeDataString(bucket)}/{escapedPath}")
            {
                Content = new StringContent("{\"expiresIn\":60}", Encoding.UTF8, "application/json")
            };
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Không thể tạo liên kết bảo vệ cho tài liệu.");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var signedPath = document.RootElement.GetProperty("signedURL").GetString();
            if (string.IsNullOrWhiteSpace(signedPath) || !signedPath.StartsWith("/object/sign/", StringComparison.Ordinal))
                throw new InvalidOperationException("Kho lưu trữ trả về liên kết tài liệu không hợp lệ.");
            return $"{_supabaseUrl}/storage/v1{signedPath}";
        }

        private static string CohortPreparationPath(int cohortId)
            => $"cohort-preparation/{cohortId}/materials.zip";

        private static string LevelPreparationPath(string level)
        {
            if (!RikiPath.Domain.MentorScheduling.MentorSlotPolicy.IsSupportedClassLevel(level))
                throw new ArgumentException("Cấp độ lớp không hợp lệ.", nameof(level));
            return $"level-preparation/{level.Trim().ToUpperInvariant()}/materials.zip";
        }

        public Task<string> UploadLevelPreparationZipAsync(string level, Stream contentStream,
            CancellationToken cancellationToken)
            => UploadPrivatePreparationZipAsync(LevelPreparationPath(level), contentStream, cancellationToken);

        public Task<bool> LevelPreparationZipExistsAsync(string level, CancellationToken cancellationToken)
            => PrivatePreparationZipExistsAsync(LevelPreparationPath(level), cancellationToken);

        public async Task<string?> GetLevelPreparationZipDownloadUrlAsync(string level,
            CancellationToken cancellationToken)
        {
            var objectPath = LevelPreparationPath(level);
            if (!await PrivatePreparationZipExistsAsync(objectPath, cancellationToken)) return null;
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            return await SignObjectAsync(bucket, objectPath, cancellationToken);
        }

        public async Task<string> UploadCohortPreparationZipAsync(int cohortId, Stream contentStream,
            CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            return await UploadPrivatePreparationZipAsync(CohortPreparationPath(cohortId), contentStream,
                cancellationToken);
        }

        private async Task<string> UploadPrivatePreparationZipAsync(string objectPath, Stream contentStream,
            CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            using var content = new StreamContent(contentStream);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/storage/v1/object/{Uri.EscapeDataString(bucket)}/{objectPath}") { Content = content };
            request.Headers.TryAddWithoutValidation("x-upsert", "true");
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể tải ZIP tài liệu lớp lên Supabase (HTTP {(int)response.StatusCode}).");
            return $"{_supabaseUrl}/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{objectPath}";
        }

        public async Task<string?> GetCohortPreparationZipDownloadUrlAsync(int cohortId,
            CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            var objectPath = CohortPreparationPath(cohortId);
            if (!await PrivatePreparationZipExistsAsync(objectPath, cancellationToken)) return null;
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            return await SignObjectAsync(bucket, objectPath, cancellationToken);
        }

        private async Task<bool> PrivatePreparationZipExistsAsync(string objectPath,
            CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            using var info = new HttpRequestMessage(HttpMethod.Head,
                $"/storage/v1/object/info/{Uri.EscapeDataString(bucket)}/{objectPath}");
            using var response = await httpClient.SendAsync(info, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể kiểm tra ZIP tài liệu lớp trên Supabase (HTTP {(int)response.StatusCode}).");
            return true;
        }

        public async Task<string> SignCohortPreparationZipAsync(int cohortId, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            return await SignObjectAsync(bucket, CohortPreparationPath(cohortId), cancellationToken);
        }

        public async Task VerifyPrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken)
        {
            _ = await SignPrivateVerificationUrlAsync(storedUrl, cancellationToken);
        }

        public async Task<PrivateVerificationReadResult> OpenPrivateVerificationAsync(
            string storedUrl, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            await VerifyPrivateVerificationAsync(storedUrl, cancellationToken);
            var uri = new Uri(storedUrl);
            using var response = await httpClient.GetAsync(uri.AbsolutePath, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new FileNotFoundException("Không tìm thấy chứng chỉ trong kho riêng tư.");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Không thể đọc chứng chỉ từ kho riêng tư.");
            // Homework scans/documents are accepted up to 10 MB; the read cap must not be lower than the upload cap.
            const int maxBytes = 10 * 1024 * 1024;
            if (response.Content.Headers.ContentLength > maxBytes)
                throw new InvalidOperationException("Chứng chỉ vượt quá giới hạn dung lượng.");
            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (contentType is not ("application/pdf" or "image/jpeg" or "image/png") && HomeworkAudioFormat.Extension(contentType) is null
                && HomeworkDocumentFormat.Extension(contentType) is null)
                throw new InvalidOperationException("Loại chứng chỉ không hợp lệ.");
            var result = new MemoryStream();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[81920];
            int count;
            while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (result.Length + count > maxBytes)
                {
                    await result.DisposeAsync();
                    throw new InvalidOperationException("Chứng chỉ vượt quá giới hạn dung lượng.");
                }
                await result.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }
            result.Position = 0;
            return new PrivateVerificationReadResult(result, contentType!);
        }
    }
}
