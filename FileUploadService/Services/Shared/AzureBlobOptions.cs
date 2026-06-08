namespace FileUploadService.Services.Shared;

public sealed class AzureBlobOptions
{
    public const string SectionName = "AzureBlob";

    public string ConnectionString { get; set; } = "";

    public string ContainerName { get; set; } = "uploads";

    public string QuarantineContainerName { get; set; } = "quarantine";

    public int SasExpiryMinutes { get; set; } = 60;
}
