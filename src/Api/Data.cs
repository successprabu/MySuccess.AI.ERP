using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using MySuccess.Domain;

namespace MySuccess.Api;

public class AppUser : IdentityUser<Guid>
{
    public Guid CompanyId { get; set; }
}

public class ErpDb(DbContextOptions<ErpDb> options) : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<TallyEntry> TallyEntries => Set<TallyEntry>();
    public DbSet<QuoteRevision> QuoteRevisions => Set<QuoteRevision>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Enquiry> Enquiries => Set<Enquiry>();
    public DbSet<TallyStock> TallyStock => Set<TallyStock>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(18, 3);
        builder.Properties<string>().HaveMaxLength(450);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<TallyEntry>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.SourceKey).HasMaxLength(100);
            e.Property(x => x.Payload).HasColumnType("nvarchar(max)").HasMaxLength(-1);
            e.Property(x => x.Accepted).HasColumnType("nvarchar(max)").HasMaxLength(-1);
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.SourceKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.TargetId }).IsUnique().HasFilter("[TargetId] IS NOT NULL");
        });
        model.Entity<QuoteRevision>(q =>
        {
            q.Property(x => x.Snapshot).HasColumnType("nvarchar(max)").HasMaxLength(-1);
            q.HasIndex(x => new { x.CompanyId, x.EnquiryId, x.Revision }).IsUnique();
            q.HasOne<Enquiry>().WithMany().HasForeignKey(x => x.EnquiryId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Customer>().HasIndex(x => new { x.CompanyId, x.Name });
        model.Entity<Product>().Property(x => x.Price).HasPrecision(18, 2);
        model.Entity<Product>().Property(x => x.Sku).HasMaxLength(64);
        model.Entity<Product>().HasIndex(x => new { x.CompanyId, x.Sku }).IsUnique();
        model.Entity<Enquiry>(e =>
        {
            e.Property(x => x.Source).HasMaxLength(64);
            e.Property(x => x.EventId).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.CompanyId, x.Source, x.EventId }).IsUnique();
            e.HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<EnquiryLine>().HasOne(x => x.Product).WithMany().OnDelete(DeleteBehavior.Restrict);
        model.Entity<TallyStock>().HasIndex(x => new { x.CompanyId, x.Name });
    }
}

// Lets `dotnet ef` build the model without a real database.
public class ErpDbFactory : IDesignTimeDbContextFactory<ErpDb>
{
    public ErpDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<ErpDb>()
        .UseSqlServer("Server=localhost;Database=design").Options);
}
