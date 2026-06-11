using System.Runtime.CompilerServices;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services.Queue;

/// <summary>
/// Sends and receives file upload jobs using Azure Service Bus.
/// Messages stay locked until the worker is done — if processing fails, Service Bus will redeliver them.
/// Only one worker reads from this queue at a time.
/// </summary>
public sealed class ServiceBusFileUploadQueue : IFileUploadQueue, IAsyncDisposable
{
    private readonly ServiceBusClient _client;
    private readonly ServiceBusSender _sender;
    private readonly ServiceBusReceiver _receiver;

    /// <summary>Connects to Service Bus and sets up the sender and receiver for the configured queue.</summary>
    public ServiceBusFileUploadQueue(IOptions<ServiceBusOptions> options)
    {
        var opts = options.Value;
        _client = new ServiceBusClient(opts.ConnectionString);
        _sender = _client.CreateSender(opts.QueueName);
        _receiver = _client.CreateReceiver(opts.QueueName);
    }

    /// <summary>Sends a file upload job to the queue as a JSON message.</summary>
    public async ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(upload);
        await _sender.SendMessageAsync(new ServiceBusMessage(json), cancellationToken);
    }

    /// <summary>
    /// Keeps polling for messages and yields them one at a time.
    /// Each message includes a callback to mark it as done after processing.
    /// If a message can't be parsed, it's moved to the dead-letter queue and skipped.
    /// </summary>
    public async IAsyncEnumerable<QueueMessage<QueuedFileUpload>> DequeueAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            ServiceBusReceivedMessage? received;
            try
            {
                received = await _receiver.ReceiveMessageAsync(
                    maxWaitTime: TimeSpan.FromSeconds(30),
                    cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (received is null) continue;

            QueuedFileUpload upload;
            try
            {
                upload = JsonSerializer.Deserialize<QueuedFileUpload>(received.Body)!;
            }
            catch
            {
                // Don't cancel the dead-letter call even if the app is shutting down.
                await _receiver.DeadLetterMessageAsync(received, cancellationToken: CancellationToken.None);
                continue;
            }

            yield return new QueueMessage<QueuedFileUpload>(
                upload,
                ct => new ValueTask(_receiver.CompleteMessageAsync(received, ct)));
        }
    }

    /// <summary>Cleans up the sender, receiver, and client.</summary>
    public async ValueTask DisposeAsync()
    {
        await _sender.DisposeAsync();
        await _receiver.DisposeAsync();
        await _client.DisposeAsync();
    }
}
