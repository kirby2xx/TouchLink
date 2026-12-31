#!/bin/bash
# Release build from Linux: build/TouchLink-Setup.exe
set -e; cd "$(dirname "$0")"; R=$PWD; rm -rf build; mkdir build
(cd web; [ -d node_modules ] || npm ci; npm run build)
rm -rf src/TouchLink/obj/Release; ./build.sh "$R/build/app"
cp -r web/dist build/app/wwwroot
makensis -V2 "-DSRC=$R" "-DAPP=$R/build/app" "-DOUT=$R/build/TouchLink-Setup.exe" installer/TouchLink.nsi
ls -la build/TouchLink-Setup.exe
