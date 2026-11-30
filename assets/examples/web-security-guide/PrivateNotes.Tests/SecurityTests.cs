using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PrivateNotes.Data;
using PrivateNotes.Models;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace PrivateNotes.Tests;

[TestClass]
public sealed partial class SecurityTests
{
    private const string TestPassword = "Tutorial!Pass2026";
    private NotesFactory? factory;
    private HttpClient? client;
    private string stateDirectory = "";
    private NotesFactory Factory => factory ?? throw new InvalidOperationException("Factory not initialized.");
    private HttpClient Client => client ?? throw new InvalidOperationException("Client not initialized.");

    [TestInitialize]
    public void Initialize()
    {
        // Compiled tests live in the ignored .bundle workspace used for verification.
        stateDirectory = Path.Combine(AppContext.BaseDirectory, "test-state", Guid.NewGuid().ToString("N"));
        factory = new NotesFactory(stateDirectory);
        client = factory.NewClient();
    }

    [TestCleanup]
    public async Task CleanupAsync()
    {
        client?.Dispose();
        if (factory is not null) await factory.DisposeAsync();
    }

    [TestMethod]
    public async Task AnonymousNotesRequest_RedirectsToLogin()
    {
        using HttpResponseMessage response = await Client.GetAsync("/Notes");
        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.IsNotNull(response.Headers.Location);
        StringAssert.Contains(response.Headers.Location.OriginalString, "/Account/Login");
        StringAssert.Contains(response.Headers.Location.OriginalString, "ReturnUrl=");
    }

    [TestMethod]
    public async Task RealRegistration_SignsInAndStoresPasswordHash()
    {
        string cookie = await RegisterAsync(Client, "alice@example.test");
        StringAssert.StartsWith(cookie, "__Host-PrivateNotes.Auth=");
        using HttpResponseMessage notes = await Client.GetAsync("/Notes");
        Assert.AreEqual(HttpStatusCode.OK, notes.StatusCode);

        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        IdentityUser? user = await users.FindByEmailAsync("alice@example.test");
        Assert.IsNotNull(user);
        Assert.IsFalse(string.IsNullOrWhiteSpace(user.PasswordHash));
        Assert.AreNotEqual(TestPassword, user.PasswordHash);
        Assert.IsTrue(await users.CheckPasswordAsync(user, TestPassword));
    }

    private static async Task<string> TokenAsync(HttpClient browser, string path)
    {
        using HttpResponseMessage response = await browser.GetAsync(path);
        string html = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, html);
        Match match = TokenPattern().Match(html);
        Assert.IsTrue(match.Success, "A server-rendered antiforgery token was not found.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient browser, string path,
        Dictionary<string, string> fields, string? tokenPage = null)
    {
        fields["__RequestVerificationToken"] = await TokenAsync(browser, tokenPage ?? path);
        using FormUrlEncodedContent content = new(fields);
        return await browser.PostAsync(path, content);
    }

    private static async Task<string> RegisterAsync(HttpClient browser, string email)
    {
        using HttpResponseMessage response = await PostFormAsync(browser, "/Account/Register", new()
        {
            ["Input.Email"] = email,
            ["Input.Password"] = TestPassword,
            ["Input.ConfirmPassword"] = TestPassword
        });
        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual("/Notes", response.Headers.Location?.OriginalString);
        string cookie = response.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith("__Host-PrivateNotes.Auth=", StringComparison.Ordinal));
        return cookie;
    }

    private async Task<Note[]> StoredNotesAsync()
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotesDbContext>()
            .Notes.AsNoTracking().OrderBy(note => note.Id).ToArrayAsync();
    }

    private async Task<int> CreateNoteAsync(HttpClient browser, string title = "Private title", string body = "Private body")
    {
        using HttpResponseMessage response = await PostFormAsync(browser, "/Notes/Create", new()
        {
            ["Input.Title"] = title, ["Input.Body"] = body
        });
        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await StoredNotesAsync()).Last().Id;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
