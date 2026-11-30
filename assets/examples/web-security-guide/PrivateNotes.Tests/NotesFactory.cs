using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PrivateNotes.Tests;

internal sealed class NotesFactory(string stateDirectory, bool initialize = true)
    : WebApplicationFactory<global::Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Notes:DatabasePath", Path.Combine(stateDirectory, "notes.db"));
        builder.UseSetting("Notes:KeyDirectory", Path.Combine(stateDirectory, "keys"));
        builder.UseSetting("Notes:InitializeDatabase", initialize.ToString());
    }

    public HttpClient NewClient(bool handleCookies = true) => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = handleCookies
    });
}
