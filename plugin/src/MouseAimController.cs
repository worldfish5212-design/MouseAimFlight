// MouseAimController.cs - runtime side of the mod.
//
// Two independent switches:
//   flight control  (ToggleKey, I)       mouse-aim instructor  <->  stock flight controls
//   view            (ThirdPersonKey, F5) War Thunder style third-person view on/off; the game's own Switch View
//                                        (L) and its stock views are left alone
// and one for the instructor: the ground avoidance of this aircraft (GroundAvoidanceKey, P)
//
//   Update        mouse -> desired direction (AimDir), free look, view lock, recentre, keys, recorder
//   FixedStep     (PilotPlayerState patch) runs the Instructor, mixes in keyboard / joystick per axis, records
//   DriveWtView   (CameraChaseState patch) the third-person camera, hosted in the game's chase camera state so
//                 the game's own flight HUD and minimap can be shown. Since game 0.35 the game's default HUD is
//                 drawn only in the cockpit view, so the view switches the game to its classic HUD while it is on
//   DriveFirstPerson (CameraCockpitState patch) turns the pilot's head along the aim
//   OnGUI         aim circle, nose cross (when the game HUD is off), status, debug values
//
// HudParts.cs has the size and place of the game's HUD in the third-person view, HudEditor.cs the editor for it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace MouseAimFlight
{
    internal enum ViewKind { None, ThirdPerson, FirstPerson }

    internal sealed class MouseAimController : MonoBehaviour
    {
        public static MouseAimController I;
        public static ManualLogSource Log;

        private const float UnityDegPerUnit = 0.5f; // deg per unit of Input.GetAxisRaw("Mouse X") at sensitivity 1
        private const float MarkerDistance = 3000f;

        public bool InstructorOn;       // flight control mode: true = mouse-aim instructor, false = stock
        public bool WtView;             // War Thunder style third-person view active (hosted in the chase state)
        public Aircraft Current;        // local player's aircraft, or null
        public Vector3 AimDir = Vector3.forward;   // desired direction of flight (world)
        public Vector3 LookDir = Vector3.forward;  // camera direction while free look is held
        public bool FreeLook;
        public bool ViewLocked;

        private ViewKind view;          // view the mod drives, decided in Update
        private ViewKind drawnView;     // view a camera patch actually placed this frame
        private int drawnFrame = -10;
        private CameraBaseState returnState;
        private bool mapWasActive;
        private int mouseGraceFrame = -10;      // no mouse input up to this frame (just after a view switch)

        // Game 0.35+: the HUD mode manager the mod switched to the classic HUD for the third-person view.
        private HUDModeManager forcedHudManager;
        private HUDAppManager vortexBlocks;     // the aircraft's blocks on the classic HUD, and the vortex ring warning among them
        private VRSWarning vortexWarning;
        private PhysicalHUDAppManager cockpitGauges;    // the aircraft's gauges on the cockpit HUD, and the rotor speed gauge among them
        private PhysicalRPMGauge cockpitRotorGauge;
        private static FieldInfo vortexOnField, vortexRotorsField, rotorAlarmField;
        /// <summary>True only inside the mod's own HUDModeManager.SetMode call (mutes the game's side effects).</summary>
        public static bool SwitchingHudMode;
        // The classic HUD's aircraft blocks, while the mod holds them on the HUD centre (see CentreHudBlocks).
        private RectTransform hudBlocksMoved;
        private Vector2 hudBlocksHome;
        /// <summary>A block set further than this from the HUD centre (canvas units) is misplaced, not laid out.</summary>
        private const float HudBlocksMaxOffset = 200f;
        // The game's corner weapon panel, while the mod keeps it on in the third-person view (see ShowWeaponPanel).
        private GameObject weaponPanelShown;
        private HudParts hudParts;      // size and place of the parts of the game's HUD in the third-person view
        private HudEditor hudEditor;    // where the player arranges them (HudEditorKey, F11)
        // The aircraft while the editor is open (see HoldFlight).
        private bool holdFlies, holdLevel;
        private Vector3 holdHeading;
        private float climbOver, lookAheadAt;
        private readonly LevelHold levelHold = new LevelHold();

        private bool aimInit, camInit, fpInit, chaseInit;
        private Quaternion camRot = Quaternion.identity;
        private Vector3 fpDir = Vector3.forward;
        private Vector3 chaseDir = Vector3.forward;
        private Quaternion lockRel = Quaternion.identity, lockWorld = Quaternion.identity;
        private float distAdjust, zoomSpeed, fovAdjust;
        private float lookYaw, lookPitch, lastLookTime;

        private readonly Instructor instructor = new Instructor();
        private readonly InstructorParams prm = new InstructorParams();
        private readonly HeloInstructor helo = new HeloInstructor();
        private readonly HeloParams heloPrm = new HeloParams();
        private readonly FlightRecorder recorder = new FlightRecorder();
        private InstructorOutput lastOut;
        private float lastInstructorTime = -10f;
        private bool manualPitch, manualRoll, manualYaw;
        private bool guardOn = true;            // the ground avoidance of this aircraft, see ToggleGuard
        private bool guardSetting = true;       // the setting it has started from
        private bool handPitch, handTurn;       // the player had the axis since the last look (see HoldFlight)
        private string toast;
        private float toastUntil;
        private bool toastAlone;                // the message is shown even where the mod draws nothing else

        // Roll response (authority and damping at corner-speed dynamic pressure), learned in flight.
        private readonly RollLearner rollLearner = new RollLearner();
        private readonly AileronLearner ailerons = new AileronLearner();
        private int aileronTries;
        private float aileronNextTime;
        private static FieldInfo rollRangeField, servoSpeedField;
        private readonly float[] aileronHist = new float[12];
        private readonly float[] rollRateHist = new float[12];
        private int histCount;
        private float lastFbwRoll = float.NaN;
        private bool unassisted;               // the flight assist is off, or has been and the fly-by-wire is still changing over
        private bool filterRan;                 // ... which it does only while the game runs its filter
        private float lastLimited;
        private readonly WingTips wingTips = new WingTips();
        private float lastBloodPressure = 1f, lastGLimit, lastPilotG;
        private bool lastWasHelo;
        // Third-person camera pose of this frame (placed once, as early as possible in the frame).
        private int camPlacedFrame = -1;
        private Vector3 camPlacedPos;
        private Quaternion camPlacedRot;
        private static FieldInfo chaseLayerMaskField;
        private static FieldInfo fbwRollTightnessField, heloFbwField, heloFbwMaxRateField, heloFbwEnabledField, fuelReadingField, throttleReadingField, fbwAlphaLimiterField;
        private static bool extraFieldsLooked;
        private bool waterlineHidden, waterlineMoved;
        private Vector3 waterlineLocal;
        private FlightHud waterlineHud;

        private bool unityMouseOk = true;
        private static FieldInfo hudCanvasField;
        private static FieldInfo flightAssistField;
        private static FieldInfo fbwMaxRollField, fbwMaxRollSpeedField, fbwCornerField, cfMinSpeedField, cfMinAltField, fbwGLimitField, fbwMaxPitchField, fbwLimitedField, fbwRollTrimField;
        private static bool fbwFieldsLooked;
        private Texture2D ringTex, whiteTex;
        private GUIStyle textStyle;
        private string aimColorText, noseColorText;
        private Color aimColor = new Color(1f, 1f, 1f, 0.85f);
        private Color noseColor = new Color(0.55f, 1f, 0.55f, 0.9f);
        private static readonly Color WarnColor = new Color(1f, 0.35f, 0.25f, 0.95f);
        private int errorCount;

        private void Awake()
        {
            hudParts = new HudParts();
            hudEditor = new HudEditor(hudParts);
        }

        // ------------------------------------------------------------------ input (Update)

        private void Update()
        {
            try { Tick(); }
            catch (Exception e)
            {
                Fail("Update", e);
                CloseHudEditor();       // the mouse must not stay with it
            }
            try
            {
                hudEditor.ReturnMouse(false);
                hudEditor.SaveAgain(false);
            }
            catch (Exception e) { Fail("HUD editor", e); }
        }

        private void Tick()
        {
            bool typing = NuclearOption.MissionEditorScripts.InputFieldChecker.InsideInputField;
            if (!typing && Pressed(Settings.ToggleKey.Value))
            {
                InstructorOn = !InstructorOn;
                aimInit = false;
                ViewLocked = false;
                instructor.Reset();
                Report(InstructorOn ? "Flight control: <b>Mouse Aim</b>" : "Flight control: <b>Stock</b>");
            }
            if (!typing && Pressed(Settings.RecorderKey.Value)) SaveRecording();

            Aircraft ac;
            if (!GameManager.GetLocalAircraft(out ac) || ac == null)
            {
                CloseHudEditor();
                Current = null;
                view = ViewKind.None;
                FreeLook = false;
                ViewLocked = false;
                RestoreHudMode();
                RestoreHudFixes();
                return;
            }
            if (ac != Current)
            {
                CloseHudEditor();
                Current = ac;
                aimInit = false;
                ViewLocked = false;
                instructor.Reset();
                helo.Reset();
                recorder.Clear();
                rollLearner.Reset();
                ailerons.Reset();
                aileronTries = 0;
                aileronNextTime = 0f;
                histCount = 0;
                lastFbwRoll = float.NaN;
                unassisted = true;
                filterRan = false;
                wingTips.Reset();
                guardOn = guardSetting = Settings.GroundAvoidance.Value;
            }
            if (guardSetting != Settings.GroundAvoidance.Value) guardOn = guardSetting = Settings.GroundAvoidance.Value;    // changed in flight (F1)
            if (!typing && Pressed(Settings.GroundAvoidanceKey.Value)) ToggleGuard(ac);
            wingTips.Update(ac, Log);
            UpdateAileronSpeed(ac);
            if (!aimInit) InitAim(ac);

            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam != null && !typing && Pressed(Settings.ThirdPersonKey.Value))
            {
                if (WtView && cam.currentState == cam.chaseState) ExitWtView(cam, returnState);
                else EnterWtView(cam, ac);
            }

            view = ViewFor(cam, ac);
            // safety net: the classic HUD is only for the third-person view, whatever route ended it
            if (view != ViewKind.ThirdPerson)
            {
                RestoreHudMode();
                RestoreHudFixes();
            }
            TickHudEditor(ac, !typing && Pressed(Settings.HudEditorKey.Value));
            if (view == ViewKind.None)
            {
                FreeLook = false;
                return;
            }

            Rewired.Player player = GameManager.playerInput;
            bool cursor = Cursor.visible;
            bool aimMode = MouseAimActive(ac);
            bool fl = !cursor && !typing && (Held(Settings.FreeLookKey.Value) ||
                      (Settings.FreeLookUsesGameBinding.Value && player != null && player.GetButton("Free Look")));
            if (fl && !FreeLook) LookDir = cam.transform.forward;
            FreeLook = fl;

            if (!cursor && !typing)
            {
                if (aimMode)
                {
                    bool wantLock = ViewLocked;
                    if (Settings.ViewLockHold.Value) wantLock = Held(Settings.ViewLockKey.Value);
                    else if (Pressed(Settings.ViewLockKey.Value)) wantLock = !ViewLocked;
                    if (wantLock != ViewLocked) SetViewLock(wantLock, cam, ac);
                }
                if (Settings.CenterRecentersAim.Value && player != null && player.GetButtonDown("Center")) Recenter(ac);
            }
            if (!aimMode) ViewLocked = false;
            if (!cursor && !hudEditor.HoldsMouse) ApplyMouse(cam, player, aimMode);     // not the rest of a drag that the editor closed on

            // Stock flight controls in the third-person view: the look-around eases back behind the aircraft.
            if (!aimMode && view == ViewKind.ThirdPerson && !FreeLook && Time.unscaledTime - lastLookTime > Settings.LookReturnDelay.Value)
            {
                float k = 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime);
                lookYaw = Mathf.Lerp(Mathf.DeltaAngle(0f, lookYaw), 0f, k);
                lookPitch = Mathf.Lerp(lookPitch, 0f, k);
            }
        }

        private ViewKind ViewFor(CameraStateManager cam, Aircraft ac)
        {
            if (cam == null || ac == null || cam.followingUnit != ac) return ViewKind.None;
            if (ac.cockpit == null || ac.cockpit.IsDetached()) return ViewKind.None;
            CameraBaseState st = cam.currentState;
            if (st == null) return ViewKind.None;
            if (WtView && st == cam.chaseState) return ViewKind.ThirdPerson;
            if (st == cam.cockpitState && MouseAimActive(ac) && Settings.FirstPersonMouseAim.Value && !HeadTracking()) return ViewKind.FirstPerson;
            return ViewKind.None;
        }

        private static bool InstructorAllowed(Aircraft ac)
        {
            return Settings.RotorcraftMouseAim.Value || !(ac.GetControlsFilter() is HeloControlsFilter);
        }

        private bool MouseAimActive(Aircraft ac)
        {
            return InstructorOn && ac != null && InstructorAllowed(ac);
        }

        /// <summary>
        /// The player says himself whether the aircraft is to be kept from flying into the ground: no height and no angle tells a dive at a
        /// target, or a drone on its way into one, from an aim left a little low. It counts for this aircraft only. Many are lost in an attack, with
        /// the protection off, and the next one would be without it too.
        /// </summary>
        private void ToggleGuard(Aircraft ac)
        {
            if (ac.GetControlsFilter() is HeloControlsFilter) Report("Ground avoidance: <b>not for helicopters</b>");
            else if (!MouseAimActive(ac)) Report("Ground avoidance: <b>with mouse aim only</b> (" + Settings.ToggleKey.Value + ")");
            else
            {
                guardOn = !guardOn;
                Report("Ground avoidance: <b>" + (guardOn ? "On" : "Off") + "</b>");
            }
        }

        private static bool HeadTracking()
        {
            return PlayerSettings.useTrackIR && (int)PlayerSettings.headTrackerType != 0;
        }

        private void InitAim(Aircraft ac)
        {
            AimDir = ac.cockpit != null ? ac.cockpit.xform.forward : ac.transform.forward;
            LookDir = AimDir;
            camInit = false;
            fpInit = false;
            chaseInit = false;
            distAdjust = 0f;
            zoomSpeed = 0f;
            fovAdjust = 0f;
            lookYaw = 0f;
            lookPitch = 0f;
            aimInit = true;
        }

        private void Recenter(Aircraft ac)
        {
            AimDir = ac.cockpit.xform.forward;
            LookDir = AimDir;
            lookYaw = 0f;
            lookPitch = 0f;
        }

        private void SetViewLock(bool on, CameraStateManager cam, Aircraft ac)
        {
            ViewLocked = on;
            if (on)
            {
                Quaternion r = cam.transform.rotation;
                lockWorld = r;
                lockRel = Quaternion.Inverse(ac.cockpit.xform.rotation) * r;
                AimDir = KeepInView(AimDir, cam);
            }
            Report(on ? "View <b>Locked</b>" : "View <b>Unlocked</b>");
        }

        // ------------------------------------------------------------------ HUD editor

        /// <summary>The HUD stands still in the middle of the screen while it is arranged, whatever layout is set.</summary>
        private HudLayout Layout { get { return hudEditor.Open ? HudLayout.Fixed : Settings.ThirdPersonHudLayout.Value; } }

        /// <summary>True while the mouse belongs to the HUD editor (see HudEditor.HoldsMouse).</summary>
        public bool EditorHoldsMouse { get { return hudEditor.HoldsMouse; } }

        private void TickHudEditor(Aircraft ac, bool key)
        {
            if (hudEditor.Open)
            {
                bool stay = !key && EditorPossible() && HudEditor.CursorIsOurs;
                string trouble = stay ? Trouble(ac) : null;
                if (trouble != null)
                {
                    // Given back in the middle of a pull-up, it goes on. The aim follows the nose up and may still be on the ground.
                    if (climbOver > Elevation(AimDir)) AimHold(climbOver);
                    ReportTrouble(trouble);
                    stay = false;
                }
                if (stay)
                {
                    HoldFlight(ac);
                    try { stay = hudEditor.Tick(); }
                    catch (Exception e)
                    {
                        Fail("HUD editor", e);
                        stay = false;
                    }
                }
                if (!stay) CloseHudEditor();
                return;
            }
            if (!key || Cursor.visible) return;
            if (view != ViewKind.ThirdPerson) Report("HUD layout: <b>third-person view only</b> (" + Settings.ThirdPersonKey.Value + ")");
            else if (EditorPossible())
            {
                string trouble = StartHold(ac);
                if (trouble == null)
                {
                    hudEditor.Flown = holdFlies;
                    hudEditor.Start();
                }
                else ReportTrouble(trouble);
            }
        }

        private static void ReportTrouble(string what) { Report("HUD layout closed: <b>" + what + "</b>"); }

        /// <summary>
        /// In the third-person view of an aircraft that still flies, with nothing of the game's in front of it: big map,
        /// pause menu, hidden HUD.
        /// </summary>
        private bool EditorPossible()
        {
            return view == ViewKind.ThirdPerson && !Current.disabled && !DynamicMap.mapMaximized && !GameplayUI.GameIsPaused && !GameplayUI.UIHidden;
        }

        private void CloseHudEditor()
        {
            if (!hudEditor.Open) return;
            holdFlies = false;
            mouseGraceFrame = Time.frameCount + 2;      // the cursor goes back to the middle of the screen
            try { hudEditor.Close(); }
            catch (Exception e) { Fail("HUD editor", e); }
        }

        /// <summary>
        /// NightVision.BlockToggle postfix: the game's night vision key is dead as long as any cursor flag is set, so with the
        /// editor's own too. No other key of the game asks for the flags.
        /// </summary>
        public bool NightVisionKeyWorks
        {
            get
            {
                return hudEditor.Open && HudEditor.CursorIsOurs && !SettingsWindow.Open && !NuclearOption.MissionEditorScripts.InputFieldChecker.InsideInputField;
            }
        }

        /// <summary>
        /// GameplayUI.Update prefix: Esc (the game's Pause key) closes the editor and does not open the pause menu as well.
        /// </summary>
        public bool PauseKeyClosesEditor()
        {
            if (!hudEditor.Open) return false;
            Rewired.Player player = GameManager.playerInput;
            if (!Input.GetKeyDown(KeyCode.Escape) && (player == null || !player.GetButtonDown("Pause"))) return false;
            CloseHudEditor();
            return true;
        }

        /// <summary>
        /// The mouse is busy while the HUD is arranged, so the instructor flies the aircraft on once it is in the air - with
        /// stock flight controls too, and a rotorcraft whatever RotorcraftMouseAim says. The heading is that of its nose, also
        /// when the aim is somewhere else: flown to its end with nobody watching, a wide turn took a C-75 into the ground, and
        /// a bank limit against that made fighters climb away. The nose is ahead of the path by about what the roll-out takes.
        /// A helicopter keeps the attitude of its nose too, unless it was diving at something or stopping: held for minutes,
        /// the one ends in the ground and the other in flying backwards. The same goes for an aeroplane as slow as one, which
        /// has no speed to climb with.
        /// When something needs the pilot now, it says what and does nothing (see Trouble).
        /// </summary>
        private string StartHold(Aircraft ac)
        {
            Rigidbody rb = ac.CockpitRB();
            Vector3 v = rb != null ? rb.linearVelocity : Vector3.zero, nose = ac.cockpit.xform.forward;
            bool helo = ac.GetControlsFilter() is HeloControlsFilter;
            holdFlies = !OnGround(ac);
            holdHeading = Flat(nose);
            if (holdHeading == Vector3.zero) holdHeading = Flat(v.normalized);
            if (holdHeading == Vector3.zero) holdHeading = Flat(ac.cockpit.xform.up);       // straight up or down: where a pull takes it
            holdLevel = handPitch = handTurn = false;
            lookAheadAt = 0f;
            string trouble = Trouble(ac);
            if (trouble != null)
            {
                holdFlies = false;
                return trouble;
            }
            if (!holdFlies) return null;
            AimDir = nose;
            if (helo || v.magnitude < 60f) AimHold(Mathf.Clamp(Elevation(nose), -10f, helo ? 5f : 10f));
            return null;
        }

        private void AimHold(float elevation)
        {
            float e = elevation * Mathf.Deg2Rad;
            AimDir = (holdHeading * Mathf.Cos(e) + Vector3.up * Mathf.Sin(e)).normalized;
        }

        /// <summary>Degrees above the horizon.</summary>
        private static float Elevation(Vector3 v) { return Mathf.Asin(Mathf.Clamp(v.normalized.y, -1f, 1f)) * Mathf.Rad2Deg; }

        /// <summary>The direction on the horizon; zero when it points almost straight up or down.</summary>
        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.magnitude > 0.17f ? v.normalized : Vector3.zero;
        }

        /// <summary>
        /// Every frame while the editor is open. An aeroplane in flight levels off and then keeps its altitude: arranging the
        /// HUD can take minutes, and it may have been opened in a dive. So does a rotorcraft that is fast enough to fly on its
        /// wings (VL-49, UH-90). Helicopters, and anything as slow as one, keep the aim they have, which is what they do
        /// anyway when the mouse is left alone; their height is the collective's business.
        /// It climbs over what stands in its way, and to a safe height when it is very low (see Trouble).
        /// The player may take over at any time: the aircraft then keeps the heading and the altitude it has been left with
        /// and does not go back to the old ones, which may be behind the hill it was just pulled over. A stick that does not
        /// come to rest in the middle has not taken over.
        /// </summary>
        private void HoldFlight(Aircraft ac)
        {
            bool pitch = handPitch, turn = handTurn;
            handPitch = handTurn = false;
            Rigidbody rb = ac.CockpitRB();
            if (!holdFlies || rb == null || holdHeading == Vector3.zero || OnGround(ac)) return;
            Vector3 v = rb.linearVelocity, front = ac.cockpit.xform.forward;
            float speed = v.magnitude;
            bool rotor = ac.GetControlsFilter() is HeloControlsFilter;
            if (pitch || turn)
            {
                Vector3 to = Flat(speed < 60f || rotor && !holdLevel ? front : v);
                if (to != Vector3.zero) holdHeading = to;
                AimHold(Elevation(AimDir));
            }
            if (speed < SlowestLevel(rotor))
            {
                if (holdLevel) AimHold(rotor ? 0f : Mathf.Clamp(Elevation(AimDir), -10f, 10f));     // it may just have come out of a climb
                holdLevel = false;
                return;
            }
            float path = Elevation(v), nose = Elevation(front);
            if (pitch) levelHold.Start(nose, path, nose);
            else if (!holdLevel) levelHold.Start(Elevation(AimDir), path, nose);
            else if (lastOut.GroundUrgency > 0f) levelHold.Forget();       // the ground has come up to it
            holdLevel = true;
            levelHold.Step(rb.position.GlobalY(), speed, path, nose, climbOver, Time.deltaTime);
            AimHold(levelHold.Elevation);
        }

        /// <summary>The speed below which the level is not held: nothing but its nose is, as with a helicopter.</summary>
        private float SlowestLevel(bool rotor) { return !rotor ? 60f : holdLevel ? 95f : 110f; }

        /// <summary>
        /// Four times a second: what the pilot has to have the aircraft back for, in time, or null. That is the throttle when
        /// there is too little of it for level flight (LevelHold.Slowest), and the ground ahead: an aeroplane is taken over it
        /// (climbOver), unless it cannot get that high; how high a helicopter flies is the pilot's business.
        /// </summary>
        private string Trouble(Aircraft ac)
        {
            Rigidbody rb = ac.CockpitRB();
            if (!holdFlies || rb == null || OnGround(ac) || Time.time < lookAheadAt) return null;
            bool first = lookAheadAt == 0f, rotor = ac.GetControlsFilter() is HeloControlsFilter;
            lookAheadAt = Time.time + 0.25f;
            climbOver = -90f;
            Vector3 at = rb.position, v = rb.linearVelocity, way = Flat(v), to = holdHeading;
            float speed = v.magnitude, over = new Vector2(v.x, v.z).magnitude, slowest = rotor ? 95f : 60f;     // see SlowestLevel
            // slower than 60 m/s a jet that can hover stands on its nozzles, and its wing says nothing
            if (!rotor && speed > (ac.GetControlsFilter() != null && ac.GetControlsFilter().HasAutoHover() ? 60f : 30f))
            {
                Vector3 b = Quaternion.Inverse(rb.rotation) * v;
                float limiter = AlphaLimiter(ac), own = AoALimitFor(ac);       // the player may have set a lower one
                if (own > 0f && (limiter <= 0f || own < limiter)) limiter = own;
                float needed = levelHold.Slowest(speed, Mathf.Atan2(-b.y, b.z) * Mathf.Rad2Deg, ac.gForce, limiter, first);
                if (needed >= speed) return "too slow";
                slowest = Mathf.Max(slowest, needed);
            }
            const string ground = "ground ahead";
            int what = PhysicsLayers.AutopilotAvoid | PhysicsLayers.ShipsMask;
            float height = at.y - GroundAt(at, what);
            if (height < 0f)
            {
                // Inside one of the volumes that the game keeps its autopilots out of. They fit what stands in them, but the
                // one over the big city is far higher than its roofs: from in there only the houses count.
                what &= ~PhysicsLayers.ExclusionZonesMask;
                height = at.y - GroundAt(at, what);
            }
            if (way == Vector3.zero) way = to;
            if (way == Vector3.zero) return null;
            if (speed < SlowestLevel(rotor)) return GroundAhead.Hit((a, b, low) => Highest(at, way, a, b, low, what), at.y, height, over, v.y) ? ground : null;
            // where it flies now, and where it is turning to
            bool turning = to != Vector3.zero && Vector3.Angle(way, to) > 5f, blocked;
            climbOver = GroundAhead.Climb((a, b, low) =>
            {
                Vector2 one = Highest(at, way, a, b, low, what), other = turning ? Highest(at, to, a, b, low, what) : one;
                return other.y > one.y ? other : one;
            }, at.y, height, Mathf.Max(30f, over), speed - slowest, Elevation(v), out blocked);
            return blocked ? ground : null;
        }

        /// <summary>How high the ground, the sea or a ship is there: straight down from high above, as the game's autopilot looks.</summary>
        private static float GroundAt(Vector3 p, int what)
        {
            RaycastHit hit;
            p.y = Datum.LocalSeaY;
            return Physics.Linecast(p + Vector3.up * 5000f, p, out hit, what, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;
        }

        /// <summary>
        /// The highest place between two distances on the way (see GroundAhead.Strip): a box somewhat wider than the aircraft,
        /// and more so further away, is let down on that part of it.
        /// </summary>
        private Vector2 Highest(Vector3 at, Vector3 way, float from, float to, float floor, int what)
        {
            RaycastHit hit;
            Vector3 p = at + way * ((from + to) * 0.5f);
            p.y = Datum.LocalSeaY + 5000f;
            floor = Mathf.Max(floor, Datum.LocalSeaY);
            if (floor >= p.y || !Physics.BoxCast(p, new Vector3(wingTips.HalfSpan + 5f + Mathf.Min(10f, to * 0.05f), 0.5f, (to - from) * 0.5f), Vector3.down, out hit, Quaternion.LookRotation(way), p.y - floor,
                                 what, QueryTriggerInteraction.Ignore)) return new Vector2(to, floor);
            return new Vector2(Mathf.Clamp(Vector3.Dot(hit.point - at, way), from, to), hit.point.y);
        }

        /// <summary>
        /// With the landing gear down, the test of the stock code. That counts from the aircraft's origin, though, and the radar altitude
        /// from its wheels, so it says "on the ground" up to 3.3 m above it with a fighter and up to 5.6 m with a C-75. An aeroplane in
        /// fast flight with its gear up is not: there, of all places, the instructor left the ground guard and the turns out.
        /// </summary>
        private static bool OnGround(Aircraft ac)
        {
            if (!ac.gearDeployed && ac.speed > 30f && !(ac.GetControlsFilter() is HeloControlsFilter)) return false;
            return ac.radarAlt < ac.definition.spawnOffset.y + 1f;
        }

        // ------------------------------------------------------------------ third-person view on / off

        private void EnterWtView(CameraStateManager cam, Aircraft ac)
        {
            if (ac.cockpit == null || ac.cockpit.IsDetached() || cam.followingUnit != ac) return;
            CameraBaseState prev = cam.currentState;
            returnState = prev == null || prev == cam.chaseState ? (CameraBaseState)cam.cockpitState : prev;
            mapWasActive = SceneSingleton<DynamicMap>.i != null && SceneSingleton<DynamicMap>.i.gameObject.activeSelf;
            WtView = true;
            camInit = false;
            chaseInit = false;
            lookYaw = 0f;
            lookPitch = 0f;
            cam.SwitchState(cam.chaseState);
            if (cam.currentState != cam.chaseState)
            {
                WtView = false;
                return;
            }
            if (SceneSingleton<FlightHud>.i != null) SceneSingleton<FlightHud>.i.SetAircraft(ac);
            EnsureHud();
        }

        private void ExitWtView(CameraStateManager cam, CameraBaseState target)
        {
            WtView = false;
            if (target == null || target == cam.chaseState) target = cam.cockpitState;
            RestoreHudMode();
            RestoreHudFixes();
            cam.SwitchState(target);
            if (target != cam.cockpitState && !mapWasActive && SceneSingleton<DynamicMap>.i != null && !DynamicMap.mapMaximized)
                DynamicMap.EnableCanvas(false);
        }

        /// <summary>
        /// CameraChaseState.ChangeState prefix. Since game 0.35 the camera manager reads the Switch View key itself
        /// (tap = next view, 1 s hold = camera menu) and asks the current state for the next one; the stock chase
        /// state goes on to the fly-by camera. From the mod's third-person view the key goes back to the cockpit,
        /// the start of the stock view cycle. True when handled (the stock switch is skipped).
        /// </summary>
        public bool SwitchViewFromWtView(CameraStateManager cam)
        {
            Aircraft ac = Current;
            if (cam == null || !WtView || ac == null || ViewFor(cam, ac) != ViewKind.ThirdPerson) return false;
            ExitWtView(cam, cam.cockpitState);
            return true;
        }

        /// <summary>CameraStateManager.SwitchState prefix: the game's own HUD is back before the next view starts.</summary>
        public void BeforeCameraSwitch(CameraStateManager cam, CameraBaseState state)
        {
            if (cam != null && state != cam.chaseState)
            {
                RestoreHudMode();
                RestoreHudFixes();
            }
        }

        /// <summary>CameraStateManager.SwitchState postfix: leaving the chase state by any route ends the view.</summary>
        public void OnCameraSwitched(CameraStateManager cam)
        {
            camInit = false;
            fpInit = false;
            chaseInit = false;
            // The game ignores view input for a frame after entering the cockpit (a mouse jump on the switch);
            // here that jump would move the direction the aircraft is flown to.
            mouseGraceFrame = Time.frameCount + 1;
            // the state the manager is really in: a switch can be refused (mission editor)
            if (WtView && cam != null && cam.currentState != cam.chaseState) WtView = false;
        }

        /// <summary>
        /// Keeps the game's flight HUD and minimap on in the third-person view. The game only turns them back on
        /// for the cockpit view after the big map is closed, so this re-asserts them every frame (cheaply).
        /// </summary>
        private void EnsureHud()
        {
            try { EnsureClassicHud(); }
            catch (Exception e) { Fail("HUD mode", e); }
            if (GameplayUI.UIHidden) return; // "Hide UI" in the pause menu: the game switched its HUD off on purpose
            if (DynamicMap.mapMaximized) return;
            if (Settings.ThirdPersonGameHud.Value && SceneSingleton<FlightHud>.i != null && !FlightHudCanvasActive())
            {
                FlightHud.EnableCanvas(true);
                // EnableCanvas re-applies the game's HUD settings, the corner weapon panel's among them
                if ((object)weaponPanelShown != null) ShowWeaponPanel();
            }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (Settings.ThirdPersonMinimap.Value && map != null && !map.gameObject.activeSelf)
                DynamicMap.EnableCanvas(true);
        }

        /// <summary>
        /// Game 0.35 has two HUDs: the classic screen HUD of earlier versions (HUDMode.LegacyCanvas) and the new
        /// cockpit HUD (Physical3D, the default), which is projected in the cockpit and drawn only while the camera
        /// is in cockpit mode. In Physical3D the game switches the classic flight symbols, gauges, unit markers and
        /// report text off, so an outside view has no HUD at all. While the third-person view is on (and set to show
        /// the game HUD) the game is switched to its classic HUD, with its own SetMode, and back when the view ends.
        /// Not during the cockpit start-up sequence: that would leave the cockpit HUD hidden afterwards.
        /// </summary>
        private void EnsureClassicHud()
        {
            HUDModeManager m = SceneSingleton<HUDModeManager>.i;
            if (forcedHudManager != null && forcedHudManager != m) forcedHudManager = null; // another scene
            if (!Settings.ThirdPersonGameHud.Value)
            {
                RestoreHudMode();
                return;
            }
            if (m == null || BootHandler.IsBooting) return;
            if (m.IsPhysical3D)
            {
                // Noted before the call: SetMode changes the mode first and then runs the HUD's handlers, so if one of
                // those throws the mode is already changed and still has to be put back when the view ends.
                forcedHudManager = m;
                SetHudMode(m, HUDMode.LegacyCanvas);
            }
            // (another mod may have the classic HUD on in the cockpit too: then its blocks stay as they are)
            if ((object)forcedHudManager == null) return;
            SilenceCockpitRotorAlarm();
            KeepVortexWarning();
        }

        /// <summary>
        /// The low rotor speed alarm of the cockpit HUD sounds until the gauge itself stops it, and the game does not update
        /// that gauge while the classic HUD is on: an alarm from the cockpit went on for the rest of the view. (Closing the
        /// game's settings updates it once, and can set the alarm off there.) The classic HUD's own gauge has one of its own.
        /// </summary>
        private void SilenceCockpitRotorAlarm()
        {
            PhysicalHUDAppManager gauges = SceneSingleton<PhysicalHUDAppManager>.i;
            if (cockpitGauges != gauges || (object)cockpitGauges == null)
            {
                cockpitGauges = gauges;
                cockpitRotorGauge = gauges != null ? gauges.GetComponentInChildren<PhysicalRPMGauge>(true) : null;
                if (rotorAlarmField == null) rotorAlarmField = AccessTools.Field(typeof(PhysicalRPMGauge), "rpmWarningSource");
            }
            if (cockpitRotorGauge == null || rotorAlarmField == null) return;
            AudioSource alarm = rotorAlarmField.GetValue(cockpitRotorGauge) as AudioSource;    // it has none before it is set up
            if (alarm != null && alarm.isPlaying) alarm.Stop();
        }

        /// <summary>
        /// "VORTEX RING STATE", the helicopters' warning on the classic HUD. Its block switches its own object on and off,
        /// and the game updates only the blocks that are on. Changing over to the classic HUD turns every block on: the
        /// warning stood there from the start without a vortex ring, and after the first real one it went out for good.
        /// So while the third-person view shows the classic HUD the block is put out when it is on without a reason, and
        /// updated while it is off - it then comes on by itself, with its sound, when there is a vortex ring.
        /// </summary>
        private void KeepVortexWarning()
        {
            HUDAppManager blocks = SceneSingleton<HUDAppManager>.i;
            if (vortexBlocks != blocks || (object)vortexBlocks == null)
            {
                vortexBlocks = blocks;
                vortexWarning = blocks != null ? blocks.GetComponentInChildren<VRSWarning>(true) : null;
                if (vortexOnField == null) vortexOnField = AccessTools.Field(typeof(VRSWarning), "inVRS");
                if (vortexRotorsField == null) vortexRotorsField = AccessTools.Field(typeof(VRSWarning), "sources");
            }
            VRSWarning w = vortexWarning;
            // no helicopter, or not set up yet (HUDAppManager.Start)
            if (w == null || vortexOnField == null || vortexRotorsField == null || vortexRotorsField.GetValue(w) == null) return;
            Transform around = w.transform.parent;
            if (around != null && !around.gameObject.activeInHierarchy) return;     // the HUD is off altogether
            if (!w.gameObject.activeSelf) w.Refresh();
            else if (!(bool)vortexOnField.GetValue(w)) w.gameObject.SetActive(false);
        }

        /// <summary>Back to the game's own HUD mode, if (and only if) the mod changed it.</summary>
        public void RestoreHudMode()
        {
            HUDModeManager m = forcedHudManager;
            if ((object)m == null) return;
            forcedHudManager = null;
            try
            {
                if (m != null && m.CurrentMode == HUDMode.LegacyCanvas) SetHudMode(m, HUDMode.Physical3D);
            }
            catch (Exception e) { Fail("HUD mode restore", e); }
        }

        private static void SetHudMode(HUDModeManager m, HUDMode mode)
        {
            // SetMode also posts a "HUD Mode" message, replays the weapon-switch sound and resets the HUD
            // options; those are muted while this flag is set (Patches.cs).
            // It also rebuilds the weapon's HUD, and the bomb sight's sets the camera's wanted field of view to the
            // cockpit default: kept as it was (the third-person view zooms around that value).
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            float fov = cam != null ? cam.desiredFOV : 0f;
            SwitchingHudMode = true;
            try { m.SetMode(mode); }
            finally
            {
                SwitchingHudMode = false;
                if (cam != null) cam.desiredFOV = fov;
            }
        }

        private void OnDestroy()
        {
            CloseHudEditor();
            hudEditor.ReturnMouse(true);
            hudEditor.SaveAgain(true);
            RestoreHudMode();
            RestoreHudFixes();
        }

        /// <summary>
        /// FlightHud.Update postfix. The game centres its HUD on the projected nose and rolls it with the
        /// aircraft, which is right in the cockpit but unreadable from outside during manoeuvres. In the
        /// third-person view the HUD is kept upright, and with the Fixed layout pinned to the screen centre; the
        /// game's nose symbol (waterline) is then hidden and the mod's nose cross marks the nose instead.
        /// </summary>
        public void AdjustHud(FlightHud hud, Transform center, Component compass, GameObject pitchCenter)
        {
            Transform ladder = pitchCenter != null ? pitchCenter.transform : null;
            bool inView = HudUprightInView();
            HudLayout layout = Layout;
            bool drawn = WtViewDrawn();
            // the corner panels are on screen with either HUD, so also before and during the cockpit start-up sequence
            if (drawn) hudParts.Panels(hud);
            else hudParts.RestorePanels();
            // what the classic HUD lacks in an outside view, with every layout
            if (drawn && center != null && hud.LegacyHUDVisible)
            {
                CentreHudBlocks(center);
                ShowWeaponPanel();
                hudParts.FlightData(center, compass, ladder);
            }
            else RestoreFlightData();
            // nothing to lay out while the game keeps its classic flight symbols off (cockpit HUD mode)
            if (!inView || center == null || !hud.LegacyHUDVisible)
            {
                RestoreWaterline();
                return;
            }
            // FlightHud.Update has just put the centre on the nose and rolled it, placed the flight path marker on
            // its screen point and levelled the pitch ladder with the camera. The weapon
            // symbols hang under the centre too but are placed later, in CombatHUD.LateUpdate. Moving the centre
            // now would carry the marker and the ladder along if they hang under it, so both go back to where the
            // game put them.
            Vector3 nose = center.position;
            Quaternion ladderRot = ladder != null ? ladder.rotation : Quaternion.identity;
            center.rotation = Quaternion.identity;
            Transform fpm = hud.velocityVector != null ? hud.velocityVector.transform : null;
            Vector3 fpmPos = fpm != null ? fpm.position : Vector3.zero;
            if (layout == HudLayout.Fixed)
            {
                center.position = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f);
                if (hud.waterline != null)
                {
                    if (waterlineHud != hud) RestoreWaterline();
                    waterlineHud = hud;
                    if (hud.waterline.enabled)
                    {
                        hud.waterline.enabled = false;
                        waterlineHidden = true;
                    }
                    // The gun mode turns the waterline back on with the gear down (CombatHUD.LateUpdate, after this
                    // hook); it then marks the real nose rather than the screen centre.
                    if (!waterlineMoved)
                    {
                        waterlineLocal = hud.waterline.transform.localPosition;
                        waterlineMoved = true;
                    }
                    if (nose.z == 0f) hud.waterline.transform.position = nose;
                }
            }
            else RestoreWaterline();
            if (fpm != null) fpm.position = fpmPos;
            if (ladder != null) ladder.rotation = ladderRot;
        }

        /// <summary>
        /// The classic HUD's aircraft blocks (speed, altitude, climb rate, fuel, throttle, nozzle ...) are one prefab
        /// per aircraft, hung under the HUD centre and laid out around it. The EW-25's prefab root sits half a
        /// 1920x1080 screen away from the centre (960, 540), so in the game's classic HUD the whole set is off the
        /// top-right corner of the screen - never seen in the game itself, whose cockpit HUD draws these blocks.
        /// While the third-person view shows the classic HUD such a root is held on the centre, where every other
        /// aircraft has it; it goes back when the view ends.
        /// </summary>
        private void CentreHudBlocks(Transform center)
        {
            HUDAppManager apps = SceneSingleton<HUDAppManager>.i;
            RectTransform root = apps != null ? apps.transform as RectTransform : null;
            if ((object)hudBlocksMoved != null && hudBlocksMoved != root) RestoreHudBlocks();
            if (root == null || root.parent != center) return;
            if ((object)hudBlocksMoved == null)
            {
                if (root.anchoredPosition.sqrMagnitude < HudBlocksMaxOffset * HudBlocksMaxOffset) return;
                hudBlocksMoved = root;
                hudBlocksHome = root.anchoredPosition;
            }
            if (root.anchoredPosition != Vector2.zero) root.anchoredPosition = Vector2.zero;
        }

        private void RestoreHudBlocks()
        {
            if (hudBlocksMoved != null) hudBlocksMoved.anchoredPosition = hudBlocksHome;
            hudBlocksMoved = null;
        }

        /// <summary>
        /// The game's "weapons display" setting puts the selected weapon and the countermeasures on the cockpit HUD
        /// (0), in the panel in the top-right corner (1, the default) or nowhere (2). The cockpit HUD is not drawn
        /// in an outside view and the classic HUD has no weapon block of its own, so with the first choice the
        /// third-person view showed no weapon at all. There the corner panel is switched on for as long as the
        /// view shows the classic HUD; the game's own rule applies again when it ends.
        /// </summary>
        private void ShowWeaponPanel()
        {
            if (PlayerSettings.hudWeapons != 0)
            {
                RestoreWeaponPanel();
                return;
            }
            GameObject panel = HudParts.WeaponPanel(SceneSingleton<CombatHUD>.i);
            if ((object)weaponPanelShown != null && weaponPanelShown != panel) RestoreWeaponPanel();
            if (panel == null) return;
            if (!panel.activeSelf)
            {
                panel.SetActive(true);
                weaponPanelShown = panel;
            }
        }

        private void RestoreWeaponPanel()
        {
            // as CombatHUD.RefreshSettings sets it
            if (weaponPanelShown != null) weaponPanelShown.SetActive(PlayerSettings.hudWeapons == 1);
            weaponPanelShown = null;
        }

        /// <summary>
        /// The game is about to read the place of one of the corner panels (see ThreatListPlacePatch): its own places and
        /// sizes for that long.
        /// </summary>
        public void PanelsForGame(bool gameLayout)
        {
            if (gameLayout) hudParts.RestorePanels();
            else if (WtViewDrawn() && SceneSingleton<FlightHud>.i != null) hudParts.Panels(SceneSingleton<FlightHud>.i);
        }

        /// <summary>Undoes what the mod changed on the game's HUD for the third-person view.</summary>
        private void RestoreHudFixes()
        {
            hudParts.RestorePanels();
            RestoreFlightData();
        }

        private void RestoreFlightData()
        {
            hudParts.RestoreFlightData();   // first: it noted the blocks' place after CentreHudBlocks had moved them
            RestoreHudBlocks();
            RestoreWeaponPanel();
        }

        /// <summary>
        /// True while a gun is the selected weapon and the game draws its gun reticle for it (on the classic HUD or
        /// on the cockpit HUD). The reticle marks where the gun points - the nose - and with the gear down the game
        /// shows its nose symbol in its place.
        /// </summary>
        private static bool GameGunReticleShown()
        {
            HUDWeaponState ws = HudParts.WeaponSymbols(SceneSingleton<CombatHUD>.i);
            if (ws == null || !ws.isActiveAndEnabled) return false;
            return ws is HUDBoresightState || ws is PhysicalHUDBoresightState;
        }

        private void RestoreWaterline()
        {
            if (waterlineHud != null && waterlineHud.waterline != null)
            {
                if (waterlineHidden) waterlineHud.waterline.enabled = true;
                if (waterlineMoved) waterlineHud.waterline.transform.localPosition = waterlineLocal;
            }
            waterlineHidden = false;
            waterlineMoved = false;
            waterlineHud = null;
        }

        private static bool FlightHudCanvasActive()
        {
            FlightHud hud = SceneSingleton<FlightHud>.i;
            if (hud == null) return false;
            if (hudCanvasField == null) hudCanvasField = AccessTools.Field(typeof(FlightHud), "canvas");
            Canvas canvas = hudCanvasField != null ? hudCanvasField.GetValue(hud) as Canvas : null;
            return canvas != null && canvas.gameObject.activeSelf;
        }

        /// <summary>
        /// True while the game's own flight symbols (nose symbol, flight path marker, pitch ladder) are on screen:
        /// the classic HUD with its symbols on, or the cockpit HUD while the game is drawing it.
        /// </summary>
        private static bool GameFlightHudVisible()
        {
            FlightHud hud = SceneSingleton<FlightHud>.i;
            if (hud == null || !FlightHudCanvasActive()) return false;
            if (hud.LegacyHUDVisible) return true;
            PhysicalHUDRoot root = SceneSingleton<PhysicalHUDRoot>.i;
            Camera overlay = root != null ? root.HUDOverlayCamera : null;
            return overlay != null && overlay.enabled;
        }

        /// <summary>True while the game's report line (AircraftActionsReport) can be seen.</summary>
        private static bool GameReportVisible()
        {
            HUDModeManager m = SceneSingleton<HUDModeManager>.i;
            if (m == null || !m.IsPhysical3D) return true;
            return CameraStateManager.cameraMode == CameraMode.cockpit;
        }

        // ------------------------------------------------------------------ mouse

        private void ApplyMouse(CameraStateManager cam, Rewired.Player player, bool aimMode)
        {
            float dx, dy;
            if (!ReadMouse(cam, player, out dx, out dy)) return;
            if (dx == 0f && dy == 0f || Time.frameCount <= mouseGraceFrame) return;
            if (!aimMode || FreeLook)
            {
                // the mouse only turns the camera here: its own sensitivity, on top of the common one
                dx *= Settings.FreeLookSensitivity.Value;
                dy *= Settings.FreeLookSensitivity.Value;
            }
            Transform ct = cam.transform;
            if (!aimMode)
            {
                // stock flight controls: the mouse only looks around the aircraft (third-person view)
                if (view != ViewKind.ThirdPerson) return;
                lookYaw = Mathf.DeltaAngle(0f, lookYaw + dx);
                lookPitch = Mathf.Clamp(lookPitch + dy, -80f, 80f);
                lastLookTime = Time.unscaledTime;
            }
            else if (FreeLook)
            {
                LookDir = Turn(LookDir, dx, dy, ct.up, ct.right);
            }
            else
            {
                AimDir = Turn(AimDir, dx, dy, ct.up, ct.right);
                if (ViewLocked) AimDir = KeepInView(AimDir, cam);
            }
        }

        /// <summary>Mouse movement in degrees: right and down.</summary>
        private bool ReadMouse(CameraStateManager cam, Rewired.Player player, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            float fov = cam.mainCamera != null ? cam.mainCamera.fieldOfView : 60f;
            float sens = Settings.MouseSensitivity.Value * Mathf.Clamp(fov / 60f, 0.15f, 1f);
            bool invert = PlayerSettings.viewInvertPitch != Settings.InvertMouseY.Value;
            if (Settings.Mouse.Value == MouseSource.Unity && unityMouseOk)
            {
                try
                {
                    dx = Input.GetAxisRaw("Mouse X");
                    dy = -Input.GetAxisRaw("Mouse Y");
                }
                catch (Exception)
                {
                    unityMouseOk = false;
                    Log.LogWarning("Unity mouse axes are not available; using the game's Pan View / Tilt View bindings.");
                }
                if (unityMouseOk)
                {
                    dx *= UnityDegPerUnit * sens;
                    dy *= UnityDegPerUnit * sens * (invert ? -1f : 1f);
                    return true;
                }
            }
            if (player == null) return false;
            // Same scaling as the stock orbit camera (CameraOrbitState.Inputs). "Tilt View" > 0 looks down.
            float k = 90f * PlayerSettings.viewSensitivity * Time.unscaledDeltaTime * sens;
            dx = player.GetAxis("Pan View") * k;
            dy = player.GetAxis("Tilt View") * k * (invert ? -1f : 1f);
            return true;
        }

        private static Vector3 Turn(Vector3 v, float rightDeg, float downDeg, Vector3 up, Vector3 right)
        {
            v = Quaternion.AngleAxis(rightDeg, up) * v;
            v = Quaternion.AngleAxis(downDeg, right) * v; // positive rotation about +right tilts forward down
            return v.normalized;
        }

        private static Vector3 KeepInView(Vector3 aim, CameraStateManager cam)
        {
            Transform ct = cam.transform;
            float fov = cam.mainCamera != null ? cam.mainCamera.fieldOfView : 60f;
            float maxAngle = fov * 0.45f;
            if (Vector3.Angle(ct.forward, aim) <= maxAngle) return aim;
            return Vector3.RotateTowards(ct.forward, aim, maxAngle * Mathf.Deg2Rad, 0f).normalized;
        }

        // ------------------------------------------------------------------ instructor (FixedUpdate)

        /// <summary>True when the instructor flies the local aircraft this physics step.</summary>
        public bool InstructorWanted()
        {
            if (Current == null) return false;
            if (hudEditor.Open && holdFlies) return true;
            return MouseAimActive(Current) && (view != ViewKind.None || Settings.HoldAimInOtherViews.Value);
        }

        /// <summary>Called right before PilotPlayerState.PlayerAxisControls: the controls still hold what the
        /// game's fly-by-wire made of the previous step, which completes the previous flight-record row.</summary>
        public void BeforeAxisControls(Pilot pilot)
        {
            if (pilot == null || pilot.aircraft == null || pilot.aircraft != Current) return;
            ControlInputs inputs = pilot.aircraft.GetInputs();
            if (inputs == null) return;
            lastFbwRoll = inputs.roll; // aileron command of the previous step, for the roll authority estimate
            if (recorder.Count == 0) return;
            recorder.SetLast(FlightRecorder.ColFbwPitch, inputs.pitch);
            recorder.SetLast(FlightRecorder.ColFbwRoll, inputs.roll);
            recorder.SetLast(FlightRecorder.ColFbwYaw, inputs.yaw);
            ControlsFilter cf = pilot.aircraft.GetControlsFilter();
            ControlsFilter.FlyByWire fbw = cf != null ? cf.GetFlyByWire() : null;
            if (fbw != null && fbw.Enabled)
            {
                recorder.SetLast(FlightRecorder.ColFbwTarget, fbw.GetTargetPitchAngVel());
                recorder.SetLast(FlightRecorder.ColFbwRemap, fbw.GetRemapFactor());
            }
        }

        /// <summary>Called right after PilotPlayerState.PlayerAxisControls, before Aircraft.FilterInputs.</summary>
        public void FixedStep(Pilot pilot, float pilotStrength)
        {
            Aircraft ac = pilot != null ? pilot.aircraft : null;
            if (ac == null || ac != Current)
            {
                instructor.Reset();
                return;
            }
            Rigidbody rb = ac.CockpitRB();
            ControlInputs inputs = ac.GetInputs();
            if (rb == null || inputs == null) return;
            float stockP = inputs.pitch, stockR = inputs.roll, stockY = inputs.yaw;
            lastBloodPressure = pilotStrength;
            lastPilotG = pilot.gForce;
            bool isHelo = ac.GetControlsFilter() is HeloControlsFilter;
            AircraftState st = BuildState(ac, rb, pilotStrength, isHelo);
            if (!isHelo) UpdateRollLearner(ac, rb, st);

            // Same early-outs as the stock code: ejected, G-LOC (stock zeroes the stick), auto hover owns the stick.
            bool run = InstructorWanted() && ac.cockpit != null && !ac.cockpit.IsDetached() && pilotStrength >= 0.2f && !ac.IsAutoHoverEnabled();
            InstructorOutput o = new InstructorOutput();
            if (run && isHelo)
            {
                Settings.CopyTo(heloPrm);
                instructor.Reset();
                o = helo.Step(st, AimDir, heloPrm, HeloRateScale(ac), Time.fixedDeltaTime);
            }
            else if (run)
            {
                Settings.CopyTo(prm);
                prm.GroundAvoidance = guardOn || hudEditor.Open;        // (nobody watches the height while the HUD is arranged)
                // The bank limit for the wing tips goes with it, but for take-off and landing.
                if (!prm.GroundAvoidance && !st.GearDown) prm.WingtipClearance = 0f;
                if (hudEditor.Open)
                {
                    // The hold levels off with a push, to an aim as far below the nose as LevelHold.PushReach. With settings that
                    // make the instructor push less, or roll over and pull instead, a transport opened in a climb went on climbing.
                    prm.MaxPush = Mathf.Max(prm.MaxPush, 0.4f);
                    prm.PushAngle = Mathf.Max(prm.PushAngle, 25f);
                    prm.PushRollLimit = Mathf.Max(prm.PushRollLimit, 35f);
                }
                prm.AoALimit = AoALimitFor(ac);
                helo.Reset();
                // the player's own pitch input: the instructor has to know when the pitch axis is not its own
                float dzP = Settings.ManualOverrideDeadzone.Value;
                if (Mathf.Abs(stockP) > dzP)
                {
                    st.ManualPitch = stockP;
                    st.ManualPitchWeight = Mathf.Clamp01((Mathf.Abs(stockP) - dzP) / 0.25f);
                }
                o = instructor.Step(st, AimDir, prm, Time.fixedDeltaTime);
            }
            lastWasHelo = isHelo;
            if (run)
            {
                // The stock code has already put the keyboard / joystick axes into the inputs: they take over per axis.
                float dz = Settings.ManualOverrideDeadzone.Value;
                bool pitched = manualPitch, turned = manualRoll || manualYaw;
                inputs.pitch = Mix(o.Pitch, stockP, dz, out manualPitch);
                inputs.roll = Mix(o.Roll, stockR, dz, out manualRoll);
                inputs.yaw = Mix(o.Yaw, stockY, dz, out manualYaw);
                // in earnest (four fifths of the axis are the player's then), or a gentle push that is over now
                handPitch |= Mathf.Abs(stockP) > dz + 0.2f || pitched && !manualPitch;
                handTurn |= Mathf.Max(Mathf.Abs(stockR), Mathf.Abs(stockY)) > dz + 0.2f || turned && !manualRoll && !manualYaw;
                lastOut = o;
                lastInstructorTime = Time.time;
            }
            else
            {
                instructor.Reset();
                helo.Reset();
                manualPitch = manualRoll = manualYaw = false;
            }
            Record(ac, rb, st, run, o, stockP, stockR, stockY, inputs);
        }

        /// <summary>
        /// g the instructor may pull, from the game's blackout model (GLOC.SimulateGLOC): blood pressure falls at
        /// (0.04 g - 0.28)/s above 7 g and recovers below; the screen starts to darken at 0.6 and the pilot passes
        /// out at 0.2. Nothing is limited above 0.9; below, the allowed g falls from 8.5 g to 5.5 g at 0.55, so the
        /// pressure settles around 0.7 in a sustained pull instead of running down. 0 = no limit.
        /// </summary>
        private static float GLimitFor(float bloodPressure)
        {
            if (!Settings.GLocProtection.Value || bloodPressure >= 0.9f) return 0f;
            return Mathf.Lerp(5.5f, 8.5f, Mathf.InverseLerp(0.55f, 0.9f, bloodPressure));
        }

        /// <summary>Rates per unit stick of the helicopter fly-by-wire (x pitch, y yaw, z roll); zero when it is off.</summary>
        private static Vector3 HeloRateScale(Aircraft ac)
        {
            LookUpExtraFields();
            HeloControlsFilter hf = ac.GetControlsFilter() as HeloControlsFilter;
            if (hf == null || heloFbwField == null) return Vector3.zero;
            object fbw = heloFbwField.GetValue(hf);
            if (fbw == null) return Vector3.zero;
            if (heloFbwEnabledField == null) heloFbwEnabledField = AccessTools.Field(fbw.GetType(), "Enabled");
            if (heloFbwEnabledField != null && !(bool)heloFbwEnabledField.GetValue(fbw)) return Vector3.zero;
            if (heloFbwMaxRateField == null) heloFbwMaxRateField = AccessTools.Field(fbw.GetType(), "maxAngularVel");
            if (heloFbwMaxRateField == null) return new Vector3(1f, 2f, 2f); // the game's defaults
            return (Vector3)heloFbwMaxRateField.GetValue(fbw);
        }

        private static void LookUpExtraFields()
        {
            if (extraFieldsLooked) return;
            extraFieldsLooked = true;
            fbwRollTightnessField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "rollTightness");
            heloFbwField = AccessTools.Field(typeof(HeloControlsFilter), "heloFlyByWire");
            fuelReadingField = AccessTools.Field(typeof(FuelGauge), "fuelReading");
            throttleReadingField = AccessTools.Field(typeof(ThrottleGauge), "throttleReading");
            chaseLayerMaskField = AccessTools.Field(typeof(CameraChaseState), "layerMask");
        }

        /// <summary>
        /// How quickly the ailerons turn, from the control surface with the most roll travel. Asked for again for a while when there
        /// is none: an aircraft may still be put together. One without any (UH-90) keeps 0; helicopters do not use it.
        /// Aircraft.controlSurfaces is no help (the game lists only its split air brakes there), nor are the children of the
        /// aircraft alone: in flight its parts are taken out of it (AeroPart.CreateRB).
        /// </summary>
        private void UpdateAileronSpeed(Aircraft ac)
        {
            if (ailerons.Speed > 0f || aileronTries >= 5 || Time.time < aileronNextTime) return;
            aileronTries++;
            aileronNextTime = Time.time + 2f;
            if (rollRangeField == null) rollRangeField = AccessTools.Field(typeof(ControlSurface), "rollRange");
            if (servoSpeedField == null) servoSpeedField = AccessTools.Field(typeof(ControlSurface), "servoSpeed");
            float most = 1f;    // deg
            FindAilerons(ac, ref most);
            if (ac.partLookup != null)
                foreach (UnitPart part in ac.partLookup)
                    if (part != null) FindAilerons(part, ref most);
            if (ailerons.Speed > 0f || aileronTries >= 5) Log.LogInfo("Ailerons of " + (ac.definition != null ? ac.definition.name : "aircraft") + ": " + (ailerons.Speed > 0f ? (1f / ailerons.Speed).ToString("0.00", CultureInfo.InvariantCulture) + " s from neutral to a stop" : "none"));
        }

        private void FindAilerons(Component where, ref float most)
        {
            foreach (ControlSurface one in where.GetComponentsInChildren<ControlSurface>(true))
            {
                float range = Mathf.Abs(ReadFloat(rollRangeField, one, 0f)), speed = ReadFloat(servoSpeedField, one, 0f);   // deg, deg/s
                if (range <= most || speed <= 0f) continue;
                most = range;
                ailerons.Speed = speed / range;
            }
        }

        private AircraftState BuildState(Aircraft ac, Rigidbody rb, float bloodPressure, bool isHelo)
        {
            AircraftState st = new AircraftState();
            st.Rotation = rb.rotation;
            st.AngularVelocity = rb.angularVelocity;
            st.Velocity = rb.linearVelocity;
            st.RadarAltitude = ac.radarAlt;
            st.OnGround = OnGround(ac);
            st.GearDown = ac.gearDeployed;
            float rho = ac.airDensity > 0.01f ? ac.airDensity : 1.225f;
            float v = rb.linearVelocity.magnitude;
            AircraftParameters ap = ac.GetAircraftParameters();
            float corner = ap != null ? ap.cornerSpeed : 0f;
            if (corner > 1f)
            {
                st.CornerSpeed = corner;
                st.QRatio = v * v * rho / (corner * corner * 1.225f);
            }
            ControlsFilter cf = ac.GetControlsFilter();
            ControlsFilter.FlyByWire fbw = cf != null ? cf.GetFlyByWire() : null;
            st.FlyByWire = fbw != null && fbw.Enabled;
            LookUpFbwFields();
            if (st.FlyByWire)
            {
                // FlyByWire.Filter: roll rate target = stick * maxRollAngularVel * clamp(q / maxRollSpeed, 0.5, 1),
                // q = V^2 rho / (its cornerSpeed^2 * 1.225)
                float maxRoll = ReadFloat(fbwMaxRollField, fbw, 3f);
                float maxRollSpeed = ReadFloat(fbwMaxRollSpeedField, fbw, 1f);
                float fbwCorner = ReadFloat(fbwCornerField, fbw, corner > 1f ? corner : 150f);
                float qf = fbwCorner > 1f ? v * v * rho / (fbwCorner * fbwCorner * 1.225f) : 1f;
                st.FbwQ = qf;
                st.RollRatePerStick = maxRoll * Mathf.Clamp(qf / Mathf.Max(maxRollSpeed, 1e-3f), 0.5f, 1f);
                // ... and pitch rate target = stick * gLimitPositive * 9.81 / max(V, 0.75 * cornerSpeed), times
                // clamp(q, 0.3, 1) below its corner-speed dynamic pressure; with the flight assist off and q <= 1.2
                // the stick asks for maxPitchAngularVel instead. It changes over from one to the other within seconds, both ways.
                float perStick = ReadFloat(fbwGLimitField, fbw, 9f) * 9.81f / Mathf.Max(v, 0.75f * Mathf.Max(fbwCorner, 1f));
                if (qf < 1f) perStick *= Mathf.Clamp(qf, 0.3f, 1f);
                bool assist = FlightAssistOn(ac);
                float limit = assist || qf > 1.2f ? 1f : 0f, limited = Mathf.Lerp(ReadFloat(fbwLimitedField, fbw, limit), limit, Time.fixedDeltaTime);
                unassisted = Instructor.StillUnassisted(assist, unassisted, limited, lastLimited, filterRan);
                lastLimited = limited;
                st.PitchRatePerStick = unassisted ? Mathf.Lerp(ReadFloat(fbwMaxPitchField, fbw, perStick), perStick, limited) : perStick;
                st.PitchRateAssist = unassisted ? perStick : 0f;
                // ControlsFilter.Filter skips the fly-by-wire below minSpeed or minAlt (most aircraft: on the ground).
                st.FbwActive = filterRan = ac.speed >= ReadFloat(cfMinSpeedField, cf, 25f) && ac.radarAlt >= ReadFloat(cfMinAltField, cf, 1f);
            }
            // What the learned roll response means at this speed: the roll rate the aircraft settles at per unit
            // stick (through the fly-by-wire roll channel: aileron = Lerp(stick, tightness * (R * stick - p), remap)).
            if (Settings.LearnRollAuthority.Value && (rollLearner.Valid || ailerons.Valid) && !isHelo)
            {
                float qr = st.QRatio > 0f ? st.QRatio : 1f;
                bool viaFbw = st.FlyByWire && st.FbwActive;
                LookUpExtraFields();
                float remap = viaFbw ? fbw.GetRemapFactor() : 1f;
                float tight = viaFbw ? ReadFloat(fbwRollTightnessField, fbw, 1f) : 0f;
                if (rollLearner.Valid)
                {
                    st.RollAuthority = rollLearner.A;
                    st.RollDamping = rollLearner.B * Mathf.Sqrt(qr);
                    st.RollRateEff = RollLearner.SteadyRatePerStick(rollLearner.A, rollLearner.B, qr, viaFbw, remap, tight, st.RollRatePerStick);
                }
                if (ailerons.Valid)
                {
                    st.AileronPower = ailerons.A;
                    st.AileronDamping = ailerons.B * Mathf.Sqrt(qr);
                    st.AileronSpeed = ailerons.Speed;
                    st.RollPush = ailerons.Push;
                }
                if (viaFbw)
                {
                    st.FbwRemap = remap;
                    st.RollTrim = remap * ReadFloat(fbwRollTrimField, fbw, 0f);
                    st.FbwRollTightness = tight;
                }
            }
            st.HalfSpan = wingTips.HalfSpan;
            st.TipUp = wingTips.Up;
            st.TipAhead = wingTips.Ahead;
            st.OriginHeight = ac.definition.spawnOffset.y;
            st.GForce = Mathf.Abs(lastPilotG);
            st.GLimit = GLimitFor(bloodPressure);
            lastGLimit = st.GLimit;
            return st;
        }

        private static void LookUpFbwFields()
        {
            if (fbwFieldsLooked) return;
            fbwFieldsLooked = true;
            fbwMaxRollField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "maxRollAngularVel");
            fbwMaxRollSpeedField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "maxRollSpeed");
            fbwCornerField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "cornerSpeed");
            cfMinSpeedField = AccessTools.Field(typeof(ControlsFilter), "minSpeed");
            cfMinAltField = AccessTools.Field(typeof(ControlsFilter), "minAlt");
            fbwGLimitField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "gLimitPositive");
            fbwMaxPitchField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "maxPitchAngularVel");
            fbwLimitedField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "limitFactorSmoothed");
            fbwRollTrimField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "rollTrim");
        }

        /// <summary>The aircraft's flight assist (off = the fly-by-wire takes the stick as a raw pitch rate at low speed).</summary>
        private static bool FlightAssistOn(Aircraft ac)
        {
            if (ac.IsAutoHoverEnabled()) return true;
            if (flightAssistField == null) flightAssistField = AccessTools.Field(typeof(Aircraft), "flightAssist");
            if (flightAssistField == null) return true;
            try { return (bool)flightAssistField.GetValue(ac); }
            catch (Exception) { return true; }
        }

        private static float ReadFloat(FieldInfo f, object o, float fallback)
        {
            if (f == null || o == null) return fallback;
            try { return (float)f.GetValue(o); }
            catch (Exception) { return fallback; }
        }

        /// <summary>
        /// Feeds the roll-response learners, in flight: roll acceleration against the control-surface command ~0.05 s earlier
        /// (RollLearner) or against where the ailerons are (AileronLearner), and the roll rate. Hard pulls couple yaw and sideslip into
        /// the roll, so nothing is learned beyond 3.5 g; there it only sees what else rolls the aircraft (AileronLearner.Push).
        /// </summary>
        private void UpdateRollLearner(Aircraft ac, Rigidbody rb, AircraftState st)
        {
            float p = -(Quaternion.Inverse(rb.rotation) * rb.angularVelocity).z; // roll rate, + = right
            for (int i = aileronHist.Length - 1; i > 0; i--)
            {
                aileronHist[i] = aileronHist[i - 1];
                rollRateHist[i] = rollRateHist[i - 1];
            }
            aileronHist[0] = float.IsNaN(lastFbwRoll) ? 0f : lastFbwRoll; // command of step k-1
            rollRateHist[0] = p;                                             // rate at step k
            histCount++;
            float dt = Time.fixedDeltaTime;
            float speed = rb.linearVelocity.magnitude;
            ailerons.Turn(aileronHist[0], dt);
            if (histCount < aileronHist.Length || dt <= 0f || st.OnGround || speed < 50f || ac.cockpit == null || ac.cockpit.IsDetached() || st.QRatio <= 0f)
            {
                ailerons.Push = 0f;
                return;
            }
            // Game 0.35 shakes the air below 25 m above sea level from 250 m/s (sea-skim turbulence): those
            // samples say nothing about the ailerons.
            bool learn = ac.radarAlt >= 10f && !(st.GForce > 3.5f) && !(speed >= 250f && GlobalPositionExtensions.GlobalY(rb.position) <= 25f);
            int d = Mathf.Clamp(Mathf.RoundToInt(0.05f / dt), 1, aileronHist.Length - 2);
            float pdot = (rollRateHist[0] - rollRateHist[2]) / (2f * dt);    // centred on step k-1
            if (learn) rollLearner.Add(aileronHist[d], rollRateHist[1], pdot, st.QRatio, dt);
            Vector3 air = Quaternion.Inverse(st.Rotation) * st.Velocity;
            ailerons.Add(rollRateHist[1], pdot, st.QRatio, Mathf.Atan2(-air.y, air.z) * Mathf.Rad2Deg, dt, learn);
        }

        private static float Mix(float auto, float manual, float deadzone, out bool overridden)
        {
            float a = Mathf.Abs(manual);
            overridden = a > deadzone;
            if (!overridden) return auto;
            float t = Mathf.Clamp01((a - deadzone) / 0.25f);
            return Mathf.Clamp(Mathf.Lerp(auto, manual, t), -1f, 1f);
        }

        private static float AoALimitFor(Aircraft ac)
        {
            switch (Settings.AoAProtection.Value)
            {
                case AoAProtectionMode.On:
                    return Settings.AoALimit.Value;
                case AoAProtectionMode.Off:
                    return 0f;
                default:
                    // The fly-by-wire's own alpha limiter is soft (strength 0.1-0.2): full stick still pulled a PB-22
                    // to 19 deg against its 15 deg limiter, where it rolled off into the turn by itself. Hold the
                    // aircraft's own limit (the F-4E's is 27 deg, far beyond what it uses).
                    float lim = AlphaLimiter(ac);
                    return lim < 0f ? Settings.AoALimit.Value : lim;
            }
        }

        /// <summary>The angle of attack at which the fly-by-wire steps in, in degrees; 0 when it does not, -1 without one.</summary>
        private static float AlphaLimiter(Aircraft ac)
        {
            ControlsFilter cf = ac.GetControlsFilter();
            ControlsFilter.FlyByWire fbw = cf != null ? cf.GetFlyByWire() : null;
            if (fbw == null || !fbw.Enabled) return -1f;
            if (fbwAlphaLimiterField == null) fbwAlphaLimiterField = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "alphaLimiter");
            float lim = ReadFloat(fbwAlphaLimiterField, fbw, 0f);
            return lim > 1f ? lim : 0f;
        }

        private bool InstructorRecentlyActive()
        {
            return Time.time - lastInstructorTime < 0.25f;
        }

        // ------------------------------------------------------------------ flight recorder

        private void Record(Aircraft ac, Rigidbody rb, AircraftState st, bool ran, InstructorOutput o, float stockP, float stockR, float stockY, ControlInputs inputs)
        {
            float[] r = recorder.Begin();
            Quaternion rot = rb.rotation;
            Quaternion inv = Quaternion.Inverse(rot);
            Vector3 vel = rb.linearVelocity;
            Vector3 vb = inv * vel;
            Vector3 rate = inv * rb.angularVelocity;
            Vector3 fwd = rot * Vector3.forward, up = rot * Vector3.up;
            Vector3 rh = Vector3.Cross(Vector3.up, fwd);
            int c = 0;
            r[c++] = Time.time;
            r[c++] = Time.fixedDeltaTime;
            r[c++] = ran ? 1f : 0f;
            r[c++] = (float)view;
            r[c++] = vel.magnitude;
            r[c++] = ac.radarAlt;
            r[c++] = vb.sqrMagnitude > 1f ? Mathf.Atan2(-vb.y, vb.z) * Mathf.Rad2Deg : 0f;
            r[c++] = rh.sqrMagnitude > 1e-6f ? Mathf.Atan2(Vector3.Dot(up, rh.normalized), Vector3.Dot(up, Vector3.up)) * Mathf.Rad2Deg : 0f;
            r[c++] = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            r[c++] = Mathf.Repeat(Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg, 360f);
            r[c++] = -rate.z * Mathf.Rad2Deg;  // roll rate, + right
            r[c++] = -rate.x * Mathf.Rad2Deg;  // pitch rate, + nose up
            r[c++] = rate.y * Mathf.Rad2Deg;   // yaw rate, + nose right
            r[c++] = ac.gForce;
            r[c++] = Mathf.Repeat(Mathf.Atan2(AimDir.x, AimDir.z) * Mathf.Rad2Deg, 360f);
            r[c++] = Mathf.Asin(Mathf.Clamp(AimDir.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (ran)
            {
                r[c++] = o.OffAngle;
                r[c++] = o.RollError;
                r[c++] = o.BankWeight;
                r[c++] = o.AimRate;
                r[c++] = o.GroundUrgency;
                r[c++] = o.PitchGainScale;
                r[c++] = o.RollGainScale;
                r[c++] = o.PushMode ? 1f : 0f;
                r[c++] = (manualPitch ? 1f : 0f) + (manualRoll ? 2f : 0f) + (manualYaw ? 4f : 0f);
            }
            else c += 9;
            r[c++] = stockP;
            r[c++] = stockR;
            r[c++] = stockY;
            if (ran)
            {
                r[c++] = o.Pitch;
                r[c++] = o.Roll;
                r[c++] = o.Yaw;
            }
            else c += 3;
            r[c++] = inputs.pitch;
            r[c++] = inputs.roll;
            r[c++] = inputs.yaw;
            c += 5; // fbwPitch, fbwRoll, fbwYaw, fbwTargetPitchRate, fbwRemap: filled in by BeforeAxisControls next step
            r[c++] = ran ? o.RollRateCmd : float.NaN;
            r[c++] = rollLearner.Valid ? rollLearner.A : 0f;
            r[c++] = st.RollRatePerStick;
            r[c++] = st.FbwActive ? 1f : 0f;
            r[c++] = rollLearner.Valid ? rollLearner.B : 0f;
            r[c++] = st.RollRateEff;
            r[c++] = lastPilotG;
            r[c++] = lastBloodPressure;
            r[c++] = st.GLimit;
            r[c++] = ran ? o.PullLimit : float.NaN;
            r[c++] = ran && !lastWasHelo && prm.GroundAvoidance ? 1f : 0f;
            r[c++] = lastWasHelo ? 1f : 0f;
            r[c++] = vb.sqrMagnitude > 25f ? Mathf.Atan2(vb.x, Mathf.Max(vb.z, 1f)) * Mathf.Rad2Deg : 0f;  // sideslip, + = moving right of the nose
            r[c++] = vel.x * vel.x + vel.z * vel.z > 25f ? Mathf.Repeat(Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg, 360f) : float.NaN;  // flight path bearing
            r[c++] = ran && !lastWasHelo ? o.PitchCap : float.NaN;
            r[c++] = ran && !lastWasHelo ? o.RollHold : float.NaN;
            r[c++] = st.PitchRatePerStick;
            r[c++] = st.AileronPower;
            r[c++] = st.AileronDamping;
            r[c++] = st.RollTrim;
            r[c++] = st.RollPush;
            r[c++] = ran && o.BankLimit > 0f ? o.BankLimit : float.NaN;
            recorder.Commit();
        }

        private void SaveRecording()
        {
            if (recorder.Count == 0)
            {
                ShowToast("No flight data yet");
                toastAlone = true; // also where the mod draws nothing else
                return;
            }
            try
            {
                string dir = Path.Combine(Paths.BepInExRootPath, "MouseAimFlight");
                Directory.CreateDirectory(dir);
                string file = "flight_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv";
                string path = Path.Combine(dir, file);
                recorder.Save(path, RecordingHeader());
                Log.LogInfo("Flight record saved: " + path);
                ShowToast("Flight data saved: " + file);
                Report("Flight data saved: " + file);
            }
            catch (Exception e)
            {
                Fail("SaveRecording", e);
                ShowToast("Saving flight data failed (see log)");
                toastAlone = true;
            }
        }

        private string RecordingHeader()
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder h = new StringBuilder();
            h.AppendLine("# Mouse Aim Flight " + MouseAimFlightPlugin.PluginVersion + " flight record, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", ci));
            h.AppendLine("# rates deg/s (roll + right, pitch + nose up, yaw + right); stick values in game convention (pitch + nose down, roll + right, yaw + right)");
            h.AppendLine("# stock* = keyboard/joystick, instr* = instructor, out* = written by the mod, fbw* = after the game's fly-by-wire (control surfaces)");
            Aircraft ac = Current;
            if (ac != null)
            {
                h.AppendLine("# aircraft: " + (ac.definition != null ? ac.definition.name : "?"));
                AircraftParameters ap = ac.GetAircraftParameters();
                if (ap != null)
                    h.AppendLine(string.Format(ci, "# parameters: cornerSpeed={0}, aircraftGLimit={1}, PIDReferenceAirspeed={2}, maxSpeed={3}, takeoffSpeed={4}, landingSpeed={5}",
                        ap.cornerSpeed, ap.aircraftGLimit, ap.PIDReferenceAirspeed, ap.maxSpeed, ap.takeoffSpeed, ap.landingSpeed));
                ControlsFilter cf = ac.GetControlsFilter();
                if (flightAssistField == null) flightAssistField = AccessTools.Field(typeof(Aircraft), "flightAssist");
                object fa = flightAssistField != null ? flightAssistField.GetValue(ac) : null;
                h.AppendLine("# controlsFilter: " + (cf != null ? cf.GetType().Name : "none") + ", flightAssist=" + Convert.ToString(fa, ci));
                if (cf != null) h.AppendLine("# flyByWire: " + FlightRecorder.DumpFields(cf.GetFlyByWire()));
            }
            Settings.CopyTo(prm);
            h.AppendLine("# instructor: " + FlightRecorder.DumpFields(prm));
            Settings.CopyTo(heloPrm);
            h.AppendLine("# helicopter: " + FlightRecorder.DumpFields(heloPrm) + (Current != null ? ", rateScale=" + HeloRateScale(Current).ToString("0.00") : ""));
            h.AppendLine(string.Format(ci, "# rollLearned A={0} B={1} (valid={2}), halfSpan={3} m, wingTips up={6} m ahead={7} m, hudLayout={4}, gLocProtection={5}",
                rollLearner.A, rollLearner.B, rollLearner.Valid, wingTips.HalfSpan, Settings.ThirdPersonHudLayout.Value, Settings.GLocProtection.Value, wingTips.Up, wingTips.Ahead));
            h.AppendLine(string.Format(ci, "# ailerons: speed={0} 1/s, learned A={1} B={2} (valid={3})", ailerons.Speed, ailerons.A, ailerons.B, ailerons.Valid));
            return h.ToString();
        }

        // ------------------------------------------------------------------ cameras (LateUpdate)

        /// <summary>Replaces CameraChaseState.UpdateState while the third-person view is active.</summary>
        public bool DriveWtView(CameraStateManager cam, int layerMask)
        {
            Aircraft ac = Current;
            if (!WtView || ac == null || ViewFor(cam, ac) != ViewKind.ThirdPerson) return false;
            Rewired.Player player = GameManager.playerInput;
            float dt = Time.unscaledDeltaTime;

            if (GameManager.flightControlsEnabled && player != null && !Cursor.visible)
            {
                // The game's Switch View (L) is handled in SwitchViewFromWtView (CameraChaseState.ChangeState).
                // zoom and FOV the way the stock orbit camera does it
                zoomSpeed -= player.GetAxis("Zoom View") * 60f * dt;
                if (cam.mainCamera != null)
                    fovAdjust -= cam.fovChangeSpeed * Mathf.Min(cam.mainCamera.fieldOfView / 20f, 1f) * player.GetAxis("FOV");
            }
            zoomSpeed = Mathf.Clamp(Mathf.Lerp(zoomSpeed, 0f, 4f * dt), -10f, 10f);
            distAdjust = Mathf.Clamp(distAdjust + zoomSpeed * dt, 0f, 10f);
            fovAdjust = Mathf.Clamp(fovAdjust, 15f - cam.desiredFOV, 110f - cam.desiredFOV);
            EnsureHud();
            PlaceWtCamera(cam, layerMask);
            return true;
        }

        /// <summary>
        /// Places the third-person camera for this frame as early as the frame allows (FlightHud.Update and
        /// CombatHUD.LateUpdate call this too). The game draws its HUD symbols - unit markers, the flight path
        /// marker - from the camera when those run; with the camera only moved later, in the camera manager's
        /// LateUpdate, they used the previous frame's camera and shook with the aircraft. Once per frame: later
        /// calls put back the same pose.
        /// </summary>
        public void EarlyCamera()
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            Aircraft ac = Current;
            if (cam == null || !WtView || ac == null || cam.currentState != cam.chaseState || ViewFor(cam, ac) != ViewKind.ThirdPerson) return;
            LookUpExtraFields();
            int mask = 0;
            if (chaseLayerMaskField != null && cam.chaseState != null)
            {
                try { mask = (int)chaseLayerMaskField.GetValue(cam.chaseState); }
                catch (Exception) { mask = 0; }
            }
            PlaceWtCamera(cam, mask);
        }

        private void PlaceWtCamera(CameraStateManager cam, int layerMask)
        {
            if (camPlacedFrame == Time.frameCount)
            {
                cam.transform.SetPositionAndRotation(camPlacedPos, camPlacedRot);
                return;
            }
            Aircraft ac = Current;
            float dt = Time.unscaledDeltaTime;
            Rigidbody rb = ac.CockpitRB();
            Transform at = rb != null ? rb.transform : ac.transform;
            Quaternion rot = MouseAimActive(ac) ? AimRotation(ac, dt) : ChaseRotation(ac, rb, dt);
            float dist = 2f * (1f + ac.maxRadius * (1f + distAdjust)) * Settings.CameraDistance.Value;
            Vector3 pivot = at.position;
            Vector3 pos = pivot - rot * Vector3.forward * dist + rot * Vector3.up * (dist * Settings.CameraHeight.Value);
            RaycastHit hit;
            if (layerMask != 0 && Physics.Linecast(pivot, pos, out hit, layerMask))
            {
                Vector3 back = (pos - pivot).normalized;
                pos = hit.point - back * 0.5f + hit.normal * 0.3f;
            }
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.cameraVelocity = rb != null ? rb.linearVelocity : Vector3.zero;
            if (cam.mainCamera != null)
            {
                float target = Mathf.Clamp(cam.desiredFOV + fovAdjust, 15f, 110f);
                cam.mainCamera.fieldOfView = Mathf.Lerp(cam.mainCamera.fieldOfView, target, 1f - Mathf.Exp(-8f * dt));
            }
            camPlacedFrame = Time.frameCount;
            camPlacedPos = pos;
            camPlacedRot = rot;
            MarkDrawn(ViewKind.ThirdPerson);
        }

        /// <summary>True while the third-person view is the view on screen (this frame or the one before).</summary>
        private bool WtViewDrawn()
        {
            return WtView && Current != null && drawnView == ViewKind.ThirdPerson && drawnFrame >= Time.frameCount - 1;
        }

        /// <summary>
        /// CombatHUD.DisplayHit (see HitMarkerPatch): true while the third-person view is on screen, so that gun
        /// hits are marked and heard there as they are in the cockpit. The game only reports hits to its classic
        /// HUD while that HUD is the one in use, which in this view is the case whenever a game HUD is shown.
        /// </summary>
        public bool HitMarkersInView()
        {
            return WtViewDrawn();
        }

        /// <summary>True while the game's HUD is shown upright in the third-person view (Fixed or Upright layout).</summary>
        private bool HudUprightInView()
        {
            return WtViewDrawn() && Layout != HudLayout.Stock;
        }

        /// <summary>
        /// FuelGauge.UpdateFuelGauge / ThrottleGauge.UpdateThrottleDisplay postfix. Both set their reading's world
        /// rotation to the aircraft's roll relative to the camera, to match a HUD that rolls with the aircraft; with
        /// the HUD held upright that tilted the fuel percentage with every bank. Upright again here.
        /// </summary>
        public void UprightGaugeText(object gauge, bool fuel)
        {
            if (gauge == null || !HudUprightInView()) return;
            LookUpExtraFields();
            FieldInfo f = fuel ? fuelReadingField : throttleReadingField;
            Component text = f != null ? f.GetValue(gauge) as Component : null;
            if (text != null) text.transform.rotation = Quaternion.identity;
        }

        /// <summary>
        /// GLOC.SimulateGLOC only draws the blackout (darkening, tunnel vision, grey-out, muffled sound) when the
        /// camera is in cockpit mode; in the third-person view the screen went black without warning. True when the
        /// third-person view should get the same effects.
        /// </summary>
        public bool GEffectsInView()
        {
            return Settings.ThirdPersonGEffects.Value && WtView && Current != null && drawnView == ViewKind.ThirdPerson && drawnFrame >= Time.frameCount - 2;
        }

        /// <summary>Mouse aim: the camera looks along the aim (or the free-look direction, or the locked view).</summary>
        private Quaternion AimRotation(Aircraft ac, float dt)
        {
            Quaternion goal;
            float speed;
            if (ViewLocked)
            {
                goal = Settings.ViewLock.Value == ViewLockMode.Aircraft ? ac.cockpit.xform.rotation * lockRel : lockWorld;
                speed = 25f;
            }
            else
            {
                Vector3 dir = FreeLook ? LookDir : AimDir;
                goal = LevelLook(dir);
                speed = Mathf.Max(0.1f, Settings.CameraSmoothing.Value);
            }
            camRot = camInit ? Quaternion.Slerp(camRot, goal, 1f - Mathf.Exp(-speed * dt)) : goal;
            camInit = true;
            return camRot;
        }

        /// <summary>Stock flight controls: chase camera behind the flight path, plus the mouse look-around.</summary>
        private Quaternion ChaseRotation(Aircraft ac, Rigidbody rb, float dt)
        {
            Vector3 v = rb != null ? rb.linearVelocity : Vector3.zero;
            Vector3 baseDir = v.magnitude > 30f ? v.normalized : ac.cockpit.xform.forward;
            chaseDir = chaseInit ? Vector3.Slerp(chaseDir, baseDir, 1f - Mathf.Exp(-4f * dt)).normalized : baseDir;
            chaseInit = true;
            Vector3 dir = Quaternion.AngleAxis(lookYaw, Vector3.up) * chaseDir;
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            if (right.sqrMagnitude < 1e-6f) right = camRot * Vector3.right;
            dir = (Quaternion.AngleAxis(lookPitch, right.normalized) * dir).normalized;
            Quaternion goal = LevelLook(dir);
            camRot = camInit ? Quaternion.Slerp(camRot, goal, 1f - Mathf.Exp(-Mathf.Max(0.1f, Settings.CameraSmoothing.Value) * dt)) : goal;
            camInit = true;
            return camRot;
        }

        /// <summary>Level horizon, except near the vertical where the camera keeps its own up (no flip over the top).</summary>
        private Quaternion LevelLook(Vector3 dir)
        {
            Vector3 up = camInit && Mathf.Abs(dir.y) > 0.9f ? camRot * Vector3.up : Vector3.up;
            return Quaternion.LookRotation(dir, up);
        }

        /// <summary>Runs after CameraCockpitState.UpdateState: turns the pilot's head along the aim.</summary>
        public bool DriveFirstPerson(CameraStateManager cam)
        {
            Aircraft ac = Current;
            if (ac == null || cam.currentState != cam.cockpitState || ViewFor(cam, ac) != ViewKind.FirstPerson) return false;
            Transform x = ac.cockpit.xform;
            float dt = Time.unscaledDeltaTime;
            Quaternion rot;
            if (ViewLocked)
            {
                rot = Settings.ViewLock.Value == ViewLockMode.Aircraft ? x.rotation * lockRel : lockWorld;
                fpDir = rot * Vector3.forward;
                fpInit = true;
            }
            else
            {
                Vector3 dir = FreeLook ? LookDir : AimDir;
                if (!fpInit)
                {
                    fpDir = dir;
                    fpInit = true;
                }
                float k = 1f - Mathf.Exp(-Mathf.Max(0.1f, Settings.FirstPersonSmoothing.Value) * dt);
                fpDir = Vector3.Slerp(fpDir, dir, k).normalized;
                Vector3 up = x.up; // the head rolls with the cockpit
                float dot = Vector3.Dot(fpDir, up);
                if (Mathf.Abs(dot) > 0.995f) up = -x.forward * Mathf.Sign(dot);
                rot = Quaternion.LookRotation(fpDir, up);
            }
            cam.transform.rotation = rot;
            MarkDrawn(ViewKind.FirstPerson);
            return true;
        }

        private void MarkDrawn(ViewKind kind)
        {
            drawnView = kind;
            drawnFrame = Time.frameCount;
        }

        // ------------------------------------------------------------------ HUD (OnGUI)

        private void OnGUI()
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.Repaint) return;
            try
            {
                DrawHud();
                hudEditor.Draw();
            }
            catch (Exception ex) { Fail("OnGUI", ex); }
        }

        private void DrawHud()
        {
            // the game's "hide the UI" (screenshots, recordings) hides the mod's markers and text too
            if (GameplayUI.UIHidden && !Settings.DebugOverlay.Value) return;
            float s = Mathf.Max(0.5f, Settings.MarkerScale.Value) * Screen.height / 1080f;
            if (Current == null || drawnFrame != Time.frameCount)
            {
                // a view the mod does not draw in: only its own message, where the game's report line is not shown
                if (toastAlone && toast != null && Time.unscaledTime < toastUntil)
                {
                    EnsureGui();
                    DrawStatusText(toast, s);
                }
                return;
            }
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null || cam.mainCamera == null || Current.cockpit == null) return;
            EnsureGui();
            Camera c = cam.mainCamera;
            if (Settings.ShowMarkers.Value)
            {
                Vector3 cp = c.transform.position;
                Transform x = Current.cockpit.xform;
                bool aimMode = MouseAimActive(Current);
                bool hudVisible = GameFlightHudVisible();
                // With the Fixed HUD layout the game's nose symbol is hidden, so the nose cross always marks the nose.
                bool fixedHud = drawnView == ViewKind.ThirdPerson && hudVisible && Layout == HudLayout.Fixed;
                // Not with a gun selected: the game's gun reticle is drawn on the nose and the cross would cover it.
                bool gunReticle = hudVisible && GameGunReticleShown();
                if (!gunReticle && (fixedHud || (aimMode && (Settings.NoseCrossWithGameHud.Value || !hudVisible))))
                    DrawCross(c, x.position + x.forward * MarkerDistance, 26f * s, noseColor);
                if (aimMode)
                {
                    DrawRing(c, cp + AimDir * MarkerDistance, 36f * s, aimColor, true);
                    if (InstructorRecentlyActive() && lastOut.GroundUrgency > 0.01f)
                        DrawRing(c, cp + lastOut.EffectiveAim * MarkerDistance, 18f * s, WarnColor, false);
                }
            }
            if (Settings.ShowStatus.Value) DrawStatus(s);
            else if (toastAlone && toast != null && Time.unscaledTime < toastUntil) DrawStatusText(toast, s);
            if (Settings.DebugOverlay.Value) DrawDebug(s);
        }

        private void DrawStatus(float s)
        {
            StringBuilder t = new StringBuilder();
            t.Append(InstructorOn ? "FLIGHT  MOUSE AIM" : "FLIGHT  STOCK").Append("  [").Append(Settings.ToggleKey.Value).Append(']');
            t.Append('\n').Append(drawnView == ViewKind.ThirdPerson ? "VIEW  3RD PERSON  [" + Settings.ThirdPersonKey.Value + "]" : "VIEW  COCKPIT");
            if (FreeLook) t.Append("\nFREE LOOK");
            if (ViewLocked) t.Append("\nVIEW LOCK");
            if (MouseAimActive(Current))
            {
                if (InstructorRecentlyActive())
                {
                    if (manualPitch || manualRoll || manualYaw)
                        t.Append("\nMANUAL ").Append(manualPitch ? "P" : "").Append(manualRoll ? "R" : "").Append(manualYaw ? "Y" : "");
                    if (lastOut.GroundUrgency > 0.01f) t.Append("\nPULL UP");
                    else if (!guardOn && !lastWasHelo) t.Append("\nGROUND AVOIDANCE OFF  [").Append(Settings.GroundAvoidanceKey.Value).Append(']');
                    if (lastOut.PullLimit < 0.95f) t.Append("\nG LIMIT (BLACKOUT)");
                    if (!lastWasHelo && lastOut.PitchCap < 0.95f) t.Append("\nAOA LIMIT");
                }
                else t.Append("\nINSTRUCTOR IDLE");
            }
            if (toast != null && Time.unscaledTime < toastUntil) t.Append('\n').Append(toast);
            DrawStatusText(t.ToString(), s);
        }

        private void DrawStatusText(string text, float s)
        {
            textStyle.fontSize = Mathf.RoundToInt(15f * s);
            float w = 460f * s, h = textStyle.lineHeight * 7f, m = 16f * s;
            Rect r;
            TextAnchor anchor;
            switch (Settings.StatusCorner.Value)
            {
                case ScreenCorner.TopLeft: r = new Rect(m, m, w, h); anchor = TextAnchor.UpperLeft; break;
                case ScreenCorner.TopRight: r = new Rect(Screen.width - w - m, m, w, h); anchor = TextAnchor.UpperRight; break;
                case ScreenCorner.BottomRight: r = new Rect(Screen.width - w - m, Screen.height - h - m, w, h); anchor = TextAnchor.LowerRight; break;
                default: r = new Rect(m, Screen.height - h - m, w, h); anchor = TextAnchor.LowerLeft; break;
            }
            Shadowed(r, text, anchor);
        }

        private void DrawDebug(float s)
        {
            string text;
            if (InstructorRecentlyActive())
            {
                InstructorOutput o = lastOut;
                text = string.Format(CultureInfo.InvariantCulture,
                    "off {0,6:0.0}   rollErr {1,6:0.0}   rollRateCmd {2,6:0}   push {3}   aimRate {4,5:0.0}\n" +
                    "pitch {5,5:0.00}   roll {6,5:0.00}   yaw {7,5:0.00}   pitchScale {8:0.00}   rollK {9:0.00}\n" +
                    "AoA {10,5:0.0}   ground {11:0.00}{12}   radarAlt {13:0}   roll A/B {14}   span/2 {15:0.0}\n" +
                    "pilot g {16,4:0.0}   blood {17:0.00}   gLimit {18:0.0}   pullCap {19:0.00}   {20}rec {21}",
                    o.OffAngle, o.RollError, o.RollRateCmd, o.PushMode ? "Y" : "N", o.AimRate,
                    o.Pitch, o.Roll, o.Yaw, o.PitchGainScale, o.RollGainScale,
                    o.AoA, o.GroundUrgency, guardOn ? "" : " (off)", Current.radarAlt,
                    rollLearner.Valid ? rollLearner.A.ToString("0.0", CultureInfo.InvariantCulture) + "/" + rollLearner.B.ToString("0.0", CultureInfo.InvariantCulture) : "-",
                    wingTips.HalfSpan, lastPilotG, lastBloodPressure, lastGLimit, o.PullLimit, lastWasHelo ? "HELO   " : "", recorder.Count);
            }
            else
            {
                text = "instructor not running   rec " + recorder.Count;
            }
            textStyle.fontSize = Mathf.RoundToInt(14f * s);
            Shadowed(new Rect(16f * s, 120f * s, 1000f * s, 160f * s), text, TextAnchor.UpperLeft);
        }

        private void Shadowed(Rect r, string text, TextAnchor anchor)
        {
            textStyle.alignment = anchor;
            textStyle.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, textStyle);
            textStyle.normal.textColor = new Color(1f, 1f, 1f, 0.9f);
            GUI.Label(r, text, textStyle);
        }

        private void DrawRing(Camera c, Vector3 world, float size, Color col, bool clampToEdge)
        {
            Vector3 sp = c.WorldToScreenPoint(world);
            float x = sp.x, y = Screen.height - sp.y;
            bool behind = sp.z < 0f;
            if (behind)
            {
                x = Screen.width - x;
                y = Screen.height - y;
            }
            bool outside = behind || x < 0f || x > Screen.width || y < 0f || y > Screen.height;
            if (outside)
            {
                if (!clampToEdge) return;
                // Park it on the screen edge in the direction of the aim.
                Vector2 centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                Vector2 d = new Vector2(x, y) - centre;
                if (d.sqrMagnitude < 1f) d = new Vector2(0f, 1f);
                float kx = (centre.x - size) / Mathf.Max(Mathf.Abs(d.x), 1e-3f);
                float ky = (centre.y - size) / Mathf.Max(Mathf.Abs(d.y), 1e-3f);
                float k = Mathf.Min(kx, ky);
                x = centre.x + d.x * k;
                y = centre.y + d.y * k;
                col.a *= 0.6f;
                size *= 0.7f;
            }
            GUI.color = col;
            GUI.DrawTexture(new Rect(x - size * 0.5f, y - size * 0.5f, size, size), ringTex);
            GUI.color = Color.white;
        }

        private void DrawCross(Camera c, Vector3 world, float size, Color col)
        {
            Vector3 sp = c.WorldToScreenPoint(world);
            if (sp.z < 0f) return;
            float x = sp.x, y = Screen.height - sp.y;
            float t = Mathf.Max(2f, size * 0.09f), gap = size * 0.22f, len = size * 0.5f;
            GUI.color = col;
            GUI.DrawTexture(new Rect(x - len, y - t * 0.5f, len - gap, t), whiteTex);
            GUI.DrawTexture(new Rect(x + gap, y - t * 0.5f, len - gap, t), whiteTex);
            GUI.DrawTexture(new Rect(x - t * 0.5f, y - len, t, len - gap), whiteTex);
            GUI.DrawTexture(new Rect(x - t * 0.5f, y + gap, t, len - gap), whiteTex);
            GUI.color = Color.white;
        }

        private void EnsureGui()
        {
            if (ringTex == null) ringTex = MakeRing(128, 9f);
            if (whiteTex == null)
            {
                whiteTex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
                whiteTex.hideFlags = HideFlags.HideAndDontSave;
                whiteTex.SetPixel(0, 0, Color.white);
                whiteTex.Apply();
            }
            if (textStyle == null)
            {
                textStyle = new GUIStyle(GUI.skin.label);
                textStyle.fontStyle = FontStyle.Bold;
                textStyle.wordWrap = false;
            }
            if (aimColorText != Settings.AimColor.Value)
            {
                aimColorText = Settings.AimColor.Value;
                Color col;
                if (ColorUtility.TryParseHtmlString(aimColorText, out col)) aimColor = col;
            }
            if (noseColorText != Settings.NoseColor.Value)
            {
                noseColorText = Settings.NoseColor.Value;
                Color col;
                if (ColorUtility.TryParseHtmlString(noseColorText, out col)) noseColor = col;
            }
        }

        private static Texture2D MakeRing(int size, float thickness)
        {
            Texture2D t = new Texture2D(size, size, TextureFormat.ARGB32, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            float c = (size - 1) * 0.5f;
            float r = size * 0.5f - 1.5f - thickness * 0.5f;
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - c, dy = y - c;
                    float d = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - r);
                    px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(thickness * 0.5f + 0.5f - d));
                }
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        // ------------------------------------------------------------------ helpers

        // BepInEx's KeyboardShortcut.IsPressed/IsDown refuse to fire while any other modifier is held, and this
        // game puts the throttle on Shift / Ctrl. These only require the listed keys.
        private static bool Held(KeyboardShortcut k)
        {
            if (k.MainKey == KeyCode.None || !Input.GetKey(k.MainKey)) return false;
            foreach (KeyCode m in k.Modifiers) if (!Input.GetKey(m)) return false;
            return true;
        }

        private static bool Pressed(KeyboardShortcut k)
        {
            if (k.MainKey == KeyCode.None || !Input.GetKeyDown(k.MainKey)) return false;
            foreach (KeyCode m in k.Modifiers) if (!Input.GetKey(m)) return false;
            return true;
        }

        private void ShowToast(string text)
        {
            toast = text;
            toastUntil = Time.unscaledTime + 4f;
            toastAlone = false;
        }

        private static void Report(string text)
        {
            AircraftActionsReport r = SceneSingleton<AircraftActionsReport>.i;
            if (r != null) r.ReportText(text, 3f);
            // Game 0.35: with the cockpit HUD the report line is drawn only in the cockpit view. Elsewhere the
            // message goes to the mod's own text, also when the status block is off.
            MouseAimController mc = I;
            if (mc == null) return;
            bool hidden;
            try { hidden = !GameReportVisible(); }
            catch (Exception) { hidden = false; }
            if (hidden)
            {
                mc.ShowToast(text.Replace("<b>", "").Replace("</b>", ""));
                mc.toastAlone = true;
            }
        }

        public void Fail(string where, Exception e)
        {
            errorCount++;
            if (errorCount <= 5 || errorCount % 500 == 0)
                Log.LogError(where + " failed (" + errorCount + "): " + e);
        }
    }
}
