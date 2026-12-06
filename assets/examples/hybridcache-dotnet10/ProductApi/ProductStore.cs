using System.Data;
using Microsoft.Data.SqlClient;

internal sealed record ProductSnapshot(int Id, string Name, int Version);

internal sealed class ProductStore(string connectionString)
{
    // Local lab only: use a separate least-privilege identity and certificate validation in production.
    public static string CreateConnectionString(string server, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        return new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = "HybridCacheLab",
            UserID = "sa",
            Password = password,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = true,
            ConnectTimeout = 3,
            ApplicationName = "HybridCacheLab"
        }.ConnectionString;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var masterSettings = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var master = new SqlConnection(masterSettings.ConnectionString))
        {
            await master.OpenAsync(cancellationToken);
            await using var create = new SqlCommand(
                "IF DB_ID(N'HybridCacheLab') IS NULL CREATE DATABASE [HybridCacheLab];", master)
            { CommandTimeout = 30 };
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new SqlCommand("""
            SET XACT_ABORT ON;
            IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
            CREATE TABLE dbo.Products (
                Id int NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
                Name nvarchar(80) NOT NULL,
                [Version] int NOT NULL CONSTRAINT DF_Products_Version DEFAULT 1,
                CONSTRAINT CK_Products_Name CHECK (LEN(Name) BETWEEN 1 AND 80),
                CONSTRAINT CK_Products_Version CHECK ([Version] > 0)
            );

            INSERT dbo.Products(Id, Name, [Version])
            SELECT seed.Id, seed.Name, 1
            FROM (VALUES
                (1, N'Mechanical Keyboard'),
                (2, N'Wireless Mouse'),
                (3, N'USB-C Hub')
            ) seed(Id, Name)
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.Products existing WITH (UPDLOCK, HOLDLOCK)
                WHERE existing.Id = seed.Id
            );
            """, connection, transaction)
        { CommandTimeout = 15 };
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await using var connection = await OpenAsync(deadline.Token);
            await using var command = new SqlCommand("""
                SELECT CAST(CASE WHEN COUNT_BIG(*) = 3 THEN 1 ELSE 0 END AS bit)
                FROM dbo.Products WHERE Id IN (1, 2, 3);
                """, connection)
            { CommandTimeout = 2 };
            return (bool)(await command.ExecuteScalarAsync(deadline.Token) ?? false);
        }
        catch (SqlException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    public async Task<ProductSnapshot?> ReadAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new SqlCommand(
            "SELECT Id, Name, [Version] FROM dbo.Products WHERE Id = @id;", connection)
        { CommandTimeout = 5 };
        command.Parameters.Add("@id", SqlDbType.Int).Value = id;
        ProductSnapshot? product = null;
        await using (SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                product = ReadProduct(reader);
            }
        }
        return product;
    }

    public async Task<ProductSnapshot?> RenameAsync(int id, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        name = name.Trim();
        if (name.Length is < 1 or > 80)
        {
            throw new ArgumentException("A product name of 1 to 80 characters is required.", nameof(name));
        }

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new SqlCommand("""
            SET NOCOUNT ON;
            UPDATE dbo.Products
            SET Name = @name, [Version] = [Version] + 1
            OUTPUT inserted.Id, inserted.Name, inserted.[Version]
            WHERE Id = @id;
            """, connection)
        { CommandTimeout = 5 };
        command.Parameters.Add("@id", SqlDbType.Int).Value = id;
        command.Parameters.Add("@name", SqlDbType.NVarChar, 80).Value = name;
        ProductSnapshot? product = null;
        await using (SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            // OUTPUT rows can arrive before the statement completes. Read through DONE and close the
            // reader before returning, so callers invalidate caches only after the auto-commit finishes.
            while (await reader.ReadAsync(cancellationToken))
            {
                product = ReadProduct(reader);
            }
        }
        return product;
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static ProductSnapshot ReadProduct(SqlDataReader reader)
        => new(reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2));
}
