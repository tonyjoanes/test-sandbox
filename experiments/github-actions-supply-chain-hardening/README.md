# GitHub Actions supply chain hardening

A defensive lab that shows how to keep untrusted pull request code away from secrets and publishing rights in GitHub Actions, plus a small C# linter that catches the mistakes behind the ProjectDiscovery incident of 1 January 2027.

Nothing here reproduces the attack. The insecure examples are static YAML fixtures that are only read as text by the tests.

## What happened

On 1 January 2027 [StepSecurity reported](https://www.stepsecurity.io/blog/projectdiscovery-ci-credential-exposure-ongoing) that a pull request from an hour-old account got code to run in the CI of `projectdiscovery/nuclei-templates` and leaked a personal access token. The vulnerable workflow ran on `pull_request_target`, which runs with the base repository's secrets even for pull requests from forks.

The token was then used to push modified GitHub Actions (`projectdiscovery/actions@v1` and `projectdiscovery/nuclei-action@v3`) and templates that were automatically signed and released. Workflows that referenced those actions by a movable tag picked up the modified code, and the modified actions wrote job secrets into job logs. Some workflows that pinned an action to a commit SHA were still affected, because composite actions inside `projectdiscovery/actions` loaded other actions by tag (for example `setup/go@v1`).

ProjectDiscovery told StepSecurity the activity came from its own red team, which went beyond the intended scope. The lessons are the same either way.

## The threat model in plain words

- **Pull request code is untrusted.** Anyone can open a pull request. If that code runs in a job that can see secrets or has a write token, the author of the pull request effectively has those secrets.
- **`pull_request_target` is the dangerous trigger.** It runs the workflow from the base branch with secrets and a write token, which is fine for labelling, but checking out and building the pull request's head in it hands all of that to the pull request author.
- **Tags move.** `@v3` is a pointer the action's owner can move, and so can anyone who steals their token. A full 40-character commit SHA cannot be moved.
- **Pinning is only as deep as the pins inside.** If you pin a composite action by SHA but its `action.yml` says `uses: other/action@v1`, you still run whatever `v1` points to today.
- **Publishing rights should need a human and trusted code.** Signing keys and publish tokens belong in a separate job that only runs code already on `main`, behind an environment that needs approval.
- **Defaults are too generous.** Without a `permissions` block, every job gets the repository's default token permissions, which may include write.

## What's here

| Path | What it demonstrates |
|---|---|
| `src/Sample.Greetings`, `tests/Sample.Greetings.Tests` | A tiny .NET 10 library and its tests. It is only the thing the sample workflows build, pack and sign. |
| `workflows/contribution-ci.yml` | The untrusted lane. Runs on `pull_request`, top-level `permissions: contents: read`, no secrets, `persist-credentials: false`, builds, tests and lints. |
| `workflows/publish.yml` | The trusted lane. Runs only on push to `main` or a manual run limited to `main`. A read-only build job packs the library; a separate publish job waits on the protected `release` environment, gets only `id-token: write` and `attestations: write`, signs build provenance and does a dry-run publish with the fake secret `FAKE_PUBLISH_TOKEN`. |
| `ruleset/main-protection.json` | A repository ruleset for `main`: no deletion, no force pushes, changes only through a pull request with one approving review, and the lab's status check must pass. Not applied. |
| `tools/WorkflowLint` | An offline C# linter for the four mistakes above (rules below). |
| `tests/WorkflowLint.Tests` | xUnit v3 tests for every rule, plus tests that run the linter over the fixtures and the lab's own workflows. |
| `samples/safe`, `samples/misconfigured` | Static YAML fixtures. Safe ones must produce no findings; the misconfigured ones must trigger every rule. They are never executed. |
| `.github/workflows/github-actions-supply-chain-hardening.yml` (repo root) | The one workflow that really runs. It builds and tests this folder on pull requests that touch it, lints the lab's workflows, the safe samples and itself, and fails if the misconfigured samples ever pass. It follows every rule it enforces. |

The workflows in `workflows/` are stored outside `.github/workflows` on purpose, so GitHub never runs them in this repository. Copy them into `.github/workflows/` to use them for real.

### Pinned actions

Every action is pinned to a full commit SHA with its version as a comment. The SHAs were looked up on 1 January 2027 with `gh api repos/<owner>/<repo>/git/ref/tags/<tag>` (all five are lightweight tags pointing straight at a commit) and confirmed with `gh api repos/<owner>/<repo>/commits/<sha>`.

| Action | Version | Commit SHA |
|---|---|---|
| `actions/checkout` | v7.0.1 | `3d3c42e5aac5ba805825da76410c181273ba90b1` |
| `actions/setup-dotnet` | v6.1.0 | `0f4a354dd5547a28c70b7853dbd95d5b67886e73` |
| `actions/upload-artifact` | v7.0.2 | `cf430e030ddbb5b0abf93d22962f4752f3646cd9` |
| `actions/download-artifact` | v8.0.2 | `9000827ccba6bdab643e8b6fd33ac0654aef8333` |
| `actions/attest-build-provenance` | v4.2.2 | `4d101475d8b20a2381f78447822ac1eab6504dd8` |

`actions/attest-build-provenance` is itself a composite action. At that SHA its only nested step is `actions/attest@508db95dd578ae2727ebd6217d5ba78e4fbda05d # v4.2.1`, so it is pinned all the way down. That is the property the `UNPINNED_NESTED_ACTION` rule checks for local composite actions.

To look up a SHA yourself, remembering that an annotated tag points at a tag object first:

```bash
gh api repos/actions/checkout/git/ref/tags/v7.0.1 --jq '.object.type + " " + .object.sha'
# if the type is "tag", dereference it:
gh api repos/actions/checkout/git/tags/<tag-object-sha> --jq '.object.sha'
```

## The linter

`WorkflowLint` scans files or folders for `*.yml` and `*.yaml`. A file is checked as a workflow if it has `on` and `jobs`, or as a composite action if it is `action.yml` or `action.yaml` with `runs.using: composite`. Anything else is skipped.

| Rule | Severity | Fires when |
|---|---|---|
| `UNPINNED_ACTION` | error | A workflow step's `uses:` or a job's reusable workflow `uses:` is not a local `./` path, not a `docker://...@sha256:` digest, and not pinned to a 40-character hex SHA. Tags, branches, short SHAs and missing refs all fail. |
| `UNPINNED_NESTED_ACTION` | error | The same check applied to the steps of a composite action found in the scanned folders. |
| `BROAD_PERMISSIONS` | error | The workflow has no top-level `permissions`, uses `write-all`, or grants any `write` scope at workflow level. `read-all`, `{}` and read scopes pass. Job-level writes are allowed, because that is where they belong. |
| `PULL_REQUEST_TARGET` | warning, or error | Any `pull_request_target` trigger is a warning to review. It becomes an error if the same workflow checks out the pull request head: `actions/checkout` with a `ref` or `repository` built from `github.event.pull_request.head.*` or `github.head_ref`, or a `run` step using `gh pr checkout` or `git` with those values. |
| `INVALID_YAML` | error | The file cannot be parsed. |

Output is one line per finding, `file:line: severity RULE: message`, then a summary. The exit code is 0 when there are no errors (warnings alone pass), 1 when there is at least one error, and 2 for bad arguments.

```text
samples/misconfigured/pr-preview.yml:17: error PULL_REQUEST_TARGET: the workflow runs on 'pull_request_target' and job 'preview' step 1 checks out the pull request head. ...
samples/misconfigured/actions/bootstrap/action.yml:9: error UNPINNED_NESTED_ACTION: composite step 2 uses 'actions/cache@v4': ...
11 error(s), 0 warning(s) in 3 workflow(s) and 1 composite action(s); 0 other YAML file(s) skipped.
```

### How the code is organised

- **Vertical slices.** Each rule is one folder under `tools/WorkflowLint/Rules/` with a single static `Check` function. Adding a rule means adding a folder and one line in `Linting/Linter.cs`.
- **Functional core, IO at the edges.** `Program.cs` and `FileSystem/WorkflowFileSource.cs` are the only code that touches the disk or the console. Everything else takes values and returns values, with no logging or other side effects.
- **No nulls or exceptions for outcomes.** Missing YAML values are `Option<T>`; loading and parsing return `Result<T, TError>`. YamlDotNet's parse exceptions are caught at the parser boundary and turned into an `INVALID_YAML` finding.
- **Immutable data.** YamlDotNet's mutable nodes are copied once into immutable records (`YamlScalar`, `YamlSequence`, `YamlMapping`) with line numbers, and findings and reports are records.

## Run it locally

You need the .NET 10 SDK. From this folder:

```bash
dotnet build
dotnet test

# lint the safe samples and the lab's own workflows: exit code 0
dotnet run --project tools/WorkflowLint -- samples/safe workflows

# lint the deliberately bad samples: exit code 1 with a finding for every rule
dotnet run --project tools/WorkflowLint -- samples/misconfigured

# lint this repository's real workflows
dotnet run --project tools/WorkflowLint -- ../../.github/workflows
```

When this lab was added, the last command reported 25 `UNPINNED_ACTION` and 5 `BROAD_PERMISSIONS` errors in the repository's five older workflows, which use tags such as `actions/checkout@v4` and have no `permissions` block. They are left as they are in this change, and are a good follow-up.

## Apply the ruleset yourself

The ruleset in `ruleset/main-protection.json` is not applied by this change. To apply it to this repository:

```bash
gh api --method POST repos/tonyjoanes/test-sandbox/rulesets \
  --input experiments/github-actions-supply-chain-hardening/ruleset/main-protection.json

# check it, or remove it again
gh api repos/tonyjoanes/test-sandbox/rulesets
gh api --method DELETE repos/tonyjoanes/test-sandbox/rulesets/<ruleset-id>
```

Things to decide before you apply it:

- **Solo maintainers cannot approve their own pull requests.** With one required approval and no bypass, you would not be able to merge your own changes. Either add a second reviewer, or let repository admins bypass only through pull requests (direct pushes stay blocked):

  ```bash
  jq '.bypass_actors = [{"actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "pull_request"}]' \
    experiments/github-actions-supply-chain-hardening/ruleset/main-protection.json \
    | gh api --method POST repos/tonyjoanes/test-sandbox/rulesets --input -
  ```

  `actor_id` 5 is the built-in admin role.
- **The required check only runs when this folder changes.** The ruleset requires the `Lint, build and test` check from GitHub Actions (`integration_id` 15368). Because that workflow has a `paths` filter, pull requests that do not touch this lab would wait for it forever. For a repository-wide rule, remove the `paths` filter or add a small always-run gate job, and require that instead.
- **`require_last_push_approval`** means someone other than the last pusher must approve, and **`dismiss_stale_reviews_on_push`** throws away approvals when new commits arrive. Both stop someone sneaking a change in after review.

## Set up the `release` environment yourself

`publish.yml` relies on an environment called `release`. Nothing in this change creates it. In the repository go to **Settings**, then **Environments**, then **New environment**, and name it `release`:

1. Tick **Required reviewers** and add yourself (and ideally someone else). The publish job will wait until a reviewer approves each run.
2. Under **Deployment branches and tags**, choose **Selected branches and tags** and add `main`, so a run from any other branch cannot use the environment.
3. Optionally add an environment secret named `FAKE_PUBLISH_TOKEN` with an obviously fake value such as `not-a-real-token`. Environment secrets are only available to jobs that reference the environment and have been approved, which is the point of the design. The workflow works without it and only ever does a dry run.

## Known limitations and extensions

- **Remote composite actions are not checked.** The nested check only looks at composite actions in the folders you scan. To check a third-party composite action, the linter would have to fetch its `action.yml` at the pinned SHA (for example `gh api repos/<owner>/<repo>/contents/action.yml?ref=<sha>`) and check it recursively. That is a natural extension but needs network access and caching.
- **A SHA says nothing about whether the code is good.** Pinning stops silent changes, but you still need to review updates. Dependabot's `github-actions` ecosystem can raise pull requests that bump a SHA and its version comment together. Note that it only looks at `.github/workflows` and action files in the repository, not at samples like these.
- **Job-level permissions are not linted.** A job that asks for `contents: write` passes, by design. A stricter version could require a comment justifying each write scope, or flag `write-all` at job level.
- **The head-checkout detection is heuristic.** It catches the common forms (`actions/checkout` with a head ref or repository, `gh pr checkout`, and `git` commands using head refs). Other ways of fetching pull request code, or `workflow_run` workflows that download artifacts from untrusted runs, are not covered.
- **Other risky patterns are out of scope here,** such as script injection through `${{ github.event.pull_request.title }}` in `run` steps, self-hosted runners on public repositories, and cache poisoning. Tools such as [zizmor](https://github.com/zizmorcore/zizmor) and [actionlint](https://github.com/rhysd/actionlint) cover more ground and are worth running alongside this.
