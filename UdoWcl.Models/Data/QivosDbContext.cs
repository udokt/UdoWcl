using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Qivos;

namespace UdoWcl.Models.Data;

public class QivosDbContext(DbContextOptions<QivosDbContext> options) : DbContext(options)
{
    public DbSet<QivosMember> Members => Set<QivosMember>();
    public DbSet<QivosPointLog> PointLogs => Set<QivosPointLog>();
    public DbSet<QivosTransaction> Transactions => Set<QivosTransaction>();
    public DbSet<QivosCoupon> Coupons => Set<QivosCoupon>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("qivos");

        // pointlog has no PK — use composite key
        modelBuilder.Entity<QivosPointLog>()
            .HasNoKey()
            .ToTable("pointlog", "qivos");

        modelBuilder.Entity<QivosMember>()
            .HasMany(m => m.Coupons)
            .WithOne(c => c.Member)
            .HasForeignKey(c => c.MemberQid)
            .HasPrincipalKey(m => m.MemberQid);

        modelBuilder.Entity<QivosMember>()
            .HasMany(m => m.Transactions)
            .WithOne(t => t.Member)
            .HasForeignKey(t => t.MemberQid)
            .HasPrincipalKey(m => m.MemberQid);

        base.OnModelCreating(modelBuilder);
    }
}
