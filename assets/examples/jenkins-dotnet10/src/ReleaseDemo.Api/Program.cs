using ReleaseDemo.Api;

var startedAt = DateTimeOffset.UtcNow;
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(_ => ReleaseMetadata.Load(
    builder.Configuration,
    builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName,
    startedAt));
builder.Services.AddSingleton<TodoStore>();

var app = builder.Build();
_ = app.Services.GetRequiredService<ReleaseMetadata>();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/api/info", (ReleaseMetadata metadata) => Results.Ok(metadata));
app.MapGet("/api/todos", (TodoStore todos) => Results.Ok(todos.GetAll()));
app.MapGet("/api/todos/{id:int}", (int id, TodoStore todos) =>
    todos.Find(id) is { } todo ? Results.Ok(todo) : Results.NotFound());
app.MapPost("/api/todos", (CreateTodoRequest request, TodoStore todos) =>
{
    var title = request.Title?.Trim();
    if (string.IsNullOrWhiteSpace(title) || title.Length > 120)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["title"] = ["Title must contain 1 to 120 characters after trimming."]
        });
    }

    var todo = todos.Add(title);
    return Results.Created($"/api/todos/{todo.Id}", todo);
});

app.Run();

// WebApplicationFactory uses this entry point for real HTTP pipeline tests.
public partial class Program;
