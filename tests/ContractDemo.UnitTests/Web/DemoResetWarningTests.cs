using System.Globalization;
using System.Text.RegularExpressions;
using ContractDemo.Web.Infrastructure;

namespace ContractDemo.UnitTests.Web;

/// <summary>The banner before the weekly demo reset (DM-04): when it shows and what it says.</summary>
public sealed class DemoResetWarningTests
{
    // The default schedule: Mondays at 05:00 UTC (DM-03), warned an hour ahead.
    private static readonly DemoOptions Demo = new() { Enabled = true };

    // Monday 2026-12-28 is a reset day.
    private static DateTimeOffset Utc(int day, int hour, int minute, int second = 0) =>
        new(2026, 12, day, hour, minute, second, TimeSpan.Zero);

    [Theory]
    [Trait("Requirement", "DM-04")]
    [InlineData(28, 4, 0, 0, 60)]   // exactly an hour before
    [InlineData(28, 4, 18, 0, 42)]
    [InlineData(28, 4, 59, 0, 1)]
    [InlineData(28, 4, 59, 59, 1)] // the last second still says 1 minute
    [InlineData(28, 4, 0, 1, 60)]  // part of a minute rounds up
    public void InTheHourBefore_ShowsTheMinutesLeft(int day, int hour, int minute, int second, int expectedMinutes)
    {
        var warning = DemoResetWarning.At(Demo, Utc(day, hour, minute, second));

        Assert.NotNull(warning);
        Assert.Equal(Utc(28, 5, 0), warning.ResetAt);
        Assert.Equal(expectedMinutes, warning.MinutesLeft);
    }

    [Theory]
    [Trait("Requirement", "DM-04")]
    [InlineData(28, 3, 59)] // just over an hour before
    [InlineData(28, 5, 0)]  // the reset has started: the next one is a week away
    [InlineData(28, 5, 30)]
    [InlineData(27, 4, 30)] // Sunday at the same time
    [InlineData(29, 4, 30)] // Tuesday
    public void AtOtherTimes_ShowsNothing(int day, int hour, int minute) =>
        Assert.Null(DemoResetWarning.At(Demo, Utc(day, hour, minute)));

    [Fact]
    [Trait("Requirement", "DM-04")]
    public void WithoutDemoMode_ShowsNothing() =>
        Assert.Null(DemoResetWarning.At(new DemoOptions { Enabled = false }, Utc(28, 4, 30)));

    [Fact]
    [Trait("Requirement", "DM-04")]
    public void FollowsTheConfiguredSchedule()
    {
        var demo = new DemoOptions { Enabled = true, ResetDay = DayOfWeek.Wednesday, ResetHourUtc = 0, ResetWarningMinutes = 30 };

        var warning = DemoResetWarning.At(demo, Utc(29, 23, 45)); // Tuesday 23:45

        Assert.NotNull(warning);
        Assert.Equal(Utc(30, 0, 0), warning.ResetAt);
        Assert.Equal(15, warning.MinutesLeft);
        Assert.Null(DemoResetWarning.At(demo, Utc(29, 23, 15)));
    }

    [Theory]
    [Trait("Requirement", "DM-03")]
    [InlineData(28, 4, 59, 28)] // Monday before 05:00: today
    [InlineData(28, 5, 0, 4)]   // Monday at 05:00: next Monday (2027-01-04)
    [InlineData(31, 12, 0, 4)]  // Thursday: the coming Monday
    public void NextReset_IsTheComingResetDay(int day, int hour, int minute, int expectedDay)
    {
        var next = DemoResetWarning.NextReset(Demo, Utc(day, hour, minute));

        var expected = expectedDay == 28 ? Utc(28, 5, 0) : new DateTimeOffset(2027, 1, expectedDay, 5, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, next);
    }

    [Fact]
    [Trait("Requirement", "DM-04")]
    public void TheDefaults_MatchTheResetJobsScheduleInTerraform()
    {
        var jobs = File.ReadAllText(Path.Combine(RepoRoot(), "infra", "modules", "environment", "jobs.tf"));
        var block = Regex.Match(jobs, @"demo_reset\s*=\s*\{(?<body>[^}]*)\}");
        Assert.True(block.Success, "jobs.tf has no demo_reset block");

        int Setting(string name) =>
            int.Parse(Regex.Match(block.Groups["body"].Value, name + @"\s*=\s*(\d+)").Groups[1].Value, CultureInfo.InvariantCulture);

        var defaults = new DemoOptions();
        Assert.Equal((int)defaults.ResetDay, Setting("cron_day")); // both count from Sunday = 0
        Assert.Equal(defaults.ResetHourUtc, Setting("hour_utc"));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "infra")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Can't find the repo's root (a folder with infra and src) above " + AppContext.BaseDirectory);
    }

    [Fact]
    [Trait("Requirement", "DM-04")]
    public void TimesInOtherZones_AreComparedInUtc()
    {
        // Sunday 23:30 in Toronto (UTC-5) is Monday 04:30 UTC.
        var toronto = new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.FromHours(-5));

        var warning = DemoResetWarning.At(Demo, toronto);

        Assert.NotNull(warning);
        Assert.Equal(30, warning.MinutesLeft);
    }
}
