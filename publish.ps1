# One file that runs without .NET installed: dist\zeithub.panny.exe
# Not compressed on purpose: a compressed one unpacks itself into memory and takes twice as much of it
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot\zeithub.panny.csproj" -c Release -r win-x64 --self-contained -o "$PSScriptRoot\dist" -v q `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Get-Item "$PSScriptRoot\dist\zeithub.panny.exe" | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB)}}
