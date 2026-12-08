#!/usr/bin/env bash
# Builds and runs the calculation core tests with whichever toolchain is available.
set -e
cd "$(dirname "$0")"
if command -v dotnet >/dev/null 2>&1; then
  dotnet run --project tests/RoomAcoustics.Core.Tests
else
  # Fallback: Mono C# compiler (Linux/macOS without .NET SDK)
  mkdir -p /tmp/ra_build
  mcs -out:/tmp/ra_build/tests.exe src/RoomAcoustics.Core/*.cs tests/RoomAcoustics.Core.Tests/Program.cs
  mono /tmp/ra_build/tests.exe
fi
