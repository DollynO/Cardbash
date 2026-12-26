#!/bin/sh
# Offline lanes for a Linux worker with the Godot editor and .NET SDK cached.
set -eu
cd "$(dirname "$0")/../.."
case "${1:-quick}" in quick|long) ;; *) echo "usage: $0 [quick|long]" >&2; exit 2 ;; esac
python3 tools/playtest/runner.py doctor
dotnet build CardBase.csproj
python3 tools/playtest/run.py regression --suite unit
python3 tools/playtest/run.py regression --suite sessions
python3 tools/playtest/run.py regression --suite harness
python3 tools/playtest/run.py regression --suite smoke
python3 tools/playtest/run.py scenario burst --seed 42 --trace
if [ "${1:-quick}" = long ]; then
    python3 tools/playtest/run.py benchmark --scenarios all --pairs 2 --seed 42 --trace
    python3 tools/playtest/run.py draft --rounds 3 --seed 42
    python3 tools/playtest/run.py audit-release
    python3 tools/playtest/run.py regression --suite all
fi
