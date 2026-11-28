#!/usr/bin/env sh
# Linux/macOS developer build. Needs liblouis (3.39+), ICU and SQLite shared libraries.
# Use TBS_LIBLOUIS=/path/to/liblouis.so.20 if liblouis is not on the library path.
set -e
cd "$(dirname "$0")/.."
dotnet build -c Release ${TBS_OFFLINE:+-p:TbsOffline=true}
dotnet run --project tests/BrailleCore.Tests -c Release
dotnet run --project src/BrailleCore.Cli -c Release -- corpus data/corpus/thai-core.json
