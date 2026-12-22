using System.Globalization;

namespace TraiUsage.Usage;

/// <summary>Text for the flyout cards and the tray tooltip. Sentence case, no exclamation marks.</summary>
internal static class UsageFormatter
{
    /// <summary>Countdowns shorter than this also say the time they end.</summary>
    private static readonly TimeSpan ExactTimeThreshold = TimeSpan.FromHours(10);

    /// <summary>From this far out, the day and part of day replace the countdown.</summary>
    private static readonly TimeSpan DayOnlyThreshold = TimeSpan.FromHours(36);

    public static string Percent(double percent)
    {
        if (percent > 0 && percent < 0.5)
        {
            return "<1%";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(percent, MidpointRounding.AwayFromZero):0}%");
    }

    /// <summary>"1 extra request", "12 extra requests" (billed beyond the plan), or empty when there are none.</summary>
    public static string Overage(int count) => count switch
    {
        <= 0 => string.Empty,
        1 => "1 extra request",
        _ => string.Create(CultureInfo.CurrentCulture, $"{count:N0} extra requests"),
    };

    /// <summary>"2 days 5 hr", "3 hr 12 min", "12 min". Rounds up, so a countdown never reads 0 min early.</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1))
        {
            return "less than a minute";
        }

        long totalMinutes = (long)Math.Ceiling(span.TotalMinutes);
        long days = totalMinutes / (24 * 60);
        long hours = totalMinutes / 60 % 24;
        long minutes = totalMinutes % 60;

        if (days > 0)
        {
            string dayText = days == 1 ? "1 day" : $"{days} days";
            return hours > 0 ? $"{dayText} {hours} hr" : dayText;
        }

        if (hours > 0)
        {
            return minutes > 0 ? $"{hours} hr {minutes} min" : $"{hours} hr";
        }

        return $"{minutes} min";
    }

    /// <summary>"3:00 PM" today, "tomorrow 3:00 PM", "Thu 3:00 PM" this week, else the date.</summary>
    public static string ResetTime(DateTimeOffset resetsAt, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        DateTime local = TimeZoneInfo.ConvertTime(resetsAt, zone).DateTime;
        DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
        string time = local.ToString("t", culture);

        if (local.Date == today)
        {
            return time;
        }

        if (local.Date == today.AddDays(1))
        {
            return $"tomorrow {time}";
        }

        return local.Date < today.AddDays(7)
            ? $"{local.ToString("ddd", culture)} {time}"
            : local.ToString("M", culture);
    }

    /// <summary>
    /// The left side of a card's last line: when the window ends, more precisely as it gets closer.
    /// "Resets Thursday morning" from 36 hours out, then "20 hr left", then under 10 hours
    /// "2 hr 30 min left (3:00 PM)". A week or more out a weekday would be ambiguous, so that
    /// stays a countdown.
    /// </summary>
    public static string TimeLeft(
        UsagePace pace, DateTimeOffset? resetsAt, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        if (pace.State == PaceState.Idle || resetsAt is not { } at)
        {
            return "Starts with your next message";
        }

        DateTime local = TimeZoneInfo.ConvertTime(at, zone).DateTime;
        DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
        if (pace.TimeLeft >= DayOnlyThreshold && local.Date < today.AddDays(7))
        {
            return $"Resets {DayAndPart(local, culture)}";
        }

        string duration = Duration(pace.TimeLeft);
        string text = pace.State == PaceState.LimitReached ? $"Resets in {duration}" : $"{duration} left";
        return pace.TimeLeft < ExactTimeThreshold ? $"{text} ({local.ToString("t", culture)})" : text;
    }

    // Before 5 AM is "early Thursday": "Thursday night" would read as the end of that day.
    private static string DayAndPart(DateTime local, CultureInfo culture)
    {
        string day = local.ToString("dddd", culture);
        return local.Hour switch
        {
            < 5 => $"early {day}",
            < 12 => $"{day} morning",
            < 17 => $"{day} afternoon",
            < 21 => $"{day} evening",
            _ => $"{day} night",
        };
    }

    /// <summary>The right side of a card's last line: where the rate so far leads.</summary>
    public static string Pace(UsagePace pace) => pace.State switch
    {
        PaceState.OnTrack when pace.ProjectedPercent is { } projected => $"On pace for {Percent(projected)}",
        PaceState.RunsOut when pace.RunsOutIn is { } runsOutIn => $"est. limit in {Duration(runsOutIn)}",
        PaceState.LimitReached => "Limit reached",
        _ => string.Empty,
    };

    public static string ProviderName(UsageProvider provider) => provider switch
    {
        UsageProvider.Copilot => "GitHub Copilot",
        UsageProvider.Codex => "Codex",
        _ => "Claude",
    };

    /// <summary>
    /// Tray tooltip lines under the app name: "Session 42% · Week 18%", then "Updated 9:41 AM".
    /// With more than one provider each line starts with its name: "Claude Session 42% · Week 18%".
    /// </summary>
    public static string TrayStatus(IReadOnlyList<UsageReport> reports, TimeZoneInfo zone, CultureInfo culture)
    {
        IEnumerable<string> lines = reports.Select(report =>
        {
            string values = string.Join(" · ", report.Limits.Select(l => $"{l.ShortTitle} {Percent(l.Percent)}"));
            return reports.Count > 1 ? $"{report.Provider} {values}" : values;
        });
        DateTimeOffset latest = reports.Max(r => r.FetchedAt);
        string updated = TimeZoneInfo.ConvertTime(latest, zone).DateTime.ToString("t", culture);
        return $"{string.Join('\n', lines)}\nUpdated {updated}";
    }
}
