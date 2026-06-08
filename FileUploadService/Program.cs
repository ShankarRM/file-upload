using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var maxFileSizeBytes = builder.Configuration
    .GetSection(FileUploadService.Services.Shared.FileUploadOptions.SectionName)
    .GetValue<long>(nameof(FileUploadService.Services.Shared.FileUploadOptions.MaxFileSizeBytes), 50 * 1024 * 1024);

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = maxFileSizeBytes);

builder.Services.Configure<FileUploadService.Services.Shared.FileUploadOptions>(
    builder.Configuration.GetSection(FileUploadService.Services.Shared.FileUploadOptions.SectionName));
builder.Services.AddControllers();
builder.Services.AddSingleton<FileUploadService.Services.Shared.SnowflakeIdGenerator>();
builder.Services.AddSingleton<FileUploadService.Services.Queue.IFileUploadQueue, FileUploadService.Services.Queue.FileUploadQueue>();
builder.Services.AddSingleton<FileUploadService.Services.Status.IFileUploadStatusStore, FileUploadService.Services.Status.JsonFileUploadStatusStore>();
builder.Services.AddScoped<FileUploadService.Services.Acceptance.IFileUploadHandler, FileUploadService.Services.Acceptance.FileUploadHandler>();
builder.Services.Configure<FileUploadService.Services.Shared.AzureBlobOptions>(
    builder.Configuration.GetSection(FileUploadService.Services.Shared.AzureBlobOptions.SectionName));
builder.Services.AddSingleton<FileUploadService.Services.Storage.IAzureBlobStorageService, FileUploadService.Services.Storage.AzureBlobStorageService>();
builder.Services.AddHostedService<FileUploadService.Services.FileUploadWorker>();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseAuthorization();
app.MapControllers();

await app.RunAsync();
