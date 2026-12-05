#!/usr/bin/env python3
"""
A fake Azure DevOps REST API with generated data, so every script can be run end to end
without a real organisation:

    python3 tests/fake_ado.py 8765 &
    ADO_ORG_URL=http://localhost:8765/fabrikam ADO_PROJECT=Platform ADO_PAT=fake \
        dotnet run scripts/pipelines/pipeline-pass-rates.cs

It mimics the parts of the real API the scripts rely on: Basic auth with a PAT,
api-version, x-ms-continuationtoken paging, $top/$skip paging, the reporting API's
continuationToken/isLastBatch, one preview-only endpoint, and one throttled (429) request.
Response shapes follow the Azure DevOps REST reference (api-version 7.1).
"""
import base64
import json
import random
import sys
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs

random.seed(42)
NOW = datetime.now(timezone.utc)


def iso(dt):
    return dt.strftime("%Y-%m-%dT%H:%M:%S.%fZ")


def ago(days=0, hours=0, minutes=0):
    return NOW - timedelta(days=days, hours=hours, minutes=minutes)


# ---------------------------------------------------------------- pipelines
DEFINITIONS = [
    {"id": 1, "name": "orders-api-ci", "path": "\\Orders", "yaml": True},
    {"id": 2, "name": "orders-api-cd", "path": "\\Orders", "yaml": True},
    {"id": 3, "name": "payments-ci", "path": "\\Payments", "yaml": True},
    {"id": 4, "name": "legacy-portal", "path": "\\Legacy", "yaml": False},
    {"id": 5, "name": "infra-bicep", "path": "\\Platform", "yaml": True},
    {"id": 6, "name": "old-nightly", "path": "\\Legacy", "yaml": False, "disabled": True},
]
FAIL_RATE = {1: 0.1, 2: 0.05, 3: 0.35, 4: 0.2, 5: 0.15, 6: 0}

BUILDS = []
_id = 1000
for day in range(60):
    for d in DEFINITIONS[:5]:
        for _ in range(random.randint(0, 3)):
            _id += 1
            queued = ago(days=day, hours=random.randint(0, 23), minutes=random.randint(0, 59))
            start = queued + timedelta(minutes=random.randint(0, 8))
            finish = start + timedelta(minutes=random.randint(4, 40))
            roll = random.random()
            result = "failed" if roll < FAIL_RATE[d["id"]] else ("canceled" if roll > 0.97 else ("partiallySucceeded" if roll > 0.94 else "succeeded"))
            BUILDS.append({
                "id": _id, "buildNumber": f"2026.{_id}", "status": "completed", "result": result,
                "queueTime": iso(queued), "startTime": iso(start), "finishTime": iso(finish),
                "reason": random.choice(["individualCI", "pullRequest", "schedule", "manual"]),
                "sourceBranch": random.choice(["refs/heads/main", "refs/heads/main", "refs/pull/12/merge"]),
                "definition": {"id": d["id"], "name": d["name"], "path": d["path"]},
                "_links": {"web": {"href": f"https://dev.azure.com/fabrikam/Platform/_build/results?buildId={_id}"}},
            })
BUILDS.sort(key=lambda b: b["finishTime"], reverse=True)

ERRORS = [
    "##[error]Response status code does not indicate success: 401 (Unauthorized) from https://pkgs.dev.azure.com/fabrikam/_packaging/feed/nuget/v3/index.json",
    "##[error]No space left on device : '/home/vsts/work/_temp/a1b2c3d4e5f6.tmp'",
    "##[error]Bash exited with code '1'.",
    "##[error]The job running on agent agent-07 ran longer than the maximum time of 60 minutes.",
]


def timeline(build_id):
    rnd = random.Random(build_id)
    err = rnd.choice(ERRORS)
    task = {"Response": "NuGetAuthenticate", "No space": "DotNetCoreCLI build", "Bash": "Run tests", "The job": "DotNetCoreCLI test"}
    task_name = next(v for k, v in task.items() if err.find(k) >= 0)
    return {"records": [
        {"id": "s1", "parentId": None, "type": "Stage", "name": "Build", "result": "failed"},
        {"id": "p1", "parentId": "s1", "type": "Phase", "name": "Build", "result": "failed"},
        {"id": "j1", "parentId": "p1", "type": "Job", "name": "Build job", "result": "failed"},
        {"id": "t1", "parentId": "j1", "type": "Task", "name": "Checkout", "result": "succeeded"},
        {"id": "t2", "parentId": "j1", "type": "Task", "name": task_name, "result": "failed",
         "issues": [{"type": "error", "message": err.replace("a1b2c3d4e5f6", f"{build_id:x}abcdef1234")}]},
    ]}


# ---------------------------------------------------------------- agents
POOLS = [
    {"id": 1, "name": "Default", "isHosted": False, "autoProvision": True},
    {"id": 9, "name": "Azure Pipelines", "isHosted": True, "autoProvision": True},
    {"id": 12, "name": "linux-vmss", "isHosted": False, "autoProvision": False},
]
AGENTS = {
    1: [
        {"id": 1, "name": "agent-01", "status": "online", "enabled": True, "version": "4.252.0", "osDescription": "Linux 5.15 Ubuntu 22.04",
         "createdOn": iso(ago(300)), "lastCompletedRequest": {"finishTime": iso(ago(0, 2))}, "assignedRequest": {"requestId": 1}},
        {"id": 2, "name": "agent-02", "status": "offline", "enabled": True, "version": "3.236.1", "osDescription": "Windows Server 2019",
         "createdOn": iso(ago(900)), "lastCompletedRequest": {"finishTime": iso(ago(45))}},
        {"id": 3, "name": "agent-03", "status": "online", "enabled": False, "version": "4.252.0", "osDescription": "Linux 5.15 Ubuntu 22.04",
         "createdOn": iso(ago(100))},
    ],
    12: [
        {"id": 10 + i, "name": f"vmss-{i:03}", "status": "online", "enabled": True, "version": "4.260.0",
         "osDescription": "Linux 6.8 Ubuntu 24.04", "createdOn": iso(ago(2)),
         "lastCompletedRequest": {"finishTime": iso(ago(0, i))}} for i in range(4)
    ],
}


def job_requests(pool_id):
    rnd = random.Random(pool_id)
    out = []
    for i in range(400):
        queued = ago(days=rnd.uniform(0, 10))
        peak = 8 <= queued.hour <= 11
        wait = rnd.uniform(0, 25 if peak and pool_id == 12 else 2)
        assigned = queued + timedelta(minutes=wait)
        finish = assigned + timedelta(minutes=rnd.uniform(3, 30))
        out.append({"requestId": i, "queueTime": iso(queued), "assignTime": iso(assigned), "receiveTime": iso(assigned),
                    "finishTime": iso(finish), "result": "succeeded",
                    "definition": {"name": rnd.choice(["orders-api-ci", "payments-ci", "infra-bicep"])}})
    out.sort(key=lambda r: r["queueTime"], reverse=True)
    return out


# ---------------------------------------------------------------- environments
ENVIRONMENTS = [{"id": 1, "name": "dev"}, {"id": 2, "name": "prod"}]


def deployment_records(env_id):
    rnd = random.Random(env_id)
    out = []
    for i in range(120 if env_id == 1 else 40):
        start = ago(days=i * (1 if env_id == 1 else 3), hours=rnd.randint(0, 5))
        out.append({"id": i, "environmentId": env_id, "stageName": "Deploy",
                    "definition": {"id": 2, "name": rnd.choice(["orders-api-cd", "payments-cd"])},
                    "result": "failed" if rnd.random() < 0.15 else "succeeded",
                    "queueTime": iso(start), "startTime": iso(start), "finishTime": iso(start + timedelta(minutes=rnd.randint(3, 20)))})
    return out


# ---------------------------------------------------------------- tests
TEST_RUNS = []
for i in range(80):
    total = 200
    failed = random.choice([0, 0, 0, 1, 2, 5])
    TEST_RUNS.append({"id": 5000 + i, "name": random.choice(["orders-api-ci", "payments-ci"]), "state": "Completed",
                      "isAutomated": True, "completedDate": iso(ago(days=random.uniform(0, 13))),
                      "totalTests": total, "passedTests": total - failed, "unanalyzedTests": failed, "notApplicableTests": 0})


def test_results(run_id):
    run = next(r for r in TEST_RUNS if r["id"] == run_id)
    names = ["Orders.Tests.CreateOrder_Succeeds", "Orders.Tests.Cancel_Refunds", "Payments.Tests.Retry_On_Timeout"]
    return [{"automatedTestName": names[(run_id + k) % 3], "outcome": "Failed", "errorMessage": "Assert.Equal() Failure\nExpected 1"}
            for k in range(run["unanalyzedTests"])]


# ---------------------------------------------------------------- work items
STATES = {
    "Product Backlog Item": ["New", "Approved", "Committed", "Done"],
    "Bug": ["New", "Approved", "Committed", "Done"],
}
WORK_ITEMS = {}
REVISIONS = []
for wid in range(1, 151):
    wtype = "Bug" if wid % 3 == 0 else "Product Backlog Item"
    created = ago(days=random.uniform(1, 200))
    t = created
    rev = 1
    states = STATES[wtype]
    reached = random.randint(0, 3)
    path = states[: reached + 1]
    if reached >= 2 and random.random() < 0.15:
        path = path[:3] + ["Approved", "Committed"] + path[3:]  # bounce back
    activated = closed = None
    for i, state in enumerate(path):
        if i > 0:
            t = t + timedelta(days=random.uniform(0.2, 15))
            if t > NOW:
                t = NOW - timedelta(minutes=5)
        if state == "Committed" and activated is None:
            activated = t
        if state == "Done":
            closed = t
        REVISIONS.append({"id": wid, "rev": rev, "fields": {
            "System.WorkItemType": wtype, "System.State": state, "System.Title": f"{wtype} {wid}",
            "System.AreaPath": "Platform\\Team A" if wid % 2 else "Platform\\Team B", "System.ChangedDate": iso(t)}})
        rev += 1
    WORK_ITEMS[wid] = {"id": wid, "fields": {
        "System.Id": wid, "System.WorkItemType": wtype, "System.Title": f"{wtype} {wid}", "System.State": path[-1],
        "System.AreaPath": "Platform\\Team A" if wid % 2 else "Platform\\Team B",
        "System.AssignedTo": {"displayName": random.choice(["Ana", "Ben", "Chen"])},
        "System.CreatedDate": iso(created), "Microsoft.VSTS.Common.StateChangeDate": iso(t),
        **({"Microsoft.VSTS.Common.ActivatedDate": iso(activated)} if activated else {}),
        **({"Microsoft.VSTS.Common.ClosedDate": iso(closed)} if closed else {}),
        "Microsoft.VSTS.Scheduling.Effort": random.choice([1, 2, 3, 5, 8]),
        "Microsoft.VSTS.Common.Severity": random.choice(["1 - Critical", "2 - High", "3 - Medium", "4 - Low"]),
        "Microsoft.VSTS.Common.Priority": random.choice([1, 2, 3]),
        "System.Reason": "Reactivated" if wid % 17 == 0 else "Moved to state",
    }}
REVISIONS.sort(key=lambda r: r["fields"]["System.ChangedDate"])

# ---------------------------------------------------------------- repos
REPOS = [
    {"id": "r1", "name": "orders-api", "defaultBranch": "refs/heads/main", "size": 52_000_000, "isDisabled": False,
     "webUrl": "https://dev.azure.com/fabrikam/Platform/_git/orders-api"},
    {"id": "r2", "name": "payments", "defaultBranch": "refs/heads/main", "size": 12_000_000, "isDisabled": False,
     "webUrl": "https://dev.azure.com/fabrikam/Platform/_git/payments"},
    {"id": "r3", "name": "legacy-portal", "defaultBranch": "refs/heads/master", "size": 400_000_000, "isDisabled": False,
     "webUrl": "https://dev.azure.com/fabrikam/Platform/_git/legacy-portal"},
    {"id": "r4", "name": "empty-repo", "isDisabled": False},
]
POLICIES = [
    {"id": 1, "isEnabled": True, "isBlocking": True, "type": {"displayName": "Minimum number of reviewers"},
     "settings": {"minimumApproverCount": 2, "scope": [{"repositoryId": None, "refName": "refs/heads/main", "matchKind": "Exact"}]}},
    {"id": 2, "isEnabled": True, "isBlocking": True, "type": {"displayName": "Build"},
     "settings": {"buildDefinitionId": 1, "scope": [{"repositoryId": "r1", "refName": "refs/heads/main", "matchKind": "Exact"}]}},
    {"id": 3, "isEnabled": True, "isBlocking": False, "type": {"displayName": "Comment requirements"},
     "settings": {"scope": [{"repositoryId": "r2", "refName": "refs/heads/", "matchKind": "Prefix"}]}},
    {"id": 4, "isEnabled": False, "isBlocking": True, "type": {"displayName": "Build"},
     "settings": {"scope": [{"repositoryId": "r2", "refName": "refs/heads/main", "matchKind": "Exact"}]}},
]
PRS = []
for i in range(1, 61):
    repo = random.choice(REPOS[:3])
    created = ago(days=random.uniform(0, 40))
    status = random.choice(["completed"] * 6 + ["abandoned", "active"])
    closed = created + timedelta(hours=random.uniform(1, 96)) if status != "active" else None
    if closed and closed > NOW:
        closed = NOW
    author = random.choice([("u1", "Ana"), ("u2", "Ben"), ("u3", "Chen")])
    PRS.append({"pullRequestId": i, "repository": {"id": repo["id"], "name": repo["name"]}, "title": f"Change {i}",
                "status": status, "isDraft": i % 11 == 0, "createdBy": {"id": author[0], "displayName": author[1]},
                "creationDate": iso(created), **({"closedDate": iso(closed)} if closed else {}),
                "targetRefName": repo["defaultBranch"],
                "reviewers": [{"displayName": n, "vote": random.choice([0, 10]), "isContainer": False}
                              for n in random.sample(["Ana", "Ben", "Chen", "Dee"], 2)]})


def threads(pr_id):
    pr = next(p for p in PRS if p["pullRequestId"] == pr_id)
    created = datetime.fromisoformat(pr["creationDate"].replace("Z", "+00:00"))
    return [
        {"comments": [{"author": {"id": "system"}, "commentType": "system", "publishedDate": iso(created)}],
         "properties": {"CodeReviewThreadType": {"$type": "System.String", "$value": "RefUpdate"}}},
        {"comments": [{"author": {"id": "u9", "displayName": "Dee"}, "commentType": "text",
                       "publishedDate": iso(created + timedelta(hours=pr_id % 7 + 1))}]},
    ]


def branch_stats(repo_id):
    rnd = random.Random(repo_id)
    return [{"name": "main", "isBaseVersion": True, "aheadCount": 0, "behindCount": 0,
             "commit": {"committer": {"date": iso(ago(1))}, "author": {"name": "Ana"}}}] + [
        {"name": f"feature/{repo_id}-{i}", "isBaseVersion": False, "aheadCount": rnd.choice([0, 0, 3]),
         "behindCount": rnd.randint(0, 300),
         "commit": {"committer": {"date": iso(ago(rnd.randint(1, 500)))}, "author": {"name": rnd.choice(["Ana", "Ben"])}}}
        for i in range(8)]


# ---------------------------------------------------------------- governance
ENDPOINTS = [
    {"id": "e1", "name": "azure-prod", "type": "azurerm", "authorization": {"scheme": "ServicePrincipal"}, "isReady": True,
     "isShared": False, "createdBy": {"displayName": "Ana"}, "serviceEndpointProjectReferences": [{"name": "Platform"}]},
    {"id": "e2", "name": "azure-dev", "type": "azurerm", "authorization": {"scheme": "WorkloadIdentityFederation"}, "isReady": True,
     "createdBy": {"displayName": "Ben"}, "serviceEndpointProjectReferences": [{"name": "Platform"}, {"name": "Orders"}]},
    {"id": "e3", "name": "dockerhub", "type": "dockerregistry", "authorization": {"scheme": "UsernamePassword"}, "isReady": False,
     "createdBy": {"displayName": "Chen"}, "serviceEndpointProjectReferences": [{"name": "Platform"}]},
]
HISTORY = {"e1": [{"data": {"finishTime": iso(ago(2)), "definition": {"name": "orders-api-cd"}, "result": "succeeded"}}],
           "e2": [{"data": {"finishTime": iso(ago(200)), "definition": {"name": "infra-bicep"}, "result": "succeeded"}}],
           "e3": []}
VARIABLE_GROUPS = [
    {"id": 1, "name": "orders-secrets", "type": "Vsts", "modifiedOn": iso(ago(500)), "modifiedBy": {"displayName": "Ana"},
     "variables": {"DbPassword": {"isSecret": True}, "ApiKey": {"isSecret": True}, "Region": {"value": "uksouth"}}},
    {"id": 2, "name": "kv-linked", "type": "AzureKeyVault", "modifiedOn": iso(ago(30)), "modifiedBy": {"displayName": "Ben"},
     "variables": {"DbPassword": {"isSecret": True}}},
    {"id": 3, "name": "settings", "type": "Vsts", "modifiedOn": iso(ago(10)), "modifiedBy": {"displayName": "Chen"},
     "variables": {"LogLevel": {"value": "Info"}}},
]

THROTTLED_ONCE = set()


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send_json(self, body, status=200, headers=None):
        data = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        for k, v in (headers or {}).items():
            self.send_header(k, v)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def paged(self, items, q, size=50):
        """x-ms-continuationtoken paging, as builds/definitions/policies/test runs use."""
        start = int(q.get("continuationToken", ["0"])[0])
        page = items[start:start + size]
        headers = {"x-ms-continuationtoken": str(start + size)} if start + size < len(items) else {}
        self.send_json({"count": len(page), "value": page}, headers=headers)

    def do_POST(self):
        self.do_GET()

    def do_GET(self):
        auth = self.headers.get("Authorization", "")
        if not auth.startswith("Basic ") or base64.b64decode(auth[6:]).decode() != ":fake":
            self.send_response(203)
            self.send_header("Content-Type", "text/html")
            self.end_headers()
            self.wfile.write(b"<html>Sign in</html>")
            return

        url = urlparse(self.path)
        q = parse_qs(url.query)
        if "api-version" not in q:
            return self.send_json({"message": "No api-version was supplied"}, 400)
        body = {}
        if self.command == "POST":
            body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))) or b"{}")
        p = url.path

        # One throttled request, to exercise the retry path.
        if p.endswith("/_apis/git/repositories") and "repos" not in THROTTLED_ONCE:
            THROTTLED_ONCE.add("repos")
            return self.send_json({"message": "throttled"}, 429, {"Retry-After": "1"})

        if p.endswith("/_apis/connectionData"):
            return self.send_json({"authenticatedUser": {"providerDisplayName": "Fake User"}})
        if p.endswith("/_apis/projects"):
            return self.send_json({"value": [{"name": "Platform", "visibility": "private", "lastUpdateTime": iso(ago(1))}]})

        if p.endswith("/_apis/build/builds"):
            since = q.get("minTime", [iso(ago(9999))])[0]
            items = [b for b in BUILDS if b["finishTime"] >= since.replace("+00:00", "Z")]
            return self.paged(items, q, 100)
        if "/_apis/build/builds/" in p and p.endswith("/timeline"):
            return self.send_json(timeline(int(p.split("/")[-2])))
        if p.endswith("/_apis/build/definitions"):
            defs = [d for d in DEFINITIONS if q.get("processType", [None])[0] != "2" or d["yaml"]]
            latest = {d["id"]: next((b for b in BUILDS if b["definition"]["id"] == d["id"]), None) for d in defs}
            return self.paged([{"id": d["id"], "name": d["name"], "path": d["path"],
                                "queueStatus": "disabled" if d.get("disabled") else "enabled", "createdDate": iso(ago(400)),
                                "authoredBy": {"displayName": "Ana"},
                                **({"latestBuild": latest[d["id"]]} if latest[d["id"]] else {})} for d in defs], q, 4)

        if p.endswith("/_apis/distributedtask/pools"):
            return self.send_json({"value": POOLS})
        if "/_apis/distributedtask/pools/" in p and p.endswith("/agents"):
            return self.send_json({"value": AGENTS.get(int(p.split("/")[-2]), [])})
        if "/_apis/distributedtask/pools/" in p and p.endswith("/jobrequests"):
            return self.send_json({"value": job_requests(int(p.split("/")[-2]))})

        if p.endswith("/_apis/distributedtask/environments"):
            # Preview-only on this fake server, to exercise the automatic "-preview" retry.
            if "preview" not in q["api-version"][0]:
                return self.send_json({"message": "The requested version \"7.1\" of the resource is under preview. "
                                                  "The -preview flag must be supplied in the api-version for such requests."}, 400)
            return self.paged(ENVIRONMENTS, q)
        if p.endswith("/environmentdeploymentrecords"):
            return self.paged(deployment_records(int(p.split("/")[-2])), q)

        if p.endswith("/_apis/test/runs"):
            lo, hi = q["minLastUpdatedDate"][0], q["maxLastUpdatedDate"][0]
            lo_dt, hi_dt = datetime.fromisoformat(lo), datetime.fromisoformat(hi)
            if hi_dt - lo_dt > timedelta(days=7, minutes=1):
                return self.send_json({"message": "date range must be 7 days or less"}, 400)
            runs = [r for r in TEST_RUNS if lo_dt <= datetime.fromisoformat(r["completedDate"].replace("Z", "+00:00")) <= hi_dt]
            return self.paged(runs, q)
        if "/_apis/test/Runs/" in p and p.endswith("/results"):
            return self.send_json({"value": test_results(int(p.split("/")[-2]))})

        if p.endswith("/_apis/wit/reporting/workitemrevisions"):
            start = int(q.get("continuationToken", ["0"])[0])
            since = q["startDateTime"][0]
            types = q.get("types", [""])[0].split(",") if "types" in q else None
            items = [r for r in REVISIONS if r["fields"]["System.ChangedDate"] >= since.replace("+00:00", "Z")
                     and (types is None or r["fields"]["System.WorkItemType"] in types)]
            page = items[start:start + 100]
            last = start + 100 >= len(items)
            return self.send_json({"values": page, "continuationToken": str(start + 100), "isLastBatch": last})
        if p.endswith("/_apis/wit/wiql"):
            query = body.get("query", "")
            ids = list(WORK_ITEMS)
            if "'Bug'" in query and "'Product Backlog Item'" not in query:
                ids = [i for i in ids if WORK_ITEMS[i]["fields"]["System.WorkItemType"] == "Bug"]
            if "ClosedDate] >=" in query and "OR" not in query:
                ids = [i for i in ids if "Microsoft.VSTS.Common.ClosedDate" in WORK_ITEMS[i]["fields"]]
            if "NOT IN" in query and "OR" not in query:
                ids = [i for i in ids if WORK_ITEMS[i]["fields"]["System.State"] != "Done"]
            return self.send_json({"workItems": [{"id": i} for i in ids]})
        if p.endswith("/_apis/wit/workitemsbatch"):
            if len(body["ids"]) > 200:
                return self.send_json({"message": "too many ids"}, 400)
            return self.send_json({"value": [WORK_ITEMS[i] for i in body["ids"]]})

        if p.endswith("/_apis/git/pullrequests"):
            top, skip = int(q["$top"][0]), int(q["$skip"][0])
            items = PRS
            if q.get("searchCriteria.status", ["all"])[0] == "active":
                items = [x for x in PRS if x["status"] == "active"]
            elif "searchCriteria.minTime" in q:
                items = [x for x in PRS if x["creationDate"] >= q["searchCriteria.minTime"][0].replace("+00:00", "Z")]
            return self.send_json({"value": items[skip:skip + top]})
        if "/pullRequests/" in p and p.endswith("/threads"):
            return self.send_json({"value": threads(int(p.split("/")[-2]))})
        if p.endswith("/_apis/git/repositories"):
            return self.send_json({"value": REPOS})
        if p.endswith("/stats/branches"):
            return self.send_json({"value": branch_stats(p.split("/")[-3])})
        if p.endswith("/_apis/policy/configurations"):
            return self.paged(POLICIES, q, 2)

        if p.endswith("/_apis/serviceendpoint/endpoints"):
            return self.send_json({"value": ENDPOINTS})
        if p.endswith("/executionhistory"):
            return self.send_json({"value": HISTORY[p.split("/")[-2]]})
        if p.endswith("/_apis/distributedtask/variablegroups"):
            return self.send_json({"value": VARIABLE_GROUPS})

        self.send_json({"message": f"fake server has no route for {p}"}, 404)


if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 8765
    ThreadingHTTPServer(("127.0.0.1", port), Handler).serve_forever()
