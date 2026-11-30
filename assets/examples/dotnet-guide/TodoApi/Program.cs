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

// Relative paths are anchored to this project's content root, not the shell's directory.
// In deployment, configure an absolute path on writable, persistent storage.
string databasePath = Path.GetFullPath(configuredPath, builder.Environment.ContentRootPath);
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
string connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();

builder.Services.AddDbContext<TodoDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // Development can throw for binding errors; preserve their HTTP status.
    StatusCodeSelector = exception => exception is BadHttpRequestException requestError
        ? requestError.StatusCode
        : StatusCodes.Status500InternalServerError
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// This checks whether the process responds; it is not a database readiness probe.
app.MapGet("/healthz", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/todos", async (TodoDbContext database, CancellationToken cancellationToken) =>
    await database.Todos.AsNoTracking()
        .OrderBy(todo => todo.Id)
        .ToArrayAsync(cancellationToken));

app.MapGet("/todos/{id:int}", async (int id, TodoDbContext database,
    CancellationToken cancellationToken) =>
{
    TodoItem? todo = await database.Todos.AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    return todo is null ? MissingTodo(id) : Results.Ok(todo);
})
    .Produces<TodoItem>()
    .ProducesProblem(StatusCodes.Status404NotFound);

app.MapPost("/todos", async (TodoInput input, TodoDbContext database,
    CancellationToken cancellationToken) =>
{
    string title = input.Title?.Trim() ?? string.Empty;
    if (title.Length is < 1 or > 120)
    {
        return InvalidTitle();
    }

    var todo = new TodoItem { Title = title, IsComplete = input.IsComplete };
    database.Todos.Add(todo);
    await database.SaveChangesAsync(cancellationToken);
    return Results.Created($"/todos/{todo.Id}", todo);
})
    .Produces<TodoItem>(StatusCodes.Status201Created)
    .ProducesValidationProblem();

app.MapPut("/todos/{id:int}", async (int id, TodoInput input, TodoDbContext database,
    CancellationToken cancellationToken) =>
{
    string title = input.Title?.Trim() ?? string.Empty;
    if (title.Length is < 1 or > 120)
    {
        return InvalidTitle();
    }

    TodoItem? todo = await database.Todos.FindAsync([id], cancellationToken);
    if (todo is null)
    {
        return MissingTodo(id);
    }

    todo.Title = title;
    todo.IsComplete = input.IsComplete;
    await database.SaveChangesAsync(cancellationToken);
    return Results.NoContent();
})
    .Produces(StatusCodes.Status204NoContent)
    .ProducesValidationProblem()
    .ProducesProblem(StatusCodes.Status404NotFound);

app.MapDelete("/todos/{id:int}", async (int id, TodoDbContext database,
    CancellationToken cancellationToken) =>
{
    TodoItem? todo = await database.Todos.FindAsync([id], cancellationToken);
    if (todo is null)
    {
        return MissingTodo(id);
    }

    database.Todos.Remove(todo);
    await database.SaveChangesAsync(cancellationToken);
    return Results.NoContent();
})
    .Produces(StatusCodes.Status204NoContent)
    .ProducesProblem(StatusCodes.Status404NotFound);

app.Run();

static IResult InvalidTitle() => Results.ValidationProblem(new Dictionary<string, string[]>
{
    ["title"] = ["Title must contain 1 to 120 characters after trimming."]
});

static IResult MissingTodo(int id) => Results.Problem(
    statusCode: StatusCodes.Status404NotFound,
    title: "Todo not found",
    detail: $"No todo exists with ID {id}.");

// WebApplicationFactory uses this public entry point for integration tests.
public partial class Program { }
