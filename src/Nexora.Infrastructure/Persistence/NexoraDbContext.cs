using Microsoft.EntityFrameworkCore;
using Nexora.Domain.Accounts;
using Nexora.Domain.Libraries;

namespace Nexora.Infrastructure.Persistence;

public sealed class NexoraDbContext(DbContextOptions<NexoraDbContext> options) : DbContext(options)
{
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<KnowledgeBase> Libraries => Set<KnowledgeBase>();
    public DbSet<LibraryDocument> Documents => Set<LibraryDocument>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("nexora");
        modelBuilder.Entity<UserAccount>(user =>
        {
            user.Property(item => item.Email).HasMaxLength(254);
            user.Property(item => item.NormalizedEmail).HasMaxLength(254);
            user.HasIndex(item => item.NormalizedEmail).IsUnique();
        });
        modelBuilder.Entity<KnowledgeBase>(library =>
        {
            library.Property(item => item.Name).HasMaxLength(120);
            library.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.OwnerId);
        });
        modelBuilder.Entity<LibraryDocument>(document =>
        {
            document.Property(item => item.FileName).HasMaxLength(255);
            document.HasOne<KnowledgeBase>().WithMany().HasForeignKey(item => item.LibraryId);
        });
    }
}
