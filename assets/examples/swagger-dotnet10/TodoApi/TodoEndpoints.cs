using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;

namespace TodoApi;

internal static class TodoEndpoints
{
    public static void MapTodoEndpoints(this IEndpointRouteBuilder app)
    {
        var todos = app.MapGroup("/todos").WithTags("Todos").RequireAuthorization();

        todos.MapGet("", ListTodos)
            .WithName("ListTodos")
            .WithSummary("List todos.")
            .WithDescription("Use the optional isComplete query parameter to filter by completion.")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        todos.MapGet("/{id:int}", GetTodo)
            .WithName("GetTodo")
            .WithSummary("Find a todo by ID.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        todos.MapPost("", CreateTodo)
            .WithName("CreateTodo")
            .WithSummary("Create a todo and return its location.")
            .WithDescription("Requires the TodoWriter role.")
            .RequireAuthorization(ApiAuthentication.TodoWriter)
            .ProducesValidationProblem();

        todos.MapPut("/{id:int}", UpdateTodo)
            .WithName("UpdateTodo")
            .WithSummary("Replace a todo's title and completion state.")
            .WithDescription("Requires the TodoWriter role.")
            .RequireAuthorization(ApiAuthentication.TodoWriter)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        todos.MapDelete("/{id:int}", DeleteTodo)
            .WithName("DeleteTodo")
            .WithSummary("Delete a todo by ID.")
            .WithDescription("Requires the TodoWriter role.")
            .RequireAuthorization(ApiAuthentication.TodoWriter)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<TodoResponse[]>> ListTodos(
        bool? isComplete, TodoDbContext database, CancellationToken cancellationToken)
    {
        var query = database.Todos.AsNoTracking();
        if (isComplete is bool done)
        {
            query = query.Where(todo => todo.IsComplete == done);
        }

        var todos = await query.OrderBy(todo => todo.Id)
            .Select(todo => new TodoResponse(todo.Id, todo.Title, todo.IsComplete))
            .ToArrayAsync(cancellationToken);
        return TypedResults.Ok(todos);
    }

    private static async Task<Results<Ok<TodoResponse>, ProblemHttpResult>> GetTodo(
        int id, TodoDbContext database, CancellationToken cancellationToken)
    {
        TodoItem? todo = await database.Todos.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return todo is null ? MissingTodo(id) : TypedResults.Ok(ToResponse(todo));
    }

    private static async Task<CreatedAtRoute<TodoResponse>> CreateTodo(
        TodoInput input, TodoDbContext database, CancellationToken cancellationToken)
    {
        var todo = new TodoItem { Title = input.Title.Trim(), IsComplete = input.IsComplete };
        database.Todos.Add(todo);
        await database.SaveChangesAsync(cancellationToken);
        return TypedResults.CreatedAtRoute(ToResponse(todo), "GetTodo", new { id = todo.Id });
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> UpdateTodo(
        int id, TodoInput input, TodoDbContext database, CancellationToken cancellationToken)
    {
        TodoItem? todo = await database.Todos.FindAsync([id], cancellationToken);
        if (todo is null)
        {
            return MissingTodo(id);
        }

        todo.Title = input.Title.Trim();
        todo.IsComplete = input.IsComplete;
        await database.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteTodo(
        int id, TodoDbContext database, CancellationToken cancellationToken)
    {
        TodoItem? todo = await database.Todos.FindAsync([id], cancellationToken);
        if (todo is null)
        {
            return MissingTodo(id);
        }

        database.Todos.Remove(todo);
        await database.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static TodoResponse ToResponse(TodoItem todo) => new(todo.Id, todo.Title, todo.IsComplete);

    private static ProblemHttpResult MissingTodo(int id) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Todo not found",
        detail: $"No todo exists with ID {id}.");
}
