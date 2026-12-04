using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TodoApi;
using TodoApi.Data;

var builder = WebApplication.CreateBuilder(args);

string configuredPath = builder.Configuration["TodoDatabasePath"] ?? "data/todos.db";
if (string.IsNullOrWhiteSpace(configuredPath))
{
    throw new InvalidOperationException("TodoDatabasePath must not be empty.");
}

string databasePath = Path.GetFullPath(configuredPath, builder.Environment.ContentRootPath);
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
string connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();

builder.Services.AddDbContext<TodoDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddProblemDetails();
builder.Services.AddValidation();
builder.AddApiAuthentication();
builder.Services.AddApiDocumentation();

var app = builder.Build();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception is BadHttpRequestException requestError
        ? requestError.StatusCode
        : StatusCodes.Status500InternalServerError
});
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<TodoDbContext>().Database.MigrateAsync();
}

app.MapApiDocumentation();

app.MapGet("/healthz", () => TypedResults.Ok(new HealthResponse("healthy")))
    .AllowAnonymous()
    .WithName("HealthCheck")
    .WithTags("Operations")
    .WithSummary("Check whether the API process responds.")
    .WithDescription("This liveness endpoint does not check the database.");
app.MapTodoEndpoints();

app.Run();

// Public entry point used by the integration tests.
public partial class Program { }

public sealed record HealthResponse(string Status);
