<#
.SYNOPSIS
    Builds the plugin and lays it out the way Jellyfin expects in its plugins directory.

.DESCRIPTION
    Reads name / guid / version / targetAbi / artifacts from build.yaml (the single source of truth),
    then:
      1. optionally runs the unit tests,
      2. publishes the plugin with the version from build.yaml stamped into the assembly,
      3. creates "<output>/<Name>_<Version>/" containing only the artifacts listed in build.yaml,
      4. writes meta.json (Jellyfin's local plugin manifest) next to them,
      5. optionally zips the folder and/or copies it into a Jellyfin plugins directory.

    Works on PowerShell 7+ (Windows, Linux, macOS) and Windows PowerShell 5.1.

.EXAMPLE
    ./build.ps1
    Build into ./dist/Transcode Control_1.0.0.0

.EXAMPLE
    ./build.ps1 -Zip -SkipTests

.EXAMPLE
    ./build.ps1 -PluginsDir "C:\ProgramData\Jellyfin\Server\plugins"
    Build and install into a local Jellyfin server (restart Jellyfin afterwards).
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',

    # Where the plugin folder is created.
    [string] $Output = (Join-Path $PSScriptRoot 'dist'),

    # Overrides the version from build.yaml (e.g. for CI builds).
    [string] $Version,

    # Also produce <Name>_<Version>.zip with the folder contents at its root (installable format).
    [switch] $Zip,

    # Copy the finished folder into this Jellyfin plugins directory, replacing older versions of this plugin.
    [string] $PluginsDir,

    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Read-BuildYaml([string] $Path) {
    # Minimal reader for the flat build.yaml format used by Jellyfin plugins:
    # "key: value", "key: >" folded blocks and "key:" followed by "- item" lists.
    $result = @{}
    $key = $null
    $mode = $null
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ($line -match '^---\s*$' -or $line -match '^\s*#') { continue }
        if ($line -match '^([A-Za-z][\w-]*):\s*(.*)$') {
            $key = $Matches[1]
            $value = $Matches[2].Trim()
            if ($value -eq '>' -or $value -eq '|') { $mode = 'block'; $result[$key] = '' }
            elseif ($value -eq '') { $mode = 'list'; $result[$key] = @() }
            else { $mode = $null; $result[$key] = $value.Trim('"', "'") }
            continue
        }
        if ($mode -eq 'list' -and $line -match '^\s*-\s*(.+)$') {
            $result[$key] += $Matches[1].Trim().Trim('"', "'")
        }
        elseif ($mode -eq 'block' -and $line.Trim() -ne '') {
            $result[$key] = ($result[$key] + ' ' + $line.Trim()).Trim()
        }
    }
    return $result
}

$repoRoot = $PSScriptRoot
$manifest = Read-BuildYaml (Join-Path $repoRoot 'build.yaml')
foreach ($required in 'name', 'guid', 'version', 'targetAbi', 'framework', 'artifacts') {
    if (-not $manifest.ContainsKey($required)) { throw "build.yaml is missing '$required'." }
}

if ($Version) { $manifest['version'] = $Version }
$pluginVersion = $manifest['version']
if (-not ($pluginVersion -as [version])) { throw "Version '$pluginVersion' is not a valid four-part version (e.g. 1.0.0.0)." }

$project = Join-Path $repoRoot 'Jellyfin.Plugin.TranscodeControl/Jellyfin.Plugin.TranscodeControl.csproj'
$folderName = '{0}_{1}' -f $manifest['name'], $pluginVersion
$pluginDir = Join-Path $Output $folderName
$publishDir = Join-Path $Output '.publish'

Write-Host "==> $($manifest['name']) $pluginVersion (targetAbi $($manifest['targetAbi']), $($manifest['framework']))" -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $userDotnet = Join-Path $HOME '.dotnet'
    if (Test-Path (Join-Path $userDotnet 'dotnet*')) { $env:PATH = $userDotnet + [IO.Path]::PathSeparator + $env:PATH }
    else { throw 'The .NET SDK (dotnet) was not found. Install the .NET 10 SDK.' }
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

if (-not $SkipTests) {
    Write-Host '==> Running tests' -ForegroundColor Cyan
    & dotnet test --solution (Join-Path $repoRoot 'Jellyfin.Plugin.TranscodeControl.slnx')
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

Write-Host '==> Publishing' -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
& dotnet publish $project -c $Configuration -f $manifest['framework'] -o $publishDir `
    "-p:Version=$pluginVersion" "-p:AssemblyVersion=$pluginVersion" "-p:FileVersion=$pluginVersion"
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

Write-Host "==> Creating $pluginDir" -ForegroundColor Cyan
# Empty the folder rather than deleting it, so a shell or Explorer window open on it does not break the build.
New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
Get-ChildItem -LiteralPath $pluginDir -Force | Remove-Item -Recurse -Force
foreach ($artifact in $manifest['artifacts']) {
    $source = Join-Path $publishDir $artifact
    if (-not (Test-Path $source)) { throw "Artifact '$artifact' listed in build.yaml was not produced by the build." }
    Copy-Item -LiteralPath $source -Destination $pluginDir
}
Remove-Item -Recurse -Force $publishDir

# Dashboard plugin card image. Jellyfin serves it from the plugin folder via meta.json "imagePath".
$thumbSource = Join-Path $repoRoot 'assets/thumb.png'
$imagePath = $null
if (Test-Path $thumbSource) {
    Copy-Item -LiteralPath $thumbSource -Destination (Join-Path $pluginDir 'thumb.png')
    $imagePath = 'thumb.png'
}
else {
    Write-Warning 'assets/thumb.png not found; the plugin will show without an image. Run assets/render.ps1.'
}

# meta.json mirrors MediaBrowser.Common.Plugins.PluginManifest. "assemblies" restricts which DLLs
# Jellyfin loads from the folder; "status" must be a PluginStatus name.
$meta = [ordered]@{
    category    = $manifest['category']
    changelog   = $manifest['changelog']
    description = $manifest['description']
    guid        = $manifest['guid']
    name        = $manifest['name']
    overview    = $manifest['overview']
    owner       = $manifest['owner']
    targetAbi   = $manifest['targetAbi']
    timestamp   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ')
    version     = $pluginVersion
    status      = 'Active'
    autoUpdate  = $false
    imagePath   = $imagePath
    assemblies  = @($manifest['artifacts'])
}
$metaPath = Join-Path $pluginDir 'meta.json'
[IO.File]::WriteAllText($metaPath, ($meta | ConvertTo-Json -Depth 3), (New-Object Text.UTF8Encoding($false)))

if ($Zip) {
    $zipPath = Join-Path $Output ($folderName + '.zip')
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    Compress-Archive -Path (Join-Path $pluginDir '*') -DestinationPath $zipPath
    $md5 = (Get-FileHash -Algorithm MD5 -LiteralPath $zipPath).Hash.ToLowerInvariant()
    Write-Host "==> Zip: $zipPath (md5 $md5)" -ForegroundColor Cyan
}

if ($PluginsDir) {
    if (-not (Test-Path $PluginsDir)) { throw "Plugins directory '$PluginsDir' does not exist." }
    # Remove other versions of this plugin so Jellyfin does not load two copies.
    Get-ChildItem -LiteralPath $PluginsDir -Directory |
        Where-Object { $_.Name -like ($manifest['name'] + '_*') } |
        ForEach-Object { Write-Host "    removing $($_.FullName)"; Remove-Item -Recurse -Force $_.FullName }
    Copy-Item -Recurse -LiteralPath $pluginDir -Destination $PluginsDir
    Write-Host "==> Installed into $(Join-Path $PluginsDir $folderName). Restart Jellyfin to load it." -ForegroundColor Green
}

Write-Host "==> Done: $pluginDir" -ForegroundColor Green
Get-ChildItem -LiteralPath $pluginDir | ForEach-Object { Write-Host ('    {0,-45} {1,10:N0} bytes' -f $_.Name, $_.Length) }
