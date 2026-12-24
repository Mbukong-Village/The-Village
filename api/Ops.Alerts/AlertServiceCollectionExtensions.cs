using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ops.Alerts;

public static class AlertServiceCollectionExtensions
{
    // Registers the notifier Alerts:Provider names. Resolve IAlertNotifier at startup so bad settings stop
    // the program at once.
    public static IServiceCollection AddAlertNotifier(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<AlertSettings>(config.GetSection(AlertSettings.SectionName));
        switch (config[$"{AlertSettings.SectionName}:Provider"] ?? "Fake")
        {
            case "Fake":
                services.AddSingleton<FakeAlertNotifier>();
                services.AddSingleton<IAlertNotifier>(sp => sp.GetRequiredService<FakeAlertNotifier>());
                break;
            case "Ntfy":
                services.AddHttpClient(NtfyAlertNotifier.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));
                services.AddSingleton<IAlertNotifier, NtfyAlertNotifier>();
                break;
            case var other:
                throw new InvalidOperationException($"Unknown Alerts:Provider '{other}'. Use 'Fake' or 'Ntfy'.");
        }
        return services;
    }
}
