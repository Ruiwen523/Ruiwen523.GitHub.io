using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PrivateNotes.Models;

namespace PrivateNotes.Data;

public sealed class NotesDbContext(DbContextOptions<NotesDbContext> options)
    : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Note> Notes => Set<Note>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Note>().HasOne<IdentityUser>().WithMany()
            .HasForeignKey(note => note.OwnerId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Note>().HasIndex(note => new { note.OwnerId, note.Id });
    }
}
