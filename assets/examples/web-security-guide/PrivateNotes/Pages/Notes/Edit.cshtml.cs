using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PrivateNotes.Data;
using PrivateNotes.Models;

namespace PrivateNotes.Pages.Notes;

public sealed class EditModel(NotesDbContext database, UserManager<IdentityUser> users) : PageModel
{
    [BindProperty] public NoteInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        string? ownerId = users.GetUserId(User);
        Note? note = await database.Notes.AsNoTracking().SingleOrDefaultAsync(
            note => note.Id == id && note.OwnerId == ownerId, HttpContext.RequestAborted);
        if (note is null) return NotFound();
        Input = new NoteInput { Title = note.Title, Body = note.Body };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        string? ownerId = users.GetUserId(User);
        Note? note = await database.Notes.SingleOrDefaultAsync(
            note => note.Id == id && note.OwnerId == ownerId, HttpContext.RequestAborted);
        if (note is null) return NotFound();
        if (!ModelState.IsValid) return Page();
        note.Title = Input.Title.Trim();
        note.Body = Input.Body;
        note.UpdatedAtUtc = DateTime.UtcNow;
        await database.SaveChangesAsync(HttpContext.RequestAborted);
        return RedirectToPage("Index");
    }
}
