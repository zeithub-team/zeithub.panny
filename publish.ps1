# One file that runs without .NET installed: dist\zeithub.panny.exe, and its setup when Inno Setup 6 is there
# Not compressed on purpose: a compressed one unpacks itself into memory and takes twice as much of it
# -Out dist-new builds next to a dock that is running from dist
param([string]$Out = 'dist')
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot\zeithub.panny.csproj" -c Release -r win-x64 --self-contained -o "$PSScriptRoot\$Out" -v q `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($iscc) {
  & $iscc /Q "/DExe=$PSScriptRoot\$Out\zeithub.panny.exe" "/O$PSScriptRoot\$Out" "$PSScriptRoot\installer\panny.iss"
  if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
Get-ChildItem "$PSScriptRoot\$Out\*.exe" | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB)}}
