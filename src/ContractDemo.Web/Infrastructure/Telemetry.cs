using System.Net.Http.Headers;
using System.Text;
using ContractDemo.Application;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace ContractDemo.Web.Infrastructure;

/// <summary>
/// Where the app sends its metrics (OPS-04, ADR 0023): Grafana Cloud's OpenTelemetry (OTLP)
/// endpoint. Set only where metrics are wanted; with no endpoint, nothing is sent.
/// </summary>
public sealed class MetricsOptions
{
    public const string Section = "Metrics";

    /// <summary>The OTLP endpoint, e.g. https://otlp-gateway-prod-us-central-0.grafana.net/otlp. Not secret.</summary>
    public string? Endpoint { get; set; }

    /// <summary>The Grafana Cloud stack's instance id: the user name for the endpoint. Not secret.</summary>
    public string? InstanceId { get; set; }

    /// <summary>A Grafana Cloud access token that may only write metrics. Secret: from Key Vault.</summary>
    public string? Token { get; set; }

    /// <summary>How often the app sends its numbers. Grafana Cloud's free tier assumes about once a minute.</summary>
    public int IntervalSeconds { get; set; } = 60;

    public bool Enabled => !string.IsNullOrWhiteSpace(Endpoint);
}

public static class Telemetry
{
    /// <summary>
    /// The meters sent: ASP.NET's HTTP requests (rate, duration, status by route), .NET's runtime
    /// (memory, garbage collection, thread pool) and the app's own (<see cref="AppMetrics"/>).
    /// </summary>
    public static readonly string[] Meters = ["Microsoft.AspNetCore.Hosting", "System.Runtime", AppMetrics.MeterName];

    public static IServiceCollection AddAppMetrics(this IServiceCollection services, MetricsOptions options, VersionInfo version)
    {
        if (!options.Enabled)
        {
            return services;
        }

        if (string.IsNullOrWhiteSpace(options.InstanceId) || string.IsNullOrWhiteSpace(options.Token))
        {
            throw new InvalidOperationException("Metrics:Endpoint is set, so Metrics:InstanceId and Metrics:Token must be too.");
        }

        if (options.IntervalSeconds < 10)
        {
            throw new InvalidOperationException("Metrics:IntervalSeconds must be 10 or more.");
        }

        var endpoint = new Uri(options.Endpoint!.TrimEnd('/') + "/v1/metrics");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.InstanceId}:{options.Token}"));

        services.AddMetrics();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<VisitorCounter>();

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService("contractdemo", serviceVersion: version.Version, serviceInstanceId: version.Revision ?? Environment.MachineName)
                .AddAttributes([new("deployment.environment.name", version.Environment)]))
            .WithMetrics(metrics => metrics
                .AddMeter(Meters)
                .AddOtlpExporter((exporter, reader) =>
                {
                    exporter.Endpoint = endpoint;
                    exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
                    // The header is set on the client rather than through exporter.Headers, whose
                    // "key=value" parsing would have to be trusted with the token.
                    exporter.HttpClientFactory = () =>
                    {
                        var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(exporter.TimeoutMilliseconds) };
                        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
                        return client;
                    };
                    reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = options.IntervalSeconds * 1000;
                }));

        return services;
    }
}
