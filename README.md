# Mouse Aim Flight — War Thunder style mouse aim for Nuclear Option

> **Beta.** This is a test release. Expect rough edges on aircraft that have not been tuned yet, and please report problems (see [Reporting problems](#reporting-problems)).
>
> 中文说明见 [README.zh-CN.md](README.zh-CN.md).

A [BepInEx 5](https://github.com/BepInEx/BepInEx) plugin for **Nuclear Option** that adds War Thunder style **mouse aim** flight controls: you point the camera with the mouse, and a "virtual instructor" flies the aircraft toward that direction.

The control law follows the method described in Gaijin's patent family *System and Method for Simulated Aircraft Control Through Desired Direction of Flight* (US8770979B2, US9011152B2, US9858830B2, EP2642467A1): the player only gives a *desired direction of flight*, and the instructor computes aileron, elevator and rudder inputs from a **predicted** attitude of the aircraft.

The mod only writes the pilot's stick inputs. Everything after that — the game's fly-by-wire, auto-trim and networking — is untouched. It is purely client-side and behaves like a different input device, so it also works in multiplayer.

## Features

- **War Thunder style third-person view (F5)** — the camera follows the mouse. The white **aim circle** is where you want to fly; the green **nose cross** is where the nose currently points. The game's own flight HUD (altitude, speed, G, heading, weapons and ammo, countermeasures, RWR, target boxes) and the minimap stay on screen. By default the HUD is fixed to the screen centre and kept upright.
- **Cockpit mouse aim** — in first person the view follows the mouse and the aircraft follows the view.
- **Stock views untouched** — the game's view cycle (**L**) still works as before. If you switch to another view while mouse aim is on, the aircraft keeps flying toward the last aim direction.
- **Control toggle (I)** — switch between mouse aim and the stock flight controls at any time.
- **Helicopters** — mouse aim works for helicopters too: the instructor handles cyclic and pedals, you keep the collective (throttle).
- **Free look** (hold Left Alt), **view lock** (H), and **manual override** — touching the keyboard or a joystick axis takes over that axis instantly. Throttle is always yours.
- **Protections** — ground avoidance (keeps at least 5 m by default, and stays out of the way when you aim at a ground target), AoA protection (uses the aircraft's own FBW AoA limit), **G-LOC protection** based on the game's blood-pressure model, and wingtip clearance near the ground.
- **G effects in F5 view** — the screen dims and narrows as blood pressure drops, instead of an unannounced blackout.
- **Flight recorder (F10)** — saves the last 60 s of attitude, rates, instructor output and FBW output to CSV for tuning.

## Requirements

- **Nuclear Option 0.35 or later** (Steam, Windows) — the update that moved the game to Unity 6. On game 0.34.x use [Mouse Aim Flight 1.4.0](../../releases/tag/v1.4.0); 1.5.0 and later do not load on the old game.
- **BepInEx 5** (x64, Mono) installed in the game folder. If you already use other Nuclear Option mods, you most likely have it.
- Optional: **BepInEx ConfigurationManager**, to change settings in-game with **F1**.

## Installation

1. Install BepInEx 5 into the Nuclear Option folder if you haven't already, and start the game once so that `BepInEx\plugins` is created.
2. Download `MouseAimFlight-<version>.zip` from the [Releases](../../releases) page.
3. **Close the game**, then extract the zip **into the Nuclear Option game folder** (the folder that contains `NuclearOption.exe`). You should end up with:

   ```
   Nuclear Option\BepInEx\plugins\MouseAimFlight\MouseAimFlight.dll
   ```

   The default Steam location is `C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option`. You can find yours via Steam → right-click the game → *Manage* → *Browse local files*.
4. Start the game and take off. Mouse aim is on by default; press **F5** for the third-person view.

To check that it loaded, look for a line like `Mouse Aim Flight 1.5.1: 14/14 patches applied` in `BepInEx\LogOutput.log`.

### Updating

Close the game and overwrite `MouseAimFlight.dll` with the new one. Your settings are kept. When a new version changes the meaning of a setting, that setting is reset to its new default automatically.

### Uninstalling

Delete the folder `BepInEx\plugins\MouseAimFlight`. Optionally also delete the settings file `BepInEx\config\mouseaim.flight.instructor.cfg`.

If you cloned the repository instead, you can use the script (game closed):

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
```

## Controls

| Key | Action | Setting |
|---|---|---|
| **I** | Toggle flight control: mouse aim ⇄ stock controls (view is unchanged) | `1. General / ToggleKey` |
| **F5** | Enter / leave the War Thunder style third-person view (with game HUD and minimap) | `2. View / ThirdPersonKey` |
| **L** (game's "Switch view") | Stock view cycle, unchanged; in F5 view, L returns to the cockpit | game key bindings |
| **Hold Left Alt** (or the game's Free Look binding) | Free look: flight direction is locked, the mouse only turns the camera | `2. View / FreeLookKey` |
| **H** | View lock on / off: the camera stops following the mouse and the aim circle moves on screen | `2. View / ViewLockKey`, `ViewLockHold`, `ViewLockMode` |
| Numpad 5 (game's "Center") | Reset the aim direction to where the nose points | `2. View / CenterRecentersAim` |
| Mouse wheel / PageUp / PageDown | Third-person camera distance (as stock) | |
| W/S, A/D, Q/E, joystick | Temporarily take over pitch / roll / yaw. While you pull or push yourself the instructor keeps the bank once the nose is near or past the circle, so the aircraft simply turns on | `6. Instructor / ManualOverrideDeadzone`, `ManualPitchHoldsBank` |
| **F10** | Save the last 60 s to `BepInEx\MouseAimFlight\flight_*.csv` | `5. HUD / RecorderKey` |

Default keys avoid ones used by the game and by common mods (V is the game's "next countermeasure", F1 is ConfigurationManager, etc.). All keys and parameters can be changed live with **F1** (ConfigurationManager) or in `BepInEx\config\mouseaim.flight.instructor.cfg`.

> Note: the setting descriptions inside the config file are currently in Chinese. The setting names are in English and are listed in this README.

## How to fly

- **Take-off** — leave the mouse still (circle on the runway heading) and add throttle. Once you have speed, move the mouse up a little to rotate.
- **Turning** — drag the circle where you want to go. Small offsets give a gentle coordinated turn; large offsets bank hard and pull. There are no thresholds that make it switch back and forth.
- **Low flying** — put the circle on the horizon to hold altitude. Ground avoidance only stops unintended sinking (e.g. a steep turn at low level) and keeps at least 5 m (`GroundClearance`).
- **Ground attack / kamikaze drones** — if your aim line hits the ground within 3 km (`GroundAimYieldDistance`), the mod assumes you mean it and ground avoidance does not pull up. The status line shows `AIM ON GROUND - NO AUTO PULL-UP`. Lift the circle after the attack!
- **High-G manoeuvres** — the instructor limits the pull when your blood pressure starts dropping (`GLocProtection`); the status line shows `G LIMIT`. At the aircraft's angle-of-attack limit it holds that angle (status line `AOA LIMIT`) — pulling harder with the keyboard there only bleeds speed.
- **Tightening a turn with the keyboard** — holding pitch-up overrides the instructor's pitch (and its G and AoA limits). Let go before the nose reaches the circle; if you hold on, the aircraft keeps turning past it and comes back when you release.
- **Diving** — if the target is a little below the nose (< 25°) it pushes over; steeper, it rolls inverted, pulls down and rolls upright again once the flight path has come round (the nose gets there first; it stays inverted for a moment with the nose already on the circle).
- **Level flight** — the instructor aims the *nose*, not the velocity vector. To hold altitude, keep the circle slightly above the horizon.
- **Landing** — ground avoidance is disabled with the gear down. Put the circle on the runway and lift it a little before touchdown to flare.
- **Looking around** — hold Left Alt, or press L for a stock view; the aircraft keeps its heading.
- **Fly yourself** — press I to return to stock controls. The F5 HUD and minimap stay available.
- **Helicopters** — collective (throttle) controls climb and descent; the mouse controls direction. Circle on the horizon = hover / hold, below = nose down and fly forward (up to 30°), above = nose up and slow down. Sideways: hover turns on the spot, in forward flight it banks into a coordinated turn. When the game's auto-hover is on, the instructor hands over control.

## Reporting problems

If an aircraft wobbles, feels sluggish, or does something unexpected:

1. Press **F10** within a few seconds after it happens. This saves the last 60 s of flight.
2. Open an [issue](../../issues) and attach the `flight_*.csv` from `BepInEx\MouseAimFlight\`, together with the aircraft type and what you were doing.

The record contains attitude, rates, AoA, G, aim direction, the instructor's internal values, your keyboard/joystick input, what the mod wrote, and the control-surface commands after the game's FBW, plus the aircraft's FBW parameters. With it the controller can be tuned against the real aircraft instead of an offline model.

## Tuning

Turn on `5. HUD / DebugOverlay` in F1 to see live values. Common adjustments:

| Symptom | Try |
|---|---|
| Too slow to respond | Increase `PitchGain` / `RollGain`, or reduce `LeadTime` |
| Always lagging behind a crossing target | Increase `AimRateFeedForward` (max 1.5) or `AimLeadTime` (0.3 → 0.5), or reduce `FineAimAngle` or `AimPersistence` |
| Nose bobbing / wings rocking after small, quick mouse moves | Increase `AimPersistence` (0.5 → 0.8) |
| Rocking side to side in fast dives / fine aiming | Increase `FineAimAngle` (3 → 4–6) or reduce `TurnSpeedCap` (1.2 → 1.0) |
| Nose swinging left and right at high speed | Increase `RollRateTau` (0.5 → 0.8) |
| Tail twitching / airframe buzzing in pitch at high speed | Increase `PitchSmoothing` (0.05 → 0.1) or reduce `PitchLeadFbw` |
| Nose nodding / tail, canards or nozzles flapping in a hard turn (`AOA LIMIT` shown) | Reduce `7. Protection / AoAHoldGain` (2.5 → 1.5) or `6. Instructor / PitchRateSlew` (1.2 → 0.8) |
| Aircraft keeps turning past the circle while I hold pitch-up | That is `ManualPitchHoldsBank`; turn it off for the old behaviour (it then rolls around the circle) |
| Small lateral corrections too slow | Increase `TurnGain` (0.6 → 1) or `YawGain` |
| Nose bobbing / overshooting in pitch | Increase `LeadTime` or `PitchDamping`, or reduce `PitchGain` |
| Rolling back and forth / overshooting bank | Reduce `RollGain`, or reduce `RollStopMargin` / increase `RollLagTime`; keep `LearnRollAuthority` on |
| Rocking after lift-off | Increase `WingtipClearance` or reduce `RollGain` |
| Large aircraft losing altitude in turns | Keep `SlowRollBankLimit` and `LearnRollAuthority` on |
| Nose swinging during the take-off roll | Reduce `GroundYawGain` or increase `GroundYawSmoothing` |
| Whole aircraft jittering | Increase `RateFilterTime` (0.06 → 0.1); keep `AngularAccelWeight = 0` |
| Mouse too sensitive / not sensitive enough | `3. Mouse / Sensitivity` |
| Ground avoidance gets in the way at low level | Reduce `GroundClearance` / `GroundMargin`, or turn off `GroundAvoidance` |
| Want auto pull-up even when aiming at the ground | `GroundAimYieldDistance = 0` |
| G limit feels too early | Turn off `GLocProtection` |
| Helicopter turns slowly / wobbles in hover | `8. Helicopter / HeadingGain`, `AttitudeGain` |
| Helicopter wobbles in forward flight | `8. Helicopter / TrackGain`, `AttitudeLead`, `MaxBank` |
| Joystick noise counted as manual override | Increase `ManualOverrideDeadzone` |
| F5 HUD should follow the nose / be stock | `2. View / ThirdPersonHudLayout` = `Upright` / `Stock` |
| No G dimming in F5 view | `2. View / ThirdPersonGEffects = false` |

## Compatibility and known limitations

- Default parameters are calibrated from F-4E, PB-22, F-16, FS-20, KR-67 and SAH-46 flight records. Other aircraft learn their roll response in flight, but may still need tuning — flight records are very welcome.
- Mods that replace an aircraft's flight-control system (the game's `ControlsFilter`) change how it answers the stick. The instructor copes (it works from measured angle of attack, g and roll response), but tell us about such mods when reporting a problem.
- Tilt-rotor and other VTOL types are treated as fixed-wing aircraft.
- With TrackIR / Tobii head tracking, the cockpit view keeps head tracking and mouse aim works only in the F5 view.
- Game 0.35 has two HUDs: the new cockpit HUD (projected in the cockpit, the default) and the classic screen HUD of earlier versions. The game draws the cockpit HUD only in the cockpit view, so while the F5 view is on the mod switches the game to its classic HUD and switches back when you leave the view. With `2. View / ThirdPersonGameHud = false` nothing is switched and the F5 view has no game HUD. After spawning on the ground the classic HUD appears in the F5 view only once the cockpit start-up sequence (it begins with the first throttle input and takes a few seconds) has finished; before that the game has not started its HUD at all. A radar or jamming warning icon, or a missile's notch indicator, that appears just before a view switch may keep its old form (or be missing) until it expires.
- A few things exist only on the cockpit HUD, or only work in the cockpit view, and are absent in the F5 view: the terrain-warning flash (the warning sound still plays), the targeting-camera picture, the marks on vehicles under a hold order, and free aiming of a manually controlled turret (a selected target is tracked in any view). The EW-25's classic HUD has no approach angle-of-attack indexer.
- Client-side only; other players don't need the mod.

## Building from source

The plugin is built with the C# compiler that ships with Windows (.NET Framework 4.x `csc.exe`, C# 5) — no Visual Studio or .NET SDK needed. It references the game's assemblies and BepInEx, so the game and BepInEx must be installed.

```powershell
powershell -ExecutionPolicy Bypass -File plugin\build.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option"
```

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option"
```

`-GameDir` can be omitted if the game is in the default Steam location. The build writes `dist\MouseAimFlight\MouseAimFlight.dll`; `install.ps1` copies it into `BepInEx\plugins\MouseAimFlight`.

### Offline tests

`tests/` contains closed-loop tests that compile the **same** `Instructor.cs` against a Unity math stub and fly it on simplified flight models built from the game's FBW code and fitted to real flight records (F-4E, PB-22, F-16, FS-20, SAH-46). They check signs, convergence, overshoot, tracking lag, noise rejection, ground avoidance, AoA and G-LOC protection and helicopter behaviour, and replay recorded flights.

```powershell
powershell -ExecutionPolicy Bypass -File tests\run.ps1
```

`tests\run.ps1 replay <csv> [start end]` replays a flight record's stick inputs into the F-4E model; `tests\run.ps1 trace <test>` prints per-frame data for one test.

### In-game smoke test

`tests\ingame\run-ingame.ps1` checks the mod against the installed game (Steam running, game closed). It builds the mod and a small test plugin into a private BepInEx folder under `%TEMP%` — the game's own `BepInEx\plugins` is not touched — starts the game straight into a free-flight mission, spawns an aircraft in the air, flies it on the instructor (level, two turns, a dive and recovery), goes through the cockpit view, the F5 view with each HUD layout, Switch View and the stock chase view, and writes a log, screenshots and a flight record to `tests\ingame\results\run_<time>`. About 90 seconds. `-Aircraft <prefab name>` picks another aircraft (`AttackHelo1`, `Fighter1`, `SmallFighter1`, `QuadVTOL1` …; for rotorcraft add `-Altitude 300 -Speed 20`). `-Ground` runs the other scenario instead: the aircraft comes out of a hangar the way the game spawns it, and the F5 view is checked before, during and after the cockpit start-up sequence. `-Hud` runs the HUD checks instead: the three settings of the game's weapons display in the cockpit and in the F5 view, the gun reticle with every HUD layout, and the gun hit markers.

```powershell
powershell -ExecutionPolicy Bypass -File tests\ingame\run-ingame.ps1
```

## How it works (short version)

Every physics frame (`Instructor.cs`):

1. Start from the current (filtered) angular rate and attitude, and step them forward `LeadTime` seconds to get a **predicted attitude** (patent steps 401–403, 408–410).
2. Transform the desired direction into the body frame of that predicted attitude (step 404).
3. **Ailerons** roll the lift vector toward the target (405), **elevator** pulls the target into the nose (406), **rudder** handles the last few degrees (407).

Using the predicted attitude acts as built-in damping: when the aircraft is already rotating toward the target, the predicted error is small and the inputs come off early. On top of the patent, the mod adds a continuous lift-vector bank law with gravity compensation, roll-rate requests with stopping distance, online estimation of each aircraft's roll response, speed-scheduled gains, aim lead for moving targets, ground avoidance, AoA and G-LOC protection, and per-axis manual override. Full details (in Chinese) are in [README.zh-CN.md](README.zh-CN.md).

## Repository layout

| Path | Contents |
|---|---|
| `plugin/src/Instructor.cs` | The instructor (control laws); no game dependencies, testable offline |
| `plugin/src/MouseAimController.cs` | Mouse input, control toggle, F5 view, cockpit view, HUD markers, manual override |
| `plugin/src/FlightRecorder.cs` | Flight recorder |
| `plugin/src/Patches.cs` | Harmony patches |
| `plugin/src/Settings.cs` | All settings (including migration of old configs) |
| `plugin/src/Plugin.cs` | BepInEx entry point |
| `plugin/build.ps1` | Build script |
| `install.ps1` | Install / uninstall script |
| `tests/` | Offline closed-loop tests and calibrated aircraft models |
| `tests/ingame/` | In-game smoke test (test plugin + runner script) |
| `tests/data/` | Flight records used for calibration and replay |

## Changelog

**1.5.1** — F5 view HUD fixes. Needs game 0.35 or later.

- **EW-25: flight data in the F5 view.** Speed, angle of attack, Mach and g, climb rate and altitude, fuel, throttle and nozzle angle were missing in the F5 view. The game's classic-HUD layout for the EW-25 sits half a screen away from the HUD centre, so the whole set ended up beyond the top-right corner of the screen (it goes unnoticed in the game itself, where the cockpit HUD draws these blocks). The F5 view now holds such a block set on the HUD centre, as on every other aircraft, and puts it back when the view ends. Modded aircraft built on the EW-25 get the same treatment.
- **Selected weapon in the F5 view.** The game's HUD setting for the weapons display has three positions: on the HUD, in the top-right corner panel (the default), or hidden. "On the HUD" means the cockpit HUD, which the game draws only in the cockpit view, so with that choice the F5 view showed neither the selected weapon nor the countermeasures. The F5 view now switches the corner panel on for as long as it lasts. With the display set to hidden it stays hidden.
- **No nose cross while a gun is selected.** The game's translucent gun reticle marks where the gun — the nose — points, and the mod's green nose cross sat on top of it. With a gun selected the cross is no longer drawn (with the gear down the game shows its own nose symbol instead of the reticle). Other weapons: as before.
- **Gun hit markers and the hit sound in the F5 view.** The game's classic HUD, which the F5 view uses, marks a gun hit on the target and plays the hit sound only in the cockpit view; the F5 view now gets both (the classic HUD's marker, the same sound, the same "show hit markers" game setting). With `ThirdPersonGameHud` off the F5 view has no game HUD and therefore no marker; the sound still plays. Other outside views are unchanged.
- In-game test: `-Hud` runs the HUD checks (where each aircraft's HUD blocks sit, the three weapons-display settings in the cockpit and in the F5 view, the gun reticle in every HUD layout, hit markers).

**1.5.0** — Game 0.35 (Unity 6). Needs game 0.35 or later.

- **Builds and loads on the new game.** The game code the instructor is tuned against was compared with the old version: the fly-by-wire control laws, the helicopter fly-by-wire and the blackout model are unchanged (the fly-by-wire only gained an input lock used while an AI aircraft is launched from a rail). The game removed its relaxed-stability pre-filter, and pilots of the new "mechanical" kind no longer black out; neither needed a change, so the instructor's control laws and tuning are as in 1.4.0.
- **F5 view: game HUD.** The game's new default HUD is drawn only in the cockpit view; in an outside view the game now shows no flight HUD at all. The F5 view switches the game to its classic screen HUD while it is on (silently: no "HUD Mode" message, no sound, HUD options untouched) and restores the cockpit HUD on every way out of the view.
- **F5 view: Switch View (L).** The game now handles this key in its camera manager (tap = next view, hold 1 s = camera menu). In the F5 view a tap still goes back to the cockpit; holding opens the game's camera menu as in any other view.
- The mod's own messages ("Flight control: Mouse Aim", "View Locked", "Flight data saved: …" and the F10 failure messages) also appear at the mod's status text where the game no longer shows its report line (outside views with the cockpit HUD).
- The game's "hide UI" hides the mod's aim circle, nose cross and status text too, and the F5 view no longer switches the game's flight HUD back on while the UI is hidden.
- The mouse is ignored for one frame after a view switch, as the game does, so a view change cannot jerk the aim direction.
- The roll-response learner skips the game's new low-altitude high-speed turbulence (below 25 m above the sea from 250 m/s).
- The game's virtual-joystick marker is centred when mouse aim takes over instead of freezing where it was.
- Flight recorder: the buffer really holds 60 s now (it held 50 s at the game's 60 Hz physics rate).
- `tests/ingame`: an automated in-game smoke test (spawns an aircraft, flies it on the instructor, walks through the views, saves screenshots and a log).

**1.4.0** — Agile fly-by-wire fighters (KR-67, FS-20, FS-12, FS-3 and modded ones), from ten flight records. Four fixes:

- **Hard turns: nose nodding, tail / canards / nozzles flapping, loss of control.** At altitude these aircraft sit on their angle-of-attack limit in every hard turn (the game's fly-by-wire limits it only softly, and not at all above corner-speed dynamic pressure). The mod's own limiter was all-or-nothing: full pull, zero, full pull once or twice a second, the elevator running stop to stop; an FS-20 swung between −22° and +36° of angle of attack, lost 2400 m and departed with 27° of sideslip. The limit is now *held*: the stick is a pitch-rate demand, so the instructor allows the rate the flight path turns at plus `AoAHoldGain` per degree of margin. The pitch demand also changes no faster than the fly-by-wire can follow (`PitchRateSlew`).
- **Pulling the circle straight down: stuck inverted, rocking.** The nose reaches the circle long before the flight path does (16° of angle of attack in the record). The roll goal went to "upright" as soon as the nose was within 5°, the nose swung back, the goal went back to "inverted" — seven seconds of rocking upside down. The lift now stays where it is while the aircraft is loaded: it finishes the pull inverted, unloads, then rolls upright once. A half-turn roll also keeps its direction instead of picking the shorter way anew each frame.
- **End of a turn: wings rocking.** A nose 5° high asked for a roll through inverted (280°/s on a KR-67). Close to the circle an upright aircraft now rolls wings level and pushes the nose down; only an aircraft already banked hard toward the circle finishes with a slice.
- **Keyboard pitch held in a turn: barrel rolls that would not stop.** With the pitch axis in the player's hands the roll alone chased the circle. The bank is now held once the nose is near or past the circle (`ManualPitchHoldsBank`), and the aircraft turns back when the key is released.

Also: G-LOC protection no longer swings between full and half pull on aircraft whose g follows the stick slowly; the status line shows `AOA LIMIT`; the flight record has three more columns. New settings `6. Instructor / ManualPitchHoldsBank`, `PitchRateSlew`, `7. Protection / AoAHoldGain`. In-game testing of this version showed none of these problems any more, including on quad-rotor helicopters, which had been reported to rock in hard turns too.

**1.3.4** — F-16 attack run (from a flight record and video). Fixed the nose bobbing up and down after small aim adjustments, and the tail flapping while rolling. Mouse motion arrives in short bursts; the aim lead and the bank feed-forward extrapolated each flick as a fast-moving target (the error jumped from 0.4° to 8° and back), so the pitch went from full pull to push and back, the F-16's slow stabilator overshot (±50°/s pitch rate) and the wings rolled back and forth. Lead and feed-forward now follow only aim motion that lasts (`AimPersistence`, 0.5 s); steady tracking of a moving target is unchanged. New setting `6. Instructor / AimPersistence`.

**1.3.3** — F-16 at high speed (from a flight record). Fixed the tail twitching constantly and the aircraft bobbing in pitch above ~1.3 × corner speed: the mod's pitch-rate feedback and the FBW's rate-limited stabilator formed a ~6 Hz limit cycle. On fly-by-wire aircraft, pitch is now judged only `PitchLeadFbw` (0.1 s) ahead and the pitch stick is smoothed (`PitchSmoothing`), fading in from corner speed (full at 1.4 ×); take-off and climb-out are unchanged. Fixed the nose swinging left and right in fast pull-ups and dives: at ~380 m/s the FBW keeps only about a fifth of its roll and yaw damping, and roll stick, rudder and sideslip couple strongly; the high-speed roll loop now uses the learned roll response and reaches the asked roll rate in `RollRateTau` (0.5 s). G-LOC protection overshoots less. Removed a small roll flicker in steady steep turns. New settings `6. Instructor / RollRateTau`, `PitchLeadFbw`, `PitchSmoothing`.

**1.3.2** — Fixed uncontrolled side-to-side rocking in high-speed dive attacks (F-16). With the aim just below the flight path the wanted lift is near zero and its direction flipped between wings level and inverted; and the bank asked for by small errors and mouse drift grew with speed. Now the bank goal eases to wings level when little lift is wanted, small errors (< `FineAimAngle`, 3°) are corrected mostly with rudder and pitch, and above `TurnSpeedCap` × corner speed the sideways demand stops growing with speed. Fixed the wing-span measurement used for wingtip clearance. New settings `6. Instructor / FineAimAngle`, `TurnSpeedCap`.

**1.3.1** — Fixed helicopters wobbling side to side in forward flight (bank now controls the flight path; pedals remove sideslip). New settings `8. Helicopter / TrackGain`, `AttitudeLead`.

**1.3.0** — Large aircraft no longer lose altitude in turns (learned roll authority, bank limit for slow-rolling aircraft, AoA protection from the aircraft's own FBW limit, rudder only for fine pointing). Ground avoidance minimum lowered to 5 m and disabled when aiming at the ground within 3 km. Wingtip clearance instead of a fixed low-altitude bank limit. Helicopter mouse aim. G-LOC protection. G effects in F5 view. Fixed tilted fuel/throttle readouts and shaking unit markers in F5 view.

**1.2.0** — Fixed nose swinging on the take-off roll and wobble after lift-off; continuous lift-vector bank law; F5 HUD fixed at screen centre and upright by default.

**1.1.0** — F5 third-person view with the game HUD and minimap; I toggles flight control only; jitter and lateral-tracking fixes; flight recorder.

**1.0.0** — First version.

## Disclaimer

This is an unofficial fan-made mod. It is not affiliated with or endorsed by the developers of Nuclear Option or by Gaijin Entertainment. "War Thunder" is used only to describe the control style.

## License

[MIT](LICENSE) © 2026 worldfish5212-design
