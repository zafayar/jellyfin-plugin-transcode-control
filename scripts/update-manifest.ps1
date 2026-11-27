<#
.SYNOPSIS
    Adds (or replaces) a version in manifest.json, the Jellyfin plugin repository file.

.DESCRIPTION
    Jellyfin installs third-party plugins from a "repository": a JSON array of packages, each with a list
    of versions pointing at a zip file plus its MD5 checksum. Add the raw URL of manifest.json under
    Dashboard → Plugins → Repositories and Jellyfin will offer this plugin in its catalog.

    Package details (name, guid, owner, description, targetAbi) come from build.yaml; the changelog
    entry is the "<version>: ..." part of build.yaml's changelog. Versions are kept newest first.

.EXAMPLE
    ./scripts/update-manifest.ps1 -Version 1.2.1.0 -ZipPath dist/transcode-control_1.2.1.0.zip `
        -SourceUrl https://github.com/owner/repo/releases/download/v1.2.1.0/transcode-control_1.2.1.0.zip `
        -ImageUrl https://raw.githubusercontent.com/owner/repo/master/assets/thumb.png
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $ZipPath,
    [Parameter(Mandatory)] [string] $SourceUrl,
    [string] $ImageUrl,
    [string] $ManifestPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'manifest.json')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'BuildYaml.ps1')

if (-not ($Version -as [version])) { throw "Version '$Version' is not a valid four-part version (e.g. 1.2.1.0)." }
if (-not (Test-Path -LiteralPath $ZipPath)) { throw "Zip '$ZipPath' not found." }

$build = Read-BuildYaml (Join-Path (Split-Path $PSScriptRoot -Parent) 'build.yaml')

$entry = [ordered]@{
    version   = $Version
    changelog = Get-VersionChangelog $build $Version
    targetAbi = $build['targetAbi']
    sourceUrl = $SourceUrl
    checksum  = (Get-FileHash -Algorithm MD5 -LiteralPath $ZipPath).Hash.ToLowerInvariant()
    timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
}

# Keep versions that are already published (except the one being replaced).
$existing = @()
if (Test-Path -LiteralPath $ManifestPath) {
    $packages = @(Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json)
    $current = $packages | Where-Object { $_.guid -eq $build['guid'] } | Select-Object -First 1
    if ($current) {
        $existing = @($current.versions | Where-Object { $_.version -ne $Version })
    }
}

$versions = @(@($entry) + $existing | Sort-Object -Property { [version] $_.version } -Descending)

$package = [ordered]@{
    guid        = $build['guid']
    name        = $build['name']
    description = $build['description']
    overview    = $build['overview']
    owner       = $build['owner']
    category    = $build['category']
}
if ($ImageUrl) { $package['imageUrl'] = $ImageUrl }
$package['versions'] = $versions

$json = ConvertTo-Json -InputObject @($package) -Depth 6
[IO.File]::WriteAllText($ManifestPath, $json + "`n", (New-Object Text.UTF8Encoding($false)))

Write-Host ("Updated {0}: {1} version(s), latest {2} ({3})" -f $ManifestPath, $versions.Count, $versions[0].version, $entry.checksum)
