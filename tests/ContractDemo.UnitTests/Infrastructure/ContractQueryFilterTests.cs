using ContractDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ContractDemo.UnitTests.Infrastructure;

/// <summary>
/// DB-10's contract query filters, checked in the SQL EF Core generates (no database needed).
/// The tenant filter must be a plain OrganizationId = @tenant, so the OrganizationId indexes can
/// serve list queries, and it must fail closed: no tenant, no contracts (case study 0014).
/// </summary>
public sealed class ContractQueryFilterTests
{
    private static readonly Guid Org = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private sealed class FixedTenant(Guid? organizationId) : ITenantContext
    {
        public Guid? OrganizationId => organizationId;
    }

    // ToQueryString only translates; it never opens this connection.
    private static AppDbContext Context(Guid? tenant) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer("Server=unused;Database=unused;Integrated Security=false")
                .Options,
            new FixedTenant(tenant));

    private static string Where(string sql) =>
        sql.Contains("WHERE", StringComparison.Ordinal) ? sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..] : "";

    [Fact]
    public void ContractQuery_WithTenant_FiltersByOrganizationWithoutAnOr()
    {
        using var db = Context(Org);

        var where = Where(db.Contracts.ToQueryString());

        Assert.Contains("[c].[OrganizationId] = @", where, StringComparison.Ordinal);
        Assert.Contains("[c].[IsDeleted] = CAST(0 AS bit)", where, StringComparison.Ordinal);
        // The old filter's "no tenant sees everything" branch made every list query scan and sort.
        Assert.DoesNotContain(" OR ", where, StringComparison.Ordinal);
    }

    [Fact]
    public void ContractQuery_WithoutTenant_MatchesNothing()
    {
        using var db = Context(null);

        var sql = db.Contracts.ToQueryString();

        // Fails closed: either EF folds "OrganizationId = NULL" to false, or it compares with a
        // NULL parameter, which no row matches. Never an unfiltered query.
        var where = Where(sql);
        Assert.True(
            where.Contains("0 = 1", StringComparison.Ordinal)
            || where.Contains("1 = 0", StringComparison.Ordinal)
            || where.Contains("[c].[OrganizationId] = @", StringComparison.Ordinal),
            sql);
    }

    [Fact]
    public void ContractQuery_IgnoringTenantFilter_SeesEveryOrganizationButNotDeleted()
    {
        using var db = Context(null);

        var where = Where(db.Contracts.IgnoreQueryFilters([QueryFilters.Tenant]).ToQueryString());

        Assert.DoesNotContain("OrganizationId", where, StringComparison.Ordinal);
        Assert.Contains("[c].[IsDeleted] = CAST(0 AS bit)", where, StringComparison.Ordinal);
    }
}
