using Microsoft.EntityFrameworkCore;
using TodoData;

if (args.Contains("--healthcheck", StringComparer.Ordinal))
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        using var response = await client.GetAsync("http://127.0.0.1:8080/health/ready");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException) { return 1; }
    catch (TaskCanceledException) { return 1; }
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddDbContext<TodoDbContext>(options => options.UseSqlServer(
    DatabaseSettings.ConnectionString(builder.Configuration),
    sqlServer => sqlServer.EnableRetryOnFailure(3, TimeSpan.FromSeconds(2), null)));
var app = builder.Build();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = error => error is BadHttpRequestException requestError ? requestError.StatusCode : 500
});
app.UseDefaultFiles();
app.UseStaticFiles();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapGet("/info", () => Results.Ok(new
{
    application = "Docker .NET 10 Todo workshop",
    endpoints = new[] { "/health/live", "/health/ready", "/todos" },
    scope = "Local learning API; authentication is not implemented."
}));
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet("/health/ready", async (TodoDbContext db, ILogger<Program> logger, CancellationToken token) =>
{
    using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
    budget.CancelAfter(TimeSpan.FromSeconds(3));
    var readinessToken = budget.Token;
    try
    {
        if (!await db.Database.CanConnectAsync(readinessToken) || (await db.Database.GetPendingMigrationsAsync(readinessToken)).Any())
            return Results.Problem(statusCode: 503, title: "Database is not ready.");
        _ = await db.Todos.AsNoTracking().AnyAsync(readinessToken);
        return Results.Ok(new { status = "ready" });
    }
    catch (OperationCanceledException) when (!token.IsCancellationRequested)
    {
        return Results.Problem(statusCode: 503, title: "Database readiness deadline exceeded.");
    }
    catch (Exception error) when (error is not OperationCanceledException)
    {
        logger.LogWarning("Readiness failed ({ExceptionType}).", error.GetType().Name);
        return Results.Problem(statusCode: 503, title: "Database is not ready.");
    }
});
app.MapGet("/todos", async (TodoDbContext db, CancellationToken token) =>
    Results.Ok(await db.Todos.AsNoTracking().OrderBy(todo => todo.Id).ToListAsync(token)));
app.MapGet("/todos/{id:int}", async (int id, TodoDbContext db, CancellationToken token) =>
    await db.Todos.AsNoTracking().SingleOrDefaultAsync(todo => todo.Id == id, token) is { } todo
        ? Results.Ok(todo) : Results.NotFound());
app.MapPost("/todos", async (TodoWriteRequest request, TodoDbContext db, CancellationToken token) =>
{
    var title = request.Title?.Trim();
    if (string.IsNullOrEmpty(title) || title.Length > 120)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["title"] = ["Title must contain 1–120 UTF-16 code units after trimming."] });
    var todo = new TodoItem { Title = title, IsCompleted = request.IsCompleted };
    db.Todos.Add(todo);
    await db.SaveChangesAsync(token);
    return Results.Created($"/todos/{todo.Id}", todo);
});
app.MapPut("/todos/{id:int}", async (int id, TodoWriteRequest request, TodoDbContext db, CancellationToken token) =>
{
    var title = request.Title?.Trim();
    if (string.IsNullOrEmpty(title) || title.Length > 120)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["title"] = ["Title must contain 1–120 UTF-16 code units after trimming."] });
    var todo = await db.Todos.FindAsync([id], token);
    if (todo is null) return Results.NotFound();
    todo.Title = title;
    todo.IsCompleted = request.IsCompleted;
    await db.SaveChangesAsync(token);
    return Results.NoContent();
});
app.MapDelete("/todos/{id:int}", async (int id, TodoDbContext db, CancellationToken token) =>
{
    var todo = await db.Todos.FindAsync([id], token);
    if (todo is null) return Results.NotFound();
    db.Todos.Remove(todo);
    await db.SaveChangesAsync(token);
    return Results.NoContent();
});
// No EnsureCreated/Migrate here. The separate migrator must complete first.
app.Run();
return 0;

public sealed record TodoWriteRequest(string? Title, bool IsCompleted);
