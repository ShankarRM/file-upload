namespace FileUploadService.Services.Shared;

public sealed class FileUploadOptions
{
    public const string SectionName = "FileUpload";

    public string QueuePath { get; set; } = "App_Data/upload-queue";

    public string ChunkPath { get; set; } = "App_Data/upload-chunks";

    public int ChannelCapacity { get; set; } = 100;

    public long MaxFileSizeBytes { get; set; } = 50 * 1024 * 1024;

    public int RecommendedChunkSizeBytes { get; set; } = 5 * 1024 * 1024;

    public int ChunkSessionTimeoutMinutes { get; set; } = 60;

    public int ChunkSessionCleanupIntervalMinutes { get; set; } = 15;
}
