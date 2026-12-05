using ReportJobs;
using ReportWorker;

var builder = Host.CreateApplicationBuilder(args);
var workerId = builder.Configuration["Worker:Id"];
if (workerId is not ("A" or "B"))
{
    throw new InvalidOperationException("Set Worker__Id to A or B.");
}

var server = builder.Configuration["Database:Server"]
    ?? throw new InvalidOperationException("Set Database__Server.");
var password = builder.Configuration["Database:Password"]
    ?? throw new InvalidOperationException("Set Database__Password.");
var connectionString = JobStore.CreateConnectionString(server, password);

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(8));
builder.Services.AddSingleton(new WorkerIdentity(workerId));
builder.Services.AddScoped(_ => new JobStore(connectionString));
builder.Services.AddHostedService<ReportWorkerService>();

await builder.Build().RunAsync();
