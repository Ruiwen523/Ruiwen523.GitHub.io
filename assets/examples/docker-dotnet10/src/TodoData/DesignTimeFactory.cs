using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TodoData;

// Model/migration generation needs no live database or development password.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<TodoDbContext>
{
    public TodoDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<TodoDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=todo_design;Username=todo_design")
            .Options);
}
