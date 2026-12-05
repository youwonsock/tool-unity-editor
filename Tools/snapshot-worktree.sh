# Sourced by the run-*-tests.sh scripts. Copies the current working tree into
# a separate Git worktree, so an open Unity Editor keeps its project lock.
# Ignored files are left out, which also proves a fresh checkout is sufficient.
# Also provides run_limited and summarize_results.
#
# UNITY_PATH           Unity executable (default: the Hub install of the project version)
# UNITY_WORKTREE       Reused worktree (default: under TMPDIR, keeps its Library)
# UNITY_RESULTS        Folder for results and logs (default: <worktree>-results)
# UNITY_TREE           Commit (hash, branch or HEAD of this checkout) to use instead of the working tree

root=$(git rev-parse --show-toplevel)
version=$(sed -n 's/^m_EditorVersion: //p' "$root/ToyProject/ProjectSettings/ProjectVersion.txt" | tr -d '\r')
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*)
        default_unity="/c/Program Files/Unity/Hub/Editor/$version/Editor/Unity.exe" ;;
    *)
        default_unity="/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity" ;;
esac
unity=${UNITY_PATH:-$default_unity}
worktree=${UNITY_WORKTREE:-${TMPDIR:-/tmp}/tool-unity-editor-snapshot}
results=${UNITY_RESULTS:-$worktree-results}
mkdir -p "$results"

stop_tree() {
    # Git Bash has no pgrep; taskkill ends the Windows process tree instead.
    if [ -r "/proc/$1/winpid" ]; then
        taskkill //F //T //PID "$(cat "/proc/$1/winpid")" >/dev/null 2>&1 || true
        return
    fi
    local child
    for child in $(pgrep -P "$1" 2>/dev/null); do
        stop_tree "$child"
    done
    kill -9 "$1" 2>/dev/null || true
}

stop_limited() {
    stop_tree "$limited_pid"
    wait "$limited_pid" 2>/dev/null || true
}

# run_limited <seconds> <command...> stops the command and everything it started
# with exit code 124 after that time. Unity can deadlock and never exit, and macOS
# has no timeout command. A run in the background ignores Ctrl+C, so the trap
# passes it on.
run_limited() {
    local limit=$1
    shift
    "$@" &
    limited_pid=$!
    trap 'stop_limited; exit 130' INT TERM
    local deadline=$((SECONDS + limit))
    while kill -0 "$limited_pid" 2>/dev/null; do
        if [ "$SECONDS" -ge "$deadline" ]; then
            stop_limited
            echo "Timed out after $limit seconds."
            return 124
        fi
        sleep 1
    done
    wait "$limited_pid"
}

# summarize_results <NUnit XML> prints the totals and every test that did not
# pass. On Windows python3 can be the Store stub that runs nothing, so the
# first interpreter that really starts is used.
summarize_results() {
    local python
    for python in python3 python; do
        if "$python" -c 'import sys' >/dev/null 2>&1; then
            "$python" - "$1" <<'PY'
import sys, xml.etree.ElementTree as ET
if hasattr(sys.stdout, 'reconfigure'):
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
root = ET.parse(sys.argv[1]).getroot()
print(f"total {root.get('total')}  passed {root.get('passed')}  failed {root.get('failed')}  "
      f"skipped {root.get('skipped')}  duration {float(root.get('duration') or 0):.0f}s")
for case in root.iter('test-case'):
    result = case.get('result')
    if result == 'Passed':
        continue
    message = case.find('.//message')
    text = (message.text or '').strip()[:300] if message is not None else ''
    print('FAIL' if result == 'Failed' else 'SKIP', case.get('fullname'), text)
PY
            return
        fi
    done
    echo "No Python interpreter found; the results are in $1"
}

[ -e "$worktree/.git" ] || git -C "$root" worktree add -q --detach "$worktree" HEAD

if [ -n "${UNITY_TREE:-}" ]; then
    # Resolved in this repository, so HEAD or a branch name means the same
    # commit here as in the caller's checkout, not the snapshot's own HEAD.
    tree=$(git -C "$root" rev-parse --verify "$UNITY_TREE^{tree}")
else
    # A temporary index captures tracked edits and new files without touching
    # the real index, the stash or any branch.
    index=$(mktemp "${TMPDIR:-/tmp}/snapshot-index.XXXXXX")
    rm -f "$index"
    trap 'rm -f "$index"' EXIT
    GIT_INDEX_FILE=$index git -C "$root" add -A
    tree=$(GIT_INDEX_FILE=$index git -C "$root" write-tree)
fi
git -C "$worktree" read-tree -u --reset "$tree"
git -C "$worktree" clean -fdq
# Earlier runs leave large ignored assets. Library stays, because it holds the import.
git -C "$worktree" clean -fdqX -- ToyProject/Assets
