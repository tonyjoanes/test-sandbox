using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SampleApi.Tests;

// In-process API tests: real HTTP pipeline, no network. They run in the Build/Test stage
// alongside the unit tests, which is why a team might filter them in or out (see the
// customTestStepList example in azure-pipelines.yml).
[Trait("Category", "Api")]
public sealed class ApiEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Forecasts_endpoint_returns_requested_number_of_days()
    {
        var forecasts = await _client.GetFromJsonAsync<List<ForecastDto>>(
            "/forecasts?days=3", TestContext.Current.CancellationToken);

        Assert.NotNull(forecasts);
        Assert.Equal(3, forecasts.Count);
    }

    [Fact]
    public async Task Forecasts_endpoint_rejects_out_of_range_days()
    {
        var response = await _client.GetAsync("/forecasts?days=30", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record ForecastDto(DateOnly Date, int TemperatureC, string Summary);
}
