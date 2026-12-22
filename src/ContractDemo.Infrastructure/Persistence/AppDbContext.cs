using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContractDemo.Infrastructure.Persistence;

/// <summary>The application database (spec §5). Also the unit of work, so one SaveChanges is one transaction (LC-14).</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : IdentityDbContext<AppUser>(options), IUnitOfWork, IDataProtectionKeyContext
{
    /// <summary>Shared key ring, so sign-in cookies survive restarts and work across replicas.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Organization> Organizations => Set<Organization>();

    public DbSet<Contract> Contracts => Set<Contract>();

    public DbSet<Approval> Approvals => Set<Approval>();

    public DbSet<ReviewComment> ReviewComments => Set<ReviewComment>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<ReferenceCounter> ReferenceCounters => Set<ReferenceCounter>();

    public DbSet<JobRun> JobRuns => Set<JobRun>();

    public DbSet<TestClockState> TestClock => Set<TestClockState>();

    /// <summary>
    /// Organization of the signed-in user; null for the system (jobs, migrations, seeding) and
    /// anonymous requests, which see no contracts unless they ignore <see cref="QueryFilters.Tenant"/>.
    /// </summary>
    private Guid? TenantId => tenant.OrganizationId;

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConcurrencyException();
        }
    }

    public Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        var strategy = Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async token =>
        {
            await using var transaction = await Database.BeginTransactionAsync(token);
            var result = await work(token);
            await transaction.CommitAsync(token);
            return result;
        }, ct);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // All timestamps are stored as datetime2(3) in UTC (spec §5.3).
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>().HaveColumnType("datetime2(3)");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Organization>(b =>
        {
            b.Property(o => o.Name).HasMaxLength(200);
            b.HasIndex(o => o.Name).IsUnique();
            b.HasData(new Organization
            {
                Id = Organization.DefaultId,
                Name = "Northwind Demo Co.",
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            });
        });

        builder.Entity<AppUser>(b =>
        {
            b.Property(u => u.DisplayName).HasMaxLength(100);
            b.Property(u => u.IsActive).HasDefaultValue(true);
            b.HasOne<Organization>().WithMany().HasForeignKey(u => u.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IdentityRole>().HasData(RoleSeed.Roles);

        ConfigureContract(builder.Entity<Contract>());

        // Child ids are assigned by the Domain layer. ValueGeneratedNever tells EF that a new child found
        // through a navigation is an INSERT, not an UPDATE of an existing row.
        builder.Entity<Approval>(b =>
        {
            b.Property(a => a.Id).ValueGeneratedNever();
            b.Property(a => a.ApproverId).HasMaxLength(450);
            EnumAsString(b.Property(a => a.Decision), 10);
            b.Property(a => a.Comment).HasMaxLength(ReviewComment.TextMax);
            b.HasOne<AppUser>().WithMany().HasForeignKey(a => a.ApproverId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(a => new { a.ContractId, a.ApprovalRound, a.ApproverId }).IsUnique(); // BR-04
            b.ToTable(t => t.HasCheckConstraint("CK_Approvals_Decision", InList("Decision", Enum.GetNames<ApprovalDecision>())));
        });

        builder.Entity<ReviewComment>(b =>
        {
            b.Property(r => r.Id).ValueGeneratedNever();
            b.Property(r => r.AuthorId).HasMaxLength(450);
            EnumAsString(b.Property(r => r.Kind), 20);
            b.Property(r => r.Text).HasMaxLength(ReviewComment.TextMax);
            b.HasOne<AppUser>().WithMany().HasForeignKey(r => r.AuthorId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint("CK_ReviewComments_Kind", InList("Kind", Enum.GetNames<ReviewCommentKind>())));
        });

        builder.Entity<Notification>(b =>
        {
            b.Property(n => n.UserId).HasMaxLength(450);
            b.Property(n => n.Type).HasMaxLength(30).IsUnicode(false);
            b.Property(n => n.Message).HasMaxLength(500);
            b.HasOne<AppUser>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Contract>().WithMany().HasForeignKey(n => n.ContractId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(n => new { n.UserId, n.ReadAt });
        });

        builder.Entity<AuditEntry>(b =>
        {
            b.Property(a => a.Id).UseIdentityColumn();
            b.Property(a => a.ActorUserId).HasMaxLength(450);
            b.Property(a => a.ActorDisplayName).HasMaxLength(100);
            b.Property(a => a.Action).HasMaxLength(50).IsUnicode(false);
            b.Property(a => a.EntityType).HasMaxLength(50).IsUnicode(false);
            b.Property(a => a.EntityId).HasMaxLength(50).IsUnicode(false);
            b.Property(a => a.CorrelationId).HasMaxLength(64).IsUnicode(false);
            b.HasIndex(a => new { a.EntityType, a.EntityId, a.Timestamp });
            b.HasIndex(a => new { a.OrganizationId, a.Timestamp }).IsDescending(false, true);
            b.ToTable(t => t.HasCheckConstraint("CK_AuditEntries_Changes", "[Changes] IS NULL OR ISJSON([Changes]) = 1"));
        });

        builder.Entity<ReferenceCounter>(b =>
        {
            b.HasKey(r => new { r.OrganizationId, r.Year });
        });

        builder.Entity<JobRun>(b =>
        {
            b.Property(j => j.Id).UseIdentityColumn();
            b.Property(j => j.JobName).HasMaxLength(50).IsUnicode(false);
            EnumAsString(b.Property(j => j.Status), 20);
            b.HasIndex(j => new { j.JobName, j.RunDate }).IsUnique().HasFilter("[Status] = 'Succeeded'"); // JOB-02
        });

        builder.Entity<TestClockState>(b =>
        {
            b.ToTable("TestClock", t => t.HasCheckConstraint("CK_TestClock_SingleRow", "[Id] = 1"));
            b.Property(c => c.Id).ValueGeneratedNever();
        });
    }

    private void ConfigureContract(EntityTypeBuilder<Contract> b)
    {
        // Computed views over real data, not mapped columns or relationships.
        b.Ignore(c => c.CurrentRoundApprovals);
        b.Ignore(c => c.Details);

        b.Property(c => c.ReferenceNumber).HasMaxLength(20).IsUnicode(false);
        b.Property(c => c.Title).HasMaxLength(ContractDetails.TitleMax);
        b.Property(c => c.CounterpartyName).HasMaxLength(ContractDetails.CounterpartyMax);
        EnumAsString(b.Property(c => c.ContractType), 20);
        EnumAsString(b.Property(c => c.RenewalType), 10);
        EnumAsString(b.Property(c => c.Status), 20);
        b.Property(c => c.Value).HasPrecision(18, 2);
        b.Property(c => c.RenewalNoticeDays).HasDefaultValue(ContractDetails.DefaultRenewalNoticeDays);
        b.Property(c => c.OwnerId).HasMaxLength(450);
        b.Property(c => c.ReviewerId).HasMaxLength(450);
        b.Property(c => c.TerminationReason).HasMaxLength(Contract.TerminationReasonMax);
        b.Property(c => c.RowVersion).IsRowVersion();

        b.HasOne<Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(c => c.ReviewerId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(c => c.Approvals).WithOne().HasForeignKey(a => a.ContractId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(c => c.ReviewComments).WithOne().HasForeignKey(r => r.ContractId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(c => c.Approvals).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(c => c.ReviewComments).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasIndex(c => new { c.OrganizationId, c.ReferenceNumber }).IsUnique(); // CT-01
        b.HasIndex(c => new { c.OrganizationId, c.Status, c.EndDate });
        b.HasIndex(c => new { c.OrganizationId, c.UpdatedAt }).IsDescending(false, true);
        b.HasIndex(c => new { c.OrganizationId, c.CounterpartyName });
        // Sorting by end date or value, and value ranges (case study 0014: about 74 ms and
        // 55 ms of database CPU per request without them, 13 ms and 4 ms with).
        b.HasIndex(c => new { c.OrganizationId, c.EndDate });
        b.HasIndex(c => new { c.OrganizationId, c.Value });

        // DB-10: tenant and soft-delete filters apply to every contract query. Named, so system
        // code can turn off the tenant filter alone (QueryFilters.Tenant) and still skip deleted
        // contracts. The tenant filter has no "no tenant sees everything" branch: without a
        // tenant it matches nothing (fails closed), and the SQL is a plain
        // OrganizationId = @tenant that the OrganizationId indexes can serve. The old
        // "@noTenant = 1 OR OrganizationId = @tenant" kept every list query from using them
        // (case study 0014).
        b.HasQueryFilter(QueryFilters.SoftDelete, c => !c.IsDeleted);
        b.HasQueryFilter(QueryFilters.Tenant, c => c.OrganizationId == TenantId);

        // The database repeats the application's validation on purpose (spec §5.3).
        b.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Contracts_Description", "LEN([Description]) <= 5000");
            t.HasCheckConstraint("CK_Contracts_Value", "[Value] BETWEEN 0 AND 10000000");
            t.HasCheckConstraint("CK_Contracts_Dates", "[EndDate] > [StartDate]");
            t.HasCheckConstraint("CK_Contracts_RenewalNoticeDays", "[RenewalNoticeDays] BETWEEN 0 AND 180");
            t.HasCheckConstraint("CK_Contracts_ContractType", InList("ContractType", Enum.GetNames<ContractType>()));
            t.HasCheckConstraint("CK_Contracts_RenewalType", InList("RenewalType", Enum.GetNames<RenewalType>()));
            t.HasCheckConstraint("CK_Contracts_Status", InList("Status", Enum.GetNames<ContractStatus>()));
        });
    }

    /// <summary>DB-09: enums are stored as readable strings.</summary>
    private static void EnumAsString<TEnum>(PropertyBuilder<TEnum> property, int maxLength) =>
        property.HasConversion<string>().HasMaxLength(maxLength).IsUnicode(false);

    private static string InList(string column, IEnumerable<string> values) =>
        $"[{column}] IN ({string.Join(", ", values.Select(v => $"'{v}'"))})";

    private sealed class UtcDateTimeOffsetConverter() : ValueConverter<DateTimeOffset, DateTime>(
        v => v.UtcDateTime,
        v => new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)));
}

/// <summary>Per-organization, per-year sequence for reference numbers (CT-01).</summary>
public sealed class ReferenceCounter
{
    public Guid OrganizationId { get; set; }

    public short Year { get; set; }

    public int LastNumber { get; set; }
}

/// <summary>Single-row table holding the test clock offset (TH-04). Present everywhere, only read when test hooks are enabled.</summary>
public sealed class TestClockState
{
    public int Id { get; set; } = 1;

    public long OffsetSeconds { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Supplies the signed-in user's organization for query filtering.</summary>
public interface ITenantContext
{
    Guid? OrganizationId { get; }
}

/// <summary>
/// No tenant. Used by jobs, migrations and seeding. The tenant filter then matches nothing, so
/// system code that must see every organization says so: IgnoreQueryFilters([QueryFilters.Tenant]).
/// </summary>
public sealed class SystemTenantContext : ITenantContext
{
    public Guid? OrganizationId => null;
}

/// <summary>Names of the contract query filters (DB-10), for IgnoreQueryFilters.</summary>
public static class QueryFilters
{
    /// <summary>Only the tenant's own organization.</summary>
    public const string Tenant = "Tenant";

    /// <summary>No soft-deleted contracts.</summary>
    public const string SoftDelete = "SoftDelete";
}
