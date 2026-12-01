using Microsoft.Extensions.Configuration;
using Npgsql;

namespace TodoData;

public static class DatabaseSettings
{
    public static string ConnectionString(IConfiguration configuration)
    {
        var passwordFile = configuration["Database:PasswordFile"] ?? "/run/secrets/db_password";
        if (!Path.IsPathFullyQualified(passwordFile) || !File.Exists(passwordFile))
            throw new InvalidOperationException("Database:PasswordFile must identify an existing absolute secret file path.");
        var password = File.ReadAllText(passwordFile).TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Database secret file must not be empty.");

        return new NpgsqlConnectionStringBuilder
        {
            Host = configuration["Database:Host"] ?? "db",
            Port = int.Parse(configuration["Database:Port"] ?? "5432", System.Globalization.CultureInfo.InvariantCulture),
            Database = configuration["Database:Name"] ?? "todo",
            Username = configuration["Database:Username"] ?? "todo",
            Password = password,
            Timeout = 5,
            CommandTimeout = 15,
            IncludeErrorDetail = false,
            // Same-host Compose network only. A remote database needs its own
            // TLS/certificate configuration; this example does not configure it.
            SslMode = SslMode.Disable
        }.ConnectionString;
    }
}
