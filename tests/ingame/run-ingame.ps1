# In-game smoke test for Mouse Aim Flight.
#   Builds the mod and the probe plugin into a private BepInEx folder (the game's own BepInEx\plugins is not
#   touched), starts Nuclear Option straight into a mission with that folder as the BepInEx root (doorstop
#   command line), waits for the probe to finish and prints its log. Screenshots and logs land in
#   tests\ingame\results\run_<timestamp>.
# Needs Steam running and the game closed. ASCII only (Windows PowerShell 5.1 reads scripts in the system code page).
#
# Usage:  powershell -ExecutionPolicy Bypass -File run-ingame.ps1 [-Aircraft Multirole1] [-Mission "<name>"]
param(
    [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
    [string]$Mission = 'Free Flight - Ignus Archipelago',
    [string]$Aircraft = 'Multirole1',
    [int]$Altitude = 2500,
    [int]$Speed = 220,
    [int]$StockSeconds = 0,
    [double]$Throttle = -1,
    [switch]$Ground,
    [switch]$Hud,
    [int]$CloseAfter = 600,
    [string]$ModDll = ''
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path -Parent (Split-Path -Parent $here)

if (Get-Process -Name NuclearOption -ErrorAction SilentlyContinue) { throw 'Nuclear Option is already running - close it first.' }
if (-not (Get-Process -Name steam -ErrorAction SilentlyContinue)) { throw 'Steam is not running.' }

$root = Join-Path $env:TEMP 'MafProbeRun'
if (Test-Path $root) { Remove-Item -LiteralPath $root -Recurse -Force -Confirm:$false }
$bep = Join-Path $root 'BepInEx'
$plug = Join-Path $bep 'plugins'
New-Item -ItemType Directory -Force (Join-Path $plug 'MouseAimFlight') | Out-Null
New-Item -ItemType Directory -Force (Join-Path $plug 'MafProbe') | Out-Null
Copy-Item (Join-Path $GameDir 'BepInEx\core') $bep -Recurse

if ($ModDll) { Copy-Item $ModDll (Join-Path $plug 'MouseAimFlight\MouseAimFlight.dll') }
else { & (Join-Path $repo 'plugin\build.ps1') -GameDir $GameDir -OutDir (Join-Path $plug 'MouseAimFlight') }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$managed = Join-Path $GameDir 'NuclearOption_Data\Managed'
$core = Join-Path $GameDir 'BepInEx\core'
$refs = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll', 'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll', 'Rewired_Core.dll', 'Mirage.dll') |
    ForEach-Object { Join-Path $managed $_ }
$refs += (Join-Path $core 'BepInEx.dll'), (Join-Path $core '0Harmony.dll')
$refs += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object { $_.FullName }
$probeOut = Join-Path $plug 'MafProbe\MafProbe.dll'
$cscArgs = @('/nologo', '/noconfig', '/nostdlib+', '/target:library', '/optimize+', '/debug-', '/warn:4', '/nowarn:1701,1702', "/out:$probeOut")
foreach ($r in $refs) { $cscArgs += "/reference:$r" }
$cscArgs += (Join-Path $here 'MafProbe.cs')
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc (probe) failed with exit code $LASTEXITCODE" }

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$out = Join-Path $here "results\run_$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
[System.IO.File]::WriteAllLines((Join-Path $plug 'MafProbe\RUN_TEST.flag'), [string[]]@($out, "aircraft=$Aircraft", "altitude=$Altitude", "speed=$Speed", "stockSeconds=$StockSeconds", ("throttle=" + $Throttle.ToString([System.Globalization.CultureInfo]::InvariantCulture)), ("ground=" + [int][bool]$Ground), ("hud=" + [int][bool]$Hud)))

# what the run would otherwise change: Unity's own window settings and the recent-missions list
$regKey = 'Software\Shockfront\NuclearOption'
$saved = @{}
$k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($regKey)
if ($k) {
    foreach ($n in $k.GetValueNames()) { if ($n -like 'Screenmanager*') { $saved[$n] = @($k.GetValue($n), $k.GetValueKind($n)) } }
    $k.Close()
}
$recent = Join-Path $env:USERPROFILE 'AppData\LocalLow\Shockfront\NuclearOption\recent_missions.json'
$recentBackup = $null
if (Test-Path $recent) { $recentBackup = [System.IO.File]::ReadAllBytes($recent) }

$preloader = Join-Path $bep 'core\BepInEx.Preloader.dll'
$gameArgs = @('-mission', ('"' + $Mission + '"'), '-state', 'SinglePlayer', '-socket', 'Offline', '-autoHost', '-closeafter', "$CloseAfter",
              '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720',
              '--doorstop-enabled', 'true', '--doorstop-target-assembly', ('"' + $preloader + '"'))
$proc = Start-Process -FilePath (Join-Path $GameDir 'NuclearOption.exe') -ArgumentList $gameArgs -WorkingDirectory $GameDir -PassThru
"started pid $($proc.Id) at $(Get-Date -Format T); output folder: $out"

$result = 'unknown'
try {
    $start = Get-Date
    $done = Join-Path $out 'DONE.txt'
    $doneSeen = $null
    while ($true) {
        Start-Sleep -Seconds 3
        $el = ((Get-Date) - $start).TotalSeconds
        $proc.Refresh()
        if ($proc.HasExited) {
            # a relaunch through Steam would show up as a new process
            $other = Get-Process -Name NuclearOption -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($other -and $el -lt 90) { $proc = $other; "game was relaunched as pid $($proc.Id)"; continue }
            $result = "game exited after $([int]$el) s"
            break
        }
        if (Test-Path $done) {
            if (-not $doneSeen) { $doneSeen = Get-Date }
            elseif (((Get-Date) - $doneSeen).TotalSeconds -gt 30) {
                $result = 'probe done, game did not close by itself - stopped it'
                Stop-Process -Id $proc.Id -Force
                break
            }
            continue
        }
        if ($el -gt 300 -and -not (Test-Path (Join-Path $out 'probe.log'))) {
            $result = 'probe never started - stopped the game'
            Stop-Process -Id $proc.Id -Force
            break
        }
        if ($el -gt ($CloseAfter + 60)) {
            $result = 'timeout - stopped the game'
            Stop-Process -Id $proc.Id -Force
            break
        }
    }
}
finally {
    Start-Sleep -Seconds 3
    try {
        $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($regKey, $true)
        if ($k) {
            foreach ($n in $saved.Keys) { $k.SetValue($n, $saved[$n][0], $saved[$n][1]) }
            $k.Close()
        }
    } catch { "could not restore window settings: $_" }
    try { if ($recentBackup) { [System.IO.File]::WriteAllBytes($recent, $recentBackup) } } catch { "could not restore recent missions: $_" }
    foreach ($f in @('LogOutput.log', 'config\mouseaim.flight.instructor.cfg')) {
        try { Copy-Item (Join-Path $bep $f) $out -Force } catch { }
    }
    try { Get-ChildItem (Join-Path $bep 'MouseAimFlight') -Filter 'flight_*.csv' -ErrorAction Stop | Copy-Item -Destination $out -Force } catch { }
    try { Copy-Item (Join-Path $env:USERPROFILE 'AppData\LocalLow\Shockfront\NuclearOption\Player.log') (Join-Path $out 'Player.log') -Force } catch { }
}
"RESULT: $result"
"output folder: $out"
if (Test-Path (Join-Path $out 'probe.log')) { Get-Content (Join-Path $out 'probe.log') }
