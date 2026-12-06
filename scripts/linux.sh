#!/bin/sh
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
output=${1:-"$root/artifacts/framework-dependent/linux-x64"}
dotnet publish "$root/src/Kraska.Linux/Kraska.Linux.csproj" -c Release -r linux-x64 --self-contained false -p:DebugType=none -o "$output"
cp "$root/src/Kraska.Linux/kRASka" "$output/kRASka"
chmod +x "$output/kRASka" "$output/kRASka.Linux"
cp "$root/README.md" "$output/README.md"
cp -R "$root/docs" "$output/docs"
cp -R "$root/licenses" "$output/licenses"
