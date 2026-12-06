using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TodoData;

// Model/migration generation needs no live database or development password.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<TodoDbContext>
{
    public TodoDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<TodoDbContext>()
            .UseSqlServer("Server=127.0.0.1,1433;Database=todo_design")
            .Options);
}
