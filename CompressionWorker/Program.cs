using CompressionWorker;
using CompressionWorker.Services;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<GZipFileCompressor>();
builder.Services.AddHttpClient();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
