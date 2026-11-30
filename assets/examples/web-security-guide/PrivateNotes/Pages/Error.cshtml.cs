using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace PrivateNotes.Pages;

[AllowAnonymous]
[IgnoreAntiforgeryToken] // Re-executed errors do not mutate application data.
public sealed class ErrorModel : PageModel
{
    public void OnGet() { }
    public void OnPost() { }
}
