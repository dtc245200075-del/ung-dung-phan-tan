using FileProcessing.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<StorageOptions>(
    builder.Configuration.GetSection(StorageOptions.SectionName));
builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<FileProcessorService>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
