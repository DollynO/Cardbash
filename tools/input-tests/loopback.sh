#!/usr/bin/env bash
set -eu
log=$(mktemp -d)
echo "Logs in $log"
run_peer() {
    timeout 22 "${GODOT_BIN:-godot}" --headless --path . --script res://tools/input-tests/loopback.gd -- "$@"
}
for mode in 0 1 2; do
    run_peer host "$mode" >"$log/host$mode" 2>&1 &
    pid=$!
    for _ in {1..100}; do
        if grep -q LISTEN "$log/host$mode"; then break; fi
        sleep 0.05
    done
    run_peer guest "$mode" >"$log/guest$mode" 2>&1 || { wait "$pid" || true; exit 1; }
    wait "$pid"
    grep PASS "$log/host$mode" "$log/guest$mode"
    if grep ERROR "$log/host$mode" "$log/guest$mode"; then exit 1; fi
done
