namespace FileUploadService.Services.Storage;

public interface IAzureBlobStorageService
{
    Task UploadAsync(Stream stream, string blobName, string contentType, CancellationToken cancellationToken);
    Task QuarantineAsync(Stream stream, string blobName, CancellationToken cancellationToken);
    Uri GenerateSasUrl(string blobName, TimeSpan expiry);
}
