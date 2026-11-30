using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TodoApi.Data;

namespace TodoApi.Tests;

// Each factory owns a separate database. The connection keeps :memory: alive
// across the independent DbContext instances created for HTTP requests.
internal sealed class TodoApiFactory : WebApplicationFactory<global::Program>
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly string environment;

    public TodoApiFactory(string environment = "Testing")
    {
        this.environment = environment;
        connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TodoDbContext>();
            services.RemoveAll<DbContextOptions<TodoDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<TodoDbContext>>();
            services.AddDbContext<TodoDbContext>(options => options.UseSqlite(connection));
        });
    }

    public async Task MigrateDatabaseAsync()
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        TodoDbContext database = scope.ServiceProvider.GetRequiredService<TodoDbContext>();
        await database.Database.MigrateAsync();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            connection.Dispose();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await connection.DisposeAsync();
    }
}
