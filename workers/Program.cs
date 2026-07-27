using DotNetEnv;
using VideoMaker.Infrastructure;
using VideoMaker.Worker;


#if DEBUG
Env.Load("D:/repos/_IA/VideoMaker/.env");
#endif

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddVideoMakerInfrastructure(builder.Configuration);
builder.Services.AddHostedService<ProjectJobWorker>();
builder.Services.AddHostedService<ShortsAutomationWorker>();

var host = builder.Build();
await host.RunAsync();
