using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace PrivateNotes.Pages.Account;

[AllowAnonymous]
[EnableRateLimiting("auth")]
public sealed class RegisterModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) : PageModel
{
    [BindProperty] public RegisterInput Input { get; set; } = new();
    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        string email = Input.Email.Trim();
        var user = new IdentityUser { UserName = email, Email = email };
        IdentityResult result = await users.CreateAsync(user, Input.Password);
        if (result.Succeeded)
        {
            await signIn.SignInAsync(user, isPersistent: false);
            return RedirectToPage("/Notes/Index");
        }
        ModelState.AddModelError("", "無法建立帳號。請確認資料及密碼規則，或改用登入。");
        return Page();
    }

    public sealed class RegisterInput
    {
        [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
        [Required, StringLength(128, MinimumLength = 12), DataType(DataType.Password)]
        public string Password { get; set; } = "";
        [Required, Compare(nameof(Password)), DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = "";
    }
}
