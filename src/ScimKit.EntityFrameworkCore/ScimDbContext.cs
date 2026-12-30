using Microsoft.EntityFrameworkCore;

namespace ScimKit.EntityFrameworkCore;

/// <summary>
/// EF Core context containing the ScimKit tables. Applications can use it directly with AddDbContext&lt;ScimDbContext&gt;
/// or derive their own context and add their own entities.
/// </summary>
public class ScimDbContext : DbContext
{
    public ScimDbContext(DbContextOptions<ScimDbContext> options)
        : base(options)
    {
    }

    protected ScimDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<ScimUserEntity> ScimUsers => Set<ScimUserEntity>();

    public DbSet<ScimGroupEntity> ScimGroups => Set<ScimGroupEntity>();

    public DbSet<ScimGroupMemberEntity> ScimGroupMembers => Set<ScimGroupMemberEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyScimKitModel();
        base.OnModelCreating(modelBuilder);
    }
}

public static class ScimModelBuilderExtensions
{
    public static ModelBuilder ApplyScimKitModel(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<ScimUserEntity>(entity =>
        {
            entity.ToTable("ScimUsers");
            entity.HasKey(static user => new { user.TenantId, user.Id });
            entity.Property(static user => user.TenantId).HasMaxLength(128).IsRequired();
            entity.Property(static user => user.Id).HasMaxLength(64).IsRequired();
            entity.Property(static user => user.UserName).HasMaxLength(256).IsRequired();
            entity.Property(static user => user.UserNameNormalized).HasMaxLength(256).IsRequired();
            entity.Property(static user => user.ExternalId).HasMaxLength(256);
            entity.Property(static user => user.ExternalIdNormalized).HasMaxLength(256);
            entity.Property(static user => user.DisplayName).HasMaxLength(256);
            entity.Property(static user => user.DisplayNameNormalized).HasMaxLength(256);
            entity.Property(static user => user.Version).HasMaxLength(64).IsRequired().IsConcurrencyToken();
            entity.Property(static user => user.DataJson).IsRequired();
            entity.HasIndex(static user => new { user.TenantId, user.UserNameNormalized }).IsUnique();
            entity.HasIndex(static user => new { user.TenantId, user.ExternalIdNormalized });
            entity.HasIndex(static user => new { user.TenantId, user.DisplayNameNormalized });
            entity.HasIndex(static user => new { user.TenantId, user.CreatedUtc });
            entity.HasIndex(static user => new { user.TenantId, user.LastModifiedUtc });
        });

        modelBuilder.Entity<ScimGroupEntity>(entity =>
        {
            entity.ToTable("ScimGroups");
            entity.HasKey(static group => new { group.TenantId, group.Id });
            entity.Property(static group => group.TenantId).HasMaxLength(128).IsRequired();
            entity.Property(static group => group.Id).HasMaxLength(64).IsRequired();
            entity.Property(static group => group.DisplayName).HasMaxLength(256).IsRequired();
            entity.Property(static group => group.DisplayNameNormalized).HasMaxLength(256).IsRequired();
            entity.Property(static group => group.ExternalId).HasMaxLength(256);
            entity.Property(static group => group.ExternalIdNormalized).HasMaxLength(256);
            entity.Property(static group => group.Version).HasMaxLength(64).IsRequired().IsConcurrencyToken();
            entity.Property(static group => group.DataJson).IsRequired();
            entity.HasIndex(static group => new { group.TenantId, group.DisplayNameNormalized }).IsUnique();
            entity.HasIndex(static group => new { group.TenantId, group.ExternalIdNormalized });
            entity.HasIndex(static group => new { group.TenantId, group.CreatedUtc });
            entity.HasIndex(static group => new { group.TenantId, group.LastModifiedUtc });
        });

        modelBuilder.Entity<ScimGroupMemberEntity>(entity =>
        {
            entity.ToTable("ScimGroupMembers");
            entity.HasKey(static member => new { member.TenantId, member.GroupId, member.MemberId });
            entity.Property(static member => member.TenantId).HasMaxLength(128).IsRequired();
            entity.Property(static member => member.GroupId).HasMaxLength(64).IsRequired();
            entity.Property(static member => member.MemberId).HasMaxLength(64).IsRequired();
            entity.Property(static member => member.MemberType).HasMaxLength(16).IsRequired();
            entity.Property(static member => member.Display).HasMaxLength(256);
            entity.HasIndex(static member => new { member.TenantId, member.MemberId });
            entity.HasOne<ScimGroupEntity>()
                .WithMany()
                .HasForeignKey(static member => new { member.TenantId, member.GroupId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        return modelBuilder;
    }
}
