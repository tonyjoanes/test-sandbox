using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AdoInsights;

public static class WorkItems
{
    /// <summary>Runs a WIQL query in the current project and returns the matching work item ids.</summary>
    public static async Task<List<int>> QueryIdsAsync(AdoClient ado, string wiql)
    {
        var result = await ado.PostAsync(ado.Proj("_apis/wit/wiql?$top=20000"), new { query = wiql });
        return result.Arr("workItems").Select(w => w.Int("id")).OfType<int>().ToList();
    }

    /// <summary>Fetches work items (200 per request, the API maximum) with only the fields asked for.</summary>
    public static async Task<List<JsonElement>> GetAsync(AdoClient ado, IReadOnlyCollection<int> ids, params string[] fields)
    {
        var batches = ids.Chunk(200).ToList();
        var results = new JsonElement[batches.Count][];
        await AdoClient.ForEachAsync(Enumerable.Range(0, batches.Count), async i =>
        {
            var page = await ado.PostAsync(ado.Org("_apis/wit/workitemsbatch"),
                new { ids = batches[i], fields, errorPolicy = "omit" });
            results[i] = page.Arr("value").Where(v => v.ValueKind == JsonValueKind.Object).ToArray();
        });
        return results.SelectMany(r => r).ToList();
    }

    /// <summary>WIQL query + field fetch in one go.</summary>
    public static async Task<List<JsonElement>> QueryAsync(AdoClient ado, string wiql, params string[] fields) =>
        await GetAsync(ado, await QueryIdsAsync(ado, wiql), fields);

    /// <summary>
    /// Every revision of every work item changed since <paramref name="since"/>, via the reporting API
    /// (one paged stream for the whole project — far cheaper than asking for each item's history).
    /// </summary>
    public static async IAsyncEnumerable<JsonElement> RevisionsAsync(
        AdoClient ado, DateTimeOffset since, string[] fields, string[] types,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var url = ado.Proj("_apis/wit/reporting/workitemrevisions")
            + $"?fields={Uri.EscapeDataString(string.Join(',', fields))}"
            + $"&startDateTime={Uri.EscapeDataString(since.ToString("O"))}"
            + "&includeLatestOnly=false&includeDeleted=false&maxPageSize=1000";
        if (types.Length > 0)
        {
            url += $"&types={Uri.EscapeDataString(string.Join(',', types))}";
        }

        string? token = null;
        while (true)
        {
            var page = await ado.GetAsync(token is null ? url : AdoClient.WithQuery(url, "continuationToken", token), ct);
            foreach (var revision in page.Arr("values")) yield return revision;

            token = page.Str("continuationToken");
            if (page.Bool("isLastBatch") || string.IsNullOrEmpty(token)) yield break;
        }
    }

    /// <summary>WIQL clauses for the common --area / --types options.</summary>
    public static string Filters(Cli cli, params string[] defaultTypes)
    {
        var clauses = new List<string>();
        var area = cli.Str("area");
        if (area is not null) clauses.Add($"[System.AreaPath] UNDER '{Escape(area)}'");

        var types = cli.List("types", defaultTypes);
        if (types.Length > 0) clauses.Add($"[System.WorkItemType] IN ({string.Join(", ", types.Select(t => $"'{Escape(t)}'"))})");

        return string.Concat(clauses.Select(c => " AND " + c));
    }

    public static string Escape(string value) => value.Replace("'", "''");

    /// <summary>
    /// States treated as finished. Covers the Agile, Scrum, CMMI and Basic processes;
    /// override with --done-states for custom processes.
    /// </summary>
    public static string[] DoneStates(Cli cli) =>
        cli.List("done-states", "Done", "Closed", "Removed", "Resolved", "Completed", "Cut");

    public const string WorkItemOptions = """
          --area PATH       only work items under this area path (e.g. "Fabrikam\Platform")
          --types A,B       work item types (default depends on the script)
          --done-states A,B states that count as finished
                            (default Done,Closed,Removed,Resolved,Completed,Cut)
        """;
}
