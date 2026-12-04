using System.ComponentModel.DataAnnotations;

namespace TodoApi;

public sealed record TodoInput
{
    [Required]
    [StringLength(120, MinimumLength = 1)]
    public required string Title { get; init; }

    public bool IsComplete { get; init; }
}

public sealed record TodoResponse(int Id, string Title, bool IsComplete);
