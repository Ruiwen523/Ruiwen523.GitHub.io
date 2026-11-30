using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PrivateNotes.Data;

namespace PrivateNotes.Pages.Notes;

public sealed class DeleteModel(NotesDbContext database, UserManager<IdentityUser> users) : PageModel
{
    public IActionResult OnGet() => StatusCode(StatusCodes.Status405MethodNotAllowed);

    public async Task<IActionResult> OnPostAsync(int id)
    {
        string? ownerId = users.GetUserId(User);
        var note = await database.Notes.SingleOrDefaultAsync(
            note => note.Id == id && note.OwnerId == ownerId, HttpContext.RequestAborted);
        if (note is null) return NotFound();
        database.Notes.Remove(note);
        await database.SaveChangesAsync(HttpContext.RequestAborted);
        return RedirectToPage("Index");
    }
}
