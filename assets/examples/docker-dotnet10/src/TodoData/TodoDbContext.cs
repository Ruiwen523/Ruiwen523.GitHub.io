using Microsoft.EntityFrameworkCore;

namespace TodoData;

public sealed class TodoDbContext(DbContextOptions<TodoDbContext> options) : DbContext(options)
{
    public DbSet<TodoItem> Todos => Set<TodoItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TodoItem>(entity =>
        {
            entity.ToTable("Todos");
            entity.HasKey(todo => todo.Id);
            entity.Property(todo => todo.Title).IsRequired().HasMaxLength(120);
            // datetime2 stores the UTC clock value. Restore its kind when reading JSON-facing data.
            entity.Property(todo => todo.CreatedAtUtc)
                .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
                .HasColumnType("datetime2");
        });
    }
}
