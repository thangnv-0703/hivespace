#!/usr/bin/env bash
# Runs every test project of one .NET component, in CI and locally: bash scripts/ci-dotnet-test.sh identity
set -euo pipefail

component="$1"
case "$component" in
  gateway) dir=gateway ;;
  libs) dir=libs/dotnet ;;
  fake-idp) dir=tools/fake-idp ;;
  *) dir="services/$component" ;;
esac

mapfile -t projects < <(find "$dir" -name '*Tests.csproj' | sort)
if [ "${#projects[@]}" -eq 0 ]; then
  echo "No test project under $dir" >&2
  exit 1
fi

failed=0
for project in "${projects[@]}"; do
  echo "== $project"
  dotnet test --project "$project" -c Release || failed=1
done
exit "$failed"
