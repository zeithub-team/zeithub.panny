# One file that runs without .NET installed: dist\zeithub.panny.exe
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot\zeithub.panny.csproj" -c Release -r win-x64 --self-contained -o "$PSScriptRoot\dist" -v q `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Get-Item "$PSScriptRoot\dist\zeithub.panny.exe" | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB)}}
