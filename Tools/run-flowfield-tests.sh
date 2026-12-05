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
# every test, otherwise 1800, which also covers the Editor's start and import).
#
# FLOWFIELD_BENCHMARK=1 lets the scale benchmark run, which otherwise starts
# only from its menu and is reported as skipped. Set it for the Benchmark
# category alone (--category Benchmark): with it, a run of every test measures too.
#
# The exit code is not 0 when Unity's is not, when a test failed, or when no
# test ran (a category name that matches nothing).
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

if [ ! -x "$unity" ]; then
    echo "Unity $version was not found at $unity. Set UNITY_PATH to the Unity executable." >&2
    exit 127
fi

if [ -n "$category" ]; then
    name=flowfield-$(printf '%s' "$category" | tr '[:upper:]' '[:lower:]')-tests
    timeout=${FLOWFIELD_TEST_TIMEOUT:-1800}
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

# Unity's exit code alone says nothing about a run that selected no test.
attribute() {
    sed -n "s/.*<test-run[^>]* $1=\"\([0-9]*\)\".*/\1/p" "$output" | head -n 1
}
total=$(attribute total)
failed=$(attribute failed)
if [ "${total:-0}" -eq 0 ]; then
    echo "No test ran${category:+: no test has the category $category}."
    [ "$code" -ne 0 ] || code=1
elif [ "${failed:-0}" -gt 0 ] && [ "$code" -eq 0 ]; then
    code=1
fi
exit "$code"
