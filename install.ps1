# Installs (or with -Uninstall removes) the Mouse Aim Flight plugin in the game's BepInEx folder.
#   powershell -ExecutionPolicy Bypass -File install.ps1 [-GameDir "<Nuclear Option folder>"] [-Uninstall]
# ASCII-only on purpose: Windows PowerShell 5.1 reads scripts without a BOM in the system code page.
param(
    [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'dist\MouseAimFlight\MouseAimFlight.dll'
$plugins = Join-Path $GameDir 'BepInEx\plugins'
$dst = Join-Path $plugins 'MouseAimFlight'

if (-not (Test-Path $plugins)) { throw "BepInEx plugins folder not found: $plugins" }
if (Get-Process -Name 'NuclearOption' -ErrorAction SilentlyContinue) { throw 'Nuclear Option is running. Close the game first.' }

if ($Uninstall) {
    if (Test-Path $dst) {
        Remove-Item -LiteralPath $dst -Recurse -Force
        "Removed $dst"
    } else {
        "Nothing to remove: $dst does not exist."
    }
    "Stock controls are back. (The settings file BepInEx\config\mouseaim.flight.instructor.cfg is kept.)"
    return
}

if (-not (Test-Path $src)) { throw "Build output not found: $src. Run plugin\build.ps1 first." }
New-Item -ItemType Directory -Force $dst | Out-Null
Copy-Item $src (Join-Path $dst 'MouseAimFlight.dll') -Force
"Installed MouseAimFlight.dll to $dst"
