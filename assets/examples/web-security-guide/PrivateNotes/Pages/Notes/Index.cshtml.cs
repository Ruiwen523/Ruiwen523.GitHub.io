using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PrivateNotes.Data;
using PrivateNotes.Models;

namespace PrivateNotes.Pages.Notes;

public sealed class IndexModel(NotesDbContext database, UserManager<IdentityUser> users) : PageModel
{
    public List<Note> Notes { get; private set; } = [];

    public async Task OnGetAsync()
    {
        string? ownerId = users.GetUserId(User);
        Notes = await database.Notes.AsNoTracking().Where(note => note.OwnerId == ownerId)
            .OrderByDescending(note => note.Id).ToListAsync(HttpContext.RequestAborted);
    }
}
