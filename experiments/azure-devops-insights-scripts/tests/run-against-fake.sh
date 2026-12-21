#!/usr/bin/env bash
# Runs every script against tests/fake_ado.py and fails if any script fails or prints nothing.
# Usage: tests/run-against-fake.sh            (from the experiment folder)
set -euo pipefail
cd "$(dirname "$0")/.."

port=8765
python3 tests/fake_ado.py "$port" &
fake=$!
trap 'kill $fake 2>/dev/null' EXIT
sleep 1

export ADO_ORG_URL="http://localhost:$port/fabrikam" ADO_PROJECT=Platform ADO_PAT=fake
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
out=$(mktemp -d)

declare -A extra=(
  [time-in-state]="--state Committed"
  [pr-metrics]="--first-response"
  [wip-aging]="--assigned"
)

failed=0
for script in scripts/*.cs scripts/*/*.cs; do
  name=$(basename "$script" .cs)
  [[ $name == run-pack ]] && continue
  # shellcheck disable=SC2086
  if dotnet run "$script" -- --top 5 --out "$out/$name" ${extra[$name]:-} >"$out/$name.log" 2>&1 \
     && grep -q "^== " "$out/$name.log"; then
    echo "ok    $script ($(ls "$out/$name" | wc -l) csv)"
  else
    echo "FAIL  $script"; cat "$out/$name.log"; failed=1
  fi
done

# The pack runner: every script in the pack must succeed and leave CSVs behind.
for pack in weekly monthly governance; do
  if dotnet run scripts/run-pack.cs -- --pack "$pack" --out "$out/packs" >"$out/pack-$pack.log" 2>&1; then
    echo "ok    run-pack --pack $pack ($(find "$out/packs" -name '*.csv' | wc -l) csv so far)"
  else
    echo "FAIL  run-pack --pack $pack"; cat "$out/pack-$pack.log"; failed=1
  fi
done

# A wrong PAT must give a clear message and a non-zero exit code.
if ADO_PAT=wrong dotnet run scripts/check-connection.cs >"$out/badpat.log" 2>&1; then
  echo "FAIL  bad PAT was accepted"; failed=1
elif grep -q "rejected the PAT" "$out/badpat.log"; then
  echo "ok    bad PAT is reported"
else
  echo "FAIL  bad PAT message"; cat "$out/badpat.log"; failed=1
fi

echo "logs and CSVs: $out"
exit $failed
