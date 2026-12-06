using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using TodoData;

try
{
    var builder = Host.CreateApplicationBuilder(args);
    var options = new DbContextOptionsBuilder<TodoDbContext>()
        .UseSqlServer(DatabaseSettings.ConnectionString(builder.Configuration)).Options;
    await using var database = new TodoDbContext(options);
    await database.Database.MigrateAsync();
    Console.WriteLine("Database migrations completed. No sample rows were inserted.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Migration failed ({error.GetType().Name}). Check database readiness and secret/configuration; no connection string is logged.");
    return 1;
}
