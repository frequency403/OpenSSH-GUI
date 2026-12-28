#!/usr/bin/env bash
# Starts a published binary with an empty home directory and fails unless it keeps running.
# On Linux and Windows the main window must also appear. macOS only checks the process, because
# reading window titles requires a privacy permission that hosted runners do not grant.
# Usage: smoke-start.sh <binary>
set -euo pipefail

BINARY="$1"
TITLE="OpenSSH GUI"
TIMEOUT_SECONDS=60
LOG="$(mktemp)"

# An empty home directory without ~/.config reproduces the first start of a new user.
if [[ "${RUNNER_OS:-Linux}" != "Windows" ]]; then
  HOME="$(mktemp -d)"
  export HOME
  unset XDG_CONFIG_HOME
fi

fail() {
  echo "::error::$1"
  cat "$LOG"
  exit 1
}

window_is_open() {
  case "${RUNNER_OS:-Linux}" in
    Linux) xdotool search --onlyvisible --name "$TITLE" > /dev/null 2>&1 ;;
    Windows) powershell -NoProfile -Command \
      "if (Get-Process | Where-Object { \$_.MainWindowTitle -like '$TITLE*' }) { exit 0 } else { exit 1 }" ;;
    *) (( SECONDS >= 20 )) ;;
  esac
}

"$BINARY" > "$LOG" 2>&1 &
PID=$!
trap 'kill "$PID" 2> /dev/null || true' EXIT

SECONDS=0
until window_is_open; do
  kill -0 "$PID" 2> /dev/null || fail "The application exited during startup."
  (( SECONDS < TIMEOUT_SECONDS )) || fail "No main window after ${TIMEOUT_SECONDS} seconds."
  sleep 1
done

sleep 3
kill -0 "$PID" 2> /dev/null || fail "The application exited after startup."
echo "Startup check passed after ${SECONDS} seconds."
