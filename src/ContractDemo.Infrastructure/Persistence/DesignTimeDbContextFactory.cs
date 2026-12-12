using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ContractDemo.Infrastructure.Persistence;

/// <summary>Lets `dotnet ef` build the model without starting the web app. No database connection is opened for `migrations add`.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Sql")
            ?? "Server=localhost;Database=ContractDemo;Trusted_Connection=False;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connectionString).Options;
        return new AppDbContext(options, new SystemTenantContext());
    }
}
