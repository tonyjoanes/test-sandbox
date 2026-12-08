using SampleApi;

namespace SampleApi.Tests;

[Trait("Category", "Unit")]
public sealed class ForecastServiceTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(14)]
    public void Returns_one_forecast_per_requested_day(int days)
    {
        var forecasts = new ForecastService().GetForecast(days);

        Assert.Equal(days, forecasts.Count);
    }

    [Fact]
    public void Forecasts_start_tomorrow_and_are_consecutive()
    {
        var forecasts = new ForecastService().GetForecast(3);
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);

        Assert.Equal([tomorrow, tomorrow.AddDays(1), tomorrow.AddDays(2)], forecasts.Select(f => f.Date));
    }

    [Fact]
    public void Rejects_zero_days()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ForecastService().GetForecast(0));
    }
}
