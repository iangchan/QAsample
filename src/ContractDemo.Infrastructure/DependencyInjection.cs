using ContractDemo.Application;
using ContractDemo.Infrastructure.Identity;
using ContractDemo.Infrastructure.Persistence;
using ContractDemo.Infrastructure.Seeding;
using ContractDemo.Infrastructure.Time;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ContractDemo.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Sql";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, bool testHooksEnabled)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.TryAddScoped<ITenantContext, SystemTenantContext>();
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString, sql =>
        {
            // OPS-06: the Azure SQL free tier may be resuming from auto-pause.
            sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(15), errorNumbersToAdd: null);
        }));

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IContractRepository, ContractRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IJobRunRepository, JobRunRepository>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IUserAccountStore, UserAccountStore>();

        // ARCH-02 / TH-04: only non-production environments with test hooks get the adjustable clock.
        if (testHooksEnabled)
        {
            services.AddScoped<IClock, AdjustableClock>();
            services.AddScoped<TestClockService>();
        }
        else
        {
            services.AddSingleton<IClock, SystemClock>();
        }

        services.Configure<SeedOptions>(configuration.GetSection(SeedOptions.Section));
        services.AddScoped<DataSeeder>();

        services.AddIdentity<AppUser, IdentityRole>(options =>
            {
                // AUTH-04: at least 12 characters; no other composition rules.
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;

                // AUTH-05: 5 failures lock the account for 15 minutes.
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                options.User.RequireUniqueEmail = true;
                options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@";
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager<AppSignInManager>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            .AddPasswordValidator<NoUserNameInPasswordValidator>()
            .AddDefaultTokenProviders();

        services.AddDataProtection().SetApplicationName("ContractDemo").PersistKeysToDbContext<AppDbContext>();

        // RB-07: sessions of deactivated users (new security stamp) stop working within a minute.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        return services;
    }
}
