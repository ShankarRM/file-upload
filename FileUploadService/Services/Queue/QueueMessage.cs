namespace FileUploadService.Services.Queue;

public sealed record QueueMessage<T>(
    T Payload,
    Func<CancellationToken, ValueTask> AckAsync);
