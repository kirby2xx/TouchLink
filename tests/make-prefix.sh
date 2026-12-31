#!/bin/bash
# Creates the Wine test environment with fake games, sensors, monitor and audio service. Needs fixtures built into /tmp/fx.
export WINEPREFIX=/tmp/wp WINEDEBUG=-all WINEDLLOVERRIDES="mscoree,mshtml=" DISPLAY=${DISPLAY:-:77}; cd "$(dirname "$0")"
wineserver -k 2>/dev/null; rm -rf /tmp/wp; wineboot -i; wineserver -w; D=/tmp/wp/drive_c
cp /tmp/fx/atiadlxx.dll /tmp/fx/dxva2.dll $D/windows/system32/; x86_64-w64-mingw32-g++ -shared -static -w fixtures/mock_audio.cpp -o $D/mockaudio.dll -lole32 -luuid
S="$D/Program Files (x86)/Steam"; mkdir -p "$S/steamapps/common/Hades II" "$S/steamapps/common/Rusty/EasyAntiCheat" "$S/appcache/librarycache/1145350" "$D/Games/steamapps/common"
printf '"libraryfolders"\n{\n "0" { "path" "C:\\\\Program Files (x86)\\\\Steam" }\n "1" { "path" "C:\\\\Games" }\n}\n' > "$S/steamapps/libraryfolders.vdf"
mf(){ printf '"AppState"\n{\n "appid" "%s"\n "name" "%s"\n "StateFlags" "%s"\n "installdir" "%s"\n}\n' "$2" "$3" "$4" "$5" > "$1/steamapps/appmanifest_$2.acf"; }
mf "$S" 1145350 "Hades II" 4 "Hades II"; mf "$S" 252490 "Rusty" 4 "Rusty"; mf "$D/Games" 620 "Portal 2" 4 "Portal 2"; mf "$S" 999 "Half Downloaded" 1026 x; mf "$S" 228980 "Steamworks Common Redistributables" 4 x
convert -size 300x450 gradient:purple-black "$S/appcache/librarycache/1145350/library_600x900.jpg"
E="$D/ProgramData/Epic/EpicGamesLauncher/Data/Manifests"; mkdir -p "$E" "$D/Epic/AlanWake2"; echo '{"DisplayName":"Alan Wake 2","AppName":"dc9d2e595d0e4650b35d659f90d41059","CatalogNamespace":"ns1","CatalogItemId":"item1","InstallLocation":"C:\\Epic\\AlanWake2","LaunchExecutable":"AlanWake2.exe","bIsApplication":true,"bIsIncompleteInstall":false}' > "$E/a.item"; echo '{broken' > "$E/b.item"
r(){ wine reg add "$@" /f /reg:64 >/dev/null; }
r 'HKCU\Software\Valve\Steam' /v SteamPath /d 'c:/program files (x86)/steam'; r 'HKCU\Software\Wine\DllOverrides' /v dxva2 /d native
printf '@echo %%1>> C:\\launched.txt\r\n' > $D/rec.bat; for p in steam com.epicgames.launcher; do r "HKCR\\$p" /v "URL Protocol" /d ""; r "HKCR\\$p\\shell\\open\\command" /ve /d 'cmd /c C:\rec.bat "%1"'; done
r 'HKLM\Software\Classes\CLSID\{BCDE0395-E52F-467C-8E3D-C4579291692E}\InProcServer32' /ve /d 'C:\mockaudio.dll'
printf 'Set s=CreateObject("WScript.Shell"):Set l=s.CreateShortcut("C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Notepad.lnk"):l.TargetPath="C:\\windows\\system32\\notepad.exe":l.Save\n' > /tmp/lnk.vbs; wine wscript 'Z:\tmp\lnk.vbs'; wineserver -w
