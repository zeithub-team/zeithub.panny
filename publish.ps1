# One file that runs without .NET installed: dist\zeithub.panny.exe, and its setup
# Not compressed on purpose: a compressed one unpacks itself into memory and takes twice as much of it
# -Out dist-new builds next to a dock that is running from dist; -SetupOnly packs the exe that is already there
param([string]$Out = 'dist', [switch]$SetupOnly)
$ErrorActionPreference = 'Stop'
$dir = [IO.Path]::GetFullPath([IO.Path]::Combine($PSScriptRoot, $Out))
$exe = "$dir\zeithub.panny.exe"
if (-not $SetupOnly) {
  dotnet publish "$PSScriptRoot\zeithub.panny.csproj" -c Release -r win-x64 --self-contained -o $dir -v q `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
  if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
$ver = ([xml](Get-Content "$PSScriptRoot\zeithub.panny.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$tmp = "$PSScriptRoot\installer\setup\bin\pack"
dotnet build "$PSScriptRoot\installer\setup\Setup.csproj" -c Release -v q -nologo "-p:Version=$ver" -o $tmp
if ($LASTEXITCODE) { exit $LASTEXITCODE }

# the setup is its window, then the zip with the dock, the length of the zip and a mark (see Setup.Parts)
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = "$tmp\payload.zip"
if (Test-Path $zip) { Remove-Item $zip }
$z = [IO.Compression.ZipFile]::Open($zip, 'Create')
[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $exe, 'zeithub.panny.exe', 'Optimal')
$z.Dispose()
$setup = "$dir\zeithub.panny-setup-$ver.exe"
$o = [IO.File]::Create($setup)
foreach ($f in "$tmp\zeithub.panny-setup.exe", $zip) { $i = [IO.File]::OpenRead($f); $i.CopyTo($o); $i.Dispose() }
$len = [BitConverter]::GetBytes([long](Get-Item $zip).Length); $o.Write($len, 0, 8)
$mark = [Text.Encoding]::ASCII.GetBytes('PANNYZIP'); $o.Write($mark, 0, 8)
$o.Dispose()
# what the update check reads (Updater.Facts): it belongs to the files of every release
$name = Split-Path $setup -Leaf; $repo = 'https://github.com/zeithub-team/zeithub.panny/releases'
$facts = [ordered]@{ tag_name = "v$ver"; html_url = "$repo/tag/v$ver"; assets = @([ordered]@{ name = $name; browser_download_url = "$repo/download/v$ver/$name"; size = (Get-Item $setup).Length; digest = 'sha256:' + (Get-FileHash $setup -Algorithm SHA256).Hash.ToLower() }) }
[IO.File]::WriteAllText("$dir\latest.json", ($facts | ConvertTo-Json -Depth 4))
Get-Item $exe, $setup, "$dir\latest.json" | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB)}}
