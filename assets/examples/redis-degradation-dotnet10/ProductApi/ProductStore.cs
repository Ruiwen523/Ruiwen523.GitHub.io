using System.Data;
using Microsoft.Data.SqlClient;

internal sealed class ProductStore(string server, string password)
{
    private readonly string _connectionString = new SqlConnectionStringBuilder
    {
        DataSource = server,
        InitialCatalog = "RedisDegradationLab",
        // The isolated Compose lab uses the bootstrap login. Deployed apps need their own login.
        UserID = "sa",
        Password = password,
        Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = true,
        ConnectTimeout = 5,
        ApplicationName = "RedisDegradationLab"
    }.ConnectionString;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var masterSettings = new SqlConnectionStringBuilder(_connectionString)
        {
            InitialCatalog = "master",
            Pooling = false
        };

        // Both APs can start together. Hold a master session lock through database and schema setup.
        await using var master = new SqlConnection(masterSettings.ConnectionString);
        await master.OpenAsync(cancellationToken);
        await using (var bootstrap = new SqlCommand("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = N'RedisDegradationLab.Initialize',
                @LockMode = N'Exclusive',
                @LockOwner = N'Session',
                @LockTimeout = 60000;
            IF @result < 0
                THROW 51000, 'Could not acquire the product database setup lock.', 1;
            IF DB_ID(N'RedisDegradationLab') IS NULL
                CREATE DATABASE [RedisDegradationLab];
            """, master) { CommandTimeout = 75 })
        {
            await bootstrap.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var schema = new SqlCommand("""
            SET XACT_ABORT ON;
            IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
                CREATE TABLE dbo.Products (
                    Id int NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
                    Name nvarchar(80) NOT NULL,
                    [Version] int NOT NULL CONSTRAINT CK_Products_Version CHECK ([Version] > 0),
                    [Description] nvarchar(160) NOT NULL
                );

            INSERT dbo.Products (Id, Name, [Version], [Description])
            SELECT seed.Id, seed.Name, 1, seed.[Description]
            FROM (VALUES
                (1, N'Mechanical Keyboard', N'A compact mechanical keyboard.'),
                (2, N'Wireless Mouse', N'An ergonomic wireless mouse.'),
                (3, N'USB-C Hub', N'A four-port USB-C hub.'),
                (4, N'Laptop Stand', N'A folding laptop stand.'),
                (5, N'Web Camera', N'A desktop web camera.'),
                (6, N'Headphones', N'A pair of over-ear headphones.'),
                (7, N'Monitor Arm', N'An adjustable monitor arm.'),
                (8, N'Desk Lamp', N'A dimmable desk lamp.'),
                (9, N'Cable Organizer', N'A cable organizer for a desk.'),
                (10, N'Card Reader', N'A USB memory card reader.')
            ) seed(Id, Name, [Description])
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Products existing WHERE existing.Id = seed.Id);
            """, connection, transaction) { CommandTimeout = 10 };
        await schema.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<ProductSnapshot?> ReadAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("""
            SELECT Id, Name, [Version], [Description] FROM dbo.Products WHERE Id = @id;
            """, connection) { CommandTimeout = 5 };
        command.Parameters.Add("@id", SqlDbType.Int).Value = id;
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        return await rows.ReadAsync(cancellationToken) ? ReadProduct(rows) : null;
    }

    public async Task<IReadOnlyList<(int Id, int Version)>> ReadVersionsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("SELECT Id, [Version] FROM dbo.Products;", connection)
        {
            CommandTimeout = 5
        };
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        var versions = new List<(int, int)>();
        while (await rows.ReadAsync(cancellationToken))
        {
            versions.Add((rows.GetInt32(0), rows.GetInt32(1)));
        }

        return versions;
    }

    public async Task<int?> ReadVersionAsync(int id, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("SELECT [Version] FROM dbo.Products WHERE Id = @id;", connection)
        {
            CommandTimeout = 5
        };
        command.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return (int?)await command.ExecuteScalarAsync(cancellationToken);
    }

    public async Task<ProductSnapshot?> RenameAsync(int id, string name, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new SqlCommand("""
            UPDATE dbo.Products
            SET Name = @name, [Version] = [Version] + 1
            OUTPUT inserted.Id, inserted.Name, inserted.[Version], inserted.[Description]
            WHERE Id = @id;
            """, connection, transaction) { CommandTimeout = 5 };
        command.Parameters.Add("@id", SqlDbType.Int).Value = id;
        command.Parameters.Add("@name", SqlDbType.NVarChar, 80).Value = name;
        ProductSnapshot? product;
        await using (var rows = await command.ExecuteReaderAsync(cancellationToken))
        {
            product = await rows.ReadAsync(cancellationToken) ? ReadProduct(rows) : null;
        }

        // Do not interrupt a commit just after the customer disconnects.
        await transaction.CommitAsync(CancellationToken.None);
        return product;
    }

    private static ProductSnapshot ReadProduct(SqlDataReader row)
        => new(row.GetInt32(0), row.GetString(1), row.GetInt32(2), row.GetString(3));
}

internal sealed record ProductSnapshot(int Id, string Name, int Version, string Description);
