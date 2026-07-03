namespace FileUploadService.Services.Shared;

public sealed class ServiceBusOptions
{
    public const string SectionName = "ServiceBus";

    public string ConnectionString { get; set; } = "";

    public string QueueName { get; set; } = "file-uploads";

    public string TopicName { get; set; } = "file-events";
}
