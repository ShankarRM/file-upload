namespace FileUploadService.Services.Shared;

public sealed class FileUploadOptions
{
    public const string SectionName = "FileUpload";

    public string QueuePath { get; set; } = "App_Data/upload-queue";

    public string StoragePath { get; set; } = "App_Data/uploads";

    public int ChannelCapacity { get; set; } = 100;

    public long MaxFileSizeBytes { get; set; } = 50 * 1024 * 1024;
}
