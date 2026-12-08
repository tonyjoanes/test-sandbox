# Composable Azure DevOps Pipelines — Standardised, Yet Extensible

How a platform team can move from a monolithic "black-box" master template to an **internal
open-source** model: application teams **own** their root `azure-pipelines.yml` and **compose**
it from small, centrally governed templates, with clear extension points between them.

> Like the rest of this sandbox, this folder stands in for a repository. Nothing here has run in
> a real Azure DevOps project yet. See [Running it for real](#running-it-for-real).

---

## The idea in one picture

```mermaid
flowchart LR
    subgraph team["App team repo (team-owned)"]
        root["azure-pipelines.yml"]
        src["src/SampleApi"]
        infra["infra/*.bicep"]
    end

    subgraph platform["platform-templates (platform-owned, versioned)"]
        build["stages/build-dotnet.yml"]
        loop["stages/deploy-environment-loop.yml"]
        bicep["steps/bicep-deploy.yml"]
    end

    root -- "template: + parameters" --> build
    root -- "template: + environments[]" --> loop
    loop -- "template:" --> bicep
```

| | Monolithic master template | Composable templates (this repo) |
|---|---|---|
| Who owns the root pipeline | Platform (via `extends`) | **App team** |
| What the team can see | A parameter list | Every stage it runs |
| Customising | Raise a ticket, wait | Parameters → hooks → replace one stage |
| Platform changes reach teams | Immediately, all at once | When the team bumps a pinned tag |
| Contribution model | Closed | PRs to `platform-templates` |

## Layout

```
azure-pipelines.yml                       Team's root pipeline: composes the templates below
platform-templates/                       Simulates the central platform repository
  stages/build-dotnet.yml                 Build stage + Test stage (parallel), with hooks
  stages/deploy-environment-loop.yml      One deploy stage per environment via ${{ each }}
  steps/bicep-deploy.yml                  What-if (optional) + az deployment group create
infra/
  main.bicep                              Orchestration only: naming, tags, module wiring
  modules/app-service.bicep               Linux plan + web app, secure defaults
  modules/apim-api.bicep                  Registers the API on an existing, shared APIM
  parameters/dev.bicepparam               Dev: B1, no APIM
  parameters/prod.bicepparam              Prod: P1v3 ×2, published through APIM
src/SampleApi/
  SampleApi.slnx
  SampleApi.Api/                          Minimal API: /health, /forecasts
  SampleApi.Tests/                        xUnit v3: Unit + in-process Api tests (by Trait)
```

The stages the root pipeline produces:

```mermaid
flowchart LR
    B[Build] --> D[Deploy_dev] --> P[Deploy_prod]
    T["Test (team-owned, Linux + Windows)"] --> D
```

---

## The three levels of autonomy

All three are live in [`azure-pipelines.yml`](azure-pipelines.yml), each marked with its LEVEL tag.

### Level 1: Standard usage, by passing parameters

```yaml
- template: platform-templates/stages/deploy-environment-loop.yml
  parameters:
    workloadName: sampleapi
    environments:
    - name: dev
      serviceConnection: sc-sampleapi-dev
      resourceGroup: rg-sampleapi-dev
      bicepParamFile: parameters/dev.bicepparam
      dependsOn: [Build, Test]
```

Most teams stop here. Adding a `test` environment means adding one more list item. Nobody copies
a stage.

### Level 2: Hook and step injection with `stepList`

The templates publish named extension points: `preBuildSteps`, `postBuildSteps`,
`customTestStepList`, `preDeploySteps` and `postDeploySteps`. The team adds steps without editing
or forking a template:

```yaml
postDeploySteps:
- pwsh: Invoke-WebRequest "https://$(bicep.appServiceHostName)/health" ...
  displayName: 'Team hook: smoke test /health'
```

The injected steps run **inside** the governed job, so checkout, SDK set-up, artefact publishing
and service connection selection stay the platform's. `customTestStepList` goes one step further:
it *replaces* the default test steps while keeping the stage around them.

### Level 3: Replace a whole stage with `stageList`

When a hook isn't enough, the team swaps out **one** stage. Here the platform's single-agent Test
stage becomes a Linux and Windows matrix written inline by the team, while Build and every deploy
stage stay exactly as the platform ships them:

```yaml
testStageOverride:
- stage: Test            # the contract: keep the name, deploy stages depend on it
  dependsOn: []
  jobs:
  - job: Test
    strategy:
      matrix:
        linux:   { vmImage: ubuntu-latest }
        windows: { vmImage: windows-latest }
    ...
```

A Level 3 override is also a useful signal. If several teams replace the same stage in the same
way, that pattern belongs in the platform template, and a PR should move it there (see
[Contributing back](#contributing-back)).

---

## How the ADO YAML mechanics work

Everything below happens at **compile time**. Azure DevOps expands every `template:` and every
`${{ }}` expression into one flat pipeline *before* any agent starts. That expansion is why typed
parameters can safely carry whole steps and stages.

| Parameter type | Holds | Inserted with |
|---|---|---|
| `string`, `boolean`, `number` | Scalars. `values:` restricts the choices | `${{ parameters.x }}` |
| `object` | Any YAML: lists and maps, such as the `environments` array | `${{ each env in parameters.environments }}` |
| `stepList` | A list of steps, validated as steps | `- ${{ each step in parameters.hook }}:` / `- ${{ step }}` |
| `stageList` | A list of stages, validated as stages | `- ${{ each stage in parameters.override }}:` / `- ${{ stage }}` |

**Hook insertion** (from `build-dotnet.yml`). An empty default makes the hook vanish when it isn't used:

```yaml
- name: postBuildSteps
  type: stepList
  default: []
...
- ${{ each step in parameters.postBuildSteps }}:
  - ${{ step }}
```

**Override with a fallback.** `length()` and `${{ else }}` pick the team's version or the default:

```yaml
- ${{ if eq(length(parameters.testStageOverride), 0) }}:
  - stage: Test
    ...                                  # platform default
- ${{ else }}:
  - ${{ each stage in parameters.testStageOverride }}:
    - ${{ stage }}                        # team's stage(s)
```

**Object loops** (from `deploy-environment-loop.yml`). Each list item becomes a stage. Optional
properties are handled with `${{ if }}` and `coalesce()`, so the data stays small:

```yaml
- ${{ each env in parameters.environments }}:
  - stage: Deploy_${{ env.name }}
    ${{ if env.dependsOn }}:
      dependsOn: ${{ env.dependsOn }}
    condition: ${{ coalesce(env.condition, 'succeeded()') }}
```

Because `env.serviceConnection` is known at compile time, ADO can authorise and enforce checks on
each service connection. A runtime variable couldn't do that.

**Bicep outputs flow back into YAML.** `bicep-deploy.yml` turns every `output` in `main.bicep`
into `$(bicep.<name>)`, so the app deployment and the team's smoke-test hook use
`$(bicep.appServiceName)` and `$(bicep.appServiceHostName)` instead of hard-coded names.

---

## Where governance actually lives

Composability doesn't mean anything goes. The hard controls sit where YAML can't route around them:

- **ADO Environments** (`sampleapi-dev`, `sampleapi-prod`): approvals, business hours and branch
  control. The deploy loop always runs a `deployment` job against one.
- **Service connection checks**: who may use `sc-sampleapi-prod`, from which branches and
  pipelines.
- **Bicep modules**: HTTPS only, TLS 1.2, FTP and basic publishing credentials off, and managed
  identity are fixed inside `app-service.bicep`. Parameters can resize the service but can't
  turn those settings off.
- **Template defaults**: `Validate Bicep` and artefact publishing run whatever hooks a team adds.

The trade-off: **Required template** checks only recognise pipelines that `extends` a template.
If an organisation needs that guarantee on production service connections, it can add a thin
`extends` wrapper that takes the same parameters and emits these same stages. Teams keep the
composable model, and the check still passes.

---

## Contributing back

`platform-templates` is run like an internal open-source project:

1. **Versioned.** Teams pin `ref: refs/tags/vX.Y.Z` (see the commented `resources:` block in
   `azure-pipelines.yml`). Adding an optional parameter is a minor version. Renaming or
   removing one, or changing a stage name or artefact contract, is a major version.
2. **Open to PRs.** Any team can propose a new hook, parameter or default. CODEOWNERS routes
   review to the platform team. A useful prompt is: "two teams wrote the same Level 3 override,
   so it should become a parameter".
3. **Validated before merge.** A harness pipeline that exercises the templates through the
   Pipelines Preview API catches expansion errors before release. See
   [`../azure-pipeline-template-validation`](../azure-pipeline-template-validation).
4. **Documented at the source.** Each template's header lists its parameters, extension
   points and contract. That header is the API reference.

---

## Running it for real

1. Copy this folder to the root of a new Azure Repos or GitHub repository. The pipeline uses
   paths relative to the repository root.
2. Create the service connections `sc-sampleapi-dev` and `sc-sampleapi-prod`, using workload
   identity federation. Then create the resource groups `rg-sampleapi-dev` and
   `rg-sampleapi-prod`, or pass `createResourceGroup: true`.
3. For prod, point `apimName` and `apimResourceGroupName` in `prod.bicepparam` at an existing
   APIM instance. The prod service connection needs rights on that resource group.
4. Create the pipeline from `azure-pipelines.yml`. ADO creates the `sampleapi-dev` and
   `sampleapi-prod` Environments on first use. Add an approval check to prod.

Locally:

```bash
dotnet test src/SampleApi/SampleApi.slnx                        # all tests
dotnet test src/SampleApi/SampleApi.slnx --filter Category=Unit # what one matrix step runs
az bicep build --file infra/main.bicep
az bicep build-params --file infra/parameters/prod.bicepparam
```
