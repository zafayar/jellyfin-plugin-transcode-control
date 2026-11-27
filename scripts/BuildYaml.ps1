# Shared helpers for build.ps1 and scripts/update-manifest.ps1. Dot-source this file.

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

function Get-PackageFileName([hashtable] $BuildYaml, [string] $Version) {
    # File names without spaces: GitHub rewrites spaces in release asset names, which would break the
    # download URL in the Jellyfin manifest.
    $slug = ($BuildYaml['name'].ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
    return '{0}_{1}.zip' -f $slug, $Version
}

function Get-VersionChangelog([hashtable] $BuildYaml, [string] $Version) {
    # build.yaml keeps one changelog with "<version>: text" entries; return the entry for $Version.
    $changelog = [string] $BuildYaml['changelog']
    $pattern = '(?s)(?:^|\s)' + [regex]::Escape($Version) + ':\s*(.*?)(?=\s+\d+\.\d+\.\d+\.\d+:|$)'
    $match = [regex]::Match($changelog, $pattern)
    if ($match.Success) { return $match.Groups[1].Value.Trim() }
    return $changelog.Trim()
}
