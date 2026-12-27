using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using API.Data;
using API.Data.Encryption;
using API.Services.AddressBook;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace API;

public class ApplicationDbContext : DbContext, IDataProtectionKeyContext
{

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = new())
    {
        var entries = ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified);
        var now = DateTimeOffset.UtcNow;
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
        var jsonOptions = new JsonSerializerOptions();
        var hiorgGroupNamesConverter = new ValueConverter<List<string>, string>(
            value => JsonSerializer.Serialize(value ?? new List<string>(), jsonOptions),
            value => string.IsNullOrWhiteSpace(value)
                ? new List<string>()
                : JsonSerializer.Deserialize<List<string>>(value, jsonOptions) ?? new List<string>());

        var hiorgGroupNamesComparer = new ValueComparer<List<string>>(
            (left, right) => (left == null && right == null) || (left != null && right != null && left.SequenceEqual(right)),
            value => value.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode())),
            value => value.ToList());

        var hiOrgPermissionsConverter = new ValueConverter<List<string>, string>(
            value => JsonSerializer.Serialize(value ?? new List<string>(), jsonOptions),
            value => string.IsNullOrWhiteSpace(value)
                ? new List<string>()
                : JsonSerializer.Deserialize<List<string>>(value, jsonOptions) ?? new List<string>());

        var hiOrgPermissionsComparer = new ValueComparer<List<string>>(
            (left, right) => (left == null && right == null) || (left != null && right != null && left.SequenceEqual(right)),
            value => value.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode())),
            value => value.ToList());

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
            entity.Property(x => x.HiorgGroupNames)
                .HasConversion(hiorgGroupNamesConverter, hiorgGroupNamesComparer);
            entity.Property(x => x.HiOrgPermissions)
                .HasConversion(hiOrgPermissionsConverter, hiOrgPermissionsComparer);

            entity.HasMany(x => x.OwnedGroups)
                .WithOne(x => x.UserEntityOwner)
                .HasForeignKey(x => x.UserOwnerId)
                .OnDelete(DeleteBehavior.NoAction);

            // Hides users that the sync job no longer found at the auth provider from every normal query. The token
            // of a removed user stops working this way. The sync jobs use IgnoreQueryFilters() to find these users
            // again.
            entity.HasQueryFilter(x => !x.IsNotListedInAuthProviderAnymore);
        });

        modelBuilder.Entity<UserNotificationSetting>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.HasIndex(x => x.UserId).IsUnique();

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebStorageKey>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();

            entity.HasIndex(x => x.UserId).IsUnique();
            entity.Property(x => x.EncryptedKey).IsRequired();

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthProviderToken>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.HasIndex(x => x.ProviderId).IsUnique();
            entity.Property(x => x.ProviderId).IsRequired();
        });

        modelBuilder.Entity<HiorgGroupVisibility>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();
            entity.Property(x => x.Name).IsRequired();
            entity.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<GroupRoleUserEntityJoinTable>(entity =>
        {
            entity.HasKey(e =>
                new
                {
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
                new
                {
                    e.EntityId,
                    e.RoleId
                });

            entity.HasOne(e => e.GroupEntity)
                .WithMany(x => x.GroupRoleGroupEntityJoinTables)
                .HasForeignKey(x => x.EntityId);

            entity.HasOne(e => e.Role)
                .WithMany(x => x.GroupRoleGroupEntityJoinTables)
                .HasForeignKey(x => x.RoleId);
        });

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

        modelBuilder.Entity<GroupParentChildLink>(entity =>
        {
            entity.HasKey(x => new { x.ParentId, x.ChildId });

            entity.HasOne(x => x.Parent)
                .WithMany(g => g.Children)
                .HasForeignKey(x => x.ParentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Child)
                .WithMany(g => g.Parents)
                .HasForeignKey(x => x.ChildId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => x.ParentId);
            entity.HasIndex(x => x.ChildId);
        });

        modelBuilder.Entity<AddressBookEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).IsRequired().HasMaxLength(AddressBookColumn.Name.MaxLength);
            entity.Property(x => x.Category).HasMaxLength(AddressBookColumn.Category.MaxLength);
            entity.Property(x => x.Street).IsRequired().HasMaxLength(AddressBookColumn.Street.MaxLength);
            entity.Property(x => x.HouseNumber).HasMaxLength(AddressBookColumn.HouseNumber.MaxLength);
            entity.Property(x => x.ZipCode).IsRequired().HasMaxLength(AddressBookColumn.ZipCode.MaxLength);
            entity.Property(x => x.City).IsRequired().HasMaxLength(AddressBookColumn.City.MaxLength);
            entity.Property(x => x.Country).HasMaxLength(AddressBookColumn.Country.MaxLength);
            entity.HasIndex(x => x.Position);
        });

        modelBuilder.Entity<AddressBookState>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Version).IsRequired().HasMaxLength(64);
        });

        modelBuilder.Entity<PdfBrandingLogo>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Content).IsRequired();
        });

        modelBuilder.Entity<ErrorReport>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.CreatedAt);

            entity.Property(x => x.PhoneNumber).HasMaxLength(32);
            entity.Property(x => x.Comment).HasMaxLength(2000);
            entity.Property(x => x.AppVersion).HasMaxLength(64);
            entity.Property(x => x.BuildNumber).HasMaxLength(32);
            entity.Property(x => x.Platform).HasMaxLength(32);
            entity.Property(x => x.OsVersion).HasMaxLength(128);
            entity.Property(x => x.DeviceModel).HasMaxLength(128);
            entity.Property(x => x.Locale).HasMaxLength(32);
            entity.Property(x => x.BackendUrl).HasMaxLength(512);

            entity.HasMany(x => x.Entries)
                .WithOne(x => x.ErrorReport)
                .HasForeignKey(x => x.ErrorReportId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ErrorReportEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedOnAdd();

            entity.Property(x => x.Method).HasMaxLength(16);
            entity.Property(x => x.Path).IsRequired().HasMaxLength(512);
            entity.Property(x => x.ErrorCode).HasMaxLength(64);
            entity.Property(x => x.Message).HasMaxLength(1000);
            entity.Property(x => x.TraceId).HasMaxLength(128);
        });

        modelBuilder.Entity<Vehicle>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.Property(x => x.Fahrzeugkennung).IsRequired();
            entity.Property(x => x.Kennzeichen).IsRequired();

            entity.HasOne(x => x.Group)
                .WithMany()
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ResponsibleUser)
                .WithMany()
                .HasForeignKey(x => x.ResponsibleUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.LastMonthEndCheckByUser)
                .WithMany()
                .HasForeignKey(x => x.LastMonthEndCheckByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(x => x.GroupId);
            entity.HasIndex(x => new { x.GroupId, x.IsArchived });
        });

        modelBuilder.Entity<ProtocolShare>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasIndex(x => x.ShortId).IsUnique();
            entity.HasIndex(x => x.ExpiresAt);
            entity.HasIndex(x => x.ProtocolId);
            entity.Property(x => x.ShortId).IsRequired();
            entity.Property(x => x.ProtocolId).IsRequired();
            entity.Property(x => x.ObjectKey).IsRequired();
            entity.Property(x => x.Salt).IsRequired();
            entity.Property(x => x.VerifierHash).IsRequired();
        });

        modelBuilder.Entity<ShareAccessLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.OccurredAt);
            entity.HasIndex(x => x.ShortId);
            entity.Property(x => x.ShortId).IsRequired();
        });

        modelBuilder.Entity<VehicleTripEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.Property(x => x.ProtocolId).IsRequired();
            entity.Property(x => x.TemplateId).IsRequired();
            entity.Property(x => x.ElementId).IsRequired();
            entity.Property(x => x.Purpose).IsRequired();
            entity.Property(x => x.DriverName).IsRequired();

            // Local time without a time zone. Without this setting, Npgsql only accepts UTC values.
            entity.Property(x => x.UsageStart).HasColumnType("timestamp without time zone");
            entity.Property(x => x.UsageEnd).HasColumnType("timestamp without time zone");

            entity.HasIndex(x => new { x.ProtocolId, x.ElementId }).IsUnique();
            entity.HasIndex(x => new { x.VehicleId, x.UsageStart });
            entity.HasIndex(x => new { x.GroupId, x.UsageStart });
            entity.HasIndex(x => x.DriverUserId);

            entity.HasOne(x => x.Vehicle)
                .WithMany(v => v.TripEntries)
                .HasForeignKey(x => x.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Group)
                .WithMany()
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.DriverUser)
                .WithMany()
                .HasForeignKey(x => x.DriverUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.CoDriverUser)
                .WithMany()
                .HasForeignKey(x => x.CoDriverUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<VehicleMonthEndCheckEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.Property(x => x.ProtocolId).IsRequired();
            entity.Property(x => x.TemplateId).IsRequired();
            entity.Property(x => x.ElementId).IsRequired();

            // Local time without a time zone
            entity.Property(x => x.CheckedAt).HasColumnType("timestamp without time zone");

            entity.HasIndex(x => new { x.ProtocolId, x.ElementId }).IsUnique();
            entity.HasIndex(x => new { x.VehicleId, x.PeriodYear, x.PeriodMonth });
            entity.HasIndex(x => new { x.GroupId, x.PeriodYear, x.PeriodMonth });

            entity.HasOne(x => x.Vehicle)
                .WithMany(v => v.MonthEndCheckEntries)
                .HasForeignKey(x => x.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Group)
                .WithMany()
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.CheckedByUser)
                .WithMany()
                .HasForeignKey(x => x.CheckedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DeviceEntity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.HasIndex(x => x.Id).IsUnique();

            entity.HasIndex(x => new { x.UserId, x.DeviceId }).IsUnique();
            entity.HasIndex(x => x.LastActivityAt);

            entity.Property(x => x.IdentityPublicKey).IsRequired();
            entity.Property(x => x.SignedPreKeyPublic).IsRequired();
            entity.Property(x => x.SignedPreKeySignature).IsRequired();

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(x => x.PreKeys)
                .WithOne(x => x.Device)
                .HasForeignKey(x => x.DeviceEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(x => x.Sessions)
                .WithOne(x => x.LocalDevice)
                .HasForeignKey(x => x.LocalDeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PreKeyEntity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();

            entity.HasIndex(x => new { x.DeviceEntityId, x.PreKeyId }).IsUnique();
            entity.HasIndex(x => x.IsUsed);

            entity.Property(x => x.PublicKey).IsRequired();
        });

        modelBuilder.Entity<SessionEntity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();

            entity.HasIndex(x => new { x.LocalDeviceId, x.RemoteUserId, x.RemoteDeviceId }).IsUnique();
            entity.HasIndex(x => x.IsActive);

            entity.Property(x => x.SessionRecord).IsRequired();
        });

        modelBuilder.Entity<IdentityKeyEntity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();

            entity.HasIndex(x => new { x.LocalUserId, x.RemoteUserId }).IsUnique();

            entity.Property(x => x.IdentityPublicKey).IsRequired();

            entity.HasOne(x => x.LocalUser)
                .WithMany()
                .HasForeignKey(x => x.LocalUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ServerConfig>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.ToTable("ServerConfig");
        });
    }

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    public DbSet<GroupRole> GroupRoles { get; set; }
    public DbSet<ApplicationRole> ApplicationRoles { get; set; }
    public DbSet<GroupPermission> GroupPermissions { get; set; }
    public DbSet<ApplicationPermission> ApplicationPermissions { get; set; }
    public DbSet<UserEntity> UserEntities { get; set; }
    public DbSet<UserNotificationSetting> UserNotificationSettings { get; set; }
    public DbSet<WebStorageKey> WebStorageKeys { get; set; }
    public DbSet<GroupEntity> GroupEntities { get; set; }
    public DbSet<Group> Groups { get; set; }
    public DbSet<GroupParentChildLink> GroupParentChildLinks { get; set; }
    public DbSet<ProtocolShare> ProtocolShares { get; set; }
    public DbSet<ShareAccessLog> ShareAccessLogs { get; set; }
    public DbSet<Vehicle> Vehicles { get; set; }
    public DbSet<VehicleTripEntry> VehicleTripEntries { get; set; }
    public DbSet<VehicleMonthEndCheckEntry> VehicleMonthEndCheckEntries { get; set; }
    public DbSet<AddressBookEntry> AddressBookEntries { get; set; }
    public DbSet<AddressBookState> AddressBookStates { get; set; }
    public DbSet<PdfBrandingLogo> PdfBrandingLogos { get; set; }
    public DbSet<ErrorReport> ErrorReports { get; set; }
    public DbSet<ErrorReportEntry> ErrorReportEntries { get; set; }
    public DbSet<AuthProviderToken> AuthProviderTokens { get; set; }
    public DbSet<HiorgGroupVisibility> HiorgGroupVisibilities { get; set; }

    public DbSet<DeviceEntity> Devices { get; set; }
    public DbSet<PreKeyEntity> PreKeys { get; set; }
    public DbSet<SessionEntity> Sessions { get; set; }
    public DbSet<IdentityKeyEntity> IdentityKeys { get; set; }
    public DbSet<ServerConfig> ServerConfigs { get; set; }
}

