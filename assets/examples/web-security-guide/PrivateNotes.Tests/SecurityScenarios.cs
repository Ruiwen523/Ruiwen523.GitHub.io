using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PrivateNotes.Data;

namespace PrivateNotes.Tests;

public sealed partial class SecurityTests
{
    [TestMethod]
    public async Task RealLoginAndPostLogout_ChangeAuthenticationState()
    {
        await RegisterAsync(Client, "alice@example.test");
        using (HttpResponseMessage logout = await PostFormAsync(Client, "/Account/Logout", new()))
        {
            Assert.AreEqual(HttpStatusCode.Redirect, logout.StatusCode);
        }
        using (HttpResponseMessage denied = await Client.GetAsync("/Notes"))
        {
            Assert.AreEqual(HttpStatusCode.Redirect, denied.StatusCode);
        }
        using (HttpResponseMessage login = await PostFormAsync(Client, "/Account/Login", new()
        {
            ["Input.Email"] = "alice@example.test", ["Input.Password"] = TestPassword
        }))
        {
            Assert.AreEqual(HttpStatusCode.Redirect, login.StatusCode);
        }
        using HttpResponseMessage notes = await Client.GetAsync("/Notes");
        Assert.AreEqual(HttpStatusCode.OK, notes.StatusCode);
    }

    [TestMethod]
    public async Task WrongPassword_DoesNotAuthenticateAndShowsGenericFailure()
    {
        await RegisterAsync(Client, "alice@example.test");
        using HttpClient stranger = Factory.NewClient();
        using HttpResponseMessage login = await PostFormAsync(stranger, "/Account/Login", new()
        {
            ["Input.Email"] = "alice@example.test", ["Input.Password"] = "Wrong!Password2026"
        });
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        StringAssert.Contains(WebUtility.HtmlDecode(await login.Content.ReadAsStringAsync()), "登入失敗");
        using HttpResponseMessage notes = await stranger.GetAsync("/Notes");
        Assert.AreEqual(HttpStatusCode.Redirect, notes.StatusCode);
    }

    [TestMethod]
    public async Task WeakPassword_DoesNotCreateUser()
    {
        using HttpResponseMessage response = await PostFormAsync(Client, "/Account/Register", new()
        {
            ["Input.Email"] = "weak@example.test", ["Input.Password"] = "short", ["Input.ConfirmPassword"] = "short"
        });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.IsNull(await users.FindByEmailAsync("weak@example.test"));
    }

    [TestMethod]
    public async Task ExternalReturnUrl_DoesNotRedirectOutsideTheApplication()
    {
        await RegisterAsync(Client, "alice@example.test");
        using HttpClient loginClient = Factory.NewClient();
        using HttpResponseMessage login = await PostFormAsync(loginClient, "/Account/Login", new()
        {
            ["Input.Email"] = "alice@example.test", ["Input.Password"] = TestPassword,
            ["ReturnUrl"] = "https://outside.example.test/"
        });
        Assert.AreEqual(HttpStatusCode.Redirect, login.StatusCode);
        Assert.AreEqual("/Notes", login.Headers.Location?.OriginalString);
    }

    [TestMethod]
    public async Task Owner_CanCreateReadUpdateAndDeleteThroughRealForms()
    {
        await RegisterAsync(Client, "alice@example.test");
        int id = await CreateNoteAsync(Client, "  First title  ", "First body");
        using HttpResponseMessage editPage = await Client.GetAsync($"/Notes/Edit/{id}");
        Assert.AreEqual(HttpStatusCode.OK, editPage.StatusCode);
        StringAssert.Contains(await editPage.Content.ReadAsStringAsync(), "First title");
        using (HttpResponseMessage edit = await PostFormAsync(Client, $"/Notes/Edit/{id}", new()
        {
            ["Input.Title"] = "Updated", ["Input.Body"] = "Updated body"
        }))
        {
            Assert.AreEqual(HttpStatusCode.Redirect, edit.StatusCode);
        }
        var updated = (await StoredNotesAsync()).Single();
        Assert.AreEqual("Updated", updated.Title);
        Assert.AreEqual("Updated body", updated.Body);
        using HttpResponseMessage delete = await PostFormAsync(Client, $"/Notes/Delete/{id}", new(), "/Notes");
        Assert.AreEqual(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.AreEqual(0, (await StoredNotesAsync()).Length);
    }

    [TestMethod]
    public async Task Bob_CannotListOrReadAlicesNote()
    {
        await RegisterAsync(Client, "alice@example.test");
        int id = await CreateNoteAsync(Client, "Alice secret", "Only Alice should see this");
        using HttpClient bob = Factory.NewClient();
        await RegisterAsync(bob, "bob@example.test");
        string listing = await bob.GetStringAsync("/Notes");
        Assert.IsFalse(listing.Contains("Alice secret", StringComparison.Ordinal));
        using HttpResponseMessage response = await bob.GetAsync($"/Notes/Edit/{id}");
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        using HttpResponseMessage missing = await bob.GetAsync("/Notes/Edit/999999");
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [TestMethod]
    public async Task Bob_CannotUpdateAlicesNoteEvenWithValidCsrfToken()
    {
        await RegisterAsync(Client, "alice@example.test");
        int id = await CreateNoteAsync(Client);
        using HttpClient bob = Factory.NewClient();
        await RegisterAsync(bob, "bob@example.test");
        using HttpResponseMessage response = await PostFormAsync(bob, $"/Notes/Edit/{id}", new()
        {
            ["Input.Title"] = "Changed by Bob", ["Input.Body"] = "Changed"
        }, "/Notes/Create");
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        var stored = (await StoredNotesAsync()).Single();
        Assert.AreEqual("Private title", stored.Title);
        Assert.AreEqual("Private body", stored.Body);
    }

    [TestMethod]
    public async Task Bob_CannotDeleteAlicesNoteEvenWithValidCsrfToken()
    {
        await RegisterAsync(Client, "alice@example.test");
        int id = await CreateNoteAsync(Client);
        using HttpClient bob = Factory.NewClient();
        await RegisterAsync(bob, "bob@example.test");
        using HttpResponseMessage response = await PostFormAsync(bob, $"/Notes/Delete/{id}", new(), "/Notes");
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual(id, (await StoredNotesAsync()).Single().Id);
    }

    [TestMethod]
    public async Task MissingCsrfToken_RejectsCreateWithoutWritingData()
    {
        await RegisterAsync(Client, "alice@example.test");
        using FormUrlEncodedContent content = new(new Dictionary<string, string>
        {
            ["Input.Title"] = "No token", ["Input.Body"] = "Should not be stored"
        });
        using HttpResponseMessage response = await Client.PostAsync("/Notes/Create", content);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual(0, (await StoredNotesAsync()).Length);
    }

    [TestMethod]
    public async Task WrongCsrfToken_RejectsCreateWithoutWritingData()
    {
        await RegisterAsync(Client, "alice@example.test");
        using FormUrlEncodedContent content = new(new Dictionary<string, string>
        {
            ["Input.Title"] = "Wrong token", ["Input.Body"] = "Should not be stored",
            ["__RequestVerificationToken"] = "not-a-valid-token"
        });
        using HttpResponseMessage response = await Client.PostAsync("/Notes/Create", content);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual(0, (await StoredNotesAsync()).Length);
    }

    [TestMethod]
    public async Task MissingCsrfToken_RejectsLogoutAndKeepsSession()
    {
        await RegisterAsync(Client, "alice@example.test");
        using FormUrlEncodedContent empty = new(new Dictionary<string, string>());
        using HttpResponseMessage response = await Client.PostAsync("/Account/Logout", empty);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        using HttpResponseMessage notes = await Client.GetAsync("/Notes");
        Assert.AreEqual(HttpStatusCode.OK, notes.StatusCode);
    }

    [TestMethod]
    public async Task GetDelete_DoesNotMutateData()
    {
        await RegisterAsync(Client, "alice@example.test");
        int id = await CreateNoteAsync(Client);
        using HttpResponseMessage response = await Client.GetAsync($"/Notes/Delete/{id}");
        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.AreEqual(1, (await StoredNotesAsync()).Length);
    }

    [TestMethod]
    public async Task StoredMarkup_IsEncodedInListingAndEditPage()
    {
        await RegisterAsync(Client, "alice@example.test");
        int id = await CreateNoteAsync(Client, "<script>alert(1)</script>",
            "</textarea><img src=x onerror=alert(1)>");
        string listing = await Client.GetStringAsync("/Notes");
        StringAssert.Contains(listing, "&lt;script&gt;");
        Assert.IsFalse(listing.Contains("<script>", StringComparison.Ordinal));
        Assert.IsFalse(listing.Contains("<img src=x", StringComparison.Ordinal));
        string editing = await Client.GetStringAsync($"/Notes/Edit/{id}");
        StringAssert.Contains(editing, "&lt;img");
        Assert.IsFalse(editing.Contains("<img src=x", StringComparison.Ordinal));
        // This inspects response HTML; it does not execute JavaScript or validate browser CSP enforcement.
    }

    [TestMethod]
    public async Task AuthenticationCookieAndResponseHeaders_UseExpectedRestrictions()
    {
        string cookie = (await RegisterAsync(Client, "alice@example.test")).ToLowerInvariant();
        StringAssert.Contains(cookie, "; secure");
        StringAssert.Contains(cookie, "; httponly");
        StringAssert.Contains(cookie, "samesite=lax");
        StringAssert.Contains(cookie, "path=/");
        Assert.IsFalse(cookie.Contains("domain=", StringComparison.Ordinal));
        Assert.IsFalse(cookie.Contains("expires=", StringComparison.Ordinal));
        using HttpResponseMessage response = await Client.GetAsync("/Notes");
        string policy = response.Headers.GetValues("Content-Security-Policy").Single();
        StringAssert.Contains(policy, "script-src 'self'");
        StringAssert.Contains(policy, "frame-ancestors 'none'");
        Assert.IsFalse(policy.Contains("unsafe-inline", StringComparison.Ordinal));
        Assert.AreEqual("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.AreEqual("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.IsTrue(response.Headers.CacheControl?.NoStore == true);
    }

    [TestMethod]
    public async Task ProductionDatabaseFailure_ReturnsGenericErrorWithoutStackOrSql()
    {
        await RegisterAsync(Client, "alice@example.test");
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            // Deliberately break only this test's private SQLite database, never an application endpoint.
            var database = scope.ServiceProvider.GetRequiredService<NotesDbContext>();
            await database.Database.ExecuteSqlRawAsync("DROP TABLE Notes");
        }
        using HttpResponseMessage response = await Client.GetAsync("/Notes");
        string html = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        StringAssert.Contains(html, "暫時無法完成");
        Assert.IsFalse(html.Contains("SqliteException", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("no such table", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("at PrivateNotes", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains(stateDirectory, StringComparison.Ordinal));
        StringAssert.Contains(response.Headers.GetValues("Content-Security-Policy").Single(), "frame-ancestors 'none'");
    }

    [TestMethod]
    public async Task NewHostWithSameDatabaseAndKeys_PreservesNoteAndAuthenticationTicket()
    {
        string cookie = (await RegisterAsync(Client, "alice@example.test")).Split(';')[0];
        await CreateNoteAsync(Client, "Retained after new host", "Stored in SQLite");
        Client.Dispose();
        client = null;
        await Factory.DisposeAsync();
        factory = null;

        await using NotesFactory restarted = new(stateDirectory, initialize: false);
        using HttpClient returningUser = restarted.NewClient(handleCookies: false);
        returningUser.DefaultRequestHeaders.Add("Cookie", cookie);
        using HttpResponseMessage response = await returningUser.GetAsync("/Notes");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "Retained after new host");
        Assert.IsTrue(Directory.GetFiles(Path.Combine(stateDirectory, "keys"), "key-*.xml").Length > 0);
    }

    [TestMethod]
    public async Task SubmittedOwnerId_CannotAssignANoteToAnotherAccount()
    {
        await RegisterAsync(Client, "alice@example.test");
        using HttpClient bob = Factory.NewClient();
        await RegisterAsync(bob, "bob@example.test");
        string aliceId;
        string bobId;
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            IdentityUser? aliceUser = await users.FindByEmailAsync("alice@example.test");
            IdentityUser? bobUser = await users.FindByEmailAsync("bob@example.test");
            Assert.IsNotNull(aliceUser);
            Assert.IsNotNull(bobUser);
            aliceId = aliceUser.Id;
            bobId = bobUser.Id;
        }
        using HttpResponseMessage response = await PostFormAsync(Client, "/Notes/Create", new()
        {
            ["Input.Title"] = "Owned by Alice", ["Input.Body"] = "Cannot choose owner",
            ["OwnerId"] = bobId, ["Input.OwnerId"] = bobId
        });
        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.AreEqual(aliceId, (await StoredNotesAsync()).Single().OwnerId);
    }

    [TestMethod]
    public async Task SqlLookingText_IsStoredAsDataAndDoesNotChangeSchema()
    {
        await RegisterAsync(Client, "alice@example.test");
        const string text = "Robert'); DROP TABLE Notes;--";
        await CreateNoteAsync(Client, text, "Literal text");
        await CreateNoteAsync(Client, "Still usable", "Second note");
        var notes = await StoredNotesAsync();
        Assert.AreEqual(2, notes.Length);
        Assert.AreEqual(text, notes[0].Title);
    }

    [TestMethod]
    public async Task AuthenticationRateLimit_Returns429AfterRepeatedRequests()
    {
        bool rejected = false;
        // At most one minute boundary can occur in this short loop. Two windows
        // of attempts keep the assertion independent of where a window started.
        for (int attempt = 0; attempt < 41; attempt++)
        {
            using HttpResponseMessage response = await Client.GetAsync("/Account/Login");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rejected = true;
                break;
            }
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.IsTrue(rejected, "Repeated authentication requests were not rate limited.");
    }
}
