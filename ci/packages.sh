#!/usr/bin/env bash
set -euo pipefail
cd -P "$(dirname "$0")/.."
version=${1:?Supply the SDK NuGet version}
compiler=${2:?Supply the PeachPie NuGet version}
output=${3:-"$PWD/artifacts/packages"}
mkdir -p "$output"
output=$(cd "$output" && pwd)
if compgen -G "$output/*.nupkg" >/dev/null; then
    echo "Use an empty package directory to prevent publishing stale artifacts." >&2
    exit 1
fi

dotnet build wpdotnet-sdk.sln -c Release -m:1 "-p:WpPackageVersion=$version" \
    "-p:PeachpieForkVersion=$compiler" "-p:PackageOutputPath=$output"
# The solution also builds the compiler submodule. Publish only the SDK packages.
for id in PeachPied.WordPress PeachPied.WordPress.AspNetCore PeachPied.WordPress.Build.Plugin PeachPied.WordPress.DotNetBridge; do
    test -s "$output/$id.$version.nupkg" || { echo "Missing package $id $version" >&2; exit 1; }
done
if [[ ${BUILD_ONLY:-0} != 1 ]]; then
    dotnet test tests/Build.Plugin.Tests -c Release --no-build --logger trx --results-directory "$output/../tests"
    dotnet test tests/AspNetCore.Tests -c Release --no-build --logger trx --results-directory "$output/../tests"
fi
