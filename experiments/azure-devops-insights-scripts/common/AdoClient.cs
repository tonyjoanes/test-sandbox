using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace AdoInsights;

/// <summary>
/// Thin Azure DevOps REST client: PAT auth, api-version, continuation-token paging,
/// retries on throttling, and errors that say what to fix.
/// </summary>
public sealed class AdoClient : IDisposable
{
    public const string DefaultApiVersion = "7.1";

    private readonly HttpClient _http;
    private readonly string? _project;

    public string OrgUrl { get; }

    public string Project => _project ?? Cli.Fail<string>(
        "This script needs a project: pass --project NAME or set ADO_PROJECT.");

    public bool HasProject => _project is not null;

    /// <summary>Number of HTTP requests made, printed at the end so you can see the cost of a script.</summary>
    public int RequestCount => _requestCount;

    private int _requestCount;

    public AdoClient(string orgUrl, string? project, string pat, HttpMessageHandler? handler = null)
    {
        OrgUrl = orgUrl.TrimEnd('/');
        _project = string.IsNullOrWhiteSpace(project) ? null : project;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(100);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($":{pat}")));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ado-insights-scripts/1.0");
    }

    /// <summary>Builds a client from --org/--project and the ADO_* environment variables.</summary>
    public static AdoClient FromEnvironment(Cli cli)
    {
        var org = cli.Str("org")
            ?? Environment.GetEnvironmentVariable("ADO_ORG_URL")
            ?? Environment.GetEnvironmentVariable("ADO_ORG")
            ?? Cli.Fail<string>("Set ADO_ORG_URL (e.g. https://dev.azure.com/contoso) or pass --org.");

        if (!org.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            org = $"https://dev.azure.com/{org}";
        }

        var pat = Environment.GetEnvironmentVariable("ADO_PAT")
            ?? Environment.GetEnvironmentVariable("AZURE_DEVOPS_EXT_PAT")
            ?? Cli.Fail<string>("Set ADO_PAT to a personal access token.");

        var project = cli.Str("project") ?? Environment.GetEnvironmentVariable("ADO_PROJECT");
        return new AdoClient(org, project, pat);
    }

    /// <summary>Organisation-level URL, e.g. <c>Org("_apis/projects")</c>.</summary>
    public string Org(string path) => $"{OrgUrl}/{path.TrimStart('/')}";

    /// <summary>Project-level URL, e.g. <c>Proj("_apis/build/builds")</c>.</summary>
    public string Proj(string path) => $"{OrgUrl}/{Uri.EscapeDataString(Project)}/{path.TrimStart('/')}";

    public async Task<JsonElement> GetAsync(string url, CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Get, url, null, ct)).Body;

    public async Task<JsonElement> PostAsync(string url, object body, CancellationToken ct = default) =>
        (await SendAsync(HttpMethod.Post, url, JsonSerializer.Serialize(body), ct)).Body;

    /// <summary>
    /// Streams every item of a list endpoint, following the <c>x-ms-continuationtoken</c> header
    /// (builds, definitions, policies, test runs, environments ...).
    /// </summary>
    public async IAsyncEnumerable<JsonElement> GetAllAsync(
        string url, string arrayProperty = "value", int? max = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var yielded = 0;
        string? token = null;
        do
        {
            var pageUrl = token is null ? url : WithQuery(url, "continuationToken", token);
            var page = await SendAsync(HttpMethod.Get, pageUrl, null, ct);
            foreach (var item in page.Body.Arr(arrayProperty))
            {
                yield return item;
                if (max is not null && ++yielded >= max) yield break;
            }

            token = page.ContinuationToken;
        }
        while (token is not null);
    }

    /// <summary>Streams a list endpoint that pages with <c>$top</c>/<c>$skip</c> (pull requests).</summary>
    public async IAsyncEnumerable<JsonElement> GetSkipPagedAsync(
        string url, int pageSize = 500, [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var skip = 0; ; skip += pageSize)
        {
            var page = await GetAsync(WithQuery(WithQuery(url, "$top", pageSize.ToString()), "$skip", skip.ToString()), ct);
            var count = 0;
            foreach (var item in page.Arr("value"))
            {
                count++;
                yield return item;
            }

            if (count < pageSize) yield break;
        }
    }

    /// <summary>Collects an async stream into a list.</summary>
    public static async Task<List<JsonElement>> ToListAsync(IAsyncEnumerable<JsonElement> source)
    {
        var list = new List<JsonElement>();
        await foreach (var item in source) list.Add(item);
        return list;
    }

    /// <summary>Runs <paramref name="work"/> for each item with bounded parallelism (polite to the API).</summary>
    public static Task ForEachAsync<T>(IEnumerable<T> items, Func<T, Task> work, int parallelism = 4) =>
        Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = parallelism },
            async (item, _) => await work(item));

    public static string WithQuery(string url, string name, string value)
    {
        var encoded = $"{name}={Uri.EscapeDataString(value)}";
        var q = url.IndexOf('?');
        if (q < 0) return $"{url}?{encoded}";

        var parts = url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            .Append(encoded);
        return $"{url[..q]}?{string.Join('&', parts)}";
    }

    private async Task<(JsonElement Body, string? ContinuationToken)> SendAsync(
        HttpMethod method, string url, string? json, CancellationToken ct)
    {
        if (!url.Contains("api-version=", StringComparison.OrdinalIgnoreCase))
        {
            url = WithQuery(url, "api-version", DefaultApiVersion);
        }

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, url);
            if (json is not null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            HttpResponseMessage response;
            try
            {
                Interlocked.Increment(ref _requestCount);
                response = await _http.SendAsync(request, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && attempt < 5 && !ct.IsCancellationRequested)
            {
                await Task.Delay(Backoff(attempt, null), ct);
                continue;
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct);

                if (response.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError && attempt < 5)
                {
                    await Task.Delay(Backoff(attempt, response.Headers.RetryAfter?.Delta), ct);
                    continue;
                }

                // Some endpoints are still preview-only on some orgs: retry once as "-preview".
                if (response.StatusCode == HttpStatusCode.BadRequest
                    && text.Contains("-preview", StringComparison.OrdinalIgnoreCase)
                    && TryUsePreview(ref url))
                {
                    continue;
                }

                // An expired/invalid PAT gets a 203 + HTML sign-in page rather than a 401.
                var isHtml = response.Content.Headers.ContentType?.MediaType == "text/html";
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NonAuthoritativeInformation || isHtml)
                {
                    throw new AdoException(
                        "Azure DevOps rejected the PAT (expired, wrong organisation, or missing scope). " +
                        $"Request: {method} {Redact(url)}");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new AdoException(
                        $"{(int)response.StatusCode} {response.ReasonPhrase} for {method} {Redact(url)}\n{Message(text)}");
                }

                var token = response.Headers.TryGetValues("x-ms-continuationtoken", out var values)
                    ? values.FirstOrDefault()
                    : null;

                var body = string.IsNullOrWhiteSpace(text)
                    ? default
                    : JsonDocument.Parse(text).RootElement.Clone();
                return (body, string.IsNullOrEmpty(token) ? null : token);
            }
        }
    }

    private static bool TryUsePreview(ref string url)
    {
        var marker = "api-version=";
        var start = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase) + marker.Length;
        var end = url.IndexOf('&', start);
        var version = end < 0 ? url[start..] : url[start..end];
        if (version.Contains("preview", StringComparison.OrdinalIgnoreCase)) return false;

        url = WithQuery(url, "api-version", Uri.UnescapeDataString(version) + "-preview");
        return true;
    }

    private static TimeSpan Backoff(int attempt, TimeSpan? retryAfter) =>
        retryAfter ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));

    private static string Redact(string url) => url.Split("continuationToken=")[0];

    private static string Message(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Str("message") ?? body;
        }
        catch (JsonException)
        {
            return body.Length > 500 ? body[..500] : body;
        }
    }

    public void Dispose() => _http.Dispose();
}

public sealed class AdoException(string message) : Exception(message);
