using Microsoft.EntityFrameworkCore;

namespace FileProcessing.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<FileRecord> Files => Set<FileRecord>();
    public DbSet<ProcessingJob> Jobs => Set<ProcessingJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FileRecord>(entity =>
        {
            entity.HasKey(f => f.Id);
            entity.Property(f => f.FileName).IsRequired();
            entity.Property(f => f.ContentType).IsRequired();
        });

        modelBuilder.Entity<ProcessingJob>(entity =>
        {
            entity.HasKey(j => j.Id);
            entity.Property(j => j.ProcessingType).IsRequired();
            entity.Property(j => j.Status).IsRequired();
            entity.HasOne<FileRecord>()
                .WithMany()
                .HasForeignKey(j => j.FileId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
