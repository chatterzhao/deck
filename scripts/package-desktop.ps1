param(
    [Parameter(Mandatory = $true)]
    [string]$DeckPath,
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$isWindows = $env:OS -eq "Windows_NT"
$root = Split-Path -Parent $PSScriptRoot
$desktop = Join-Path $root "desktop"
$configuration = $Configuration.ToLowerInvariant()

if (-not (Test-Path $DeckPath)) {
    throw "Deck CLI not found: $DeckPath"
}

Push-Location $desktop
try {
    $hostLine = rustc -vV | Where-Object { $_ -like "host: *" }
    $triple = $hostLine.Substring(6).Trim()
    $extension = if ($isWindows) { ".exe" } else { "" }
    $sidecarDirectory = Join-Path $desktop "src-tauri\bin"
    New-Item -ItemType Directory -Force -Path $sidecarDirectory | Out-Null
    Copy-Item $DeckPath (Join-Path $sidecarDirectory "deck-$triple$extension") -Force

    npm ci
    npm test
    npm run build
    npx tauri build --configuration $configuration
} finally {
    Pop-Location
}

$binaryName = if ($isWindows) { "deck-desktop.exe" } else { "deck-desktop" }
$bundleDir = Join-Path $desktop "src-tauri\target\$configuration\bundle"
$targets = if ($isWindows) { @("nsis", "msi") } else { @("app", "dmg", "deb", "rpm") }
foreach ($target in $targets) {
    $candidate = Join-Path $bundleDir $target
    if (Test-Path $candidate) {
        Get-ChildItem $candidate -Recursive -File | Where-Object { $_.Name -eq $binaryName } | ForEach-Object {
            Copy-Item $DeckPath (Join-Path $_.DirectoryName "deck$([IO.Path]::GetExtension($DeckPath))") -Force
        }
    }
}

Write-Host "Desktop package complete. Deck CLI copied next to bundled executables."
