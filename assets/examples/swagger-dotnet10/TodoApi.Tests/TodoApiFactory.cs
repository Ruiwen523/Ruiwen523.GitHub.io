using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace TodoApi.Tests;

internal sealed class TodoApiFactory : WebApplicationFactory<global::Program>
{
    private const string Issuer = "https://tokens.example.invalid";
    private const string Audience = "todo-integration-tests";

    private readonly string environment;
    private readonly DirectoryInfo storage = Directory.CreateTempSubdirectory("swagger-todo-test-");
    private readonly SymmetricSecurityKey signingKey = new(RandomNumberGenerator.GetBytes(32));
    private string DatabasePath => Path.Combine(storage.FullName, "test.db");

    public TodoApiFactory(string environment = "Development") => this.environment = environment;

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // These settings reach the application before it builds the host and opens SQLite.
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["TodoDatabasePath"] = DatabasePath,
                ["Jwt:Authority"] = Issuer,
                ["Jwt:Audience"] = Audience
            }));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        if (environment == "Development")
        {
            builder.ConfigureTestServices(services =>
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    // Replace the Development signing material. Keep the real JWT handler and policies.
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidIssuer = Issuer,
                        ValidAudience = Audience,
                        IssuerSigningKey = signingKey,
                        RequireExpirationTime = true,
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateIssuerSigningKey = true,
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero
                    };
                }));
        }
    }

    public HttpClient CreateApiClient(string? token = null)
    {
        HttpClient client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }

    public string CreateToken(bool writer = false, string? invalid = null)
    {
        DateTime now = DateTime.UtcNow;
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, "integration-test") };
        if (writer)
        {
            claims.Add(new Claim("role", "TodoWriter"));
        }
        SymmetricSecurityKey key = invalid == "signature"
            ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32))
            : signingKey;
        var token = new JwtSecurityToken(
            issuer: invalid == "issuer" ? "https://other.example.invalid" : Issuer,
            audience: invalid == "audience" ? "different-api" : Audience,
            claims: claims,
            notBefore: now.AddMinutes(-2),
            expires: invalid == "expired" ? now.AddMinutes(-1) : now.AddMinutes(5),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        // Clear only this disposable test database's connection pool before deleting its directory.
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        SqliteConnection.ClearPool(connection);
        if (storage.Exists)
        {
            storage.Delete(recursive: true);
        }
    }
}
