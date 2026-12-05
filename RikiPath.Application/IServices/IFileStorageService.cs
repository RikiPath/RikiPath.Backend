namespace RikiPath.Application.IServices
{
    public record UploadedFileResult(
        string Url,
        string StoredFileName,
        long SizeBytes,
        string? OriginalFileName = null,
        string? ContentType = null);
    public record PrivateVerificationReadResult(Stream Content, string ContentType);
    public record CohortPreparationZipStoredInfo(string DownloadUrl, long? SizeBytes = null);
    //Upload supabase
    public interface IFileStorageService
    {
        Task<UploadedFileResult> UploadAsync(Stream fileStream, string fileName, string contentType, string folder, CancellationToken cancellationToken);

        Task DeleteAsync(string storedFileName, string folder, CancellationToken cancellationToken);
        Task<string> CreateSignedReadUrlAsync(string storedUrl, CancellationToken cancellationToken);
        Task<UploadedFileResult> UploadPrivateVerificationAsync(
            Stream fileStream, string contentType, int ownerId, CancellationToken cancellationToken);
        Task VerifyPrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken);
        Task<PrivateVerificationReadResult> OpenPrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken);

        /// <summary>
        /// Removes a private object that was uploaded but never referenced (compensation after a failed save).
        /// Never call it for a reference already persisted in the database.
        /// </summary>
        Task DeletePrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken);

        Task<string> UploadCohortPreparationZipAsync(int cohortId, Stream contentStream, CancellationToken cancellationToken);
        Task<CohortPreparationZipStoredInfo?> GetCohortPreparationZipInfoAsync(int cohortId, CancellationToken cancellationToken);
        Task<string> SignCohortPreparationZipAsync(int cohortId, CancellationToken cancellationToken);
        Task<PrivateVerificationReadResult?> OpenCohortPreparationZipAsync(int cohortId, CancellationToken cancellationToken);

        Task<string> UploadPrivateObjectAsync(string objectPath, Stream contentStream, string contentType, CancellationToken cancellationToken);
        Task<string> SignPrivateObjectAsync(string objectPath, CancellationToken cancellationToken);
        Task<long?> GetPrivateObjectSizeAsync(string objectPath, CancellationToken cancellationToken);
        Task<PrivateVerificationReadResult?> OpenPrivateObjectAsync(string objectPath, CancellationToken cancellationToken);
        Task DeletePrivateObjectAsync(string objectPath, CancellationToken cancellationToken);
    }
}
