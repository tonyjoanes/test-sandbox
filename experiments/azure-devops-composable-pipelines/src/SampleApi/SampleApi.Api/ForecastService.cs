namespace SampleApi;

public sealed record Forecast(DateOnly Date, int TemperatureC, string Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

public interface IForecastService
{
    IReadOnlyList<Forecast> GetForecast(int days);
}

public sealed class ForecastService(TimeProvider? clock = null) : IForecastService
{
    private static readonly string[] Summaries =
        ["Freezing", "Chilly", "Cool", "Mild", "Warm", "Hot", "Scorching"];

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public IReadOnlyList<Forecast> GetForecast(int days)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);

        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

        return Enumerable.Range(1, days)
            .Select(offset =>
            {
                // Deterministic per date, so tests and repeated calls agree.
                var temperature = (today.AddDays(offset).DayNumber % 45) - 10;
                var summary = Summaries[Math.Clamp((temperature + 10) / 7, 0, Summaries.Length - 1)];
                return new Forecast(today.AddDays(offset), temperature, summary);
            })
            .ToList();
    }
}
