using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace SqlServerMultiAp;

internal sealed class LoginDatabase(string connectionString)
{
    public static string CreateConnectionString(string server, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        // The local Compose instance uses a development certificate and the bootstrap account.
        return new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = "MultiApLoginLab",
            UserID = "sa",
            Password = password,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = true,
            ConnectTimeout = 3,
            ApplicationName = "SqlServerMultiAp"
        }.ConnectionString;
    }

    public async Task InitializeAsync(CancellationToken token)
    {
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var connection = new SqlConnection(master.ConnectionString))
        {
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandText = "IF DB_ID(N'MultiApLoginLab') IS NULL CREATE DATABASE [MultiApLoginLab];";
            await command.ExecuteNonQueryAsync(token);
        }

        await using var db = CreateConnection();
        await db.OpenAsync(token);
        await using var schema = db.CreateCommand();
        schema.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF OBJECT_ID(N'dbo.AccountTickets', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.AccountTickets (
                    AccountHash binary(32) NOT NULL CONSTRAINT PK_AccountTickets PRIMARY KEY,
                    Generation binary(32) NOT NULL,
                    ProtectedTicket varbinary(max) NOT NULL,
                    ExpiresUtc datetime2(7) NOT NULL
                );
                CREATE INDEX IX_AccountTickets_ExpiresUtc ON dbo.AccountTickets(ExpiresUtc);
            END;
            IF OBJECT_ID(N'dbo.DataProtectionKeys', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.DataProtectionKeys (
                    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DataProtectionKeys PRIMARY KEY,
                    FriendlyName nvarchar(max) NULL,
                    Xml nvarchar(max) NULL
                );
            END;
            COMMIT TRANSACTION;
            """;
        await schema.ExecuteNonQueryAsync(token);
    }

    public async Task<bool> IsReadyAsync(CancellationToken token)
    {
        await using var db = CreateConnection();
        await db.OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandTimeout = 2;
        command.CommandText = """
            SELECT CASE WHEN OBJECT_ID(N'dbo.AccountTickets', N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.DataProtectionKeys', N'U') IS NOT NULL THEN 1 ELSE 0 END;
            """;
        return await command.ExecuteScalarAsync(token) is 1;
    }

    public SqlConnection CreateConnection() => new(connectionString);

    public static bool IsSqlFailure(Exception error) => error is SqlException
        || (error.InnerException is { } inner && IsSqlFailure(inner));
}

internal sealed class LoginKeyContext(DbContextOptions<LoginKeyContext> options)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<DataProtectionKey>().ToTable("DataProtectionKeys", "dbo");
}
