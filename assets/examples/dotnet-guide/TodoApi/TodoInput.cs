namespace TodoApi;

// Requests cannot assign database-generated IDs or other server-owned fields.
public sealed record TodoInput(string? Title, bool IsComplete);
