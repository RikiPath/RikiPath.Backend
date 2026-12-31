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

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_supabaseUrl) && !string.IsNullOrWhiteSpace(_bucket);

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
                using var body = new StringContent(JsonSerializer.Serialize(new
                    {
                        id = bucket,
                        name = bucket,
                        @public = false,
                        file_size_limit = CohortPreparationMaterialPolicy.MaxFileBytes,
                    }),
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

        private async Task<string> ValidatePrivateBucketAsync(HttpResponseMessage response, string bucket,
            CancellationToken cancellationToken)
        {
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể xác minh bucket tài liệu riêng tư (HTTP {(int)response.StatusCode}).");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (!document.RootElement.TryGetProperty("id", out var id) || id.GetString() != bucket ||
                !document.RootElement.TryGetProperty("public", out var isPublic) ||
                isPublic.ValueKind != JsonValueKind.False)
                throw new InvalidOperationException("Bucket tài liệu xác minh phải ở chế độ private.");

            if (document.RootElement.TryGetProperty("file_size_limit", out var limitEl)
                && limitEl.ValueKind == JsonValueKind.Number
                && limitEl.TryGetInt64(out var currentLimit)
                && currentLimit is > 0 and < CohortPreparationMaterialPolicy.MaxFileBytes)
            {
                try
                {
                    using var updateBody = new StringContent(JsonSerializer.Serialize(new
                        {
                            id = bucket,
                            name = bucket,
                            @public = false,
                            file_size_limit = CohortPreparationMaterialPolicy.MaxFileBytes,
                        }),
                        Encoding.UTF8, "application/json");
                    using var _ = await httpClient.PutAsync($"/storage/v1/bucket/{Uri.EscapeDataString(bucket)}", updateBody, cancellationToken);
                }
                catch
                {
                    // Plan-level caps cannot be raised via API; actual uploads handle 413 explicitly.
                }
            }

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

        private static string EscapeObjectPath(string objectPath)
            => string.Join('/', objectPath.Split('/').Select(Uri.EscapeDataString));

        private static string LevelPreparationPath(string level, string? skillFocus = null)
        {
            if (!RikiPath.Domain.MentorScheduling.MentorSlotPolicy.IsSupportedClassLevel(level))
                throw new ArgumentException("Cấp độ lớp không hợp lệ.", nameof(level));
            var normalizedLevel = level.Trim().ToUpperInvariant();
            var normalizedFocus = RikiPath.Domain.Entities.CohortSkillFocuses.Normalize(skillFocus)
                ?? throw new ArgumentException("Trọng tâm lớp học không hợp lệ.", nameof(skillFocus));
            return string.Equals(normalizedFocus, RikiPath.Domain.Entities.CohortSkillFocuses.Jlpt, StringComparison.OrdinalIgnoreCase)
                ? $"level-preparation/{normalizedLevel}/materials.zip"
                : $"level-preparation/{normalizedLevel}/{normalizedFocus.ToLowerInvariant()}/materials.zip";
        }

        public Task<string> UploadLevelPreparationZipAsync(string level, Stream contentStream,
            CancellationToken cancellationToken, string? skillFocus = null)
            => UploadPrivatePreparationZipAsync(LevelPreparationPath(level, skillFocus), contentStream, cancellationToken);

        public Task<bool> LevelPreparationZipExistsAsync(string level, CancellationToken cancellationToken, string? skillFocus = null)
            => PrivatePreparationZipExistsAsync(LevelPreparationPath(level, skillFocus), cancellationToken);

        public async Task<string?> GetLevelPreparationZipDownloadUrlAsync(string level,
            CancellationToken cancellationToken, string? skillFocus = null)
        {
            var objectPath = LevelPreparationPath(level, skillFocus);
            if (!await PrivatePreparationZipExistsAsync(objectPath, cancellationToken)) return null;
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            return await SignObjectAsync(bucket, objectPath, cancellationToken);
        }

        public static string PreparationLibraryPath(Guid fileKey)
            => $"preparation-library/{fileKey:N}.zip";

        public Task<string> UploadPreparationLibraryZipAsync(Guid fileKey, Stream contentStream,
            CancellationToken cancellationToken)
            => UploadPrivatePreparationZipAsync(PreparationLibraryPath(fileKey), contentStream, cancellationToken);

        public async Task<string?> GetPrivateObjectDownloadUrlAsync(string objectPath,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(objectPath)) return null;
            if (!await PrivatePreparationZipExistsAsync(objectPath, cancellationToken)) return null;
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            return await SignObjectAsync(bucket, objectPath, cancellationToken);
        }

        public async Task<Stream?> OpenPreparationPackObjectAsync(string objectPath,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(objectPath)) return null;
            var normalized = objectPath.Trim().Replace('\\', '/');
            if (normalized.Contains("..", StringComparison.Ordinal) || normalized.StartsWith('/'))
                throw new ArgumentException("Đường dẫn tệp ZIP không hợp lệ.", nameof(objectPath));
            if (!normalized.StartsWith("preparation-library/", StringComparison.OrdinalIgnoreCase)
                && !normalized.StartsWith("level-preparation/", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Đường dẫn bộ tài liệu ZIP không được hỗ trợ.", nameof(objectPath));

            EnsureConfigured();
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            using var response = await httpClient.GetAsync(
                $"/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{EscapeObjectPath(normalized)}",
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể đọc tệp ZIP từ Supabase (HTTP {(int)response.StatusCode}).");
            var memory = new MemoryStream();
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            await body.CopyToAsync(memory, cancellationToken);
            memory.Position = 0;
            return memory;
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

        private async Task<bool> PrivatePreparationZipExistsAsync(string objectPath,
            CancellationToken cancellationToken)
        {
            var info = await GetPrivateObjectInfoAsync(objectPath, cancellationToken);
            return info.Exists;
        }

        // Supabase exposes object metadata through GET /object/info. A missing object may be
        // returned as HTTP 400 with code NoSuchKey; HEAD hides that code and misreports absence.
        private async Task<(bool Exists, long? Size)> GetPrivateObjectInfoAsync(string objectPath,
            CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            using var response = await httpClient.GetAsync(
                $"/storage/v1/object/info/{Uri.EscapeDataString(bucket)}/{EscapeObjectPath(objectPath)}",
                cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string? code = null;
                try
                {
                    using var error = JsonDocument.Parse(body);
                    if (error.RootElement.TryGetProperty("code", out var codeElement)
                        && codeElement.ValueKind == JsonValueKind.String)
                        code = codeElement.GetString();
                }
                catch (JsonException) { }

                if (code == "NoSuchKey" || (response.StatusCode == System.Net.HttpStatusCode.NotFound
                    && string.IsNullOrEmpty(code)))
                    return (false, null);
                throw new InvalidOperationException(
                    $"Không thể kiểm tra tài liệu lớp trên Supabase (HTTP {(int)response.StatusCode}, code {code ?? "unknown"}).");
            }

            using var info = JsonDocument.Parse(body);
            long? size = null;
            if (info.RootElement.TryGetProperty("size", out var sizeElement)
                && sizeElement.ValueKind == JsonValueKind.Number && sizeElement.TryGetInt64(out var fileSize))
                size = fileSize;
            else if (info.RootElement.TryGetProperty("metadata", out var metadata)
                && metadata.ValueKind == JsonValueKind.Object
                && metadata.TryGetProperty("size", out var metadataSize)
                && metadataSize.ValueKind == JsonValueKind.Number && metadataSize.TryGetInt64(out fileSize))
                size = fileSize;
            return (true, size);
        }

        public Task<string> UploadCohortPreparationZipAsync(int cohortId, Stream contentStream,
            CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            return UploadPrivateObjectAsync(CohortPreparationPath(cohortId), contentStream, "application/zip", cancellationToken);
        }

        public async Task<CohortPreparationZipStoredInfo?> GetCohortPreparationZipInfoAsync(int cohortId,
            CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            var objectPath = CohortPreparationPath(cohortId);
            var size = await GetPrivateObjectSizeAsync(objectPath, cancellationToken);
            if (size is null) return null;
            var signedUrl = await SignPrivateObjectAsync(objectPath, cancellationToken);
            return new CohortPreparationZipStoredInfo(signedUrl, size);
        }

        public async Task<string?> GetCohortPreparationZipDownloadUrlAsync(int cohortId,
            CancellationToken cancellationToken)
            => (await GetCohortPreparationZipInfoAsync(cohortId, cancellationToken))?.DownloadUrl;

        public Task<string> SignCohortPreparationZipAsync(int cohortId, CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            return SignPrivateObjectAsync(CohortPreparationPath(cohortId), cancellationToken);
        }

        public Task<PrivateVerificationReadResult?> OpenCohortPreparationZipAsync(int cohortId,
            CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
            return OpenPrivateObjectAsync(CohortPreparationPath(cohortId), cancellationToken);
        }

        public async Task<string> UploadPrivateObjectAsync(string objectPath, Stream contentStream, string contentType,
            CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var normalizedPath = CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            var normalizedContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim();

            if (contentStream.CanSeek && contentStream.Length > 6L * 1024 * 1024)
            {
                var uploadedViaTus = await TryUploadViaTusAsync(bucket, normalizedPath, contentStream, normalizedContentType, cancellationToken);
                if (uploadedViaTus)
                {
                    return $"{_supabaseUrl}/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{EscapeObjectPath(normalizedPath)}";
                }
                contentStream.Position = 0;
            }

            var escapedPath = EscapeObjectPath(normalizedPath);
            using var content = new StreamContent(contentStream);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(normalizedContentType);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/storage/v1/object/{Uri.EscapeDataString(bucket)}/{escapedPath}") { Content = content };
            request.Headers.TryAddWithoutValidation("x-upsert", "true");
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.RequestEntityTooLarge)
                throw new InvalidOperationException("Kho lưu trữ Supabase vượt quá giới hạn dung lượng tệp cho phép (HTTP 413).");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể tải tài liệu lên Supabase (HTTP {(int)response.StatusCode}).");
            return $"{_supabaseUrl}/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{escapedPath}";
        }

        private async Task<bool> TryUploadViaTusAsync(string bucket, string objectPath, Stream contentStream,
            string contentType, CancellationToken cancellationToken)
        {
            var totalBytes = contentStream.Length;
            var metadata = string.Join(",",
                $"bucketName {Convert.ToBase64String(Encoding.UTF8.GetBytes(bucket))}",
                $"objectName {Convert.ToBase64String(Encoding.UTF8.GetBytes(objectPath))}",
                $"contentType {Convert.ToBase64String(Encoding.UTF8.GetBytes(contentType))}",
                $"cacheControl {Convert.ToBase64String(Encoding.UTF8.GetBytes("3600"))}");

            using var createRequest = new HttpRequestMessage(HttpMethod.Post, "/storage/v1/upload/resumable")
            {
                Content = new ByteArrayContent([])
            };
            createRequest.Headers.TryAddWithoutValidation("Tus-Resumable", "1.0.0");
            createRequest.Headers.TryAddWithoutValidation("Upload-Length", totalBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
            createRequest.Headers.TryAddWithoutValidation("Upload-Metadata", metadata);
            createRequest.Headers.TryAddWithoutValidation("x-upsert", "true");

            using var createResponse = await httpClient.SendAsync(createRequest, cancellationToken);
            if (createResponse.StatusCode == System.Net.HttpStatusCode.RequestEntityTooLarge)
                throw new InvalidOperationException("Kho lưu trữ Supabase vượt quá giới hạn dung lượng tệp cho phép (HTTP 413).");
            if (createResponse.StatusCode is System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.MethodNotAllowed
                or System.Net.HttpStatusCode.NotImplemented)
            {
                return false;
            }
            if (!createResponse.IsSuccessStatusCode || createResponse.Headers.Location is null)
                throw new InvalidOperationException($"Không thể khởi tạo phiên tải lên Supabase TUS (HTTP {(int)createResponse.StatusCode}).");

            var uploadUri = createResponse.Headers.Location.ToString();

            const int tusChunkBytes = 6 * 1024 * 1024;
            var buffer = new byte[tusChunkBytes];
            contentStream.Position = 0;
            long offset = 0;
            while (offset < totalBytes)
            {
                var toRead = (int)Math.Min(tusChunkBytes, totalBytes - offset);
                var read = 0;
                while (read < toRead)
                {
                    var n = await contentStream.ReadAsync(buffer.AsMemory(read, toRead - read), cancellationToken);
                    if (n <= 0) break;
                    read += n;
                }
                if (read <= 0) break;

                using var patchRequest = new HttpRequestMessage(HttpMethod.Patch, uploadUri)
                {
                    Content = new ByteArrayContent(buffer, 0, read)
                };
                patchRequest.Headers.TryAddWithoutValidation("Tus-Resumable", "1.0.0");
                patchRequest.Headers.TryAddWithoutValidation("Upload-Offset", offset.ToString(System.Globalization.CultureInfo.InvariantCulture));
                patchRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/offset+octet-stream");

                using var patchResponse = await httpClient.SendAsync(patchRequest, cancellationToken);
                if (patchResponse.StatusCode == System.Net.HttpStatusCode.RequestEntityTooLarge)
                    throw new InvalidOperationException("Kho lưu trữ Supabase vượt quá giới hạn dung lượng tệp cho phép (HTTP 413).");
                if (!patchResponse.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Không thể ghi dữ liệu tài liệu lên Supabase TUS (HTTP {(int)patchResponse.StatusCode}).");

                offset += read;
            }

            return offset == totalBytes;
        }

        public async Task<string> SignPrivateObjectAsync(string objectPath, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var normalizedPath = CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            return await SignObjectAsync(bucket, normalizedPath, cancellationToken);
        }

        public async Task<long?> GetPrivateObjectSizeAsync(string objectPath, CancellationToken cancellationToken)
        {
            var normalizedPath = CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
            var info = await GetPrivateObjectInfoAsync(normalizedPath, cancellationToken);
            return info.Exists ? info.Size : null;
        }

        public async Task<PrivateVerificationReadResult?> OpenPrivateObjectAsync(string objectPath, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var normalizedPath = CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            var response = await httpClient.GetAsync(
                $"/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{EscapeObjectPath(normalizedPath)}",
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                response.Dispose();
                return null;
            }
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw new InvalidOperationException($"Không thể đọc tài liệu lớp trên Supabase (HTTP {status}).");
            }
            if (response.Content.Headers.ContentLength > CohortPreparationMaterialPolicy.MaxFileBytes)
            {
                response.Dispose();
                throw new InvalidOperationException("Tệp tài liệu vượt quá giới hạn dung lượng 100 MB.");
            }
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return new PrivateVerificationReadResult(new HttpResponseStream(stream, response), contentType);
        }

        public async Task DeletePrivateObjectAsync(string objectPath, CancellationToken cancellationToken)
        {
            EnsureConfigured();
            var normalizedPath = CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
            var bucket = await RequirePrivateVerificationBucketAsync(cancellationToken);
            var json = JsonSerializer.Serialize(new { prefixes = new[] { normalizedPath } });
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/storage/v1/object/{Uri.EscapeDataString(bucket)}")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return;
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không thể xóa tài liệu riêng tư trên Supabase (HTTP {(int)response.StatusCode}).");
        }

        private sealed class HttpResponseStream(Stream inner, HttpResponseMessage owner) : Stream
        {
            public override bool CanRead => inner.CanRead;
            public override bool CanSeek => inner.CanSeek;
            public override bool CanWrite => false;
            public override long Length => inner.Length;
            public override long Position { get => inner.Position; set => inner.Position = value; }
            public override void Flush() => inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
                => inner.ReadAsync(buffer, cancellationToken);
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => inner.ReadAsync(buffer, offset, count, cancellationToken);
            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
            public override void SetLength(long value) => inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                    owner.Dispose();
                }
                base.Dispose(disposing);
            }
            public override async ValueTask DisposeAsync()
            {
                await inner.DisposeAsync();
                owner.Dispose();
                await base.DisposeAsync();
            }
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
