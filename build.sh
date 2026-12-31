#!/bin/bash
# Linux cross-build. usage: build.sh <out dir> [DEFINE]
cd "$(dirname "$0")/src/TouchLink" && dotnet build -c Release -o "$1" -p:FrameworkPathOverride=/usr/lib/mono/4.8-api -p:AutomaticallyUseReferenceAssemblyPackages=false ${2:+-p:DefineConstants=$2 -p:IntermediateOutputPath=obj/$2/} 2>&1 | grep -E " error |rror\(s\)|arning\(s\)| warning " | sort -u
