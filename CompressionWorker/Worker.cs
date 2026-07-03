using System.Net.Http.Json;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using CompressionWorker.Services;

namespace CompressionWorker;

public sealed class Worker(
    GZipFileCompressor compressor,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<Worker> logger) : BackgroundService
{
    private sealed record FileUploadedEvent(long Id, string BlobName, string ContentType, bool IsImage);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sbConnectionString = configuration["ServiceBus:ConnectionString"]!;
        var topicName = configuration["ServiceBus:TopicName"]!;
        var subscriptionName = configuration["ServiceBus:CompressionSubscription"]!;
        var blobConnectionString = configuration["AzureBlob:ConnectionString"]!;
        var containerName = configuration["AzureBlob:ContainerName"]!;
        var uploadApiBase = configuration["UploadApi:BaseUrl"]!;

        await using var sbClient = new ServiceBusClient(sbConnectionString);
        var receiver = sbClient.CreateReceiver(topicName, subscriptionName);
        var containerClient = new BlobContainerClient(blobConnectionString, containerName);
        var httpClient = httpClientFactory.CreateClient();

        logger.LogInformation("Compression worker started, listening on {Topic}/{Subscription}", topicName, subscriptionName);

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

                if (evt is null || !compressor.ShouldCompress(evt.ContentType))
                {
                    await receiver.CompleteMessageAsync(message, stoppingToken);
                    continue;
                }

                var blobClient = containerClient.GetBlobClient(evt.BlobName);

                var properties = await blobClient.GetPropertiesAsync(cancellationToken: stoppingToken);
                long compressedSize;

                if (properties.Value.ContentEncoding == "gzip")
                {
                    compressedSize = properties.Value.ContentLength;
                }
                else
                {
                    var download = await blobClient.DownloadStreamingAsync(cancellationToken: stoppingToken);
                    await using var downloadStream = download.Value.Content;
                    var compressed = await compressor.CompressAsync(downloadStream, stoppingToken);

                    var headers = new BlobHttpHeaders { ContentType = evt.ContentType, ContentEncoding = "gzip" };
                    await blobClient.UploadAsync(compressed, new BlobUploadOptions { HttpHeaders = headers }, stoppingToken);
                    compressedSize = compressed.Length;
                }

                var callbackUrl = $"{uploadApiBase}/api/internal/files/{evt.Id}/compression";
                var body = JsonContent.Create(new { compressedSize });
                var response = await httpClient.PostAsync(callbackUrl, body, stoppingToken);
                response.EnsureSuccessStatusCode();

                await receiver.CompleteMessageAsync(message, stoppingToken);
                logger.LogInformation("Compressed blob {BlobName} for upload {Id}: {Size} bytes", evt.BlobName, evt.Id, compressedSize);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to compress upload. Message will be redelivered.");
                // Do not complete — Service Bus redelivers after lock expiry.
            }
        }

        await receiver.DisposeAsync();
    }
}
