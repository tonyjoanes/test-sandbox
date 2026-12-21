# Azure DevOps insights scripts

A toolbox of single-file C# scripts that read the Azure DevOps REST API with a personal access
token and answer the questions a platform team gets asked: *which pipelines are unreliable, why
do they fail, are the agent pools big enough, how long do tickets sit in each state, are the
repositories governed, which service connections still hold secrets?*

Each script is one `.cs` file you run with `dotnet run` — no project, no solution, nothing to
deploy. They share a small helper library (`common/`) for authentication, paging, retries and
output, so each script contains only its own question.

```
dotnet run scripts/pipelines/pipeline-pass-rates.cs -- --days 30
```

```
== Pipeline pass rates ==
Worst first. Pass % = succeeded / (runs - canceled); partially succeeded counts as not passed.
Pipeline              Runs  Pass %  Succeeded  Partial  Failed  Canceled  Median min  P90 min  Last result  Last finished
--------------------  ----  ------  ---------  -------  ------  --------  ----------  -------  -----------  ----------------
Legacy\legacy-portal    54    73.6         39        2      12         1        20.0     35.8  succeeded    2026-12-04 22:55
Payments\payments-ci    41    75.6         31        0      10         0        19.0     33.0  succeeded    2026-12-05 13:56
Platform\infra-bicep    45    81.0         34        2       6         3        20.0     35.7  succeeded    2026-12-04 22:57
```

*(Output from the fake API in `tests/`; your numbers will be your own.)*

## Setup

1. **.NET 10 SDK** (`dotnet --version` ≥ 10.0.100). Single-file `dotnet run app.cs` is a .NET 10 feature.
2. **A PAT**: Azure DevOps → User settings → Personal access tokens. Read-only scopes are enough:

   | Scope | Used by |
   |---|---|
   | Build (Read) | pipeline-*, test-health, deployment-frequency |
   | Test Management (Read) | test-health |
   | Work Items (Read) | work-items/* |
   | Code (Read) | repos/* (repositories, PRs, branches, branch policies) |
   | Agent Pools (Read) | agents/* |
   | Service Connections (Read) | service-connections |
   | Variable Groups (Read) | variable-groups |
   | Project and Team (Read) | check-connection |
   | Environment (Read & manage) | deployment-frequency, if it gets a 401 with the scopes above — skip it if you'd rather not grant a manage scope |

3. **Environment variables** (the PAT is only ever read from the environment, never from the command line, so it stays out of shell history):

   ```powershell
   # PowerShell
   $env:ADO_ORG_URL = "https://dev.azure.com/contoso"
   $env:ADO_PROJECT = "Platform"
   $env:ADO_PAT     = Read-Host -MaskInput "PAT"
   ```

   ```bash
   # bash
   export ADO_ORG_URL=https://dev.azure.com/contoso ADO_PROJECT=Platform
   read -rs ADO_PAT && export ADO_PAT
   ```

4. **Check it works**: `dotnet run scripts/check-connection.cs` prints who you are and the projects the token can see.

The first run of each script compiles it (5–10 s); later runs reuse the build and start instantly.
On Linux/macOS the scripts are executable: `./scripts/pipelines/pipeline-pass-rates.cs --days 30`.

## The scripts

Run any script with `--help` for all its options.

### Pipelines — `scripts/pipelines/`

| Script | Answers |
|---|---|
| `pipeline-pass-rates.cs` | Pass rate, runs, failed/cancelled counts, median and P90 duration per pipeline, worst first. Total agent hours per pipeline. Filter with `--branch refs/heads/main`, `--reason pullRequest`, `--folder \Orders`, `--pipeline text`. |
| `pipeline-failures.cs` | Reads the timeline of every failed run and groups failures by **failing task** and by **normalised error message** (numbers, GUIDs, paths masked), so platform-wide causes — a feed 401, agents out of disk, a shared template step — stand out from one team's broken test. Includes a per-failure detail table with links. |
| `pipeline-inventory.cs` | Every pipeline: **YAML or classic**, enabled/paused/disabled, last run, stale (no run in `--stale-days`). Summary per folder. The list for a classic-to-YAML migration or a clean-up. |
| `deployment-frequency.cs` | DORA-style metrics from YAML **Environments**: deployments per week, change failure rate, median time to restore, per environment and per pipeline; weekly trend. |
| `test-health.cs` | Test pass rate per pipeline, most-failing tests, and **flaky candidates** (tests that failed in some runs and passed in others). |

### Agents — `scripts/agents/` (organisation-wide, no project needed)

| Script | Answers |
|---|---|
| `agent-pools.cs` | Agents per pool: online/offline/disabled/busy, agent versions, OSes, and agents that are offline, disabled or idle for `--idle-days`. |
| `agent-wait-times.cs` | How long jobs **wait for an agent** per pool (median/P90/max), a **P90-by-hour-of-day** heatmap for sizing scale sets, and the top consumers of each pool (charge-back). Covers every job in every project, YAML or classic, Microsoft-hosted pools included. |

### Work items — `scripts/work-items/`

| Script | Answers |
|---|---|
| `time-in-state.cs` | **Days spent in each state** (median/P85/mean) per work item type, every state transition with counts, **bounce-backs** (items that went back to a state they had left), and the items stuck longest in a state (`--state Committed`). One row per stay with `--out` for your own pivots. |
| `cycle-time.cs` | **Lead time** (created → closed), **cycle time** (activated → closed) and weekly **throughput** per type and area path, plus the longest cycle times. Uses the ActivatedDate/ClosedDate fields, so it is cheap. |
| `wip-aging.cs` | Open work by state with age buckets and **days in current state**, by area, per person (`--assigned`), and the items longest in their current state. |
| `bug-health.cs` | Bugs **created vs closed per week** (is the backlog growing?), open bugs by severity and priority with age, **time to close by severity** (against your SLAs) and reopen rate. |

Common options: `--area "Project\Team"`, `--types "Bug,Product Backlog Item"`, and
`--done-states` if your process uses finished-state names other than
Done/Closed/Removed/Resolved/Completed/Cut.

### Repositories — `scripts/repos/`

| Script | Answers |
|---|---|
| `pr-metrics.cs` | Per repository: PRs created/completed/abandoned, **hours to complete** (median/P85), abandon rate, reviewers per PR; reviewer load (bottlenecks); per author; open PRs older than `--stale-days`. `--first-response` adds **time to first review** (one extra request per PR). |
| `branch-policy-audit.cs` | Whether each repository's default branch has the policies your standard requires (default: blocking minimum reviewers and build validation), as a compliance matrix. Org-wide and per-repo policies are both taken into account. |
| `stale-branches.cs` | Branches with no commits for `--days`, with ahead/behind counts — "ahead 0" means fully merged and safe to delete. |

### Governance — `scripts/governance/`

| Script | Answers |
|---|---|
| `service-connections.cs` | Each service connection's **authentication scheme** (flags Azure RM connections still on a client secret → migrate to workload identity federation), sharing across projects, readiness, and **last used** date (flags unused connections). |
| `variable-groups.cs` | Variable groups that hold **secrets directly in Azure DevOps** instead of linking Key Vault, with secret counts and time since last change. Secret values are never read. |

### Packs — run a set at once

```
dotnet run scripts/run-pack.cs -- --pack weekly        # or: monthly | governance
```

Runs a predefined set of scripts and writes every table as CSV to
`reports/<date>-<pack>/<script>/*.csv`, with each script's console output beside it as `<script>.txt`.
Other options (`--project`, `--area` …) are passed on to every script. Edit the `packs`
dictionary at the top of `run-pack.cs` to make your own.

## Output

Every table prints to the console (first `--top N` rows, default 25; `--top 0` for all).
Add `--out DIR` to also write every table, in full, as `DIR/<table-name>.csv` (UTF-8 with BOM, so
Excel opens it correctly). Numbers in CSVs are plain numbers and dates are ISO 8601 UTC, ready
for Excel or Power BI. Progress and the request count go to stderr, so `> file.txt` captures only
the tables.

## Writing another script

Copy any script and change the middle. The whole shape is:

```csharp
#!/usr/bin/env dotnet
#:project ../../common/AdoInsights.csproj

using AdoInsights;

var cli = new Cli(args, """
    my-script — one line on what it answers.

      --days N    look-back window (default 30)
    """);

return await Script.RunAsync(cli, async ado =>
{
    var report = new Report("Repositories", "Name", "Size MB");
    await foreach (var repo in ado.GetAllAsync(ado.Proj("_apis/git/repositories")))
    {
        report.Add(repo.Str("name"), (repo.Num("size") ?? 0) / 1024 / 1024);
    }

    report.Print(cli);
});
```

What `common/` gives you:

| | |
|---|---|
| `ado.Org(path)` / `ado.Proj(path)` | Organisation- or project-level URL. `api-version=7.1` is added if missing; endpoints that are still preview-only are retried with `-preview` automatically. |
| `ado.GetAsync` / `PostAsync` | One request → `JsonElement`. Retries 429/5xx (honouring `Retry-After`); a bad PAT gives a clear error instead of an HTML sign-in page. |
| `ado.GetAllAsync(url)` | Every item of a list, following `x-ms-continuationtoken` paging. `GetSkipPagedAsync` for `$top`/`$skip` endpoints. |
| `AdoClient.ForEachAsync(items, work)` | Fan-out with bounded parallelism (4) for per-item calls such as timelines. |
| `json.Str("a", "b")`, `.Int`, `.Num`, `.Date`, `.Bool`, `.Arr` | Null-tolerant reads of nested JSON — no DTO classes needed. Work item fields: `wi.Field("System.State")`, `wi.DateField(...)`. |
| `WorkItems.QueryAsync(ado, wiql, fields...)` | WIQL + batched field fetch. `WorkItems.RevisionsAsync` streams full revision history via the reporting API. |
| `Builds.CompletedAsync(ado, cli)` | Completed runs in the window with the standard `--branch/--reason/--pipeline/--folder` filters. |
| `Stats.Median/P85/P90/Pct/WeekStart/AgeBucket` | The statistics used in the tables. |
| `Report` | Console table + CSV. |

The REST reference is at <https://learn.microsoft.com/rest/api/azure/devops/>.

## Testing without an organisation

`tests/fake_ado.py` is a fake Azure DevOps API with generated data (pipelines, failures, agents,
environments, test runs, work item history, PRs, policies, service connections). It enforces the
PAT header and api-version, pages with continuation tokens, throttles one request with a 429, and
makes one endpoint preview-only, so the client's paging and retry paths are exercised too.

```
tests/run-against-fake.sh
```

runs every script and every pack against it and checks that a wrong PAT is reported clearly.
The GitHub workflow `.github/workflows/ado-insights-scripts.yml` runs the same on every change.

## Caveats

These have been run against the fake API, not yet against a real organisation; expect to adjust a
field name or two the first time a script meets real data.

- **Process-specific names.** State names (`--done-states`), the Severity field and the
  ActivatedDate/ClosedDate fields come from the Agile/Scrum/CMMI processes. Inherited processes keep
  them; heavily customised ones may need the WIQL or field names adjusting.
- **time-in-state** reads history changed in the last `--days` (default 180). For items created
  before that, the entry time of the first state seen is unknown, so that one stay is left out.
- **agent-wait-times** uses the pool job-request list — the data behind a pool's *Jobs* tab. It is
  not in the published REST reference, so treat it as best effort; it returns the newest
  `--requests` jobs per pool (default 5000).
- **test-health** "flaky" is a heuristic: a test that failed in some runs but not all. A test that
  broke mid-window and was then fixed looks the same.
- **pr-metrics** hours are wall-clock (nights and weekends included). First response = the first
  text comment or vote by someone other than the author.
- **deployment-frequency** only sees YAML deployment jobs that target an Environment. Classic
  release pipelines live on `vsrm.dev.azure.com` and are not covered.
- WIQL returns at most 20,000 items; narrow with `--area`/`--types`/`--days` if you hit that.
- Each script works on one project. For several, loop:
  `foreach ($p in "A","B") { dotnet run scripts/repos/branch-policy-audit.cs -- --project $p --out "reports/$p" }`.

## Ideas for more scripts

Things that are useful to a platform team and reachable with the same PAT approach:

- **Lead time for changes** (the fourth DORA metric): for each production deployment, read the
  build's changes (`_apis/build/builds/{id}/changes`) and measure commit → production.
- **Required-template adoption**: which YAML pipelines `extends:` the platform's approved template,
  by reading each pipeline's YAML through the Git items API.
- **Deprecated task usage**: scan run timelines for task names and major versions (e.g. tasks on
  retired Node runners, `AzureCLI@1`) to plan an upgrade campaign.
- **Licence clean-up**: users with a Basic licence who have not signed in for 90 days
  (`vsaex.dev.azure.com/{org}/_apis/userentitlements`) — usually an easy cost saving.
- **Audit log digest**: permission changes, PAT/policy changes and pipeline permission grants from
  `auditservice.dev.azure.com/{org}/_apis/audit/auditlog` (needs "Read Audit Log").
- **Pipeline resource permissions**: service connections, agent pools and environments open to
  *all pipelines* (`_apis/pipelines/pipelinePermissions/...`).
- **Sprint predictability**: committed vs completed per iteration per team
  (`work/teamsettings/iterations` + WIQL on iteration path).
- **Classic releases**: deployment history from `vsrm.dev.azure.com` for teams not yet on YAML.
- **Artifacts feeds**: package counts, stale package versions and upstream sources per feed.
- **Parallel-job usage**: Microsoft-hosted and self-hosted concurrency from
  `_apis/distributedtask/resourceusage`, to decide whether to buy more parallel jobs.
