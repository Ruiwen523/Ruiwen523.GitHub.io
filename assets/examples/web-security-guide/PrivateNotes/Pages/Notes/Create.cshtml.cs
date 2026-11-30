using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PrivateNotes.Data;
using PrivateNotes.Models;

namespace PrivateNotes.Pages.Notes;

public sealed class CreateModel(NotesDbContext database, UserManager<IdentityUser> users) : PageModel
{
    [BindProperty] public NoteInput Input { get; set; } = new();
    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var note = new Note
        {
            OwnerId = users.GetUserId(User) ?? throw new InvalidOperationException("Missing authenticated user ID."),
            Title = Input.Title.Trim(), Body = Input.Body, UpdatedAtUtc = DateTime.UtcNow
        };
        database.Notes.Add(note);
        await database.SaveChangesAsync(HttpContext.RequestAborted);
        return RedirectToPage("Index");
    }
}
