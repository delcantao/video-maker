using VideoMaker.Infrastructure;
using VideoMaker.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddVideoMakerInfrastructure(builder.Configuration);
builder.Services.AddHostedService<ProjectJobWorker>();

var host = builder.Build();
await host.RunAsync();
