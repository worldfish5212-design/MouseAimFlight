# Mouse Aim Flight — War Thunder style mouse aim for Nuclear Option

> **Beta.** This is a test release. Expect rough edges on aircraft that have not been tuned yet, and please report problems (see [Reporting problems](#reporting-problems)).
>
> 中文说明见 [README.zh-CN.md](README.zh-CN.md).

A [BepInEx 5](https://github.com/BepInEx/BepInEx) plugin for **Nuclear Option** that adds War Thunder style **mouse aim** flight controls: you point the camera with the mouse, and a "virtual instructor" flies the aircraft toward that direction.

The control law follows the method described in Gaijin's patent family *System and Method for Simulated Aircraft Control Through Desired Direction of Flight* (US8770979B2, US9011152B2, US9858830B2, EP2642467A1): the player only gives a *desired direction of flight*, and the instructor computes aileron, elevator and rudder inputs from a **predicted** attitude of the aircraft.

The mod only writes the pilot's stick inputs. Everything after that — the game's fly-by-wire, auto-trim and networking — is untouched. It is purely client-side and behaves like a different input device, so it also works in multiplayer.

## Features

- **War Thunder style third-person view (F5)** — the camera follows the mouse. The white **aim circle** is where you want to fly; the green **nose cross** is where the nose currently points. The game's own flight HUD (altitude, speed, G, heading, weapons and ammo, countermeasures, RWR, target boxes) and the minimap stay on screen. By default the HUD is fixed to the screen centre and kept upright. Its gauges and panels can be moved and resized with the mouse: press **F11** in this view ([Arranging the HUD](#arranging-the-hud-f11)).
- **Cockpit mouse aim** — in first person the view follows the mouse and the aircraft follows the view.
- **Stock views untouched** — the game's view cycle (**L**) still works as before. If you switch to another view while mouse aim is on, the aircraft keeps flying toward the last aim direction.
- **Control toggle (I)** — switch between mouse aim and the stock flight controls at any time.
- **Helicopters** — mouse aim works for helicopters too: the instructor handles cyclic and pedals, you keep the collective (throttle).
- **Free look** (hold Left Alt), **view lock** (H), and **manual override** — touching the keyboard or a joystick axis takes over that axis instantly. Throttle is always yours.
- **Protections** — ground avoidance (keeps the aircraft out of the ground, by default 5 m above it; **P** switches it off and on), AoA protection (uses the aircraft's own FBW AoA limit), **G-LOC protection** based on the game's blood-pressure model, and wingtip clearance near the ground.
- **G effects in F5 view** — the screen dims and narrows as blood pressure drops, instead of an unannounced blackout.
- **Flight recorder (F10)** — saves the last 60 s of attitude, rates, instructor output and FBW output to CSV for tuning.

## Requirements

- **Nuclear Option 0.35 or later** (Steam, Windows) — the update that moved the game to Unity 6. On game 0.34.x use [Mouse Aim Flight 1.4.0](../../releases/tag/v1.4.0); 1.5.0 and later do not load on the old game.
- **BepInEx 5** (x64, Mono) installed in the game folder. If you already use other Nuclear Option mods, you most likely have it.
- Optional: **BepInEx ConfigurationManager**, to change settings in-game with **F1**. In the NOMM mod manager it is listed as *BepInEx Configuration Manager*.

## Installation

1. Install BepInEx 5 into the Nuclear Option folder if you haven't already, and start the game once so that `BepInEx\plugins` is created.
2. Download `MouseAimFlight-<version>.zip` from the [Releases](../../releases) page.
3. **Close the game**, then extract the zip **into the Nuclear Option game folder** (the folder that contains `NuclearOption.exe`). You should end up with:

   ```
   Nuclear Option\BepInEx\plugins\MouseAimFlight\MouseAimFlight.dll
   ```

   The default Steam location is `C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option`. You can find yours via Steam → right-click the game → *Manage* → *Browse local files*.
4. Start the game and take off. Mouse aim is on by default; press **F5** for the third-person view.

To check that it loaded, look for a line like `Mouse Aim Flight 1.5.5: 22/22 patches applied` in `BepInEx\LogOutput.log`.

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
| **F11** (in the F5 view) | Arrange the HUD: move and resize its parts with the mouse; F11 or Esc again to finish | `2. View / HudEditorKey` |
| **L** (game's "Switch view") | Stock view cycle, unchanged; in F5 view, L returns to the cockpit | game key bindings |
| **Hold Left Alt** (or the game's Free Look binding) | Free look: flight direction is locked, the mouse only turns the camera | `2. View / FreeLookKey` |
| **P** | Ground avoidance on / off; the screen says `Ground avoidance: On` / `Off`. Switch it off before a dive attack or to fly a drone into its target. It is on again with your next aircraft | `7. Protection / GroundAvoidanceKey` |
| **H** | View lock on / off: the camera stops following the mouse and the aim circle moves on screen | `2. View / ViewLockKey`, `ViewLockHold`, `ViewLockMode` |
| Numpad 5 (game's "Center") | Reset the aim direction to where the nose points | `2. View / CenterRecentersAim` |
| Mouse wheel | Third-person camera distance (as stock) | |
| PageUp / PageDown | Zoom in / out: narrower / wider field of view, the camera stays where it is (as stock) | |
| W/S, A/D, Q/E, joystick | Temporarily take over pitch / roll / yaw. While you pull or push by hand, the instructor keeps the bank once the nose is near or past the circle, so the aircraft simply keeps turning | `6. Instructor / ManualOverrideDeadzone`, `ManualPitchHoldsBank` |
| **F10** | Save the last 60 s to `BepInEx\MouseAimFlight\flight_*.csv` | `5. HUD / RecorderKey` |

Default keys avoid ones used by common mods and, with two exceptions, by the game (V is the game's "next countermeasure", F1 is ConfigurationManager, etc.). **H** is also the game's *Toggle Hold Selected Units* since 0.35: ground vehicles of yours that are still selected stop when you lock the view, so change one of the two keys if you command vehicles. **F10** is also *Vote Kick No* while a vote is running. All keys and parameters can be changed live with **F1** (ConfigurationManager), or in `BepInEx\config\mouseaim.flight.instructor.cfg` while the game is closed.

Language: the HUD layout window and the descriptions of the settings (in F1 and in the config file) are in Chinese when Windows is, and in English otherwise. With `1. General / Language` you can choose it yourself (`Auto`, `English`, `Chinese`); a change takes effect at the next start of the game. The names of the settings are English either way, and so are the mod's short in-game messages, like the game's own.

## Arranging the HUD (F11)

Press **F11** in the F5 view. Everything that can be moved gets a frame — blue where the game has it, orange once you have changed it, faint with a name if the part is not on the screen at the moment (the missile warning list, for example):

- **Drag** a frame to move the part, turn the **mouse wheel** over it to resize it (50–200 %), **right click** it to put it back. Where frames overlap, the mouse takes the smallest one; the part you have just dragged or resized stays in hand for the wheel and the right button until the mouse moves on.
- The window has the size of all the flight data in the middle, the size of all the corner panels, the free-look sensitivity, *Undo*, *Reset part*, *Reset all* and *Done*. Drag it by its title if it is in the way.
- Parts: speed / angle of attack / g, altitude and climb rate, fuel, throttle, heading tape, pitch ladder, warnings, gear icon, the gauges only some aircraft have (nozzle, wing, reverse thrust, rotor, auto-hover and turret icons), clock, message lines, weapon panel, minimap, damage figure, missile warning list. What marks a place in the world — gun reticle, bomb sight, target boxes, radar warning icons, flight path marker — stays where the game draws it.

While you arrange, the mouse belongs to the editor and the mod flies the aircraft, with the stock flight controls too: it levels off and flies straight on where the nose points, at one altitude. A turn you were in ends there. A helicopter keeps its heading and the pitch of its nose; its height is still up to the throttle. The fire button does nothing meanwhile (turrets set to automatic still engage by themselves). Throttle, keyboard and joystick still work: take over at any time, and the mod then keeps the heading and altitude you leave it with. An aeroplane climbs over hills in its way and stays up there; opened lower than about 100 m above the ground or the sea, it climbs to about 100 m first. The editor closes by itself and gives you the aircraft back in time when it cannot get over them or a helicopter comes too close to the ground ahead ("ground ahead"), and when there is too little throttle to stay up ("too slow"). Opened on the ground, the editor leaves the flying to you. **F11**, **Esc** or *Done* ends it; so does leaving the view, opening the map or losing the aircraft.

Changes are saved as you make them: the next mission and the next start of the game have the HUD the way you left it. If the config file cannot be written at that moment, the window says so and the mod keeps trying. One arrangement counts for all aircraft and only for the F5 view; the cockpit keeps the game's own. *Reset all* brings the game's own layout back in one click, the arrangement and the two overall sizes (*Undo* takes that back as long as the window is open). The arrangement is one line in the config file, `2. View / ThirdPersonHudArrangement`, which you can pass on to somebody else; empty = every part where the game has it. The two overall sizes are settings of their own (`ThirdPersonHudScale`, `ThirdPersonPanelScale`): pass them on too if they are not 1.

## How to fly

- **Take-off** — leave the mouse still (circle on the runway heading) and add throttle. Once you have speed, move the mouse up a little to rotate.
- **Turning** — drag the circle where you want to go. Small offsets give a gentle coordinated turn; large offsets bank hard and pull. There are no thresholds that make it switch back and forth.
- **Low flying** — leave the circle on the horizon, and the aircraft sinks gently to 5 m above the ground (`GroundClearance`) and stays there without bobbing, low enough to hide from radar-guided missiles. With the circle left on the ground or the sea ahead it is the same: the aircraft levels off in time and stays at 5 m. While ground avoidance holds the aircraft up, a small red ring near the circle shows where the instructor is really flying to. To hold a greater height keep the circle a little above the horizon (the nose always rides a few degrees above the way the aircraft goes). These 5 m are the radar altitude, `R[5m]` on the HUD; the other number is the altitude above the sea and reads about 2 m more. Ground avoidance looks straight down, not ahead: a flat beach or a slope of up to about 1.5° it follows by itself, steeper hills, buildings and ships in the way are yours to climb over.
- **Dive attacks / kamikaze drones** — press **P** first to switch ground avoidance off. The aircraft then flies all the way to where you aim: the mod does not pull up, nor does it limit the bank for the wing tips (except with the gear down). Press P again afterwards. While it is on it does not ask what you aim at: the aircraft leaves the target and levels off while it still can. A KR-67 at 200 m/s starts to do so at about 90 m in a 10° dive and at about 450 m in a 30° dive. With your next aircraft it is on again. To have it the other way round, off until you press P, set `7. Protection / GroundAvoidance` to `false`. With the stock flight controls and in helicopters there is no ground avoidance, and P only says so.
- **High-G manoeuvres** — the instructor limits the pull when your blood pressure starts dropping (`GLocProtection`). At the aircraft's angle-of-attack limit it holds that angle — pulling harder with the keyboard there only bleeds speed.
- **Status text** — off by default. `5. HUD / ShowStatus` shows the mod's state in a screen corner (`StatusCorner`): flight control mode, view, free look, view lock, manual override, and what the protections are doing (`PULL UP`, `GROUND AVOIDANCE OFF`, `G LIMIT`, `AOA LIMIT`).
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
| Too slow to respond | Increase `PitchGain` / `RollGain` (`RollGain` 1.8 → 2.5: a lightly loaded fighter reaches the bank of a turn 0.2 s sooner, but a heavily loaded F-16M may now and then roll to and fro again), or reduce `LeadTime` |
| Always lagging behind a crossing target | Increase `AimRateFeedForward` (max 1.5) or `AimLeadTime` (0.3 → 0.5), or reduce `FineAimAngle` or `AimPersistence` |
| Nose bobbing / wings rocking after small, quick mouse moves | Increase `AimPersistence` (0.5 → 0.8) |
| Rocking side to side in fast dives / fine aiming | Increase `FineAimAngle` (3 → 4–6) or reduce `TurnSpeedCap` (1.2 → 1.0) |
| Nose swinging left and right at high speed | Increase `RollRateTau` (0.5 → 0.8) |
| Tail twitching / airframe buzzing in pitch at high speed | Increase `PitchSmoothing` (0.05 → 0.1) or reduce `PitchLeadFbw` or `PitchBrake` |
| Nose nodding / tail, canards or nozzles flapping in a hard turn (the status text shows `AOA LIMIT`) | Reduce `7. Protection / AoAHoldGain` (2.5 → 1.5) or `6. Instructor / PitchRateSlew` (1.2 → 0.8) |
| Aircraft keeps turning past the circle while I hold pitch-up | That is `ManualPitchHoldsBank`; turn it off for the old behaviour (it then rolls around the circle) |
| Small lateral corrections too slow | Increase `TurnGain` (0.6 → 1) or `YawGain` |
| Nose bobbing / overshooting in pitch | Increase `LeadTime` or `PitchDamping`, or reduce `PitchGain` |
| After a hard pull the nose keeps swinging up and down | Increase `6. Instructor / PitchBrake` (0.055 → 0.08). 0 switches this brake off, as in 1.5.1 |
| Rolling back and forth / overshooting bank | Reduce `RollGain`, or reduce `RollStopMargin` / increase `RollLagTime`; keep `LearnRollAuthority` on |
| Rocking after lift-off | Increase `WingtipClearance` or reduce `RollGain` |
| Large aircraft losing altitude in turns | Keep `SlowRollBankLimit` and `LearnRollAuthority` on |
| Nose swinging during the take-off roll | Reduce `GroundYawGain` or increase `GroundYawSmoothing` |
| Whole aircraft jittering | Increase `RateFilterTime` (0.06 → 0.1); keep `AngularAccelWeight = 0` |
| Mouse too sensitive / not sensitive enough | `3. Mouse / Sensitivity` |
| Free look too fast / too slow | `3. Mouse / FreeLookSensitivity` (multiplies `Sensitivity` while the mouse only turns the camera; aiming is not affected) |
| The aircraft pulls up by itself in a dive attack or on the way into a target | Press **P** to switch ground avoidance off (`7. Protection / GroundAvoidanceKey`) |
| It should settle lower / higher in low flight | `GroundClearance` (m above the ground at which it settles) |
| Ground avoidance should be off until I want it | `GroundAvoidance = false`, and P switches it on |
| G limit feels too early | Turn off `GLocProtection` |
| Helicopter turns slowly / wobbles in hover | `8. Helicopter / HeadingGain`, `AttitudeGain` |
| Helicopter wobbles in forward flight | `8. Helicopter / TrackGain`, `AttitudeLead`, `MaxBank` |
| Joystick noise counted as manual override | Increase `ManualOverrideDeadzone` |
| F5 HUD should follow the nose / be stock | `2. View / ThirdPersonHudLayout` = `Upright` / `Stock` |
| F5 HUD too large / too small, or something in the wrong place | **F11** in the F5 view ([Arranging the HUD](#arranging-the-hud-f11)). The two sizes for all parts are `2. View / ThirdPersonHudScale` (0.5–1.5) for the flight data in the middle and `ThirdPersonPanelScale` (0.5–1.5) for the corner panels |
| Weapon panel and minimap too far in or out in F5 (ultrawide screens) | The game's own HUD settings: `Width` and `Height` under HMD SETTINGS |
| You don't want the screen to dim under G in the F5 view | `2. View / ThirdPersonGEffects = false` |

## Compatibility and known limitations

- Default parameters are calibrated from F-4E, PB-22, F-16, FS-20, KR-67 and SAH-46 flight records. Other aircraft learn their roll response in flight, but may still need tuning — flight records are very welcome.
- Mods that replace an aircraft's flight-control system (the game's `ControlsFilter`) change how it answers the stick. The instructor copes (it works from measured angle of attack, g and roll response), but tell us about such mods when reporting a problem.
- Helicopters, and the VL-49, which is flown like one, have neither ground avoidance nor wing-tip protection. The other VTOL types (FS-20, VT-7, EW-25) are treated as fixed-wing aircraft.
- With the game's *Flight Assist* switched off the instructor flies as it does with the assist on. Only your own stick gets the higher pitch rate the game then allows.
- Ground avoidance goes by the height under the aircraft: slopes of up to about 1.5° it follows, a steeper hill, a building or a ship ahead it does not see. Nor can it hold up an aircraft that is too slow for the lift it needs.
- The wing-tip protection near the ground goes by the height under the middle of the aircraft. Beside a slope, buildings or trees leave more room for the wings yourself.
- It only covers what the instructor flies: your own roll keys or joystick are not held back by it. Nor does it pull up for you, that is up to ground avoidance: once you have switched that off with P, it is you who has to pull up in time, in any aircraft.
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

`tests/` contains closed-loop tests that compile the **same** `Instructor.cs` against a Unity math stub and fly it on simplified flight models built from the game's FBW code and fitted to real flight records (F-4E, PB-22, F-16, FS-20, C-75, SAH-46). They check signs, convergence, overshoot, tracking lag, noise rejection, ground avoidance, AoA and G-LOC protection, helicopter behaviour and the level flight while the HUD is arranged, and replay recorded flights. Ten aircraft with the pitch response measured in their flight records (FS-20 at three loads, FS-12, F-16, F-22, KR-67, VT-7, PB-22, CI-22) fly twelve hard manoeuvres each at seven speeds and three altitudes: ten seconds later none may still swing its nose by more than 25°/s, with a tail 0.8 and 1.4 times as effective either, and no stick may flap (go to and fro more than four times a second and travel more than a full deflection per second). Five of them fly the same fast and low with the elevator response identified from their records, where the tail may not flutter either (with a tail 1.3 times as effective the F-16's still does, slightly), and all have their nose pushed up while the aim rests. The ten also fly the twelve manoeuvres with the game's Flight Assist off (with the law of 1.5.2 the nose went on swinging in 127 of 2520 flights, now in none) and must get to the aim as quickly as with it on; the C-75, EW-25 and SFB-81, which are delivered without it, take exactly as long as in 1.5.2 (their ailerons turn at once in these models: it is the pitch that counts here). Ailerons that take time to turn are in the models of seven aircraft in 14 states of load and speed, with the fly-by-wire's own roll trim; one of them, the modded F-16M King Viper, is built part by part, with its own lift curves, masses and servo speeds. When the aim jumps back to the nose in a hard turn, 1.5.2 rolled to and fro in 88 of 1008 cases, now in none; and in 1344 turns, half of them with a load on one side only, they must reach the bank they need (1.5.2 did not in 29, now in every one). Three aircraft (KR-67, FS-12, FS-20), whose lift, ailerons, rudder and sideslip at high angles of attack are worked out part by part from the game, turn for 44 s with the aim kept 6 to 50° beside the nose at 470 to 680 km/h, and are rolled out of it in between: with the law of 1.5.4 the KR-67 rocked in 22 of 36 such turns (by up to 53° of bank), now in none (1.9° at most); the other two never did. In the first turn of a flight, with nothing known of the ailerons yet, it rocked in 15 of 36 and lost 56 m of height a second, now in none, and 4 m. The wings of six aircraft, with the tips where they are in the game, are flown low over the ground on four of these models, in nine combinations of aircraft and speed: circles, descents in a turn, approaches corrected from side to side, shallow dives broken off with the aim thrown far to the side, an aim thrown about at random. No tip may touch once the roll response is known or being learned (with the bank limit of 1.5.3 one does in 18 of 27 descents in a turn), a turn held low must settle at one bank, whether the wings carry less than 2 g or many, a fast turn with the aim kept 9 or 12° below the horizon may not end on the ground (without a limit 168 of 240 do), nor may a slow one held for a minute from high up, which without a limit becomes a spiral dive (170 of 240 end on the ground), an approach must come down as it does without the limit, and the limit may neither cost more than about a second out of a steep dive high up nor keep the nose of a fast aircraft off the target of a gun run or of a dive at something far to the side. Eleven aircraft at four speeds each fly low with ground avoidance on and the aim left alone: on the horizon, up to half a degree below it, and on the ground ahead, from 1.5° down at 60 m to 50° down at 2,500 m. All settle at 5 m, and with the aim near the horizon they stay within 0.1 m of it (with the rule of 1.5.4 25 of 44 go up and down, by up to 20 m); a `GroundClearance` of 30 or 100 m holds just as well. A dip of the aim, a restless mouse, a push on the stick, a pull-out or a turn may not take them into the ground; in a dive at a target on the ground they have to pull out by themselves with ground avoidance on, and fly into it with ground avoidance off; and a ship, a cliff, roofs or trees passed 10 and 25 m above them may not make the aircraft pull up. In an endless turn with the aim 120 or 150° to the side and 30° down 0 and 1 of 44 flights touch the ground (1.5.4: 43 and 44). From the sea up a slope of 0.5, 1 and 1.5° with the circle left on the horizon 0, 0 and 2 of 44 end on the ground (1.5.4: 5, 13 and 39).

```powershell
powershell -ExecutionPolicy Bypass -File tests\run.ps1
```

`tests\run.ps1 -X86` runs the same tests as a 32-bit program, which calculates with more digits than a `float` has, as the game's Mono does. `tests\run.ps1 replay <csv> [start end]` replays a flight record's stick inputs into the F-4E model; `tests\run.ps1 trace <test>` prints per-frame data for one test.

### In-game smoke test

`tests\ingame\run-ingame.ps1` checks the mod against the installed game (Steam running, game closed). It builds the mod and a small test plugin into a private BepInEx folder under `%TEMP%` — the game's own `BepInEx\plugins` is not touched — starts the game straight into a free-flight mission, spawns an aircraft in the air, flies it on the instructor (level, two turns, a dive and recovery), goes through the cockpit view, the F5 view with each HUD layout, Switch View and the stock chase view, and writes a log, screenshots and a flight record to `tests\ingame\results\run_<time>`. About 90 seconds. `-Aircraft <prefab name>` picks another aircraft (`AttackHelo1`, `Fighter1`, `SmallFighter1`, `QuadVTOL1` …; for rotorcraft add `-Altitude 300 -Speed 20`). `-Ground` runs the other scenario instead: the aircraft comes out of a hangar the way the game spawns it, and the F5 view is checked before, during and after the cockpit start-up sequence. `-Hud` runs the HUD checks instead: the three settings of the game's weapons display in the cockpit and in the F5 view, the gun reticle with every HUD layout, and the gun hit markers. `-Size` checks the size settings of the F5 view's HUD (every part at the size and place asked for with each weapon's symbols, across the big map and the HUD layouts, and the game's own sizes back in the cockpit) and the free-look sensitivity; together with `-Ground` the sizes before, during and after the start-up sequence. `-Layout` checks the HUD layout editor with a simulated mouse: every part dragged, resized and put back, undo and the sliders, all the ways out of it, no shot and a steady flight while it is open, other screen sizes, the saved text, and the game's own layout in the cockpit. `-Hold` checks only how the aircraft is flown meanwhile (levels off, keeps heading and altitude) and saves a flight record of it. `-Hills` puts blocks of ground in its way: a hill to climb over, a wall nothing gets over, and then a joystick that rests off centre and a closed throttle. `-Swing` throws the aim about at three speeds (pull-ups, up and down, the HUD layout editor opened in a dive, a 170° turn) and checks that the nose is calm again afterwards (in the turn, that the tail is), and that the stick does not follow the recoil of the guns; `-Heavy` hangs the heaviest weapons on the aircraft and fills the tanks (`-Light`: none, and little fuel), `-AssistOff` switches the game's Flight Assist off, and at the end on again in the middle of a turn, and with `-Replay "<csv>|<from>|<to>"` it flies the aim of a flight record first, twice. `-Scan "<from>|<to>|<step>"` flies at a series of speeds instead and checks that the tail does not flutter after a pull-up and after flicks of the aim. `-Rolls` lets the aim jump back to the nose in the middle of a hard turn, 24 times, and checks that the aircraft does not roll to and fro afterwards and how soon it reaches the bank of the turn; `-OneSided <kg>` adds a load on one wing to it. `-Extra <folder>` loads other mods as well, with an aircraft of theirs for `-Aircraft`; the test then waits until the mod loader has added it and starts the mission again from the main menu, as a player would, because an aircraft that is added during a mission flies with another one's lift curves. `-Rough` flies straight and level in the strongest turbulence a mission can have, and at 330 m/s low over the sea, where the game shakes the air by itself: the stick must not answer every gust. `-Low` flies low over the open sea: a hard turn, a long one with the aim held to the side, an approach corrected from side to side, descents in a turn, above 230 m/s five more turns with the aim kept 8 to 12° below the horizon to the end, three of them from higher up, one of these slow, dives broken off with the aim thrown far to the side, above 230 m/s also a dive at a point on the water 45° to the side, with the bank limit and without it, and at last a wing tip torn off; it measures how near the tips come to the water and how steady the bank of the long turns is. (The mission has enemy ships: launchers and turrets that aim at the test aircraft are switched off.) `-Runway` lands on the game's runway the same way, rolls, takes off again and turns at once. `-Outline` writes the outline of every aircraft in flight to a file. `-Vortex` checks the helicopters' vortex ring warning in the F5 view: not there without a vortex ring, there with one, and gone afterwards. `-Ranges` shows every weapon of the game in the cockpit and in the F5 view, with a target high up, and compares the displays and their ranges with each other and with the game's own formula, in every frame from the change on. `-Skim "<speed>|<speed>"` flies low over the sea with the aim lying still on the horizon, 0.15 and 0.5° below it and 3° below it, with a dip of the aim, out of a 20° dive, in one long turn, and level at 8 m by the aim alone, and checks that the radar altitude settles at `GroundClearance` and does not go up and down; `'200/beach'` flies from the sea onto land that comes up gently, at three places. `-Turns "<speed>|<speed>"` keeps turning hard at these speeds, the aim always 6 to 50° beside the nose, with a shove in between and the speed kept by the test, and checks that the bank stays where it is; `"150/25"` flies only the turns with the aim 25° aside. `-Guard` checks the key that switches ground avoidance off and on: what the screen says, and when the state changes by itself (another aircraft, the layout editor, the gear, a helicopter). Then it comes down from 100, 400 and 1,500 m with the aim left on the sea, which has to end at 5 m, and at last it flies into a ship, or a spot on the water when there is none near, with ground avoidance off. `-Keep` checks that an arrangement outlives the mission and the game: `-Keep menu` arranges, goes back to the main menu and starts another mission in another aircraft; `-Keep edit`, `-Keep check` and `-Keep stock` do it over three starts of the game, each with the config file the one before has left in its results folder (`-SeedConfig`). Both end with *Reset all*. `-Texts` reads every text of the editor and every description of the settings: in the right language, and small enough for the window at four screen heights; `-Language English` or `-Language Chinese` starts any of these checks with that setting.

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
| `plugin/src/HudParts.cs`, `HudArrangement.cs` | The game's HUD in the F5 view: which part is what, sizes, the player's arrangement |
| `plugin/src/HudEditor.cs` | The HUD layout editor (F11) |
| `plugin/src/LevelHold.cs`, `GroundAhead.cs` | Level flight while the HUD is arranged, and the hills in its way; no game dependencies, testable offline |
| `plugin/src/WingTips.cs` | Where the wing tips are, for the bank limit near the ground |
| `plugin/src/Lang.cs` | English or Chinese texts |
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

**1.5.5** — A key (P) for ground avoidance, low flight that settles at 5 m and no longer bobs up and down, no more rocking in the KR-67's hard turns, and the same weapon ranges in the F5 view as in the cockpit. Needs game 0.35 or later.

- **Ground avoidance has a key.** **P** switches it off and on (`7. Protection / GroundAvoidanceKey`), and the screen says so. **Switch it off before a dive attack or to fly a drone into its target**, or the aircraft pulls up by itself. Up to now the mod guessed that you were attacking when your aim met the ground within 3 km. When it guessed wrong, a drone missed its target, or a low flight had no protection at all. Now it does not guess any more: on, it always protects, and off, it does nothing. With your next aircraft it is on again; `GroundAvoidance` decides how each aircraft starts. The setting `GroundAimYieldDistance` is gone.
- **Low flying.** Below 5 m ground avoidance used to throw the aircraft up to about 10 m; with the circle left where it was it came down again and was thrown up again, like a dolphin. With the circle a few tenths of a degree below the horizon, on the other hand, the protection did nothing at all, and the aircraft flew into the sea; and below 3 to 5.6 m, depending on the aircraft, it was taken for standing on the ground. Now the aircraft comes down the more slowly the closer it is to 5 m: with the circle left near the horizon, or on the sea ahead, it settles there and stays (`R[5m]` on the HUD; `GroundClearance` sets the height), and pushed lower it comes back up gently, without going past it. In the game all eleven fixed-wing types settled between 4.4 and 5.2 m and never went up and down; with 1.5.4 a KR-67 kept going between 4.2 and 7.7 m.
- **The KR-67 in hard turns.** Turning as hard as it could at 500 to 700 km/h, a KR-67 rolled from 50 to 110° of bank and back, its nose going up and down by almost 50°, for as long as the turn lasted. By then its wing has stalled and a quarter of its ailerons' power is left, and rolling makes the aircraft slip sideways. With such a bank the slip pushes the nose up or down; the mod took that for an aim that had moved, and rolled after it. Now the slip is taken into account, and in a quick roll the rudder helps. In the game 10 of 21 such turns rocked before, by up to 60° of bank; now all of them are steady within 1°. They no longer dive either: 10 m/s of height lost on average instead of 38. What the diving had added to the rate of turn is gone with it (17.7°/s on average instead of 20.0). The other types did not do this; in a steep bank they now get to the aim a little sooner.
- **Low noses in slow hard turns.** The mod learns in flight what the ailerons can do. It also did so with the wing stalled, when they can do very little, and in the first turn or two after the take-off it knew nothing of them yet. Either way the bank became too steep and the nose sank 10 to 30° below the horizon, most of all in a KR-67. Now it no longer learns from a stalled wing, and the first second of the first roll is enough.
- **Flight record.** A new column `groundGuard`: whether ground avoidance was on (1) or off (0).
- **Missile ranges.** In the F5 view `MAX` and `NEZ`, and with them `OUT OF RANGE` and `SHOOT`, took every target to be at sea level. For ships and low targets that is about right, but for a high one the F5 view showed another range than the cockpit. In the game test (a KR-67 at 2,400 m, the target at 10,000 m and 26 km away) it was 37 km instead of 52 for the AAM-29, 14 instead of 18 for the IRM-S2, 110 instead of 168 for the ARAD-116, and too much for the slow ones: 33 instead of 24 for the AGM-48. And for a second after each change of weapon or view the distance of the target was left out as well. The F5 view uses the game's classic HUD, which the game itself no longer shows, and its code never notes how high the target is. Now the ranges are for where the target really is, as in the cockpit.
- **Gliding bombs.** The PAB-80LR, the PAB-250LR and the GBM-500LR had no range scale in the F5 view at all. Now they have the same one as in the cockpit.
- **Laser-guided rockets.** For some seconds after each change of weapon or view the range of the AGR-18 and the AGR-24 stood up to a third too high. The game's own cockpit HUD does that too, so both are put right: the range is right at once, and the same in both views.

**1.5.4** — Wing tips stay off the ground in low turns and on landing, and the helicopters' vortex ring warning no longer stands in the F5 view all the time. Needs game 0.35 or later.

- **Wing tips stay off the ground.** Near the ground the mod limits the bank so that the lower wing tip keeps 1.5 m of height (`WingtipClearance`), but that limit had three faults. It worked with a wing span 20 to 63 % too small and took the wings to be as low as the wheels: at the bank it allowed in level flight the tips of six of the eleven fixed-wing aircraft reach the ground (C-75, EW-25, SFB-81, AB-4, T/A-30, and the VT-7, by 5 cm and only with missiles on its wing tips). It let go altogether within a few metres of the ground. And it went by the height of the moment, though an aircraft sinks on while its wings come level. The last two concern every fixed-wing aircraft that is sinking or very low. Now the mod takes the place of the wing tips from the aircraft's colliders and follows them in flight, the limit holds down to the wheels, and on the way down the bank comes back in good time, so that a turn held low settles at one bank. A long hard turn with the aim far to the side and only a little below the horizon, which can become a spiral dive by itself, is brought back to level flight in time as well. In the game all eleven fixed-wing aircraft flew low turns, descents in a turn and approaches over the sea without a tip touching the water; in the same turns with 1.5.3 the C-75, the EW-25 and the FS-12 put a wing tip into the sea and crashed. The price: turns right above the ground take longer. In the models it is a tenth on average at 10 m (up to half as long again for the C-75), 4 % at 25 m, about 1 % at 50 m, and hardly anything higher up. Making `6. Instructor / WingtipClearance` smaller hardly makes turns quicker (with 0.1 m a turn at 10 m still takes a tenth longer), it only allows a little more bank in the last few metres. 0 switches the limit off, and the protection with it.
- **The vortex ring warning.** "VORTEX RING STATE" stood in the F5 view of the SAH-46 and the UH-90 all the time, and after the first real vortex ring it never came back. Now it shows, and sounds, only when there is one. Besides, when the cockpit's low rotor speed alarm was sounding as you changed to F5, it went on for good; now it stops there (the F5 view's HUD has one of its own).
- **Flight record.** A new column `bankLimit`: the steepest bank allowed at that moment, in degrees; empty where there is no limit.

**1.5.3** — No more nose swinging with the game's *Flight Assist* off, no more rolling to and fro when light and fast. Needs game 0.35 or later.

- **Flight Assist off.** With the assist switched off, the game's fly-by-wire asks for up to three (FS-20) to five times (VT-7, A-19) the pitch rate for the same stick below about corner speed. The instructor's corrections became that much stronger, more than the tail can follow: after a hard manoeuvre the nose of an agile fighter, the FS-12 and the modded F-22 above all, could go on swinging, and in a hard turn it went far past the angle-of-attack limit. The instructor now flies as with the assist on and only converts its stick. It turns as quickly as with the assist on: in the models a short pull of 15 to 30 degrees takes on average up to 0.8 seconds longer than in 1.5.2, a larger turn up to 0.4. Your own keys and joystick still get the full rate at once. The C-75, EW-25 and SFB-81 have no Flight Assist switch and are not affected by this.
- **Rolling to and fro when light and fast.** Beyond about 250 m/s, and mostly with little on board, the FS-12, FS-20 and KR-67, and most of all the modded F-16M King Viper, could roll to and fro by 100 to 200°/s after a hard turn, at worst for more than 7 seconds. Their ailerons take 0.7 to 1.3 seconds from stop to stop. The instructor did not reckon with that: it took the aircraft to roll a third to a fifth as readily as it does, moved the stick far too much, and the ailerons ran after it. It now learns how the aircraft answers to where the ailerons really are, and asks for no more than they can follow. It also allows for whatever else rolls the aircraft, such as a missile left on one wing only. In the game tests (24 hard turns, the aim thrown back to the nose) 1.5.2 rolled to and fro after 16 of them with the F-16M, 9 with the FS-12, 6 with the FS-20 and 3 with the KR-67; now after none. The price: at high speed a light aircraft reaches the bank of a turn 0.2 to 0.3 seconds later (the KR-67 does not), and in the models a light F-16M takes about half a second longer for a small correction. Over whole turns the nose gets to the aim about as quickly as before, and your own stick keeps its full authority.
- **The tail of the F-16M King Viper does not tremble.** The README of 1.5.2 said that it does in game 0.35, and that the nose can swing after violent manoeuvres. That was a fault of our automatic test: it went into the mission before the mod loader had added the aircraft, and the game then flies it with the wing of another one. Started from the main menu, as players do, it does neither.

**1.5.2** — Arrange the F5 view's HUD yourself, HUD size, free-look sensitivity, no more nose swinging on agile fighters, setting descriptions in English, status text off by default. Needs game 0.35 or later.

- **HUD layout editor (F11 in the F5 view).** Drag the gauges and panels of the game's HUD where you want them, resize them with the mouse wheel, right click to put them back; overall sizes, free-look sensitivity, undo and reset in the same window. Meanwhile the mod keeps the aircraft level, on its heading and at its altitude (a helicopter's height stays up to the throttle), climbs over hills in the way, and the fire button does nothing. One arrangement for all aircraft, saved in the config file, only for the F5 view. See [Arranging the HUD](#arranging-the-hud-f11).
- **HUD size in the F5 view.** `2. View / ThirdPersonHudScale` sizes the flight data in the middle of the screen (speed, altitude, angle of attack, Mach and g, fuel and throttle, heading tape, pitch ladder), `ThirdPersonPanelScale` the panels in the corners (weapon and countermeasures, minimap and missile warning list, aircraft status), both from 0.5 to 1.5 with 1 = the game's size, the default. Since game 0.35 the game's own `HMD/HUD Text Scaling` and `Unit Icon Scaling` only affect its cockpit HUD; its `Width` and `Height` sliders move the weapon panel and the minimap in and out, in this view as well. Symbols that mark a place in the world (gun reticle and bomb sight, target boxes, flight path marker) keep their size, and the cockpit view is not changed. At a size other than 1 the pitch ladder's spacing no longer matches real angles on the screen.
- **Free-look sensitivity.** `3. Mouse / FreeLookSensitivity` multiplies `Sensitivity` while the mouse only turns the camera: free look (in the F5 and the cockpit view), and looking around in the F5 view with the stock flight controls. 1 = as before.
- **The nose no longer keeps swinging up and down on agile fighters.** After a hard pull or push an FS-20 could swing its nose up and down by 30–80°/s without coming to rest: for 18 seconds in a flight record at 7000 m and 620–750 km/h, at last with the aim circle standing still. The speed at which it happens depends on altitude and load; by the models the FS-12 and the modded F-16 and F-22 could do it too. The game's fly-by-wire moves the tail at a limited speed, so a nose that is turning ever faster cannot be stopped in time: it overshoots, and overshoots again on the way back. The instructor now looks at how fast the pitch rate is changing and eases the stick correspondingly earlier. In steady flight and gentle manoeuvres practically nothing changes. In the game, a fully loaded FS-20 flew the recorded mouse movement twice and then a programme of hard manoeuvres, about eight minutes in all: before, its nose swung five times for 10–23 seconds, at up to 70°/s; now not once, and it never turns faster than 25°/s. `6. Instructor / PitchBrake` sets how strong this is (0 = off, as before). It counts on the game's *Flight Assist*, which is on by default in these aircraft: with it switched off an agile fighter, the FS-12 above all, can still swing at low speed (below about 650 km/h near the ground, 850 km/h at 7000 m), though in the models less than a quarter as often as in 1.5.1.
- **English and Chinese.** The descriptions of all settings, in F1 and in the config file, used to be in Chinese only. They and the new HUD layout window now follow the language of Windows: Chinese on a Chinese system, English on every other one. With `1. General / Language` you can choose it yourself.
- **The status text is off by default.** The lines in the bottom-left corner (`FLIGHT MOUSE AIM [I]`, `VIEW COCKPIT`, `INSTRUCTOR IDLE` …) sat on the corner of the game's map and players asked for a way to remove them. There always was a setting, `5. HUD / ShowStatus`; it is now off by default, and an existing config is switched off once when updating. Turn it on again if you want the text (it then stays on); `StatusCorner` moves it to another corner. Nothing else changes: the keys, the aim circle and nose cross, and the mod's own messages where the game does not show its report line all work as before.
- **A write-protected config file** no longer keeps the mod from starting.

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
