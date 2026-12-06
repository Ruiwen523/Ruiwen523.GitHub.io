using RabbitMQ.Client;
using ReplayLab;
using ReplayWorker;

var builder = Host.CreateApplicationBuilder(args);
var configuration = builder.Configuration;
var role = configuration["Worker:Role"] switch
{
    "publisher" => WorkerRole.Publisher,
    "consumer" => WorkerRole.Consumer,
    "archiver" => WorkerRole.Archiver,
    _ => throw new InvalidOperationException("Set Worker__Role to publisher, consumer, or archiver.")
};
var workerId = configuration["Worker:Id"];
if (workerId is not ("A" or "B"))
{
    throw new InvalidOperationException("Set Worker__Id to A or B.");
}

var databaseServer = configuration["Database:Server"]
    ?? throw new InvalidOperationException("Set Database__Server.");
var databasePassword = configuration["Database:Password"]
    ?? throw new InvalidOperationException("Set Database__Password.");
var connectionString = OrderStore.CreateConnectionString(databaseServer, databasePassword);

var rabbit = new ConnectionFactory
{
    HostName = configuration["Rabbit:Host"] ?? "rabbitmq",
    UserName = configuration["Rabbit:User"] ?? throw new InvalidOperationException("Set Rabbit__User."),
    Password = configuration["Rabbit:Password"] ?? throw new InvalidOperationException("Set Rabbit__Password."),
    ClientProvidedName = $"replay-lab-{role.ToString().ToLowerInvariant()}-{workerId}",
    AutomaticRecoveryEnabled = false,
    RequestedConnectionTimeout = TimeSpan.FromSeconds(3),
    HandshakeContinuationTimeout = TimeSpan.FromSeconds(5),
    ContinuationTimeout = TimeSpan.FromSeconds(5)
};

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton(rabbit);
builder.Services.AddSingleton(new WorkerSettings(role, workerId));
builder.Services.AddScoped(_ => new OrderStore(connectionString));
builder.Services.AddHostedService<ReplayWorkerService>();

await builder.Build().RunAsync();
