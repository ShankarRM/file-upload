using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var maxFileSizeBytes = builder.Configuration
    .GetSection(FileUploadService.Services.Shared.FileUploadOptions.SectionName)
    .GetValue<long>(nameof(FileUploadService.Services.Shared.FileUploadOptions.MaxFileSizeBytes), 50 * 1024 * 1024);

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = maxFileSizeBytes);

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = maxFileSizeBytes);

// Add services to the container.

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod()));

builder.Services.Configure<FileUploadService.Services.Shared.FileUploadOptions>(
    builder.Configuration.GetSection(FileUploadService.Services.Shared.FileUploadOptions.SectionName));
builder.Services.AddControllers();
builder.Services.AddSingleton<IdGen.IdGenerator>(_ =>
{
    var epoch = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
    var options = new IdGen.IdGeneratorOptions(timeSource: new IdGen.DefaultTimeSource(epoch));
    return new IdGen.IdGenerator(0, options);
});
builder.Services.Configure<FileUploadService.Services.Shared.ServiceBusOptions>(
    builder.Configuration.GetSection(FileUploadService.Services.Shared.ServiceBusOptions.SectionName));
builder.Services.AddSingleton<FileUploadService.Services.Queue.IFileUploadQueue, FileUploadService.Services.Queue.ServiceBusFileUploadQueue>();
builder.Services.AddSingleton<FileUploadService.Services.Status.IFileUploadStatusStore, FileUploadService.Services.Status.JsonFileUploadStatusStore>();
builder.Services.AddScoped<FileUploadService.Services.Acceptance.IFileUploadHandler, FileUploadService.Services.Acceptance.FileUploadHandler>();
builder.Services.Configure<FileUploadService.Services.Shared.AzureBlobOptions>(
    builder.Configuration.GetSection(FileUploadService.Services.Shared.AzureBlobOptions.SectionName));
builder.Services.AddSingleton<FileUploadService.Services.Storage.IAzureBlobStorageService, FileUploadService.Services.Storage.AzureBlobStorageService>();
builder.Services.Configure<FileUploadService.Services.Shared.ClamAvOptions>(
    builder.Configuration.GetSection(FileUploadService.Services.Shared.ClamAvOptions.SectionName));
builder.Services.AddSingleton<FileUploadService.Services.Scanning.IVirusScanService, FileUploadService.Services.Scanning.ClamAvScanService>();
builder.Services.AddSingleton<FileUploadService.Services.Progress.IUploadProgressNotifier, FileUploadService.Services.Progress.UploadProgressHub>();
builder.Services.AddSingleton<FileUploadService.Services.IUploadFileProcessor, FileUploadService.Services.UploadFileProcessor>();
builder.Services.AddHostedService<FileUploadService.Services.FileUploadWorker>();
builder.Services.AddSingleton<FileUploadService.Services.Chunking.IChunkSessionStore, FileUploadService.Services.Chunking.InMemoryChunkSessionStore>();
builder.Services.AddHostedService<FileUploadService.Services.Chunking.ChunkSessionCleanupWorker>();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseCors();
app.UseAuthorization();

app.MapControllers();

await app.RunAsync();
