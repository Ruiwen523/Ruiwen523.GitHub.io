using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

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

        var host = configuration["Database:Host"] ?? "db";
        var port = int.Parse(configuration["Database:Port"] ?? "1433", System.Globalization.CultureInfo.InvariantCulture);
        var trustServerCertificate = bool.Parse(configuration["Database:TrustServerCertificate"] ?? "false");
        return new SqlConnectionStringBuilder
        {
            DataSource = $"{host},{port}",
            InitialCatalog = configuration["Database:Name"] ?? "todo",
            UserID = configuration["Database:Username"] ?? "sa",
            Password = password,
            ConnectTimeout = 5,
            CommandTimeout = 15,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = trustServerCertificate
        }.ConnectionString;
    }
}
