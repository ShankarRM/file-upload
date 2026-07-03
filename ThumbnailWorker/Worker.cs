using System.Net.Http.Json;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using ThumbnailWorker.Services;

namespace ThumbnailWorker;

public sealed class Worker(
    ImageSharpThumbnailService thumbnailService,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<Worker> logger) : BackgroundService
{
    private sealed record FileUploadedEvent(long Id, string BlobName, string ContentType, bool IsImage);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sbConnectionString = configuration["ServiceBus:ConnectionString"]!;
        var topicName = configuration["ServiceBus:TopicName"]!;
        var subscriptionName = configuration["ServiceBus:ThumbnailSubscription"]!;
        var blobConnectionString = configuration["AzureBlob:ConnectionString"]!;
        var containerName = configuration["AzureBlob:ContainerName"]!;
        var uploadApiBase = configuration["UploadApi:BaseUrl"]!;

        await using var sbClient = new ServiceBusClient(sbConnectionString);
        var receiver = sbClient.CreateReceiver(topicName, subscriptionName);
        var containerClient = new BlobContainerClient(blobConnectionString, containerName);
        var httpClient = httpClientFactory.CreateClient();

        logger.LogInformation("Thumbnail worker started, listening on {Topic}/{Subscription}", topicName, subscriptionName);

        while (!stoppingToken.IsCancellationRequested)
        {
            ServiceBusReceivedMessage? message = null;
            try
            {
                message = await receiver.ReceiveMessageAsync(maxWaitTime: TimeSpan.FromSeconds(30), cancellationToken: stoppingToken);
                if (message is null) continue;

                var evt = JsonSerializer.Deserialize<FileUploadedEvent>(message.Body, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (evt is null || !evt.IsImage || !thumbnailService.IsImage(evt.ContentType))
                {
                    await receiver.CompleteMessageAsync(message, stoppingToken);
                    continue;
                }

                var sourceBlob = containerClient.GetBlobClient(evt.BlobName);
                var download = await sourceBlob.DownloadStreamingAsync(cancellationToken: stoppingToken);
                await using var downloadStream = download.Value.Content;

                var thumbnails = await thumbnailService.GenerateAsync(downloadStream, stoppingToken);

                var blobNames = new Dictionary<ThumbnailSize, string>();
                foreach (var (size, stream) in thumbnails)
                {
                    await using (stream)
                    {
                        var thumbBlobName = $"{evt.Id}_thumb_{size.ToString().ToLowerInvariant()}.jpg";
                        var thumbBlob = containerClient.GetBlobClient(thumbBlobName);
                        var headers = new BlobHttpHeaders { ContentType = "image/jpeg" };
                        await thumbBlob.UploadAsync(stream, new BlobUploadOptions { HttpHeaders = headers }, stoppingToken);
                        blobNames[size] = thumbBlobName;
                    }
                }

                var callbackUrl = $"{uploadApiBase}/api/internal/files/{evt.Id}/thumbnails";
                var body = JsonContent.Create(new
                {
                    largeBlobName = blobNames[ThumbnailSize.Large],
                    smallBlobName = blobNames[ThumbnailSize.Small],
                    xsBlobName = blobNames[ThumbnailSize.Xs]
                });
                var response = await httpClient.PostAsync(callbackUrl, body, stoppingToken);
                response.EnsureSuccessStatusCode();

                await receiver.CompleteMessageAsync(message, stoppingToken);
                logger.LogInformation("Generated thumbnails for upload {Id}", evt.Id);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to generate thumbnails. Message will be redelivered.");
                // Do not complete — Service Bus redelivers after lock expiry.
            }
        }

        await receiver.DisposeAsync();
    }
}
