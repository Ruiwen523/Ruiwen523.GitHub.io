namespace ReleaseDemo.Api;

public sealed record TodoItem(int Id, string Title, bool IsComplete);
public sealed record CreateTodoRequest(string? Title);

// Deliberately in memory: restarting or deploying the app resets these demo items.
public sealed class TodoStore
{
    private readonly object gate = new();
    private readonly List<TodoItem> items =
    [
        new(1, "Push a commit to Git", true),
        new(2, "Run the Jenkins test gate", true),
        new(3, "Verify the deployed release", false)
    ];
    private int nextId = 4;

    public TodoItem[] GetAll()
    {
        lock (gate) return items.ToArray();
    }

    public TodoItem? Find(int id)
    {
        lock (gate) return items.Find(item => item.Id == id);
    }

    public TodoItem Add(string title)
    {
        lock (gate)
        {
            var todo = new TodoItem(nextId++, title, false);
            items.Add(todo);
            return todo;
        }
    }
}
