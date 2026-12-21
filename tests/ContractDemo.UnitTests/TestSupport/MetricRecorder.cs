using System.Diagnostics.Metrics;
using ContractDemo.Application;

namespace ContractDemo.UnitTests.TestSupport;

/// <summary>
/// Records the app's metric measurements (<see cref="AppMetrics"/>) made by the test that created
/// it. Tests run in parallel and share one meter, so measurements from other tests are ignored:
/// only those made in this test's async flow count. Create it inside the test method.
/// </summary>
public sealed class MetricRecorder : IDisposable
{
    private static readonly AsyncLocal<MetricRecorder?> Current = new();

    private readonly MeterListener _listener = new();
    private readonly List<Measurement> _measurements = [];

    public MetricRecorder()
    {
        Current.Value = this;
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == AppMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (!ReferenceEquals(Current.Value, this))
            {
                return;
            }

            var tagValues = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                tagValues[tag.Key] = tag.Value?.ToString();
            }

            lock (_measurements)
            {
                _measurements.Add(new Measurement(instrument.Name, value, tagValues));
            }
        });
        _listener.Start();
    }

    public IReadOnlyList<Measurement> For(string instrument)
    {
        lock (_measurements)
        {
            return _measurements.Where(m => m.Instrument == instrument).ToList();
        }
    }

    public void Dispose()
    {
        _listener.Dispose();
        Current.Value = null;
    }

    public sealed record Measurement(string Instrument, long Value, IReadOnlyDictionary<string, string?> Tags);
}
