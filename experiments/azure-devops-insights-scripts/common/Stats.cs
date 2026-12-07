namespace AdoInsights;

public static class Stats
{
    /// <summary>Percentile with linear interpolation; NaN for no data (printed as "-").</summary>
    public static double Percentile(IEnumerable<double> values, double percentile)
    {
        var sorted = values.Where(v => !double.IsNaN(v)).Order().ToArray();
        if (sorted.Length == 0) return double.NaN;

        var rank = percentile / 100.0 * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    public static double Median(IEnumerable<double> values) => Percentile(values, 50);

    public static double P85(IEnumerable<double> values) => Percentile(values, 85);

    public static double P90(IEnumerable<double> values) => Percentile(values, 90);

    public static double Mean(IEnumerable<double> values)
    {
        var list = values.Where(v => !double.IsNaN(v)).ToList();
        return list.Count == 0 ? double.NaN : list.Average();
    }

    /// <summary>Percentage 0-100; NaN when the denominator is zero.</summary>
    public static double Pct(int numerator, int denominator) =>
        denominator == 0 ? double.NaN : 100.0 * numerator / denominator;

    public static double Days(TimeSpan span) => span.TotalDays;

    public static double Days(DateTimeOffset from, DateTimeOffset to) => (to - from).TotalDays;

    public static double Minutes(DateTimeOffset from, DateTimeOffset to) => (to - from).TotalMinutes;

    /// <summary>Monday of the ISO week containing <paramref name="date"/>, for weekly trend tables.</summary>
    public static DateOnly WeekStart(DateTimeOffset date)
    {
        var d = DateOnly.FromDateTime(date.UtcDateTime);
        var offset = ((int)d.DayOfWeek + 6) % 7;
        return d.AddDays(-offset);
    }

    /// <summary>Bucket label for an age in days, e.g. "8-30d".</summary>
    public static string AgeBucket(double days) => days switch
    {
        <= 7 => "0-7d",
        <= 30 => "8-30d",
        <= 90 => "31-90d",
        <= 180 => "91-180d",
        _ => "180d+",
    };

    public static readonly string[] AgeBuckets = ["0-7d", "8-30d", "31-90d", "91-180d", "180d+"];
}
