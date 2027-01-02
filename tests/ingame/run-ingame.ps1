# In-game smoke test for Mouse Aim Flight.
#   Builds the mod and the probe plugin into a private BepInEx folder (the game's own BepInEx\plugins is not
#   touched), starts Nuclear Option straight into a mission with that folder as the BepInEx root (doorstop
#   command line), waits for the probe to finish and prints its log. Screenshots and logs land in
#   tests\ingame\results\run_<timestamp>.
# Needs Steam running and the game closed. ASCII only (Windows PowerShell 5.1 reads scripts in the system code page).
#
# Usage:  powershell -ExecutionPolicy Bypass -File run-ingame.ps1 [-Aircraft Multirole1] [-Mission "<name>"]
#   -Ground              out of a hangar with the engines off: the view before, during and after the start-up sequence
#   -Hud                 the HUD checks instead of the flight: weapon display settings, gun reticle, hit marker
#   -Vortex              rotorcraft: the "VORTEX RING STATE" warning in the F5 view, off and on
#   -Ranges              the ranges of every missile of the game on the HUD of the F5 view against those on the cockpit's HUD:
#                        a high target, a ship, two targets at once, and the moment of a change of weapon or view
#   -Low                 turns low over the sea, from 100 m on (-Altitude): do the wing tips stay clear of it? (-Aircraft, -Speed;
#                        above 230 m/s with more of them, up to nine minutes)
#   -Skim <v1|v2|...>    low over the sea at these speeds (m/s) with the aim lying still on the horizon and a hair below it, after a
#                        dip of the aim, out of a dive and in a turn: does it stay at the height the ground avoidance keeps, or go
#                        up and down like a dolphin? And level at 8 m by the aim: is it left alone there? With flight records
#                        ('170/dive|250': at 170 m/s only the parts with that word in their name)
#                        ('200/beach': from the sea onto land that comes up gently, at three places)
#   -Guard               the key that switches the ground avoidance off and on (P): what it says, when it stays as it was (another
#                        aircraft, the layout editor, a helicopter). Then down with the aim left on the water, which has to end at 5 m,
#                        and at last into a ship with it switched off (-Aircraft, -Speed)
#   -Turns <v1|v2|...>   round and round at these speeds (m/s), the aim always 6 to 50 deg beside the nose, with a shove from the side:
#                        does the aircraft lie still in the turn, or sway from side to side? With flight records ('150/25': only 25 deg)
#   -Runway              down to a runway with the aim over to the right and to the left all the way, three seconds on the
#                        wheels, and up again into a turn: do the wing tips stay clear of the ground? (-Aircraft, -Speed)
#   -Outline             the size and shape of every aircraft in the air, to a file
#   -Size                the size settings of the F5 view's HUD and the free-look sensitivity; with -Ground the sizes
#                        around the start-up sequence
#   -Layout              the HUD layout editor (F11 in the F5 view), with a simulated mouse; with -Ground opened
#                        before the start-up sequence and left open until it is over
#   -Hold                only how the aircraft flies on while the editor is open (a part of -Layout), with flight records
#   -Hills               the editor open with ground ahead: blocks of ground, a hill to climb over and a wall to warn of
#   -Swing               hard pull-ups, flicks of the aim, the editor opened in a dive and a long turn, at -Speed and up to
#                        20 percent more: does the nose swing on afterwards, does the tail flap? With flight records
#   -Replay <record>     with -Swing: first the aim of that flight record (flight_*.csv), twice; "file|from|to", in seconds
#   -Scan <from|to|step> at each of these speeds (m/s) a pull-up and the aim thrown to and fro: does the tail go on fluttering
#                        by itself? Then once more with the game's own controls, for comparison. With flight records
#   -Rolls               in a hard turn the aim jumps back to the nose, 24 times: does it roll to and fro? And how soon does it
#                        get to the bank of the turn? With flight records
#   -OneSided <kg>       with -Rolls: that much more on the right wing, as if only one of a pair of missiles were left
#   -AssistOff           with -Swing, -Scan, -Rolls, -Skim or -Turns: the game's flight assist is switched off; with -Swing at last on again,
#                        in a turn
#   -Heavy               full tanks and the heaviest weapons instead of the aircraft's own loadout
#   -Light               no weapons and little fuel
#   -Extra <folder>      the mods in this folder (.dll, .nobp) are loaded as well, with an aircraft for -Aircraft
#   -Rough               straight and level in the roughest air a mission can have, and at 330 m/s low over the sea, where the
#                        game shakes the air by itself: is the stick quiet? With flight records
#   -Texts               every text of the mod: the right language, and does it fit into the window of the editor?
#   -Language <which>    with this setting in the config file: Auto, English or Chinese
#   -Keep <part>         the arrangement over the end of the game, in three starts: edit; check, with -SeedConfig the
#                        config file that the first one has left in its results folder, and another aircraft and mission;
#                        stock, with the file of the second one. Or menu: only the mission is left and another started.
#                        check with a write-protected file: a start and an editing that cannot save, until it can
#   -RealMouse           with -Layout: also a drag, a wheel step and two clicks of the computer's own mouse, for two
#                        seconds and only while the game's window is in front
#   -ScreenHeight <n>    a window of this height (16:9) before the aircraft is made, instead of the player's setting
#   -KeepSpeed           the throttle keeps -Speed (with -Hold)
#   -SeedConfig <file>   start with this mouseaim.flight.instructor.cfg (an older version's, to check the upgrade)
#                        instead of no config file
param(
    [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
    [string]$Mission = 'Free Flight - Ignus Archipelago',
    [string]$Aircraft = 'Multirole1',
    [int]$Altitude = 2500,
    [int]$Speed = 220,
    [int]$StockSeconds = 0,
    [double]$Throttle = -1,
    [switch]$KeepSpeed,
    [switch]$Ground,
    [switch]$Hud,
    [switch]$Vortex,
    [switch]$Ranges,
    [switch]$Outline,
    [switch]$Low,
    [string]$Skim = '',
    [string]$Turns = '',
    [switch]$Guard,
    [switch]$Runway,
    [switch]$Size,
    [switch]$Layout,
    [switch]$Hold,
    [switch]$Hills,
    [switch]$Swing,
    [string]$Replay = '',
    [string]$Scan = '',
    [switch]$Rolls,
    [double]$OneSided = 0,
    [switch]$AssistOff,
    [switch]$Heavy,
    [switch]$Light,
    [string]$Extra = '',
    [switch]$Rough,
    [switch]$Texts,
    [ValidateSet('', 'Auto', 'English', 'Chinese')]
    [string]$Language = '',
    [ValidateSet('', 'edit', 'check', 'stock', 'menu')]
    [string]$Keep = '',
    [switch]$RealMouse,
    [int]$ScreenHeight = 0,
    [int]$CloseAfter = 900,
    [string]$ModDll = '',
    [string]$SeedConfig = ''
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path -Parent (Split-Path -Parent $here)

if ($Low -and -not $PSBoundParameters.ContainsKey('Altitude')) { $Altitude = 100 }
if ($Replay) {
    if (-not $Swing) { throw '-Replay needs -Swing.' }
    $parts = $Replay -split '\|'
    if ($parts.Count -ne 3) { throw '-Replay is "file|from|to", the times in seconds.' }
    # the game runs in its own folder
    $parts[0] = (Resolve-Path -LiteralPath $parts[0]).ProviderPath
    $Replay = $parts -join '|'
}
if ($Scan -and ($Scan -split '\|').Count -ne 3) { throw '-Scan is "from|to|step", in m/s.' }
if ($OneSided -and -not $Rolls) { throw '-OneSided needs -Rolls.' }
if ($AssistOff -and -not ($Swing -or $Scan -or $Rolls -or $Skim -or $Turns)) { throw '-AssistOff needs -Swing, -Scan, -Rolls, -Skim or -Turns.' }
if (Get-Process -Name NuclearOption -ErrorAction SilentlyContinue) { throw 'Nuclear Option is already running - close it first.' }
if (-not (Get-Process -Name steam -ErrorAction SilentlyContinue)) { throw 'Steam is not running.' }

$root = Join-Path $env:TEMP 'MafProbeRun'
if (Test-Path $root) { Remove-Item -LiteralPath $root -Recurse -Force -Confirm:$false }
$bep = Join-Path $root 'BepInEx'
$plug = Join-Path $bep 'plugins'
New-Item -ItemType Directory -Force (Join-Path $plug 'MouseAimFlight') | Out-Null
New-Item -ItemType Directory -Force (Join-Path $plug 'MafProbe') | Out-Null
Copy-Item (Join-Path $GameDir 'BepInEx\core') $bep -Recurse
if ($Extra) {
    New-Item -ItemType Directory -Force (Join-Path $plug 'Extra') | Out-Null
    Get-ChildItem -LiteralPath $Extra -File | Where-Object { '.dll', '.nobp' -contains $_.Extension } | ForEach-Object { Copy-Item -LiteralPath $_.FullName (Join-Path $plug 'Extra') }
}

if ($SeedConfig) {
    New-Item -ItemType Directory -Force (Join-Path $bep 'config') | Out-Null
    Copy-Item -LiteralPath $SeedConfig (Join-Path $bep 'config\mouseaim.flight.instructor.cfg')
}
if ($Language) {
    New-Item -ItemType Directory -Force (Join-Path $bep 'config') | Out-Null
    $cfg = Join-Path $bep 'config\mouseaim.flight.instructor.cfg'
    $lines = @()
    if (Test-Path $cfg) { $lines = @([System.IO.File]::ReadAllLines($cfg) | Where-Object { $_ -notmatch '^Language = ' }) }
    # a section may be there twice, the file is read line by line
    [System.IO.File]::WriteAllLines($cfg, [string[]]($lines + '' + '[1. General]' + '' + "Language = $Language"))
}
if ($ModDll) { Copy-Item $ModDll (Join-Path $plug 'MouseAimFlight\MouseAimFlight.dll') }
else { & (Join-Path $repo 'plugin\build.ps1') -GameDir $GameDir -OutDir (Join-Path $plug 'MouseAimFlight') }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$managed = Join-Path $GameDir 'NuclearOption_Data\Managed'
$core = Join-Path $GameDir 'BepInEx\core'
$refs = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll', 'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll', 'Rewired_Core.dll', 'Mirage.dll', 'Unity.TextMeshPro.dll') |
    ForEach-Object { Join-Path $managed $_ }
$refs += (Join-Path $core 'BepInEx.dll'), (Join-Path $core '0Harmony.dll')
$refs += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object { $_.FullName }
$probeOut = Join-Path $plug 'MafProbe\MafProbe.dll'
$cscArgs = @('/nologo', '/noconfig', '/nostdlib+', '/target:library', '/optimize+', '/debug-', '/warn:4', '/nowarn:1701,1702', "/out:$probeOut")
foreach ($r in $refs) { $cscArgs += "/reference:$r" }
$cscArgs += (Join-Path $here 'MafProbe.cs'), (Join-Path $here 'MafProbeLayout.cs'), (Join-Path $here 'MafProbeSwing.cs'), (Join-Path $here 'MafProbeTexts.cs'), (Join-Path $here 'MafProbeVortex.cs'), (Join-Path $here 'MafProbeLow.cs'), (Join-Path $here 'MafProbeRunway.cs'), (Join-Path $here 'MafProbeRange.cs'), (Join-Path $here 'MafProbeSkim.cs'), (Join-Path $here 'MafProbeTurn.cs'), (Join-Path $here 'MafProbeBeach.cs'), (Join-Path $here 'MafProbeGuard.cs')
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc (probe) failed with exit code $LASTEXITCODE" }

# Somebody may be working at the computer meanwhile: the window in front now gets the focus back (MafProbe.StayBehind).
$front = 0
if (-not $RealMouse) {
    Add-Type -Namespace MafProbe -Name Win -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();'
    $front = [MafProbe.Win]::GetForegroundWindow().ToInt64()
}

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$out = Join-Path $here "results\run_$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
[System.IO.File]::WriteAllLines((Join-Path $plug 'MafProbe\RUN_TEST.flag'), [string[]]@($out, "aircraft=$Aircraft", "altitude=$Altitude", "speed=$Speed", "stockSeconds=$StockSeconds", ("throttle=" + $Throttle.ToString([System.Globalization.CultureInfo]::InvariantCulture)), ("keepSpeed=" + [int][bool]$KeepSpeed), ("ground=" + [int][bool]$Ground), ("hud=" + [int][bool]$Hud), ("vortex=" + [int][bool]$Vortex), ("ranges=" + [int][bool]$Ranges), ("outline=" + [int][bool]$Outline), ("low=" + [int][bool]$Low), "skim=$Skim", "turns=$Turns", ("guard=" + [int][bool]$Guard), ("runway=" + [int][bool]$Runway), ("size=" + [int][bool]$Size), ("layout=" + [int][bool]$Layout), ("hold=" + [int][bool]$Hold), ("hills=" + [int][bool]$Hills), ("swing=" + [int][bool]$Swing), ("rolls=" + [int][bool]$Rolls), "replay=$Replay", "scan=$Scan", ("assistOff=" + [int][bool]$AssistOff), ("heavy=" + [int][bool]$Heavy), ("light=" + [int][bool]$Light), ("oneSided=" + $OneSided.ToString([System.Globalization.CultureInfo]::InvariantCulture)), ("extra=" + [int][bool]$Extra), ("rough=" + [int][bool]$Rough), ("texts=" + [int][bool]$Texts), "language=$Language", "keep=$Keep", ("realMouse=" + [int][bool]$RealMouse), "front=$front", "screen=$ScreenHeight"))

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
