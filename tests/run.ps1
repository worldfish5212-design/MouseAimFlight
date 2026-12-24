# Builds and runs the offline closed-loop checks of the instructor (no game needed).
#   powershell -ExecutionPolicy Bypass -File tests\run.ps1
#   powershell -ExecutionPolicy Bypass -File tests\run.ps1 trace "down 60"     (step-by-step trace of one case)
# ASCII-only on purpose: Windows PowerShell 5.1 reads scripts without a BOM in the system code page.
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$SimArgs)
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
$exe = Join-Path $out 'InstructorSim.exe'
$src = @(
    (Join-Path $PSScriptRoot 'UnityEngineStub.cs'),
    (Join-Path $PSScriptRoot 'InstructorSim.cs'),
    (Join-Path $PSScriptRoot 'CalibratedModel.cs'),
    (Join-Path $PSScriptRoot 'F4EModel.cs'),
    (Join-Path $PSScriptRoot 'PB22Model.cs'),
    (Join-Path $PSScriptRoot 'F16Model.cs'),
    (Join-Path $PSScriptRoot 'AgileModel.cs'),
    (Join-Path $PSScriptRoot 'Airframe.cs'),
    (Join-Path $PSScriptRoot 'F4ETests.cs'),
    (Join-Path $PSScriptRoot 'HeloModel.cs'),
    (Join-Path $PSScriptRoot 'HudArrangementTests.cs'),
    (Join-Path $PSScriptRoot 'LevelHoldTests.cs'),
    (Join-Path $PSScriptRoot 'PitchSwingTests.cs'),
    (Join-Path $PSScriptRoot 'QuickRollTests.cs'),
    (Join-Path $PSScriptRoot 'LangTests.cs'),
    (Join-Path $root 'plugin\src\Instructor.cs'),
    (Join-Path $root 'plugin\src\HudArrangement.cs'),
    (Join-Path $root 'plugin\src\LevelHold.cs'),
    (Join-Path $root 'plugin\src\GroundAhead.cs'),
    (Join-Path $root 'plugin\src\Lang.cs')
)
& $csc /nologo /target:exe /optimize+ /warn:3 "/out:$exe" @src
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
& $exe @SimArgs
exit $LASTEXITCODE
