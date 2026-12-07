# Packages the FrightWorks Launcher for Windows into dist\:
#   powershell -ExecutionPolicy Bypass -File tools\package-launcher.ps1 [-Zip] [-Installer [-Feed <dir>] [-NoDownload]] [-Version <v>]
# Always: publish\FrightWorks-Launcher.exe (self-contained single file, no .NET install needed) with the controller
#   library beside it: SDL3.dll from SDL's official release, downloaded once into dist\.sdl and checked against its
#   SHA-256. The zip and the installer hold both.
# -Zip: dist\FrightWorks-Launcher-<ver>-Windows-x64.zip, the exe, SDL3.dll and portable.txt in a FrightWorks-Launcher
#   folder. That copy keeps its settings in LauncherData beside it and only says when a newer release is out.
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
# The controller library: the games' SDL version (AURORA_SDL3_VERSION in a game repo's wiicompiled/aurora-main/CMakeLists.txt).
# Keep in step with tools/build-sdl.sh.
$SdlVersion = '3.4.4'
$SdlSha256 = '501753053faa70fd4183e5322bbaee460984ead4fd056e334a3088847dad8886'  # SDL3-<version>-win32-x64.zip
if (-not $Version) {
    $Version = ([xml](Get-Content -Raw "$root\version.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'

$publish = "$root\publish"
Remove-Item -Recurse -Force $publish -ErrorAction SilentlyContinue
dotnet publish "$root\FrightWorks.Launcher.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
$exe = "$publish\FrightWorks-Launcher.exe"
$dist = "$root\dist"
New-Item -ItemType Directory -Force $dist | Out-Null

# SDL3.dll and its license, from SDL's own release zip.
$sdl = "$dist\.sdl\$SdlVersion"
if (-not (Test-Path -LiteralPath "$sdl\SDL3.dll")) {
    New-Item -ItemType Directory -Force $sdl | Out-Null
    $sdlZip = "$sdl\SDL3-$SdlVersion-win32-x64.zip"
    if (-not (Test-Path -LiteralPath $sdlZip)) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/libsdl-org/SDL/releases/download/release-$SdlVersion/SDL3-$SdlVersion-win32-x64.zip" -OutFile $sdlZip
    }
    $hash = (Get-FileHash -LiteralPath $sdlZip -Algorithm SHA256).Hash
    if ($hash -ne $SdlSha256) { throw "SDL3-$SdlVersion-win32-x64.zip doesn't have the expected SHA-256 ($hash): $sdlZip" }
    Expand-Archive -LiteralPath $sdlZip -DestinationPath "$sdl\unpacked" -Force
    Copy-Item -LiteralPath "$sdl\unpacked\SDL3.dll" -Destination $sdl -Force
    Copy-Item -LiteralPath "$sdl\unpacked\LICENSE.txt" -Destination "$sdl\SDL3-LICENSE.txt" -Force
    Remove-Item -Recurse -Force "$sdl\unpacked"
}
$sdlFiles = "$sdl\SDL3.dll", "$sdl\SDL3-LICENSE.txt"
Copy-Item -LiteralPath $sdlFiles -Destination $publish -Force
Write-Host "DONE: $exe (SDL $SdlVersion beside it)"

# The program on its own, in a clean folder (publish\ also holds .pdb files).
function Stage([string]$to, [switch]$Portable) {
    New-Item -ItemType Directory -Force $to | Out-Null
    Copy-Item -LiteralPath $exe -Destination $to -Force
    Copy-Item -LiteralPath $sdlFiles -Destination $to -Force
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
    # Entry names are put together from each item's own name, never cut out of a full path: $env:TEMP can be a short
    # path (C:\Users\RUNNER~1 on GitHub's runners) while the files come back under the long one, which cut the names
    # three characters early in 2.0.0 and 2.1.0 (ip/FrightWorks-Launcher/...).
    function Add-ZipFolder([string]$folder, [string]$prefix) {
        foreach ($item in Get-ChildItem -LiteralPath $folder | Sort-Object Name) {
            if ($item.PSIsContainer) { Add-ZipFolder $item.FullName "$prefix$($item.Name)/" }
            else { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $item.FullName, "$prefix$($item.Name)", 'Optimal') | Out-Null }
        }
    }
    try { Add-ZipFolder $clean 'FrightWorks-Launcher/' } finally { $archive.Dispose() }
    $archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try { $outside = @($archive.Entries | Where-Object { -not $_.FullName.StartsWith('FrightWorks-Launcher/') } | ForEach-Object FullName) }
    finally { $archive.Dispose() }
    if ($outside) { throw "The zip has entries outside its FrightWorks-Launcher folder: $($outside -join ', ')" }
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
