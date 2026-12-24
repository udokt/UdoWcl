using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.ElPostcodes;

namespace UdoWcl.Models.Data;

/// <summary>
/// Maps the existing <c>elpostcodes</c> schema in the same database as <see cref="AppDbContext"/>.
/// Not part of <see cref="AppDbContext"/> migrations. History, if ever generated, stays in that schema.
/// </summary>
public class ElPostcodesDbContext(DbContextOptions<ElPostcodesDbContext> options) : DbContext(options)
{
    public DbSet<ElPostcode> Postcodes => Set<ElPostcode>();
    public DbSet<ElStreet> Streets => Set<ElStreet>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("elpostcodes");

        modelBuilder.Entity<ElPostcode>(entity =>
        {
            entity.ToTable("postcode", "elpostcodes");
            entity.HasKey(p => p.Code);
            entity.Property(p => p.Code).HasColumnName("postcode");
            entity.Property(p => p.Place).HasColumnName("place");
            entity.Property(p => p.NotFound).HasColumnName("not_found").HasDefaultValue(false);
        });

        modelBuilder.Entity<ElStreet>(entity =>
        {
            entity.ToTable("street", "elpostcodes");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            entity.Property(s => s.Postcode).HasColumnName("postcode").IsRequired();
            entity.Property(s => s.Street).HasColumnName("street");
            entity.Property(s => s.NumberRange).HasColumnName("numberrange");
            entity.HasIndex(s => s.Postcode).HasDatabaseName("ix_street_postcode");

            entity.HasOne(s => s.ElPostcode)
                .WithMany(p => p.Streets)
                .HasForeignKey(s => s.Postcode)
                .HasPrincipalKey(p => p.Code)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
}
