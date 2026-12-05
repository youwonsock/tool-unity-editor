#!/usr/bin/env bash
# Runs the TransformPath EditMode tests from a snapshot of the working tree, so
# an open Unity Editor keeps its project lock. Runs on macOS and on Windows
# under Git Bash.
#
#   Tools/run-transformpath-tests.sh [filter]
#
# The optional filter is passed to Unity's -testFilter: a regular expression on
# the full test name, such as a class name. With a filter, the output each test
# logged is printed too.
#
# See Tools/snapshot-worktree.sh for the environment variables. The run stops
# with exit code 124 after TRANSFORMPATH_TEST_TIMEOUT seconds (default 900).
# Any test that did not pass, an inconclusive one included, fails the run.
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

output=$results/transformpath-tests.xml
timeout=${TRANSFORMPATH_TEST_TIMEOUT:-900}
rm -f "$output"
arguments=(-batchmode -projectPath "$worktree/ToyProject" -runTests -testPlatform EditMode
    -assemblyNames Common.TransformPath.Tests -testResults "$output"
    -logFile "$results/transformpath-tests.log")
if [ -n "$filter" ]; then
    arguments+=(-testFilter "$filter")
fi
echo "== EditMode tests${filter:+ ($filter)}"
code=0
run_limited "$timeout" "$unity" "${arguments[@]}" || code=$?

if [ ! -f "$output" ]; then
    echo "No test results. See $results/transformpath-tests.log"
    grep -E 'error CS|No valid Unity Editor license' "$results/transformpath-tests.log" | sort -u | head -20 || true
    exit "$([ "$code" -ne 0 ] && echo "$code" || echo 1)"
fi

# Windows may only have the Store's python3 stub, which runs nothing.
python=
for candidate in python3 python "py -3"; do
    if $candidate -c '' >/dev/null 2>&1; then
        python=$candidate
        break
    fi
done

summary=0
if [ -n "$python" ]; then
    $python - "$output" "$filter" <<'PY' || summary=$?
import sys, xml.etree.ElementTree as ET
if hasattr(sys.stdout, 'reconfigure'):
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
root = ET.parse(sys.argv[1]).getroot()
show_output = bool(sys.argv[2])
print(f"total {root.get('total')}  passed {root.get('passed')}  failed {root.get('failed')}"
      f"  inconclusive {root.get('inconclusive')}  skipped {root.get('skipped')}")
not_passed = 0
for case in root.iter('test-case'):
    result = case.get('result')
    if result != 'Passed':
        not_passed += 1
        message = case.find('.//message')
        print('FAIL' if result == 'Failed' else result.upper(), case.get('fullname'),
              (message.text or '').strip()[:300] if message is not None else '')
    if show_output:
        logged = case.find('output')
        if logged is not None and (logged.text or '').strip():
            print(f"-- {case.get('fullname')}")
            print(logged.text.strip())
if int(root.get('total') or 0) == 0:
    print('No test ran.')
    sys.exit(1)
sys.exit(1 if not_passed else 0)
PY
else
    # Without Python: the totals, and the names of the tests that did not pass.
    run=$(grep -o '<test-run[^>]*>' "$output" | head -1)
    echo "$run" | grep -oE '(total|passed|failed|inconclusive|skipped)="[0-9]+"' | tr '\n' ' '
    echo
    grep -o '<test-case[^>]*>' "$output" | grep -v 'result="Passed"' | grep -oE '(result|fullname)="[^"]*"' || true
    if ! echo "$run" | grep -q 'result="Passed"'; then
        summary=1
    fi
fi

if [ "$code" -ne 0 ]; then
    exit "$code"
fi
exit "$summary"
