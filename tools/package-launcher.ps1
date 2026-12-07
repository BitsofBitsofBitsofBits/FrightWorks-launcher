# Packages the FrightWorks Launcher for Windows into dist\:
#   powershell -ExecutionPolicy Bypass -File tools\package-launcher.ps1 [-Zip] [-Installer [-Feed <dir>] [-NoDownload]] [-Version <v>]
# Always: publish\FrightWorks-Launcher.exe (self-contained single file, no .NET install needed).
# -Zip: dist\FrightWorks-Launcher-<ver>-Windows-x64.zip, the exe and portable.txt in a FrightWorks-Launcher folder. That
#   copy keeps its settings in LauncherData beside it and only says when a newer release is out.
# -Installer: Velopack's FrightWorks-Launcher-win-Setup.exe, the full package, a delta from the previous release and
#   releases.win.json in -Feed (default dist\installer). The installed launcher updates itself from these on the repo's
#   GitHub Releases, and the games' helpers download the Setup.exe by that name (helper\LauncherOffer.cs). It first
#   downloads the latest release's package into the feed so the delta can be made (-NoDownload: use what the feed
#   holds, for a local test feed: FRIGHTWORKS_UPDATE_SOURCE=<feed>).
# -Version defaults to <Version> in version.props. Uses dotnet on PATH (the .NET 10 SDK). Uploading is a separate step.
[CmdletBinding()] param([switch]$Zip, [switch]$Installer, [string]$Version, [string]$Feed, [switch]$NoDownload)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$VpkVersion = '1.2.161'  # keep in step with the Velopack PackageReference in FrightWorks.Launcher.csproj
$RepoUrl = 'https://github.com/FrightWorks/FrightWorks-launcher'
if (-not $Version) {
    $Version = ([xml](Get-Content -Raw "$root\version.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'

$publish = "$root\publish"
Remove-Item -Recurse -Force $publish -ErrorAction SilentlyContinue
dotnet publish "$root\FrightWorks.Launcher.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
$exe = "$publish\FrightWorks-Launcher.exe"
Write-Host "DONE: $exe"
$dist = "$root\dist"
New-Item -ItemType Directory -Force $dist | Out-Null

# The program on its own, in a clean folder (publish\ also holds .pdb files).
function Stage([string]$to, [switch]$Portable) {
    New-Item -ItemType Directory -Force $to | Out-Null
    Copy-Item -LiteralPath $exe -Destination $to -Force
    if ($Portable) { Set-Content -LiteralPath "$to\portable.txt" -Value 'Keeps the launcher''s settings in LauncherData beside it. Delete this file to use %LOCALAPPDATA%\FrightWorks-Launcher-Data instead.' }
}

if ($Zip) {
    $clean = Join-Path $env:TEMP "FrightWorks-Launcher-zip\FrightWorks-Launcher"
    Remove-Item -Recurse -Force (Split-Path $clean) -ErrorAction SilentlyContinue
    Stage $clean -Portable
    # Entries with forward slashes (Compress-Archive in Windows PowerShell 5.1 writes backslashes, which some unzip tools reject).
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zipPath = "$dist\FrightWorks-Launcher-$Version-Windows-x64.zip"
    Remove-Item -LiteralPath $zipPath -ErrorAction SilentlyContinue
    $archive = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        $base = Split-Path $clean
        foreach ($f in Get-ChildItem -LiteralPath $clean -Recurse -File) {
            $name = $f.FullName.Substring($base.Length + 1).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, 'Optimal') | Out-Null
        }
    } finally { $archive.Dispose() }
    Remove-Item -Recurse -Force (Split-Path $clean)
    Write-Host "DONE: $zipPath"
}

if ($Installer) {
    if (-not $Feed) { $Feed = "$dist\installer" }
    New-Item -ItemType Directory -Force $Feed | Out-Null
    # vpk (Velopack's packer), a .NET tool, pinned and kept in dist\.vpk.
    $vpkDir = "$dist\.vpk\$VpkVersion"
    $vpk = "$vpkDir\vpk.exe"
    if (-not (Test-Path -LiteralPath $vpk)) {
        dotnet tool install vpk --version $VpkVersion --tool-path $vpkDir
        if ($LASTEXITCODE -ne 0) { throw "installing vpk $VpkVersion failed" }
    }
    $clean = Join-Path $env:TEMP "FrightWorks-Launcher-installer\FrightWorks-Launcher"
    Remove-Item -Recurse -Force (Split-Path $clean) -ErrorAction SilentlyContinue
    Stage $clean
    if (-not $NoDownload) {
        # The latest release's full package, for the delta (none before the first release: fine).
        & $vpk download github --repoUrl $RepoUrl --outputDir $Feed
        if ($LASTEXITCODE -ne 0) { throw "vpk download github failed" }
    }
    # The title names the Start menu entry and the Apps entry.
    & $vpk pack --packId FrightWorks-Launcher --packVersion $Version --packDir $clean --mainExe FrightWorks-Launcher.exe --runtime win-x64 `
        --packTitle 'FrightWorks Launcher' --packAuthors FrightWorks --icon "$root\frightworks.ico" --noPortable --outputDir $Feed
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed" }
    Remove-Item -Recurse -Force (Split-Path $clean)
    Write-Host "DONE: $Feed (FrightWorks Launcher $Version)"
    Get-ChildItem -LiteralPath $Feed -File | Sort-Object LastWriteTime | ForEach-Object { "  {0}  {1:N0} MB" -f $_.Name, ($_.Length / 1MB) }
}
