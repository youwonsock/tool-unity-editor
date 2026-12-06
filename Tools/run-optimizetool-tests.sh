#!/usr/bin/env bash
# Runs the OptimizeTool EditMode tests from a snapshot of the working tree, so
# an open Unity Editor keeps its project lock. Runs on macOS and on Windows
# under Git Bash.
#
#   Tools/run-optimizetool-tests.sh [filter]
#
# The optional filter is passed to Unity's -testFilter: a regular expression on
# the full test name, such as a class name.
#
# See Tools/snapshot-worktree.sh for the environment variables. The run stops
# with exit code 124 after OPTIMIZETOOL_TEST_TIMEOUT seconds (default 900).
# A failed or inconclusive test fails the run, and so does a run without tests.
# The physics against playback measurement is reported as skipped: it runs only
# from its menu.
set -euo pipefail

if [ $# -gt 1 ]; then
    echo "Usage: $0 [filter]" >&2
    exit 64
fi
filter=${1:-}

source "$(dirname "$0")/snapshot-worktree.sh"

if [ ! -x "$unity" ]; then
    echo "Unity was not found at '$unity'. Set UNITY_PATH to the Unity executable." >&2
    exit 69
fi

output=$results/optimizetool-tests.xml
log=$results/optimizetool-tests.log
timeout=${OPTIMIZETOOL_TEST_TIMEOUT:-900}
rm -f "$output"
arguments=(-batchmode -projectPath "$worktree/ToyProject" -runTests -testPlatform EditMode
    -assemblyNames Common.OptimizeTool.Tests -testResults "$output" -logFile "$log")
if [ -n "$filter" ]; then
    arguments+=(-testFilter "$filter")
fi
echo "== EditMode tests${filter:+ ($filter)}"
code=0
run_limited "$timeout" "$unity" "${arguments[@]}" || code=$?

if [ ! -f "$output" ]; then
    echo "No test results. See $log"
    grep -E 'error CS|No valid Unity Editor license' "$log" | sort -u | head -20 || true
    exit "$([ "$code" -ne 0 ] && echo "$code" || echo 1)"
fi
summarize_results "$output"

# The counts of the test-run element decide the result, because an ignored
# test makes the run's own result "Skipped".
run=$(grep -o '<test-run[^>]*>' "$output" | head -1)
count() {
    echo "$run" | sed -n "s/.* $1=\"\([0-9]*\)\".*/\1/p"
}
if [ "$(count total)" = 0 ]; then
    echo "No test ran."
    exit 1
fi
if [ "$(count failed)" != 0 ] || [ "$(count inconclusive)" != 0 ]; then
    exit "$([ "$code" -ne 0 ] && echo "$code" || echo 1)"
fi
exit "$code"
