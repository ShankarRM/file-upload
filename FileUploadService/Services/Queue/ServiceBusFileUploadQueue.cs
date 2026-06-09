using System.Runtime.CompilerServices;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FileUploadService.Services.Shared;
using Microsoft.Extensions.Options;

namespace FileUploadService.Services.Queue;

public sealed class ServiceBusFileUploadQueue : IFileUploadQueue, IAsyncDisposable
{
    private readonly ServiceBusClient _client;
    private readonly ServiceBusSender _sender;
    private readonly ServiceBusReceiver _receiver;

    public ServiceBusFileUploadQueue(IOptions<ServiceBusOptions> options)
    {
        var opts = options.Value;
        _client = new ServiceBusClient(opts.ConnectionString);
        _sender = _client.CreateSender(opts.QueueName);
        _receiver = _client.CreateReceiver(opts.QueueName);
    }

    public async ValueTask QueueAsync(QueuedFileUpload upload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(upload);
        await _sender.SendMessageAsync(new ServiceBusMessage(json), cancellationToken);
    }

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
                await _receiver.DeadLetterMessageAsync(received, cancellationToken: CancellationToken.None);
                continue;
            }

            yield return new QueueMessage<QueuedFileUpload>(
                upload,
                ct => new ValueTask(_receiver.CompleteMessageAsync(received, ct)));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _sender.DisposeAsync();
        await _receiver.DisposeAsync();
        await _client.DisposeAsync();
    }
}
