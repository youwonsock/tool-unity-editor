#!/usr/bin/env bash
# Runs the FlowField regression tests from a snapshot of the working tree, so
# an open Unity Editor keeps its project lock.
#
#   Tools/run-flowfield-tests.sh          every test of Common.FlowField.Tests
#   Tools/run-flowfield-tests.sh --fast   only the Fast category, which never enters Play Mode
#
# See Tools/snapshot-worktree.sh for the environment variables. The run stops
# with exit code 124 after FLOWFIELD_TEST_TIMEOUT seconds (default 900 with
# --fast, otherwise 3600). The scale benchmark is reported as skipped: it runs
# only from its menu.
set -euo pipefail

fast=0
while [ $# -gt 0 ]; do
    case "$1" in
        --fast) fast=1 ;;
        *) echo "Unknown option: $1" >&2; exit 64 ;;
    esac
    shift
done

source "$(dirname "$0")/snapshot-worktree.sh"

if [ "$fast" -eq 1 ]; then
    name=flowfield-fast-tests
    timeout=${FLOWFIELD_TEST_TIMEOUT:-900}
    filter=(-testCategory Fast)
else
    name=flowfield-tests
    timeout=${FLOWFIELD_TEST_TIMEOUT:-3600}
    filter=()
fi

output=$results/$name.xml
rm -f "$output"
echo "== EditMode tests ($name)"
code=0
run_limited "$timeout" "$unity" -batchmode -projectPath "$worktree/ToyProject" -runTests -testPlatform EditMode \
    -assemblyNames Common.FlowField.Tests ${filter[@]+"${filter[@]}"} -testResults "$output" \
    -logFile "$results/$name.log" || code=$?

if [ ! -f "$output" ]; then
    echo "No test results. See $results/$name.log"
    grep -E 'error CS|No valid Unity Editor license' "$results/$name.log" | sort -u | head -20 || true
    exit "$([ "$code" -ne 0 ] && echo "$code" || echo 1)"
fi
summarize_results "$output"
exit "$code"
