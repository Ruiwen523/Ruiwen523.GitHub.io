using System.ComponentModel.DataAnnotations;

namespace PrivateNotes.Models;

public sealed class Note
{
    public int Id { get; set; }
    [MaxLength(450)] public string OwnerId { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Body { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class NoteInput
{
    [Required(ErrorMessage = "請輸入標題。")]
    [StringLength(120, ErrorMessage = "標題最多 120 字。")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "請輸入內容。")]
    [StringLength(4000, ErrorMessage = "內容最多 4000 字。")]
    public string Body { get; set; } = "";
}
