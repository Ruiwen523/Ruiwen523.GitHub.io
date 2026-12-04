using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace TodoApi;

internal static class ApiAuthentication
{
    public const string TodoWriter = "TodoWriter";

    public static void AddApiAuthentication(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment())
        {
            // The SDK's user-jwts command configures the Development Bearer scheme.
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options => options.IncludeErrorDetails = false);
        }
        else
        {
            string? authority = builder.Configuration["Jwt:Authority"];
            string? audience = builder.Configuration["Jwt:Audience"];
            if (!Uri.TryCreate(authority, UriKind.Absolute, out var authorityUri)
                || authorityUri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(audience))
            {
                throw new InvalidOperationException(
                    "Outside Development, set Jwt:Authority to an HTTPS issuer authority and set Jwt:Audience.");
            }

            const string externalScheme = "ExternalBearer";
            builder.Services.AddAuthentication(externalScheme)
                .AddJwtBearer(externalScheme, options =>
                {
                    options.Authority = authorityUri.AbsoluteUri;
                    options.Audience = audience;
                    options.RequireHttpsMetadata = true;
                    options.IncludeErrorDetails = false;
                });
        }

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(TodoWriter, policy => policy.RequireRole(TodoWriter));
    }
}
