using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure.Identity;
using ContractDemo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ContractDemo.Infrastructure.Seeding;

public sealed class SeedOptions
{
    public const string Section = "Seed";

    /// <summary>Password for every seeded user. Comes from configuration; never a real credential (SD-03).</summary>
    public string Password { get; set; } = string.Empty;
}

/// <summary>Seed data (spec §12): the baseline dataset and named scenarios. Used by test hooks and local startup.</summary>
public sealed class DataSeeder(
    AppDbContext db,
    UserManager<AppUser> users,
    IContractRepository contracts,
    IClock clock,
    IOptions<SeedOptions> options,
    ILogger<DataSeeder> logger)
{
    public static readonly IReadOnlyList<string> Scenarios = ["expiring-contracts", "large-dataset"];

    private static readonly string[] Counterparties =
    [
        "Bluefin Logistics", "Granite Peak Supply", "Halcyon Software", "Ironwood Facilities", "Juniper Analytics",
        "Kestrel Security Services", "Lumen Print Works", "Maple & Finch Legal", "Northgate Properties", "Orchid Catering",
    ];

    private static readonly string[] ApproverUserNames = ["approver1", "approver2", "author.approver"];

    /// <summary>
    /// SD-01: an active and a deactivated account for every role and for the dual role, so every
    /// combination the user list can show exists. Viewer, Author and Approver keep two active
    /// accounts (the seeded contracts use author2 and approver2) and add a deactivated "3"; for
    /// the others the "2" account is the deactivated one.
    /// </summary>
    public static readonly IReadOnlyList<SeededUser> BaselineUsers =
    [
        new("viewer1", "Vera Viewer", [Roles.Viewer], true),
        new("viewer2", "Victor Viewer", [Roles.Viewer], true),
        new("viewer3", "Vince Viewer", [Roles.Viewer], false),
        new("author1", "Ada Author", [Roles.Author], true),
        new("author2", "Arlo Author", [Roles.Author], true),
        new("author3", "Abby Author", [Roles.Author], false),
        new("reviewer1", "Rosa Reviewer", [Roles.Reviewer], true),
        new("reviewer2", "Reed Reviewer", [Roles.Reviewer], false),
        new("approver1", "Amara Approver", [Roles.Approver], true),
        new("approver2", "Abel Approver", [Roles.Approver], true),
        new("approver3", "Alma Approver", [Roles.Approver], false),
        new("admin1", "Iris Admin", [Roles.Admin], true),
        new("admin2", "Ivan Admin", [Roles.Admin], false),
        new("author.approver", "Dana Dual-Role", [Roles.Author, Roles.Approver], true), // separation-of-duties tests
        new("author.approver2", "Drew Dual-Role", [Roles.Author, Roles.Approver], false),
    ];

    /// <summary>
    /// DM-01: the accounts the demo sign-in page lists, the first active baseline account for each
    /// role combination (viewer1, author1, reviewer1, approver1, admin1, author.approver).
    /// </summary>
    public static IReadOnlyList<SeededUser> DemoSignIns { get; } = BaselineUsers
        .Where(u => u.Active)
        .GroupBy(u => string.Join('+', u.Roles))
        .Select(g => g.First())
        .ToList();

    private readonly Dictionary<string, string> _userIds = new(StringComparer.Ordinal);

    /// <summary>True when the database has no users yet.</summary>
    public async Task<bool> IsEmptyAsync(CancellationToken ct) => !await db.Users.AnyAsync(ct);

    /// <summary>Deletes all data except reference data (roles, organization) and re-seeds the baseline (SD-01).</summary>
    public async Task ResetAsync(CancellationToken ct)
    {
        await db.Notifications.ExecuteDeleteAsync(ct);
        await db.Approvals.ExecuteDeleteAsync(ct);
        await db.ReviewComments.ExecuteDeleteAsync(ct);
        await db.Contracts.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await db.AuditEntries.ExecuteDeleteAsync(ct);
        await db.JobRuns.ExecuteDeleteAsync(ct);
        await db.ReferenceCounters.ExecuteDeleteAsync(ct);
        await db.UserRoles.ExecuteDeleteAsync(ct);
        await db.UserClaims.ExecuteDeleteAsync(ct);
        await db.UserLogins.ExecuteDeleteAsync(ct);
        await db.UserTokens.ExecuteDeleteAsync(ct);
        await db.Users.ExecuteDeleteAsync(ct);
        db.ChangeTracker.Clear();

        await SeedBaselineAsync(ct);
    }

    public async Task SeedBaselineAsync(CancellationToken ct)
    {
        await SeedUsersAsync();
        await SeedBaselineContractsAsync(ct);
        logger.LogInformation("Seeded baseline data");
    }

    public async Task SeedScenarioAsync(string scenario, CancellationToken ct)
    {
        await LoadUserIdsAsync(ct);
        // Logs the matched constant, never the caller's text, so nothing from the request reaches the log.
        string seeded;
        switch (scenario)
        {
            case "expiring-contracts":
                await SeedExpiringAsync(ct);
                seeded = "expiring-contracts";
                break;
            case "large-dataset":
                await SeedLargeDatasetAsync(5000, ct);
                seeded = "large-dataset";
                break;
            default:
                throw new NotFoundException($"Unknown scenario '{scenario}'.");
        }

        logger.LogInformation("Seeded scenario {Scenario}", seeded);
    }

    private async Task SeedUsersAsync()
    {
        var password = options.Value.Password;
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Seed:Password must be configured to seed users.");
        }

        foreach (var (userName, displayName, roles, active) in BaselineUsers)
        {
            var user = new AppUser
            {
                UserName = userName,
                Email = $"{userName}@example.test",
                EmailConfirmed = true,
                DisplayName = displayName,
                OrganizationId = Organization.DefaultId,
                IsActive = active,
                // DM-02: every seeded account shares the seed password, which is public on the
                // demo site, so all of them are demo accounts: unchangeable and never locked out.
                IsDemoAccount = true,
                LockoutEnabled = true,
            };

            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException($"Couldn't seed {userName}: {string.Join("; ", created.Errors.Select(e => e.Description))}");
            }

            await users.AddToRolesAsync(user, roles);
            _userIds[userName] = user.Id;
        }
    }

    private async Task LoadUserIdsAsync(CancellationToken ct)
    {
        foreach (var user in await db.Users.AsNoTracking().ToListAsync(ct))
        {
            _userIds[user.UserName!] = user.Id;
        }
    }

    private async Task SeedBaselineContractsAsync(CancellationToken ct)
    {
        var today = clock.Today();
        var future = today.AddDays(14);
        var past = today.AddDays(-200);

        // Every status and type, including values just below, at and above the BR-03 threshold.
        var specs = new (string Title, ContractType Type, decimal Value, DateOnly Start, int TermDays, RenewalType Renewal, string Owner, ContractStatus Target)[]
        {
            ("Office cleaning services", ContractType.Services, 18_500m, future, 365, RenewalType.Manual, "author1", ContractStatus.Draft),
            ("Mutual NDA — product roadmap", ContractType.NDA, 0m, future, 730, RenewalType.None, "author1", ContractStatus.Draft),
            ("Printer fleet lease", ContractType.Lease, 42_000m, future, 1095, RenewalType.Auto, "author2", ContractStatus.Draft),
            ("Analytics platform licence", ContractType.License, 120_000m, future, 365, RenewalType.Manual, "author2", ContractStatus.Draft),
            ("Catering for all-hands", ContractType.Services, 7_250m, future, 90, RenewalType.None, "author.approver", ContractStatus.Draft),

            ("Security guard services", ContractType.Services, 64_000m, future, 365, RenewalType.Manual, "author1", ContractStatus.InReview),
            ("Paper supply agreement", ContractType.Supply, 9_900m, future, 365, RenewalType.Auto, "author2", ContractStatus.InReview),
            ("Legal advisory retainer", ContractType.Services, 30_000m, future, 365, RenewalType.Manual, "author.approver", ContractStatus.InReview),
            ("Warehouse NDA", ContractType.NDA, 0m, future, 365, RenewalType.None, "author1", ContractStatus.InReview),

            ("Logistics services — just below threshold", ContractType.Services, 49_999.99m, future, 365, RenewalType.Manual, "author1", ContractStatus.PendingApproval),
            ("Logistics services — at threshold", ContractType.Services, 50_000.00m, future, 365, RenewalType.Manual, "author2", ContractStatus.PendingApproval),
            ("Logistics services — just above threshold", ContractType.Services, 50_000.01m, future, 365, RenewalType.Manual, "author1", ContractStatus.PendingApproval),
            ("Facilities maintenance", ContractType.Services, 15_000m, future, 365, RenewalType.Auto, "author.approver", ContractStatus.PendingApproval),
            ("Data warehouse licence", ContractType.License, 250_000m, future, 1095, RenewalType.Manual, "author2", ContractStatus.PendingApproval),

            ("Courier services", ContractType.Services, 12_000m, future, 365, RenewalType.Manual, "author1", ContractStatus.Approved),
            ("Branch office lease", ContractType.Lease, 180_000m, future, 1825, RenewalType.Manual, "author2", ContractStatus.Approved),
            ("Stationery supply", ContractType.Supply, 4_800m, future, 365, RenewalType.Auto, "author.approver", ContractStatus.Approved),

            ("IT helpdesk outsourcing", ContractType.Services, 95_000m, past, 730, RenewalType.Manual, "author1", ContractStatus.Active),
            ("Design software licence", ContractType.License, 22_000m, past, 365, RenewalType.Auto, "author2", ContractStatus.Active),
            ("Head office lease", ContractType.Lease, 2_400_000m, past, 3650, RenewalType.Manual, "author1", ContractStatus.Active),
            ("Vending supply", ContractType.Supply, 3_600m, past, 215, RenewalType.Manual, "author2", ContractStatus.Active), // expiring soon
            ("Fleet maintenance", ContractType.Services, 28_000m, past, 210, RenewalType.Auto, "author1", ContractStatus.Active), // expiring soon
            ("Recruitment partner NDA", ContractType.NDA, 0m, past, 1095, RenewalType.None, "author.approver", ContractStatus.Active),
            ("Cloud backup licence", ContractType.License, 16_500m, past, 400, RenewalType.None, "author2", ContractStatus.Active),
            ("Translation services", ContractType.Services, 8_000m, past, 220, RenewalType.None, "author1", ContractStatus.Active), // expiring soon

            ("Event venue hire", ContractType.Services, 11_000m, today.AddDays(-400), 365, RenewalType.None, "author1", ContractStatus.Expired),
            ("Old copier lease", ContractType.Lease, 19_000m, today.AddDays(-800), 730, RenewalType.None, "author2", ContractStatus.Expired),
            ("Pilot analytics licence", ContractType.License, 5_000m, today.AddDays(-120), 90, RenewalType.None, "author.approver", ContractStatus.Expired),

            ("Janitorial supply", ContractType.Supply, 6_500m, past, 365, RenewalType.Manual, "author1", ContractStatus.Terminated),
            ("Marketing agency retainer", ContractType.Services, 72_000m, future, 365, RenewalType.Manual, "author2", ContractStatus.Terminated),
        };

        var i = 0;
        foreach (var s in specs)
        {
            var details = new ContractDetails(s.Title, $"Seeded {s.Target} contract for testing.", Counterparties[i++ % Counterparties.Length],
                s.Type, s.Value, s.Start, s.Start.AddDays(s.TermDays), s.Renewal, ContractDetails.DefaultRenewalNoticeDays);
            await CreateInStatusAsync(details, s.Owner, s.Target, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>SD-02: Active contracts either side of each BR-08 boundary, relative to the current clock.</summary>
    private async Task SeedExpiringAsync(CancellationToken ct)
    {
        var today = clock.Today();
        var start = today.AddDays(-300);
        foreach (var daysLeft in new[] { 29, 30, 31, 0, 1 })
        {
            foreach (var renewal in new[] { RenewalType.Manual, RenewalType.Auto, RenewalType.None })
            {
                var details = new ContractDetails($"Expiring in {daysLeft} days ({renewal})", null, Counterparties[daysLeft % Counterparties.Length],
                    ContractType.Services, 10_000m, start, today.AddDays(daysLeft), renewal, 30);
                await CreateInStatusAsync(details, "author1", ContractStatus.Active, ct);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>SD-02: a large dataset for load and pagination tests.</summary>
    private async Task SeedLargeDatasetAsync(int count, CancellationToken ct)
    {
        var today = clock.Today();
        var statuses = new[] { ContractStatus.Draft, ContractStatus.InReview, ContractStatus.Active, ContractStatus.Active, ContractStatus.Expired };
        var types = Enum.GetValues<ContractType>();
        var owners = new[] { "author1", "author2", "author.approver" };

        for (var n = 0; n < count; n++)
        {
            var type = types[n % types.Length];
            var value = type == ContractType.NDA ? 0m : 1_000m + (n * 137 % 200_000);
            var target = statuses[n % statuses.Length];
            var start = target is ContractStatus.Active ? today.AddDays(-(n % 300) - 1)
                : target is ContractStatus.Expired ? today.AddDays(-400 - (n % 300))
                : today.AddDays(7 + (n % 60));
            var details = new ContractDetails($"Load test contract {n + 1:D5}", null, Counterparties[n % Counterparties.Length],
                type, value, start, start.AddDays(365), RenewalType.None, 30);
            await CreateInStatusAsync(details, owners[n % owners.Length], target, ct);

            if (n % 250 == 249)
            {
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }
        }

        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>
    /// Creates a contract and walks it through the real domain transitions to the target status.
    /// Contracts that started in the past are walked through with "today" set to their start date.
    /// </summary>
    private async Task CreateInStatusAsync(ContractDetails details, string ownerUserName, ContractStatus target, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var realToday = clock.Today();
        var walkToday = details.StartDate < realToday ? details.StartDate : realToday;
        var owner = _userIds[ownerUserName];
        var number = await contracts.NextReferenceNumberAsync(Organization.DefaultId, now.Year, ct);
        var contract = Contract.Create(Organization.DefaultId, owner, ContractService.FormatReference(now.Year, number), details, now);
        contracts.Add(contract);

        if (target == ContractStatus.Draft)
        {
            return;
        }

        contract.Submit(owner, walkToday, now);
        if (target == ContractStatus.InReview)
        {
            return;
        }

        contract.Forward(_userIds["reviewer1"], null, walkToday, now);
        if (target == ContractStatus.PendingApproval)
        {
            // The at-threshold contract gets one of its two approvals, to test the second-approver path.
            if (details.Value == Contract.SecondApproverThreshold)
            {
                contract.Approve(_userIds["approver1"], "Looks good to me.", walkToday, now);
            }

            return;
        }

        var approvers = ApproverUserNames
            .Select(u => _userIds[u])
            .Where(id => id != owner)
            .Take(contract.RequiredApprovals);
        foreach (var approver in approvers)
        {
            contract.Approve(approver, null, walkToday, now);
        }

        switch (target)
        {
            case ContractStatus.Expired:
                contract.ProcessEndOfTerm(realToday, now);
                break;
            case ContractStatus.Terminated:
                contract.Terminate(_userIds["approver2"] == owner ? _userIds["approver1"] : _userIds["approver2"], "Supplier ceased trading; seeded termination.", now);
                break;
        }
    }
}

/// <summary>A baseline user (SD-01). Every seeded user is a demo account (DM-02).</summary>
public sealed record SeededUser(string UserName, string DisplayName, string[] Roles, bool Active);
