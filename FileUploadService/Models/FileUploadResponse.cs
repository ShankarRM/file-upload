using System.Text.Json.Serialization;

namespace FileUploadService.Models;

public sealed record FileUploadResponse(
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
    long Id,
    string FileName,
    long Length,
    FileUploadState State,
    string StatusUrl);
