using System.ComponentModel.DataAnnotations.Schema;
using API.Data;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace API;

public class ApplicationDbContext : DbContext, IDataProtectionKeyContext
{

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = new())
    {
        var entries = ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified);
        var now = DateTimeOffset.Now;
        foreach (var entry in entries)
        {
            switch (entry.Entity)
            {
                case ITrackable trackable:
                    switch (entry.State)
                    {
                        case EntityState.Added:
                            trackable.CreatedAt = now;
                            trackable.UpdatedAt = now;
                            break;
                        case EntityState.Modified:
                            trackable.UpdatedAt = now;
                            break;
                    }

                    break;
                case SoftDeletable softDeletable:
                    switch (entry.State)
                    {
                        case EntityState.Deleted:
                            if (softDeletable.IsDeleted)
                            {
                                break;
                            }

                            softDeletable.DeletedAt = now;
                            softDeletable.IsDeleted = true;
                            entry.State = EntityState.Modified;
                            break;
                    }

                    break;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Role Types
        modelBuilder.Entity<GroupRole>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.HasMany(x => x.Permissions)
                .WithOne(x => x.OwnerRole)
                .HasForeignKey(x => x.OwnerRoleId);
            entity.Property(x => x.Name).IsRequired();

            entity.HasMany(x => x.RoleUserMembers)
                .WithMany(x => x.GroupRoles)
                .UsingEntity<GroupRoleUserEntityJoinTable>();

            entity.HasMany(x => x.RoleGroupMembers)
                .WithMany(x => x.GroupRoles)
                .UsingEntity<GroupRoleGroupEntityJoinTable>();
        });

        modelBuilder.Entity<ApplicationRole>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.HasMany(x => x.Permissions).WithOne(x => x.OwnerRole).HasForeignKey(x => x.OwnerRoleId);
            entity.Property(x => x.Name).IsRequired();

            entity.HasMany(x => x.RoleUserMembers)
                .WithMany(x => x.AppRoles)
                .UsingEntity<AppRoleUserEntityJoinTable>();

            entity.HasMany(x => x.RoleGroupMembers)
                .WithMany(x => x.AppRoles)
                .UsingEntity<AppRoleGroupEntityJoinTable>();
        });

        // Permission types
        modelBuilder.Entity<GroupPermission>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.Property(x => x.Identifier).IsRequired();
        });

        modelBuilder.Entity<ApplicationPermission>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.Property(x => x.Identifier).IsRequired();
        });

        // Entity types
        modelBuilder.Entity<GroupEntity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.Property(x => x.AuthProviderUserId).IsRequired();
            entity.Property(x => x.AuthProvider).IsRequired();

            entity.HasMany(x => x.OwnedGroups)
                .WithOne(x => x.GroupEntityOwner)
                .HasForeignKey(x => x.GroupOwnerId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasMany(x => x.Members)
                .WithMany(x => x.MemberOfGroupEntities)
                .UsingEntity<GroupEntityUserEntityJoinTable>();
        });

        modelBuilder.Entity<UserEntity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.Property(x => x.AuthProviderUserId).IsRequired();
            entity.Property(x => x.AuthProvider).IsRequired();

            entity.Property(x => x.Email);
            entity.Property(x => x.FirstName);
            entity.Property(x => x.LastName);

            entity.HasMany(x => x.OwnedGroups)
                .WithOne(x => x.UserEntityOwner)
                .HasForeignKey(x => x.UserOwnerId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // Join tables
        modelBuilder.Entity<GroupRoleUserEntityJoinTable>(entity =>
        {
            entity.HasKey(e =>
                new {
                    e.EntityId,
                    e.RoleId,
                });

            entity.HasOne(e => e.User)
                .WithMany(x => x.GroupRoleUserEntityJoinTables)
                .HasForeignKey(x => x.EntityId);

            entity.HasOne(e => e.Role)
                .WithMany(x => x.GroupRoleUserEntityJoinTables)
                .HasForeignKey(x => x.RoleId);
        });

        modelBuilder.Entity<GroupRoleGroupEntityJoinTable>(entity =>
        {
            entity.HasKey(e =>
                new {
                    e.EntityId, e.RoleId
                });

            entity.HasOne(e => e.GroupEntity)
                .WithMany( x=> x.GroupRoleGroupEntityJoinTables)
                .HasForeignKey(x => x.EntityId);

            entity.HasOne(e => e.Role)
                .WithMany( x=> x.GroupRoleGroupEntityJoinTables)
                .HasForeignKey(x => x.RoleId);
        });

        // General Stuff
        modelBuilder.Entity<Group>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.HasMany(x => x.Roles)
                .WithOne(x => x.Group)
                .HasForeignKey(x => x.GroupId);

            entity.Ignore(x => x.OwnerId);
            entity.Ignore(x => x.Owner);
        });
    }

    public ApplicationDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    public DbSet<GroupRole> GroupRoles { get; set; }
    public DbSet<ApplicationRole> ApplicationRoles { get; set; }
    public DbSet<GroupPermission> GroupPermissions { get; set; }
    public DbSet<ApplicationPermission> ApplicationPermissions { get; set; }
    public DbSet<UserEntity> UserEntities { get; set; }
    public DbSet<GroupEntity> GroupEntities { get; set; }
    public DbSet<Group> Groups { get; set; }
}

