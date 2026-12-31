#!/bin/bash
# Runs the Windows build under Wine with Microsoft's Windows CoreCLR (test only). usage: run-host.sh <build dir> <data dir>
export WINEDEBUG=${WINEDEBUG:--all} WINEPREFIX=${WINEPREFIX:-/tmp/wp} WINEDLLOVERRIDES="mscoree,mshtml="
cat > "$1/TouchLink.runtimeconfig.json" <<J
{"runtimeOptions":{"tfm":"netcoreapp3.1","framework":{"name":"Microsoft.NETCore.App","version":"3.1.0"}}}
J
exec wine ${DOTNET_WIN:-/tmp/dn31}/dotnet.exe exec "Z:${1//\//\\}\\TouchLink.exe" --headless --data "Z:${2//\//\\}"
