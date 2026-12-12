using ContractDemo.Application;
using ContractDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ContractDemo.Infrastructure.Time;

/// <summary>The real clock. The only clock registered in production.</summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>
/// Real time plus an offset stored in the database (TH-04), so every replica agrees on "now".
/// Registered only when test hooks are enabled. The offset is read once per request scope.
/// </summary>
public sealed class AdjustableClock(AppDbContext db) : IClock
{
    private long? _offsetSeconds;

    public DateTimeOffset UtcNow
    {
        get
        {
            _offsetSeconds ??= db.TestClock.AsNoTracking().Where(c => c.Id == 1).Select(c => (long?)c.OffsetSeconds).FirstOrDefault() ?? 0;
            return DateTimeOffset.UtcNow.AddSeconds(_offsetSeconds.Value);
        }
    }
}

public sealed record TestClockInfo(DateTimeOffset UtcNow, DateOnly Today, long OffsetSeconds);

/// <summary>Reads and changes the test clock offset (spec §10.3).</summary>
public sealed class TestClockService(AppDbContext db)
{
    public async Task<TestClockInfo> GetAsync(CancellationToken ct)
    {
        var offset = await db.TestClock.AsNoTracking().Where(c => c.Id == 1).Select(c => c.OffsetSeconds).FirstOrDefaultAsync(ct);
        return Info(offset);
    }

    /// <summary>Sets the clock to an absolute time.</summary>
    public Task<TestClockInfo> SetAsync(DateTimeOffset utcNow, CancellationToken ct) =>
        SaveOffsetAsync((long)Math.Round((utcNow - DateTimeOffset.UtcNow).TotalSeconds), ct);

    /// <summary>Moves the clock forward (or back, with a negative value) relative to its current offset.</summary>
    public async Task<TestClockInfo> AdvanceAsync(TimeSpan by, CancellationToken ct)
    {
        var current = await GetAsync(ct);
        return await SaveOffsetAsync(current.OffsetSeconds + (long)by.TotalSeconds, ct);
    }

    public Task<TestClockInfo> ResetAsync(CancellationToken ct) => SaveOffsetAsync(0, ct);

    private async Task<TestClockInfo> SaveOffsetAsync(long offsetSeconds, CancellationToken ct)
    {
        var row = await db.TestClock.FirstOrDefaultAsync(c => c.Id == 1, ct);
        if (row is null)
        {
            row = new TestClockState { Id = 1 };
            db.TestClock.Add(row);
        }

        row.OffsetSeconds = offsetSeconds;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Info(offsetSeconds);
    }

    private static TestClockInfo Info(long offsetSeconds)
    {
        var now = DateTimeOffset.UtcNow.AddSeconds(offsetSeconds);
        return new TestClockInfo(now, DateOnly.FromDateTime(now.UtcDateTime), offsetSeconds);
    }
}
