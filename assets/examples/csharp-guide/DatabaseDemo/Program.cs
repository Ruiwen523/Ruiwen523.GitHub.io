using Microsoft.Data.Sqlite;

// The in-memory database lives as long as this open connection.
using var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();

// Create the schema before writing or querying data.
using (var create = connection.CreateCommand())
{
    create.CommandText = "CREATE TABLE People (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)";
    create.ExecuteNonQuery();
}

long id;
// Create a row and retain its ID for all later operations.
using (var insert = connection.CreateCommand())
{
    insert.CommandText = "INSERT INTO People (Name) VALUES ($name)";
    insert.Parameters.Add("$name", SqliteType.Text).Value = "Ada";
    RequireOneRow(insert.ExecuteNonQuery());

    using var identity = connection.CreateCommand();
    identity.CommandText = "SELECT last_insert_rowid()";
    id = (long)(identity.ExecuteScalar() ?? throw new InvalidOperationException("Missing ID"));
}
Console.WriteLine($"created: id={id}, name={FindName(connection, id)}");

// Update only the row identified by its primary key.
using (var update = connection.CreateCommand())
{
    update.CommandText = "UPDATE People SET Name = $name WHERE Id = $id";
    update.Parameters.Add("$name", SqliteType.Text).Value = "Grace";
    update.Parameters.Add("$id", SqliteType.Integer).Value = id;
    RequireOneRow(update.ExecuteNonQuery());
}
Console.WriteLine($"updated: id={id}, name={FindName(connection, id)}");

// Delete the same row, then demonstrate a missing query result.
using (var delete = connection.CreateCommand())
{
    delete.CommandText = "DELETE FROM People WHERE Id = $id";
    delete.Parameters.Add("$id", SqliteType.Integer).Value = id;
    RequireOneRow(delete.ExecuteNonQuery());
}
Console.WriteLine($"deleted: id={id}, name={FindName(connection, id) ?? "<missing>"}");

static string? FindName(SqliteConnection connection, long id)
{
    using var query = connection.CreateCommand();
    query.CommandText = "SELECT Name FROM People WHERE Id = $id";
    query.Parameters.Add("$id", SqliteType.Integer).Value = id;
    return (string?)query.ExecuteScalar();
}

static void RequireOneRow(int affectedRows)
{
    if (affectedRows != 1)
    {
        throw new InvalidOperationException($"Expected one affected row, got {affectedRows}.");
    }
}
