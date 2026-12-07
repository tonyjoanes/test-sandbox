using SampleApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddSingleton<IForecastService, ForecastService>();

var app = builder.Build();

// App Service's health check probe and the pipeline's post-deploy smoke test both hit this.
app.MapHealthChecks("/health");

app.MapGet("/forecasts", (IForecastService forecasts, int? days) =>
    {
        var count = days ?? 5;
        return count is < 1 or > 14
            ? Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["days"] = ["days must be between 1 and 14."]
            })
            : Results.Ok(forecasts.GetForecast(count));
    })
    .WithName("GetForecasts");

app.Run();

// Exposes the implicit Program class to WebApplicationFactory in the test project.
public partial class Program;
