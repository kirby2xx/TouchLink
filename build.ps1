# Builds the interface, the app and the installer on Windows.
$ErrorActionPreference = 'Stop'; Set-Location $PSScriptRoot
function Check { if ($LASTEXITCODE) { throw "Step failed ($LASTEXITCODE)" } }
Push-Location web; npm ci; Check; npm run build; Check; Pop-Location
Remove-Item -Recurse -Force build -ErrorAction SilentlyContinue
dotnet build src/TouchLink -c Release -o build/app; Check
Copy-Item -Recurse web/dist build/app/wwwroot
$nsis = (Get-Command makensis -ErrorAction SilentlyContinue).Source; if (-not $nsis) { $nsis = "${env:ProgramFiles(x86)}\NSIS\makensis.exe" }
& $nsis "/DSRC=$PSScriptRoot" "/DAPP=$PSScriptRoot\build\app" "/DOUT=$PSScriptRoot\build\TouchLink-Setup.exe" installer\TouchLink.nsi; Check
Write-Host "Created build\TouchLink-Setup.exe"
