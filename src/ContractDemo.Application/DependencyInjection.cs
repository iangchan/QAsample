using Microsoft.Extensions.DependencyInjection;

namespace ContractDemo.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<AuditWriter>();
        services.AddScoped<NotificationWriter>();
        services.AddScoped<ContractService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<DailyJobService>();
        return services;
    }
}
