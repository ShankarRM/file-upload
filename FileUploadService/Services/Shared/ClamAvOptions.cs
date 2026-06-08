namespace FileUploadService.Services.Shared;

public sealed class ClamAvOptions
{
    public const string SectionName = "ClamAv";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 3310;

    public int TimeoutSeconds { get; set; } = 30;
}
