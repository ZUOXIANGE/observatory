using Observatory.Api.Modules.Alerting.Notifications;
using ServiceScan.SourceGenerator;

namespace Observatory.Api.Infrastructure.DependencyInjection;

public static partial class ServiceRegistration
{
    [GenerateServiceRegistrations(
        AttributeFilter = typeof(RegisterSingletonAttribute),
        AsSelf = true,
        Lifetime = ServiceLifetime.Singleton)]
    [GenerateServiceRegistrations(
        AttributeFilter = typeof(RegisterScopedAttribute),
        AsSelf = true,
        Lifetime = ServiceLifetime.Scoped)]
    [GenerateServiceRegistrations(
        AssignableTo = typeof(INotificationChannel),
        AsImplementedInterfaces = true,
        Lifetime = ServiceLifetime.Scoped)]
    public static partial IServiceCollection AddScannedServices(this IServiceCollection services);

    [ScanForTypes(AttributeFilter = typeof(OptionAttribute), Handler = nameof(ConfigureOption))]
    public static partial IServiceCollection AddScannedOptions(
        this IServiceCollection services,
        IConfiguration configuration);

    private static void ConfigureOption<T>(
        IServiceCollection services,
        IConfiguration configuration)
        where T : class
    {
        var section = ((OptionAttribute?)Attribute.GetCustomAttribute(
            typeof(T),
            typeof(OptionAttribute)))?.Section;
        services.Configure<T>(
            string.IsNullOrWhiteSpace(section)
                ? configuration
                : configuration.GetSection(section));
    }
}
