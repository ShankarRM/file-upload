using ThumbnailWorker;
using ThumbnailWorker.Services;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<ImageSharpThumbnailService>();
builder.Services.AddHttpClient();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
