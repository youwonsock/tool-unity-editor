#!/usr/bin/env bash
# Runs the FlowField regression tests from a snapshot of the working tree, so
# an open Unity Editor keeps its project lock.
#
#   Tools/run-flowfield-tests.sh                   every test of Common.FlowField.Tests
#   Tools/run-flowfield-tests.sh --fast            only the Fast category, which never enters Play Mode
#   Tools/run-flowfield-tests.sh --category NAME   only that category (Gate, EditorBake, World, ...)
#
# See Tools/snapshot-worktree.sh for the environment variables. The run stops
# with exit code 124 after FLOWFIELD_TEST_TIMEOUT seconds (default 3600 for
# every test, otherwise 900). The scale benchmark is reported as skipped: it
# runs only from its menu.
set -euo pipefail

category=
while [ $# -gt 0 ]; do
    case "$1" in
        --fast) category=Fast ;;
        --category)
            [ $# -ge 2 ] || { echo "--category needs a name" >&2; exit 64; }
            category=$2
            shift ;;
        *) echo "Unknown option: $1" >&2; exit 64 ;;
    esac
    shift
done

source "$(dirname "$0")/snapshot-worktree.sh"

if [ -n "$category" ]; then
    name=flowfield-$(printf '%s' "$category" | tr '[:upper:]' '[:lower:]')-tests
    timeout=${FLOWFIELD_TEST_TIMEOUT:-900}
    filter=(-testCategory "$category")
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
