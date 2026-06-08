using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services.Storage;

public sealed class AzureBlobStorageService : IAzureBlobStorageService
{
    private readonly BlobContainerClient _containerClient;
    private readonly BlobContainerClient _quarantineContainerClient;
    private int _containerInitialized;
    private int _quarantineContainerInitialized;

    public AzureBlobStorageService(IOptions<AzureBlobOptions> options)
    {
        var opts = options.Value;
        _containerClient = new BlobContainerClient(opts.ConnectionString, opts.ContainerName);
        _quarantineContainerClient = new BlobContainerClient(opts.ConnectionString, opts.QuarantineContainerName);
    }

    public async Task UploadAsync(Stream stream, string blobName, string contentType, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _containerInitialized, 1, 0) == 0)
            await _containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        var blobClient = _containerClient.GetBlobClient(blobName);
        var headers = new BlobHttpHeaders { ContentType = contentType };
        await blobClient.UploadAsync(stream, new BlobUploadOptions { HttpHeaders = headers }, cancellationToken);
    }

    public async Task QuarantineAsync(Stream stream, string blobName, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _quarantineContainerInitialized, 1, 0) == 0)
            await _quarantineContainerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        var blobClient = _quarantineContainerClient.GetBlobClient(blobName);
        await blobClient.UploadAsync(stream, overwrite: true, cancellationToken);
    }

    public Uri GenerateSasUrl(string blobName, TimeSpan expiry)
    {
        var blobClient = _containerClient.GetBlobClient(blobName);
        var sasBuilder = new BlobSasBuilder
        {
            BlobContainerName = _containerClient.Name,
            BlobName = blobName,
            Resource = "b",
            ExpiresOn = DateTimeOffset.UtcNow.Add(expiry)
        };
        sasBuilder.SetPermissions(BlobSasPermissions.Read);
        return blobClient.GenerateSasUri(sasBuilder);
    }
}
