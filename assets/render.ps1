<#
.SYNOPSIS
    Re-renders the PNG artwork from the SVG sources using headless Microsoft Edge or Google Chrome.

.DESCRIPTION
    thumb.png (1280x720) is the image Jellyfin shows on the plugin card in the dashboard
    (shipped next to the DLL and referenced by meta.json "imagePath").
    icon.png (512x512, transparent) is used for the README and anywhere a square logo is needed.
    Run this after editing icon.svg or thumb.svg and commit the PNGs.
#>
[CmdletBinding()]
param([string] $Browser)

$ErrorActionPreference = 'Stop'

if (-not $Browser) {
    $Browser = @(
        "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
        "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
        "$env:ProgramFiles\Google\Chrome\Application\chrome.exe",
        '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/microsoft-edge',
        '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if (-not $Browser) { throw 'No Chromium-based browser found; pass -Browser <path>.' }

$targets = @(
    @{ Svg = 'thumb.svg'; Png = 'thumb.png'; Width = 1280; Height = 720 },
    @{ Svg = 'icon.svg'; Png = 'icon.png'; Width = 512; Height = 512 }
)

$profileDir = Join-Path ([IO.Path]::GetTempPath()) ('tc-render-' + [guid]::NewGuid())
try {
    foreach ($t in $targets) {
        $svg = Join-Path $PSScriptRoot $t.Svg
        $png = Join-Path $PSScriptRoot $t.Png
        $uri = ([Uri] (Resolve-Path $svg).Path).AbsoluteUri
        if (Test-Path $png) { Remove-Item -Force $png }
        & $Browser --headless=new --disable-gpu --hide-scrollbars --no-first-run "--user-data-dir=$profileDir" `
            --default-background-color=00000000 --force-device-scale-factor=1 `
            "--window-size=$($t.Width),$($t.Height)" "--screenshot=$png" $uri 2>&1 | Out-Null
        $deadline = (Get-Date).AddSeconds(20)
        while (-not (Test-Path $png) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
        if (-not (Test-Path $png)) { throw "Rendering $($t.Svg) failed." }
        Write-Host ("{0} -> {1} ({2:N0} bytes)" -f $t.Svg, $t.Png, (Get-Item $png).Length)
    }
}
finally {
    if (Test-Path $profileDir) { Remove-Item -Recurse -Force $profileDir -ErrorAction SilentlyContinue }
}
