using FileProcessing.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<StorageOptions>(
    builder.Configuration.GetSection(StorageOptions.SectionName));
builder.Services.AddSingleton<FileProcessorService>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
