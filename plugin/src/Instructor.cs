// Instructor.cs - the "virtual instructor": turns a desired direction of flight into stick commands.
//
// The core is process 303A of the Gaijin patent family "System and method for simulated aircraft control
// through desired direction of flight" (US8770979B2, US9011152B2, US9858830B2, EP2642467A1):
//   401/402  start from the current angular speed and orientation of the aircraft
//   403-410  integrate angular speed (plus angular acceleration) over a few steps -> predicted orientation
//   404      transform the desired direction into the predicted body frame ("LocalDirection")
//   405      aileron  from the lateral component  (roll the target onto the aircraft's plane of symmetry)
//   406      elevator from the vertical component (pull the target into the nose)
//   407      rudder   from the lateral component
// The patent leaves gains, thresholds, protections and blending open. This file fills them in:
//   - wings levelling close to the target, bank-to-turn further out (lift vector onto the target)
//   - gravity compensation of the bank angle, and a choice between pushing and rolling for targets below
//   - feed-forward of the aim's own motion, so a target the player is tracking is led instead of chased
//   - roll flown as a roll-rate request scaled with dynamic pressure, with a stopping-distance term from the
//     aircraft's roll authority (fitted from flight records: the game's roll response is close to a pure
//     integrator with ~0.1 s delay, so a fixed gain rocked the wings at low speed); bank limited near the ground
//   - the stick sized from the roll rate the aircraft really settles at per unit stick, learned in flight
//     (RollLearner: authority and damping) - heavily damped aircraft such as the PB-22 fall far short of what
//     the fly-by-wire nominally promises; slow rollers keep the bank within 90 deg for an aim near the horizon
//   - bank limited near the ground by where the wing tips are and by how fast it sinks (the lower tip keeps WingtipClearance)
//   - pitch gain rising with airspeed (the fly-by-wire pitch channel commands g: pitch rate per stick ~ 1/V)
//   - rudder for the last few degrees only (the fly-by-wire takes it as a yaw-rate demand)
//   - gentle nose-wheel steering from the current heading error (no rate terms, they made the game's yaw
//     loop saw back and forth on the ground)
//   - angle-of-attack limiting (the aircraft's own fly-by-wire limit, held by allowing the pitch rate the flight
//     path turns at plus a little per degree of margin), blackout protection (a pull cap that follows the g limit
//     the game's blood-pressure model allows), and a ground-collision guard that raises the effective aim (the player
//     switches it off to attack in a dive or to fly a drone into its target)
//   - the lift kept where it is while the aircraft is loaded (the flight path lags the nose by the angle of attack:
//     unload first, then roll), small errors below the nose left to the pitch channel unless the aircraft is
//     already rolled past the vertical, and the bank held while the player pulls or pushes himself
// HeloInstructor (below) flies helicopters the War Thunder way: bearing and nose attitude from the aim, the
// collective left to the player.
// The measured angular acceleration in the prediction (patent step 408) is supported but off by default: it is a second
// derivative of the physics state and turns every jolt (gun recoil, buffet) into stick jitter. Only a nose that is turning
// hard has it count, for the pitch channel (PitchBrake).
//
// Only UnityEngine.Vector2/Vector3/Quaternion/Mathf are used, so this file also builds against the math
// stub in ..\..\tests for the offline closed-loop checks.
//
// Nuclear Option sign conventions, taken from ControlsFilter.FlyByWire.Filter and AutopilotPlane.AutoAim:
//   ControlInputs.pitch > 0  pitches the nose DOWN  (local angular velocity x > 0)
//   ControlInputs.roll  > 0  rolls RIGHT            (local angular velocity z < 0)
//   ControlInputs.yaw   > 0  yaws the nose RIGHT    (local angular velocity y > 0)
//
// Written for the C# 5 compiler that ships with .NET Framework (csc.exe v4.0.30319), so no newer syntax.

using UnityEngine;

namespace MouseAimFlight
{
    /// <summary>Tuning values for one instructor step (copied from the BepInEx config every physics step).</summary>
    public sealed class InstructorParams
    {
        public float LeadTime = 0.25f;          // s, prediction horizon (patent: NumberOfSteps x step length)
        public int PredictionSteps = 4;         // patent: NumberOfSteps
        public float AngularAccelWeight = 0f;   // share of the measured angular acceleration used in the prediction
        public float RateFilterTime = 0.06f;    // s, low-pass on the measured angular velocity (physics jitter, recoil)
        public float AimLeadTime = 0.3f;        // s the aim is extrapolated along its own motion (0 = off)
        public float AimLeadSmoothing = 0.08f;  // s: the aim motion the lead extrapolates is averaged over this long
        public float AimFeedForwardSmoothing = 0.3f; // s: the same for the bank feed-forward
        public float AimPersistence = 0.5f;     // s: lead and feed-forward follow only the aim motion that lasts about this long (0 = off)
        public bool SpeedScheduling = true;     // scale gains with airspeed / dynamic pressure
        public float PitchGain = 4f;            // stick per radian of error
        public float YawGain = 3f;
        public float PitchDamping = 0.05f;      // stick per rad/s of body rate (on top of the prediction)
        public float YawDamping = 0.2f;
        // Roll is flown as a roll-RATE request (the game's fly-by-wire roll channel is a rate loop):
        public float RollGain = 1.8f;           // rad/s of roll rate asked per rad of roll error, at corner-speed dynamic pressure
        public float RollAuthority = 5f;        // rad/s^2 of roll acceleration at full aileron, at corner-speed dynamic pressure
        public float RollStopMargin = 0.7f;     // share of RollAuthority assumed available to stop a roll
        public float RollLagTime = 0.12f;       // s between a stick change and the roll acceleration it causes
        public float RollRateTau = 0.5f;        // s: how fast the asked roll rate is reached where the fly-by-wire no longer holds rates (high speed), or the ailerons are late (LateAilerons: 0.6 times this, at least 0.2 s)
        public float PitchLeadFbw = 0.1f;       // s: with a fly-by-wire, pitch is judged this far ahead (it damps pitch itself); 0 = LeadTime
        public float PitchSmoothing = 0.05f;    // s: low-pass on the pitch stick (keeps the tail from flapping at the fly-by-wire's own frequency)
        public float WingtipClearance = 1.5f;   // m kept under the lower wing tip near the ground (0 = no bank limit)
        public bool SlowRollBankLimit = true;   // slow-rolling aircraft do not roll past 90 deg for an aim near the horizon
        public float TurnGain = 0.6f;           // 1/s: turn rate asked per rad of error, which sets the bank angle
        public float FineAimAngle = 3f;         // deg: below this the sideways error is mostly the rudder's (bank fades in with the error)
        public float TurnSpeedCap = 1.2f;       // x corner speed: faster than this, errors and aim motion ask for no more bank (0 = off)
        public float AimFeedForwardMaxG = 1.5f; // g of sideways acceleration the aim's own motion may ask for at most
        public bool FineAimFeedForward = true;  // the aim-motion feed-forward fades in with the error too (small corrections are not tracking)
        public float AimRateFeedForward = 1f;   // share of the aim's own motion added to that turn rate
        public float MaxTurnG = 6f;             // g, cap on the acceleration the bank is chosen for
        public float BankStartAngle = 1f;       // deg off target: below it the rudder and push get full weight...
        public float BankFullAngle = 7f;        // ...above it they fade to the large-angle settings
        public float GravityCompensation = 0.25f; // used by the 1.1.0 roll goal only (tests)
        public float MaxPush = 0.4f;            // largest nose-down (negative g) command
        public float PushAngle = 25f;           // targets below the nose closer than this are reached by pushing...
        public float PushRollLimit = 35f;       // ...when at most this much roll puts them under the nose
        public float RudderLargeAngleFactor = 0.3f; // rudder share left when fully in bank-to-turn
        public float RudderMaxError = 6f;       // deg: the rudder points the nose for fine aim only; larger errors are the bank's job
        public float GroundYawGain = 1f;        // on the ground: rad/s of yaw rate asked per rad of heading error
        public float GroundYawRateMax = 0.3f;   // rad/s, cap on that yaw rate
        public float GroundSteerGain = 2f;      // stick per rad/s of yaw-rate error when the fly-by-wire is off on the ground
        public float GroundYawSmoothing = 0.15f; // s, low-pass on the ground steering command
        // Test hooks for the offline tests (not in the config): fly the 1.1.0 roll law and ground steering, or the
        // 1.3.1 push decision and roll goal, so old and new behaviour can be compared on the same calibrated model.
        internal bool Legacy110 = false;
        internal bool Legacy131 = false;
        internal bool Legacy132 = false;
        internal bool Legacy133 = false;
        internal bool Legacy134 = false;
        internal bool Legacy152 = false;
        internal bool Legacy154 = false;        // the ground guard up to 1.5.4, which threw the aircraft up and down above the height to be kept, and hard turns without regard to sideslip
        internal bool LateBankLimit = false;    // the bank limit of 1.5.3 (which left the pitch angle out): for the height right now, and none within a few metres of the ground
        internal bool Before153 { get { return Legacy152 || Legacy134 || Legacy133 || Legacy132 || Legacy131 || Legacy110; } }
        // Fixed parts of the 1.4.0 law, here so the offline experiments can vary them (not in the config):
        internal bool SliceTurns = true;        // finish a turn onto an aim below by rolling past the horizontal (latched)
        internal float LoadedPush = 0.4f;       // share of MaxPush left while the aircraft still carries a high angle of attack
        internal float GGovernorI = 2f;         // 1/s: blackout pull cap, integral gain on the relative g excess
        internal float GGovernorP = 1f;         // ... and proportional gain
        // ... and of the 1.5.5 law (see LiftDemand and the rudder):
        internal float SlipGain = 3f;           // in a hard turn sideslip counts like the angle of attack, so many times
        internal float SlipKeep = 4f;           // s: after this time a sideslip that stays counts no more (in every steady turn the nose is a little ahead of the flight path; counted, that cost 5 to 12 m/s of height)
        internal float RollAroundPath = 1f;     // share of the yaw rate that takes the nose round the flight path in a roll
        internal float SlipFast = 1f, SlipTooFast = 2f; // dynamic pressure / the one at corner speed: from the first on both do less, from the second on nothing
        public float AoALimit = 0f;             // deg, 0 = off (Nuclear Option's fly-by-wire limits AoA itself)
        public float AoAHoldGain = 2.5f;        // 1/s: pitch rate (deg/s) allowed per degree of angle of attack left below the limit
        public float PitchRateSlew = 1.2f;      // rad/s^2: how fast the pitch-rate demand may change (0 = no limit)
        public float PitchBrake = 0.055f;       // s per rad/s^2: how far ahead the pitch rate is looked at, the further the faster it changes (0 = off)
        public bool ManualPitchHoldsBank = true; // while the player pulls or pushes himself, the bank is kept once the nose is near or past the aim
        public bool GroundAvoidance = true;     // the guard; off: nothing keeps the aircraft from flying into the ground
        public float GroundClearance = 5f;      // m of radar altitude the guard keeps free
        public float GroundPullG = 4f;          // g assumed for the pull-out arc
        public float GroundReactionTime = 1f;   // s to roll upright and build up pitch rate before the arc starts
        public float GroundMargin = 1.5f;       // safety factor on the pull-out altitude
        public float GroundPullUpDeg = 8f;      // climb asked for when below the clearance height
        internal float GroundAimYieldDistance = 3000f; // Legacy154 only, m: an aim on the ground closer than this was taken for an attack and the guard stood aside
    }

    /// <summary>Physics state of the aircraft, all in world space.</summary>
    public struct AircraftState
    {
        public Quaternion Rotation;
        public Vector3 AngularVelocity; // rad/s
        public Vector3 Velocity;        // m/s
        public float RadarAltitude;     // m above ground or sea
        public bool OnGround;
        public bool GearDown;
        public float QRatio;            // dynamic pressure / dynamic pressure at corner speed at sea level (0 = unknown)
        public float CornerSpeed;       // m/s (0 = unknown)
        public bool FlyByWire;          // the game's fly-by-wire filter is enabled on this aircraft
        public bool FbwActive;          // ... and processes the stick this step (some aircraft skip it on the ground)
        public float FbwQ;              // dynamic pressure / the one at the fly-by-wire's own corner speed (0 = unknown)
        public float RollRatePerStick;  // rad/s the fly-by-wire roll channel asks per unit stick (0 = unknown)
        public float RollAuthority;     // learned RollAuthority for this aircraft (0 = use the parameter)
        public float RollRateEff;       // rad/s this aircraft actually settles at per unit stick, learned (0 = unknown)
        public float RollDamping;       // 1/s, learned aerodynamic roll damping at the current speed (0 = unknown / none)
        public float AileronPower;      // both again, learned with the time the ailerons take to turn (AileronLearner): rad/s^2 (0 = unknown)
        public float AileronDamping;    // ... and 1/s
        public float AileronSpeed;      // 1/s: how often the ailerons could turn from neutral to a stop in a second (0 = unknown)
        public float RollPush;          // rad/s^2, + = right: what rolls it besides the ailerons, learned with them (AileronLearner)
        public float RollTrim;          // what the fly-by-wire adds to the aileron command of its own accord: its roll trim x remap
        public float FbwRemap;          // the fly-by-wire's remap factor now (1 = it holds roll rates, toward 0 = direct aileron)
        public float FbwRollTightness;  // the fly-by-wire's roll rate-loop gain
        public float HalfSpan;          // m, half the wing span (0 = unknown: no wing-tip bank limit)
        public float TipUp;             // m, the wing tips above the aircraft's origin, their lowest point
        public float TipAhead;          // m, the wing tips before it, their rearmost point (below 0 = behind)
        public float OriginHeight;      // m, that origin above the point the radar altitude counts from (the wheels)
        public float GForce;            // g the pilot feels now
        public float GLimit;            // g the pilot may pull now (0 = no limit), from the game's blackout model
        public float PitchRatePerStick; // rad/s of pitch rate the fly-by-wire asks per unit stick now (0 = unknown)
        public float PitchRateAssist;   // with the game's flight assist off, or on again for only a moment: what it asks with the assist on (0 = that is what it asks now)
        public float ManualPitch;       // the player's own pitch input this step (game convention: > 0 nose down), 0 = none
        public float ManualPitchWeight; // 0..1: how much of the pitch axis the player has taken over
    }

    /// <summary>Stick commands in Nuclear Option's convention plus values for the debug overlay.</summary>
    public struct InstructorOutput
    {
        public float Pitch, Roll, Yaw;
        public float OffAngle;      // deg between the predicted nose and the effective aim
        public float RollError;     // deg of roll still wanted (+ = right)
        public float BankWeight;    // 0 = wings levelling, 1 = full bank-to-turn
        public float AoA;           // deg
        public float GroundUrgency; // 0..1
        public float AimRate;       // deg/s the aim itself is moving
        public float PitchGainScale, RollGainScale;
        public float RollRateCmd;   // deg/s of roll rate asked (+ = right)
        public bool PushMode;
        public float PullLimit;     // 0..1 cap on the pull from the blackout protection (1 = none)
        public float PitchCap;      // cap on the pull from the angle-of-attack limit (1 = none, below 0 = unloading)
        public float RollHold;      // 1 = the roll follows the aim, 0 = the bank is held (the player flies the pitch himself)
        public float BankLimit;     // deg of bank that the wing tips leave room for near the ground (0 = no limit)
        public Vector3 EffectiveAim;
    }

    public sealed class Instructor
    {
        private const float AimRateSmoothing = 0.08f; // s, low-pass on the measured aim motion
        private const float AimRateSmoothingSlow = 0.3f; // s, the same for the bank feed-forward (mouse steps are bursty)
        private const float AimRateFFMax = 10f;          // deg/s of aim motion the bank feed-forward follows at most
        private const float AimFFMaxG = 1.5f;            // g the bank feed-forward may add at most
        private const float MaxAimLead = 0.5f;        // rad, cap on the aim extrapolation

        private Vector3 prevOmega;
        private Vector3 omegaFiltered;
        private Vector3 alphaSmoothed;
        private bool hasPrev;
        private Vector3 prevAim;
        private Vector3 aimRate;
        private Vector3 aimRateLead;
        private Vector3 aimRateSlow;
        private Vector3 aimRateSustained;       // aim motion averaged over AimPersistence
        private Vector3 ffRate;                 // the aim motion the bank feed-forward follows this step
        private bool hasPrevAim;
        private float rollSign = 1f;
        private float blendSign = 1f;
        private bool pushMode;
        private float groundYaw;
        private float pullMax = 1f;             // integral part of the blackout pull cap
        private float pullCap = 1f;             // the cap itself
        private float gFilt;                    // g, low-passed for the cap's proportional part
        private bool hasGFilt;
        private float goalSide = 1f;            // which way an inverted roll-over goes when the wanted lift points straight down
        private float pitchOut;                 // smoothed pitch stick
        private bool hasPitchOut;
        private float pitchSlew;                // pitch stick after the slew limit
        private bool hasPitchSlew;
        private float prevPitchRate, pitchAccel; // rad/s and rad/s^2 (low-passed), nose up
        private bool hasPrevPitchRate;
        private const float PitchAccelTime = 0.08f; // s: low-pass on the measured pitch acceleration (shorter, a firing gun shows in the stick)
        private const float PitchBrakeMax = 0.25f; // s
        private const float PitchBrakeFade = 1.35f; // dynamic pressure / the one at corner speed from which the brake gets weaker
        private const float LateRollTau = 0.3f; // s: time constant LateAilerons asks for with RollRateTau at 0.5; with the low-passed roll rate it comes out at 0.35 to 0.7 s
        private const float GentlePitchRate = 0.3f; // rad/s: full stick may ask for this much in any case with the flight assist off
        private float prevAoA, aoaRate;         // deg, deg/s (low-passed)
        private float pathRate;                 // deg/s the flight path turns nose-up in the pitch plane (averaged)
        private const float PathRateTime = 0.3f; // s
        private bool hasPrevAoA;
        private float prevRollErrAbs;           // rad: roll still wanted at the last step
        private bool hasGround;                 // the ground under the aircraft, see Sinking
        private float groundAlt, climbed, groundAge; // m: the last height above it, and what the aircraft has climbed since then; s: how long ago that was
        private float groundRise;               // m/s at which it comes up along the way (below 0: it falls away), low-passed
        private float groundLong;               // ... and the same over a longer time
        private float lastRise, riseBefore;     // ... as measured the last time and the time before
        private const float GroundRiseTime = 0.5f, GroundLongTime = 2.5f; // s
        private float noseLead;                 // deg the nose stands above the flight path where the wings carry 1 g, see NoseLead
        private bool hasNoseLead;
        private float alphaCarried, alphaPerG;  // deg of angle of attack, low-passed like liftCarried, and how many of them each g takes
        private const float NoseLeadTime = 1f;  // s: low-pass
        private const float SettleTime = 3f;    // s in which the height above GroundClearance may be used up, close to it: quicker, and the aircraft goes through
        private const float SettleRoom = 15f;   // m above it where twice the rate is allowed
        private const float SettleFalls = 3f;   // m above it from where on the aircraft may sink along with ground that falls away
        private const float SlopeMost = 3f;     // deg: below it the aircraft climbs along with ground that rises no more than that (less and less up to twice that),
        private const float SlopeDepth = 1f;    // m below it in full
        private const float SlopeQuiet = 0.2f;  // m/s by which the radar altitude may be out
        private const float PathGain = 2f, PathGainHigh = 1f;   // deg the nose goes up per degree the flight path is too low: at GroundClearance, and PathGainRoom above it
        private const float PathGainRoom = 10f; // m
        private const float PathLeadMost = 15f; // deg the nose goes above the flight path wanted at most
        private const float PathGainLift = 1.2f; // g to spare at the angle-of-attack limit: with less than that the nose goes up by less
        private const float PullShare = 0.8f;   // of the g full stick asks for, and of the g at the angle-of-attack limit: no more is counted on for a pull-out
        private const float RollUpBank = 45f;   // deg of bank from which the time it takes to level the wings counts for a pull-out as well
        private const float RollUpFall = 1.5f;  // times that time: for so long the flight path goes on bending down as it does now
        private const float LateFrom = 3f, LateFull = 9f; // deg the flight path is too low: there the aircraft begins to pull up first and turn later
        private Vector3 lastVelocity;           // m/s
        private float climbGrowth;              // m/s^2 at which the climb rate goes up, low-passed
        private float liftCarried;              // g, low-passed
        private float liftHoped;                // g the wings can be counted on to carry, at most 2, see Sinking
        private float liftHeld;                 // g they have carried over the last seconds
        private const float SinkTime = 3f;      // s, see HoldingBank: in no less than this may a descent use up the height that is left
        private const float StopShare = 0.35f;  // the part of the lift with which that is ended in a hard turn
        private const float SinkGain = 0.5f;    // 1/s: how hard it is brought down to that
        private const float LimitGain = 0.7f;   // 1/s: at least, for coming back to the bank limit (RollGain is 0.3 for a slow C-75)
        private const float LimitHold = 2f;     // see RollCommand: how firmly a roll towards the bank limit is kept to the rate asked for
        private bool sliceMode;                 // finishing a turn onto an aim below with the lift past the horizontal
        private const float GGovernorRate = 4f; // 1/s: how fast the pull cap follows the g excess (relative to the limit)
        private const float GGovernorP = 0.5f;  // cap change per unit of relative g excess: damps the cap (alone, it swung 7.2 -> 4.4 -> 6.2 g)
        private const float GFilterTime = 0.1f; // s: keeps fast g wobble out of the cap
        private const float AoARateTime = 0.1f; // s: low-pass on the measured angle-of-attack rate
        private const float AoAMargin = 1f;     // deg kept below the aircraft's own alpha limit
        private const float AoALead = 0.3f;     // s the angle of attack is judged ahead where the stick is not a rate demand
        private const float PathLagMaxAoA = 15f; // deg of angle of attack (beyond what 1 g needs) that count toward keeping the lift where it is
        private float slipAhead;                // rad, + = the flight path to the right of where the nose will be, without the sideslip that stays; 0 where it does not count
        private float slipKept;                 // rad: that one
        private bool hasSlip;
        private const float SlipFrom = 2f, SlipFull = 8f; // deg of angle of attack beyond what 1 g needs: there the sideslip begins to count, and counts in full
        private const float SlipMost = 0.35f;   // rad: no more of it counts
        private const float FollowFrom = 5f, FollowFull = 20f; // deg/s: from the first on the rudder begins to follow the roll, from the second on it does in full

        public void Reset()
        {
            hasPrev = false;
            alphaSmoothed = Vector3.zero;
            hasPrevAim = false;
            aimRate = Vector3.zero;
            aimRateLead = Vector3.zero;
            aimRateSlow = Vector3.zero;
            aimRateSustained = Vector3.zero;
            ffRate = Vector3.zero;
            pushMode = false;
            groundYaw = 0f;
            pullMax = 1f;
            pullCap = 1f;
            hasGFilt = false;
            hasPitchOut = false;
            hasPitchSlew = false;
            hasPrevPitchRate = false;
            hasPrevAoA = false;
            aoaRate = 0f;
            prevRollErrAbs = 0f;
            sliceMode = false;
            hasGround = false;
            hasNoseLead = false;
            hasSlip = false;
        }

        public InstructorOutput Step(AircraftState s, Vector3 desired, InstructorParams p, float dt)
        {
            InstructorOutput o = new InstructorOutput();

            // Measured angular velocity, lightly low-passed: physics jitter and recoil kicks otherwise go straight
            // through the prediction and the damping terms into the stick.
            if (!hasPrev || p.RateFilterTime <= 0f) omegaFiltered = s.AngularVelocity;
            else omegaFiltered = Vector3.Lerp(omegaFiltered, s.AngularVelocity, 1f - Mathf.Exp(-dt / p.RateFilterTime));
            Vector3 omega = omegaFiltered;

            // Angular acceleration (patent input Aircraft.AngularAcceleration), measured between physics steps.
            Vector3 alpha = Vector3.zero;
            if (hasPrev && dt > 1e-5f)
            {
                Vector3 raw = (omega - prevOmega) / dt;
                alphaSmoothed = Vector3.Lerp(alphaSmoothed, raw, 0.25f);
                alpha = Vector3.ClampMagnitude(alphaSmoothed, 10f);
            }
            prevOmega = omega;
            hasPrev = true;

            Vector3 aim = desired.sqrMagnitude > 1e-8f ? desired.normalized : s.Rotation * Vector3.forward;
            Vector3 rawAim = aim;

            // Feed-forward: how fast the player is moving the aim, and where it will be AimLeadTime from now.
            if (hasPrevAim && dt > 1e-5f)
            {
                Vector3 axis = Vector3.Cross(prevAim, aim); // AngleAxis(angle, axis) * prevAim = aim
                float sinA = axis.magnitude;
                Vector3 raw = sinA > 1e-7f ? axis * (Mathf.Atan2(sinA, Vector3.Dot(prevAim, aim)) / (sinA * dt)) : Vector3.zero;
                // Mouse motion arrives in bursts (about four a second, each a tenth of a second or two). Extrapolated,
                // a flick looked like a target moving at 20 deg/s: in an F-16 attack run at 232 m/s (1.3.3) the error
                // jumped from 0.4 to 8 deg and back, the pitch went from full pull to push and back, the slow
                // stabilator overshot and the nose bobbed twice (+-50 deg/s), and the bank feed-forward rolled the
                // wings back and forth. The lead and the feed-forward now keep only the part of the motion that the
                // AimPersistence average confirms (Sustained): steady tracking keeps all of it.
                bool aim134 = !p.Legacy110 && !p.Legacy131 && !p.Legacy132 && !p.Legacy133;
                float tLead = aim134 ? Mathf.Max(p.AimLeadSmoothing, 1e-3f) : AimRateSmoothing;
                float tFF = aim134 ? Mathf.Max(p.AimFeedForwardSmoothing, 1e-3f) : AimRateSmoothingSlow;
                aimRate = Vector3.Lerp(aimRate, raw, 1f - Mathf.Exp(-dt / AimRateSmoothing));
                aimRateLead = Vector3.Lerp(aimRateLead, raw, 1f - Mathf.Exp(-dt / tLead));
                aimRateSlow = Vector3.Lerp(aimRateSlow, raw, 1f - Mathf.Exp(-dt / tFF));
                if (aim134 && p.AimPersistence > 0f)
                    aimRateSustained = Vector3.Lerp(aimRateSustained, raw, 1f - Mathf.Exp(-dt / p.AimPersistence));
                else aimRateSustained = Vector3.zero;
            }
            prevAim = aim;
            hasPrevAim = true;
            o.AimRate = aimRate.magnitude * Mathf.Rad2Deg;
            bool persist = !p.Legacy110 && !p.Legacy131 && !p.Legacy132 && !p.Legacy133 && p.AimPersistence > 0f;
            Vector3 leadRate = persist ? Sustained(aimRateLead, aimRateSustained) : aimRateLead;
            ffRate = persist ? Sustained(aimRateSlow, aimRateSustained) : aimRateSlow;
            float aimW = leadRate.magnitude;
            if (p.AimLeadTime > 0f && aimW > 1e-4f)
            {
                float lead = Mathf.Min(aimW * p.AimLeadTime, MaxAimLead);
                // Small corrections near the nose are not a target to lead: extrapolating every quick mouse touch
                // briefly doubled the error and rolled the wings in a dive. The lead fades in with the error.
                if (!p.Legacy131 && !p.Legacy110 && p.FineAimAngle > 0f)
                    lead *= Mathf.Clamp01(Vector3.Angle(s.Rotation * Vector3.forward, aim) / p.FineAimAngle);
                aim = (Quaternion.AngleAxis(lead * Mathf.Rad2Deg, leadRate / aimW) * aim).normalized;
            }

            float urgency = 0f;
            Descent down = Sinking(s, rawAim, dt);
            NoseLead(s, dt);
            if (p.GroundAvoidance && !s.OnGround && !s.GearDown)
                aim = p.Legacy154 ? AvoidTerrain154(aim, rawAim, s, p, out urgency) : AvoidTerrain(aim, s, p, ref down, out urgency);
            o.GroundUrgency = urgency;
            o.EffectiveAim = aim;

            bool fix132 = !p.Legacy110 && !p.Legacy131 && !p.Legacy132;
            bool law140 = fix132 && !p.Legacy133 && !p.Legacy134;
            bool law155 = law140 && !p.Before153 && !p.Legacy154;

            // 401-410: predicted orientation after LeadTime.
            Quaternion q = s.Rotation;
            int n = Mathf.Max(1, p.PredictionSteps);
            float h = Mathf.Max(0f, p.LeadTime) / n;
            Vector3 w = omega;
            for (int i = 0; i < n; i++)
            {
                w += alpha * (p.AngularAccelWeight * h);
                float mag = w.magnitude;
                if (mag * h > 1e-6f) q = Quaternion.AngleAxis(mag * h * Mathf.Rad2Deg, w / mag) * q;
            }
            Quaternion inv = Quaternion.Inverse(q);
            Vector3 d = inv * aim;                // 404: LocalDirection (x right, y up, z forward)
            Vector3 up = inv * Vector3.up;        // world up in the predicted body frame
            Vector3 rate = Quaternion.Inverse(s.Rotation) * omega; // x nose-down, y nose-right, z roll-left

            float off = Mathf.Acos(Mathf.Clamp(d.z, -1f, 1f)) * Mathf.Rad2Deg;
            float offRad = off * Mathf.Deg2Rad;
            o.OffAngle = off;

            Vector3 vb = Quaternion.Inverse(s.Rotation) * s.Velocity;
            float aoa = vb.sqrMagnitude > 1f ? Mathf.Atan2(-vb.y, vb.z) * Mathf.Rad2Deg : 0f;
            o.AoA = aoa;
            // Sideslip in a hard turn, see LiftDemand and the rudder. (Not for an aircraft that hovers, and faster than it turns best there is no trouble with it.)
            float flying = law155 ? SmoothStep(30f, 60f, vb.magnitude) * (1f - SmoothStep(p.SlipFast, p.SlipTooFast, s.QRatio)) : 0f;
            slipAhead = 0f;
            if (flying > 0f)
            {
                Vector3 vAhead = inv * s.Velocity;
                float slip = Mathf.Atan2(vAhead.x, Mathf.Max(vAhead.z, 1f));
                slipKept = hasSlip ? Mathf.Lerp(slipKept, slip, 1f - Mathf.Exp(-dt / Mathf.Max(p.SlipKeep, 0.01f))) : slip;
                slipAhead = flying * Mathf.Clamp(slip - slipKept, -SlipMost, SlipMost);
            }
            hasSlip = flying > 0f;

            // Where the target sits around the nose: unit vector in the body x-y plane (0,1) = straight above.
            Vector2 side = new Vector2(d.x, d.y);
            float sideMag = side.magnitude;
            Vector2 sideN = sideMag > 1e-6f ? side / sideMag : new Vector2(0f, 1f);
            if (d.z < 0f && sideMag < 0.3f)
            {
                // Nearly straight behind the projection is noise: fade toward "pull" (straight up in the body frame).
                float a = Mathf.Atan2(sideN.x, sideN.y) * (sideMag / 0.3f);
                sideN = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            }
            Vector2 levelN = new Vector2(up.x, up.y);
            levelN = levelN.sqrMagnitude > 1e-6f ? levelN.normalized : new Vector2(0f, 1f);

            float bankW = s.OnGround ? 0f : SmoothStep(p.BankStartAngle, p.BankFullAngle, off);
            o.BankWeight = bankW;

            // Pitch gain scheduling: the fly-by-wire pitch channel commands g, so the pitch rate per unit stick falls
            // as 1/V above ~0.75 x corner speed. Aircraft without fly-by-wire get moment-command scaling instead.
            float qr = s.QRatio > 0f ? s.QRatio : 1f;
            float pitchScale = 1f;
            if (p.SpeedScheduling && s.QRatio > 0f)
            {
                if (s.FlyByWire && s.CornerSpeed > 1f)
                    pitchScale = Mathf.Clamp(s.Velocity.magnitude / (0.75f * s.CornerSpeed), 1f, 2.5f);
                else
                    pitchScale = 1f / Mathf.Sqrt(Mathf.Max(qr, 1f));
            }
            o.PitchGainScale = pitchScale;
            // With the game's flight assist off, the fly-by-wire asks for up to three (FS-20) to five times (VT-7, A-19) the
            // pitch rate per unit stick below about corner speed. The same error then asked for that much more pitch rate, more
            // than the elevator can follow: the nose went on swinging (FS-12, FS-20), and in a hard turn it went far past the
            // angle-of-attack limit. So the instructor flies as with the assist on: below, a full pitch stick stands for the
            // pitch rate it gives with the assist, and only what goes out is converted to the stick that asks for the same rate
            // without it. The player's own stick still gets all there is. Aircraft that fly without the assist by default have
            // no more than GentlePitchRate at full stick, and nothing changes for them.
            float gentle = 1f;
            if (s.PitchRateAssist > 0f && s.FbwActive && !s.OnGround && s.PitchRatePerStick > 0.02f)
                gentle = Mathf.Clamp01(Mathf.Max(s.PitchRateAssist, GentlePitchRate) / s.PitchRatePerStick);
            float stickRate = s.PitchRatePerStick * gentle;

            // The lift the error asks for, seen around the nose with world up as "up" (level frame).
            float phiLevel = Mathf.Atan2(levelN.x, levelN.y);  // roll that levels the wings (rad, + = right)
            Vector2 liftL = Vector2.zero, aBody = Vector2.zero;
            float errorLiftY = 0f, levelMag = 1f;
            if (!p.Legacy110) LiftDemand(s, p, inv, up, sideN, offRad, phiLevel, aoa, law140, out liftL, out errorLiftY, out aBody, out levelMag);

            // Push or pull? A target moderately below the nose that needs little roll is reached with negative g,
            // like small corrections in War Thunder; anything else rolls the lift vector onto it and pulls.
            float pushRoll = Mathf.Atan2(-sideN.x, -sideN.y) * Mathf.Rad2Deg;
            bool wantPush;
            if (pushMode) wantPush = sideN.y < 0.1f && off < p.PushAngle + 5f && Mathf.Abs(pushRoll) < p.PushRollLimit + 10f;
            else wantPush = sideN.y < 0f && off < p.PushAngle && Mathf.Abs(pushRoll) < p.PushRollLimit;
            pushMode = wantPush && p.MaxPush > 0f && !s.OnGround;
            o.PushMode = pushMode;

            // 405, aileron: roll so the wanted lift direction points up in the body frame.
            float aimElev = Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f));
            float rollErr = p.Legacy110
                ? LegacyRollGoal(sideN, levelN, phiLevel, bankW, p)
                : LiftVectorRollGoal(s, p, liftL, errorLiftY, aBody, levelMag, phiLevel, aimElev, law140);
            if (law140)
            {
                // A goal about half a turn away can be reached either way round, and the shorter way changed from
                // one step to the next (the goal wobbles with the predicted attitude): an FS-20 upside down in a dive
                // got full roll stick left, right, left for half a second without rolling at all. Once a roll of more
                // than 90 deg is under way it keeps its direction until less than 150 deg are left.
                float absErr = Mathf.Abs(rollErr);
                if (absErr > 150f * Mathf.Deg2Rad && prevRollErrAbs > 90f * Mathf.Deg2Rad) rollErr = rollSign * absErr;
                if (Mathf.Abs(rollErr) > 1e-3f) rollSign = Mathf.Sign(rollErr);
                prevRollErrAbs = absErr;
            }
            else if (Mathf.Abs(rollErr) > 170f * Mathf.Deg2Rad) rollErr = rollSign * Mathf.Abs(rollErr); // keep the turn direction
            else if (Mathf.Abs(rollErr) > 1e-3f) rollSign = Mathf.Sign(rollErr);
            o.RollError = rollErr * Mathf.Rad2Deg;

            // The player pulling or pushing himself (keyboard, joystick) owns the pitch axis: the instructor can no
            // longer put the nose on the aim, only roll. Chasing the aim with the roll alone made things worse - an
            // FS-12 held at full pull barrel-rolled around the aim for as long as the key was down. With the pitch in
            // the player's hands the roll follows the aim only while the aim is well ahead on the side the nose is
            // being moved to; close to it, or past it, the bank is held and the aircraft simply keeps turning.
            float hold = 1f;
            if (law140 && p.ManualPitchHoldsBank && s.ManualPitchWeight > 0f && !s.OnGround)
            {
                float toward = s.ManualPitch < 0f ? sideN.y : -sideN.y;     // > 0: the nose is being moved toward the aim
                float follow = SmoothStep(10f, 25f, off) * SmoothStep(-0.3f, 0.2f, toward);
                hold = Mathf.Lerp(1f, follow, s.ManualPitchWeight);
            }
            o.RollHold = hold;
            float roll, held = 0f;                  // held: rad by which the bank limit falls short of the bank the aim needs
            if (p.Legacy110)
                roll = (p.SpeedScheduling && s.QRatio > 0f ? 1f / Mathf.Sqrt(Mathf.Max(qr, 1f)) : 1f) * (2.5f * rollErr + 0.08f * rate.z);
            else
                roll = RollCommand(s, p, rollErr, -rate.z, qr, hold, down, ref o, out held);

            // 406, elevator: the error measured in the pitch plane (~ atan2(d.y, d.z) for small angles).
            float pitchErr = offRad * sideN.y;
            if (held > 0f)
            {
                // With the wings held flatter than it needs, an aim far to the side or behind lies beside or below the nose, and nothing
                // pulled: out of a shallow descent the aircraft flew on down into the ground. Until the bank is there, bring the
                // flight path up to where the aim is. (Not with the aim near the nose: there the player holds the nose above the path
                // himself, and an approach that is corrected to the side would never come down.)
                float path = Mathf.Asin(Mathf.Clamp(s.Velocity.y / Mathf.Max(s.Velocity.magnitude, 1f), -1f, 1f));
                float lift = (aimElev - path) * Mathf.Max(0f, Mathf.Cos(phiLevel));
                pitchErr = Mathf.Lerp(pitchErr, Mathf.Max(pitchErr, lift), SmoothStep(0f, 20f * Mathf.Deg2Rad, held) * SmoothStep(20f, 60f, off));
            }
            // With a fly-by-wire the pitch channel already holds pitch rates; judging the pitch error a full LeadTime
            // ahead added ~70 % more pitch-rate feedback on top of it, and above ~285 m/s an F-16's fly-by-wire
            // (stabilator driven through an integrator limited to 2 /s) went into a 6 Hz limit cycle: the tail
            // flapping, the g swinging between 0.5 and 1.3 (in the records from ~230 m/s up, 1.3 x corner speed).
            // Fast (1.0 -> 1.4 x corner speed) pitch is judged only PitchLeadFbw ahead, and the pitch stick is
            // smoothed; slower, as before (the full lead keeps a climb-out from bobbing).
            float fastPitch = fix132 && s.FlyByWire && s.FbwActive && s.CornerSpeed > 1f
                ? SmoothStep(1.0f, 1.4f, s.Velocity.magnitude / s.CornerSpeed) : 0f;
            if (fastPitch > 0f && p.PitchLeadFbw > 0f && p.PitchLeadFbw < p.LeadTime)
                pitchErr -= rate.x * (p.LeadTime - p.PitchLeadFbw) * fastPitch;
            float pull = pitchScale * (p.PitchGain * pitchErr + p.PitchDamping * rate.x);
            // Close to the aim a banked aircraft may push its nose onto it (see LiftDemand: small errors below the
            // nose no longer ask for a roll-over, so the pitch channel has to take them while the bank comes off).
            float nearW = law140 && p.PushAngle > 0f
                ? (1f - SmoothStep(0.4f * p.PushAngle, p.PushAngle, off)) * SmoothStep(20f * Mathf.Deg2Rad, 45f * Mathf.Deg2Rad, Mathf.Abs(phiLevel)) : 0f;
            float pushLimit = pushMode ? p.MaxPush : p.MaxPush * Mathf.Max(1f - bankW, nearW);
            // An aircraft still loaded (angle of attack well beyond what 1 g needs) comes down fast when the pull is
            // merely let go; a full push on top threw an FS-20's nose 6 deg past the aim and back once a second.
            // Loaded, the push is gentle; it returns as the aircraft unloads.
            if (law140) pushLimit *= Mathf.Lerp(1f, p.LoadedPush, SmoothStep(3f, 10f, aoa * (1f - 1f / Mathf.Max(s.GForce, 1f))));
            if (pull < -pushLimit) pull = -pushLimit;

            // Angle-of-attack rate and the rate the flight path itself turns at in the pitch plane (pitch rate minus
            // angle-of-attack rate; it changes slowly - lift and speed - so it is averaged), for the limiter.
            if (hasPrevAoA && dt > 1e-5f)
            {
                float rawRate = Mathf.Clamp((aoa - prevAoA) / dt, -200f, 200f);
                float qNow = -(Quaternion.Inverse(s.Rotation) * s.AngularVelocity).x * Mathf.Rad2Deg;
                aoaRate = Mathf.Lerp(aoaRate, rawRate, 1f - Mathf.Exp(-dt / AoARateTime));
                pathRate = Mathf.Lerp(pathRate, qNow - rawRate, 1f - Mathf.Exp(-dt / PathRateTime));
            }
            else
            {
                aoaRate = 0f;
                pathRate = 0f;
            }
            prevAoA = aoa;
            hasPrevAoA = true;
            o.PitchCap = 1f;
            if (p.AoALimit > 0f && !law140)
            {
                if (pull > 0f) pull *= Mathf.Clamp01((p.AoALimit - aoa) / 3f);
                if (aoa > p.AoALimit) pull = Mathf.Min(pull, -0.1f * (aoa - p.AoALimit));
                float negLimit = -0.5f * p.AoALimit;
                if (pull < 0f) pull *= Mathf.Clamp01((aoa - negLimit) / 2f);
            }
            else if (p.AoALimit > 0f)
            {
                // Up to 1.3.4 the pull was scaled down over the last 3 deg below the limit and turned into a push above
                // it - before the clamp to full stick, so with the aim far away it was all or nothing. Thrust-vectoring
                // fighters reach their limit in every hard turn at altitude (the game's fly-by-wire only limits the
                // angle of attack below corner-speed dynamic pressure, and softly): the stick went full pull, zero,
                // full pull once or twice a second, the fly-by-wire's elevator ran from stop to stop at its rate limit
                // (canards, tail and nozzles flapping), an FS-20 swung between -22 and +36 deg of angle of attack and
                // lost 2400 m, and with roll stick on top it departed (27 deg of sideslip).
                // Now the limit is held the way the fly-by-wire itself flies: the stick is a pitch-RATE demand, so the
                // rate allowed is the rate the flight path is turning at anyway (pitch rate minus angle-of-attack
                // rate) plus AoAHoldGain per degree left below the limit. At the limit the nose turns with the path
                // and the angle of attack stays; above it the aircraft unloads, with at most a gentle push.
                pull = Mathf.Clamp(pull, -1f, 1f);
                float hi = p.AoALimit - AoAMargin, lo = -0.5f * p.AoALimit;
                float cap, floor;
                if (s.FlyByWire && s.FbwActive && s.PitchRatePerStick > 0.02f)
                {
                    float perStick = stickRate * Mathf.Rad2Deg;   // deg/s of pitch rate per unit stick
                    cap = (pathRate + p.AoAHoldGain * (hi - aoa)) / perStick;
                    floor = (pathRate + p.AoAHoldGain * (lo - aoa)) / perStick;
                }
                else
                {
                    // no rate-command fly-by-wire to go by: the old bands (3 deg below the limit, 2 deg above the
                    // negative one), judged AoALead ahead and applied to the stick as it goes out
                    cap = (p.AoALimit - aoa - AoALead * aoaRate) / 3f;
                    floor = (lo - aoa - AoALead * aoaRate) / 2f;
                }
                cap = Mathf.Max(cap, -p.MaxPush);
                floor = Mathf.Min(floor, p.MaxPush);
                if (pull > cap) pull = cap;
                if (pull < floor) pull = floor;
                o.PitchCap = Mathf.Clamp(cap, -1f, 1f);
            }
            // Blackout protection: the instructor does the pulling, so it also keeps the pilot awake. The cap on the
            // pull follows the g excess over the limit the game's blood-pressure model allows right now.
            if (s.GLimit > 0f)
            {
                gFilt = hasGFilt ? Mathf.Lerp(gFilt, s.GForce, 1f - Mathf.Exp(-dt / GFilterTime)) : s.GForce;
                hasGFilt = true;
                // 1.4.0: half the integral, twice the proportional part. Where the g follows the stick slowly (half a
                // second on a KR-67 flown through another mod's flight-control system) the old cap ran ahead of the g:
                // full stick, half stick, full stick every 2.2 s, 9.4 g and 6.8 g in turn.
                float gI = law140 ? p.GGovernorI : GGovernorRate, gP = law140 ? p.GGovernorP : GGovernorP;
                pullMax = Mathf.Clamp(pullMax - dt * gI * (s.GForce - s.GLimit) / s.GLimit, 0.05f, 1f);
                pullCap = Mathf.Clamp(pullMax - gP * (gFilt - s.GLimit) / s.GLimit, 0.05f, 1f);
                if (pull > pullCap) pull = pullCap;
            }
            else
            {
                pullMax = 1f;
                pullCap = 1f;
                hasGFilt = false;
            }
            o.PullLimit = pullCap;

            // 407, rudder: lateral error, mostly for fine aiming; on the ground it steers the nose wheel.
            float yaw;
            if (s.OnGround && p.Legacy110)
            {
                yaw = 4f * (offRad * sideN.x) - 0.2f * rate.y;
            }
            else if (s.OnGround)
            {
                // The raw aim, without the feed-forward: mouse drags arrive in uneven steps per frame, and
                // extrapolating them made the steering twitch.
                yaw = GroundSteer(s, p, rawAim, rate.y, dt);
            }
            else
            {
                // The fly-by-wire takes the rudder as a yaw-RATE demand: a 100 deg error once asked a PB-22 for
                // 1 rad/s of yaw in a 7 g turn. The rudder only points the nose for the last few degrees.
                float yawErr = offRad * sideN.x;
                float yawErrMax = p.RudderMaxError * Mathf.Deg2Rad;
                if (yawErrMax > 0f && !p.Legacy110) yawErr = Mathf.Clamp(yawErr, -yawErrMax, yawErrMax);
                yaw = p.YawGain * yawErr * Mathf.Lerp(1f, p.RudderLargeAngleFactor, bankW) - p.YawDamping * rate.y;
                // In a roll about the nose the angle of attack turns into sideslip. With that counted (LiftDemand) the roll would wait for
                // it to go; so the rudder takes the nose round the flight path instead, as well as it can. Not with the aim close by,
                // where it points the nose and nothing else, and not for a slow change of bank, which needs no help.
                if (law155 && s.FlyByWire && s.FbwActive)
                    yaw += Mathf.Clamp(p.RollAroundPath * -rate.z * Mathf.Tan(Mathf.Clamp(aoa, 0f, 40f) * Mathf.Deg2Rad), -0.5f, 0.5f) * SmoothStep(FollowFrom, FollowFull, Mathf.Abs(rate.z) * Mathf.Rad2Deg) * SmoothStep(3f, 8f, aoa) * bankW * flying;
                groundYaw = 0f;
            }

            float pitchCmd = Mathf.Clamp(-pull, -1f, 1f);
            if (fastPitch > 0f && p.PitchSmoothing > 0f && !s.OnGround)
            {
                pitchOut = hasPitchOut ? Mathf.Lerp(pitchOut, pitchCmd, 1f - Mathf.Exp(-dt / (p.PitchSmoothing * fastPitch))) : pitchCmd;
                hasPitchOut = true;
                pitchCmd = pitchOut;
                if (s.GLimit > 0f && -pitchCmd > pullCap) pitchCmd = -pullCap; // the blackout cap acts after the smoothing
            }
            else hasPitchOut = false;
            // The fly-by-wire drives the elevator through an integrator limited to 2 /s and clamps its rate error at
            // 0.25 rad/s: a pitch-rate demand that jumps by more than that saturates it, and the pitch rate overshoots
            // by its own size (FS-20: asked +-18 deg/s, got +-40 to +-80). The demand moves no faster than
            // PitchRateSlew, which the loop can follow.
            if (law140 && p.PitchRateSlew > 0f && !s.OnGround)
            {
                float perStick = s.PitchRatePerStick > 0.02f ? stickRate : 0.35f;
                float step = Mathf.Clamp(p.PitchRateSlew / perStick, 3f, 12f) * dt;
                if (hasPitchSlew) pitchCmd = Mathf.Clamp(pitchCmd, pitchSlew - step, pitchSlew + step);
                pitchSlew = pitchCmd;
                hasPitchSlew = true;
            }
            else hasPitchSlew = false;
            if (law140 && p.PitchBrake > 0f && !s.OnGround && s.FlyByWire && s.FbwActive && s.PitchRatePerStick > 0.02f)
            {
                pitchCmd = Mathf.Clamp(pitchCmd + PitchBrakeRate(s, p, dt) / stickRate, -1f, 1f);
                if (s.GLimit > 0f && -pitchCmd > pullCap) pitchCmd = -pullCap;
            }
            else hasPrevPitchRate = false;
            o.Pitch = pitchCmd * gentle;
            o.Roll = Mathf.Clamp(roll, -1f, 1f);
            o.Yaw = Mathf.Clamp(yaw, -1f, 1f);
            return o;
        }

        /// <summary>
        /// How much further the nose will have been turned up (rad/s) before its pitch acceleration can be taken back. The
        /// fly-by-wire asks for the pitch rate the stick wants, but the elevator has to travel for it, at 2 /s and no faster,
        /// and with its rate error clamped the fly-by-wire has no damping left: a nose that is turning hard goes far past the
        /// rate asked, and back, and so on. An FS-20 at 7000 m and 620 to 750 km/h swung up and down at 30 to 80 deg/s like
        /// that for 18 s, in the end with the aim standing still (flight_20261223_174852.csv).
        /// Taking back an acceleration takes the longer the larger it is: |q'| / (elevator rate x effectiveness), and half of
        /// that is how far ahead the rate counts. So this grows with the square of the acceleration and is next to nothing in
        /// ordinary flight. A fixed lead long enough to end the swinging (0.06 s) let the recoil of a gun through to the stick,
        /// and made the tail flap in the model of an F-16 with a somewhat more effective tail.
        /// Below the corner speed the elevator turns the nose less, by the dynamic pressure: the look ahead gets longer. Well
        /// above it the swinging dies out by itself, and it is the loop of fly-by-wire and tail that has little to spare (the
        /// F-16 and KR-67 turn the nose twice as hard at 6 Hz as slow movements suggest): there the look ahead fades quickly.
        /// </summary>
        private float PitchBrakeRate(AircraftState s, InstructorParams p, float dt)
        {
            float q = -(Quaternion.Inverse(s.Rotation) * s.AngularVelocity).x;
            if (hasPrevPitchRate && dt > 1e-5f) pitchAccel = Mathf.Lerp(pitchAccel, (q - prevPitchRate) / dt, 1f - Mathf.Exp(-dt / PitchAccelTime));
            else pitchAccel = 0f;
            prevPitchRate = q;
            hasPrevPitchRate = true;
            float power = Mathf.Clamp(s.FbwQ > 0f ? s.FbwQ : 1f, 0.3f, 1f), above = s.FbwQ / PitchBrakeFade;
            if (above > 1f) power = above * above * above;
            return Mathf.Min(p.PitchBrake * Mathf.Abs(pitchAccel) / power, PitchBrakeMax) * pitchAccel;
        }

        /// <summary>
        /// Where the lift should point, as a roll from the current (predicted) attitude. The turn the error asks for
        /// (TurnGain x error) plus the aim's own motion (feed-forward) is turned into an acceleration at the current
        /// speed, capped at MaxTurnG; gravity is added; the aircraft banks so its lift points along the sum. Small
        /// sideways errors therefore give small, coordinated banks, tracking a moving aim gives the bank its turn
        /// rate needs, large errors give bank-to-turn, and no error gives wings level - continuously, with no
        /// thresholds for the goal to flip across (flight records showed the old threshold blend rocking the wings
        /// when the aim sat a few degrees to the side).
        /// </summary>
        private void LiftDemand(AircraftState s, InstructorParams p, Quaternion inv, Vector3 up, Vector2 sideN, float offRad, float phiLevel, float aoaDeg, bool law140,
                                out Vector2 lift, out float errorLiftY, out Vector2 aB, out float levelMag)
        {
            Vector3 wa = inv * ffRate;
            Vector2 eB = sideN * offRad;                          // target offset, rad, body frame (x right, y up)
            Vector2 vB = new Vector2(wa.y, -wa.x);                // aim motion, rad/s, body frame
            float vMax = AimRateFFMax * Mathf.Deg2Rad;            // flicks are not tracking: cap what the feed-forward sees
            if (vB.sqrMagnitude > vMax * vMax) vB = vB * (vMax / vB.magnitude);
            float speed = Mathf.Max(s.Velocity.magnitude, 30f);
            // The acceleration a path correction needs grows with speed, and so did the bank: an F-16 diving at
            // 290 m/s was asked for ~18 deg of bank per degree of sideways error and for 1.5 g sideways by a mouse
            // drifting 3 deg/s, and rocked +-25 deg with the aim on the nose. Above TurnSpeedCap x corner speed
            // the conversion stops growing (path corrections get proportionally slower; big errors still reach
            // MaxTurnG), and the sideways part fades in over the first FineAimAngle degrees of error, where the
            // rudder and the pitch channel point the nose.
            bool fixes = !p.Legacy131;
            float speedK = speed;
            if (fixes && p.TurnSpeedCap > 0f && s.CornerSpeed > 1f) speedK = Mathf.Min(speed, p.TurnSpeedCap * s.CornerSpeed);
            float fine = fixes && p.FineAimAngle > 0f ? Mathf.Clamp01(offRad * Mathf.Rad2Deg / p.FineAimAngle) : 1f;
            float aMax = Mathf.Max(1f, p.MaxTurnG) * 9.81f;
            Vector2 aE = eB * (p.TurnGain * speedK);              // from the error
            if (aE.sqrMagnitude > aMax * aMax) aE = aE * (aMax / aE.magnitude);
            // An aim a little below the nose asked for more downward acceleration than gravity gives from ~4 deg on
            // (TurnGain x speed x error > 1 g), and the only way to get that is lift pointing down: the roll goal
            // went to inverted for a 5 deg error. Finishing a hard turn with the nose a few degrees high, a KR-67's
            // goal jumped by 100-220 deg within a tenth of a second and the aircraft (280 deg/s of roll per unit
            // stick) rocked through 100 deg; an FS-20 dithered +-20 deg/s for 5 s. For an aircraft the right way up
            // (banked less than ~90 deg) within 0.4 x PushAngle of the aim:
            //   - the downward part asks for no more than gravity gives: the lift may go down to the horizontal,
            //     not below it;
            //   - and it counts only as far as the aircraft is turning anyway (a sideways demand of 0.5 g and up,
            //     full at 2 g: a steeper bank is how a high nose comes down in a turn). With the turn done the roll
            //     goal is wings level and the pitch channel pushes the nose down.
            // Both fade out up to PushAngle, beyond which rolling over is the way down. An aircraft already past the
            // vertical - in a pull-down or a slicing turn - keeps the full demand and finishes what it is doing.
            levelMag = new Vector2(up.x, up.y).magnitude; // ~ cos(pitch)
            float near = law140 && p.PushAngle > 0f ? 1f - SmoothStep(0.4f * p.PushAngle, p.PushAngle, offRad * Mathf.Rad2Deg) : 0f;
            // From the aim's motion: only its sideways part (in the level frame) sets the bank; vertical aim motion
            // is the pitch channel's business, and letting it shrink the lift's vertical part gave steep banks.
            Vector2 aF = RotateRoll(vB * (p.AimRateFeedForward * speedK), -phiLevel);
            aF.y = 0f;
            float fMax = (fixes ? p.AimFeedForwardMaxG : AimFFMaxG) * 9.81f;
            aF.x = Mathf.Clamp(aF.x, -fMax, fMax);
            if (fixes && p.FineAimFeedForward) aF.x *= fine;
            if (fine < 1f || near > 0f)
            {
                Vector2 aEl = RotateRoll(aE, -phiLevel);
                aEl.x *= fine;
                // (an aircraft already past the vertical is in a pull-down or a slice: it finishes that, see below)
                float upright = near * (1f - SmoothStep(80f * Mathf.Deg2Rad, 110f * Mathf.Deg2Rad, Mathf.Abs(phiLevel)));
                // Slice: banked well toward the aim's side with the nose still high, rolling a little further and
                // pulling is the quick way down (a 20 deg turn onto a target 10 deg below otherwise ended with the
                // nose hanging 6 deg high for seconds). Latched, so it is flown to its end: until the nose is down,
                // the bank is off, or the aim has crossed to the other side.
                if (law140 && p.SliceTurns)
                {
                    float lat = aEl.x + aF.x, gl0 = 9.81f * levelMag;
                    // Under way, only the side the aim is on counts. Flicked back toward the nose out of a hard turn, the
                    // aim still counts as moving the other way for more than a second: that ended the slice half-way, the
                    // wings went for level, and it began again (FS-12, FS-20: over and back for 2-4 s).
                    bool latched = sliceMode && !p.Before153;
                    float toward = -phiLevel * Mathf.Sign(latched ? aEl.x : lat);
                    if (sliceMode) sliceMode = gl0 + aEl.y < 0.2f * gl0 && toward > 15f * Mathf.Deg2Rad;
                    else sliceMode = near > 0f && gl0 + aEl.y < 0f && toward > 45f * Mathf.Deg2Rad && Mathf.Abs(lat) > 0.6f * 9.81f;
                    if (sliceMode) upright = 0f;
                    if (sliceMode && !p.Before153 && aF.x * aEl.x < 0f) aF.x = 0f;
                }
                else sliceMode = false;
                if (upright > 0f && aEl.y < 0f)
                {
                    float turning = SmoothStep(0.5f * 9.81f, 2f * 9.81f, Mathf.Abs(aEl.x + aF.x));
                    aEl.y = Mathf.Lerp(aEl.y, Mathf.Max(aEl.y, -9.81f * levelMag) * turning, upright);
                }
                aE = RotateRoll(aEl, phiLevel);
            }
            aF = RotateRoll(aF, phiLevel);
            aB = aE + aF;                                         // wanted acceleration, m/s^2
            Vector2 aOwn = aE;                                    // what may ask for lift below the horizon: the error ...
            if (law140)
            {
                // The flight path lags the nose by the angle of attack. With the nose on the aim after a hard pull the
                // path still has 10-20 deg to go, and it only gets there if the lift stays where it is: an FS-20
                // pulling through a split-S with 16 deg of angle of attack was rolled upright the moment its nose came
                // within 5 deg of the aim, the nose swung back up to the flight path (the angle of attack turns into
                // sideslip in the roll), the goal went back to inverted - and the aircraft rocked upside down for 7 s.
                // The angle of attack beyond what 1 g needs counts as error still to be flown out, along the lift the
                // aircraft is pulling now: unload first, then roll.
                float n = Mathf.Max(s.GForce, 1f);
                float lag = Mathf.Clamp(aoaDeg * (1f - 1f / n), 0f, PathLagMaxAoA);
                Vector3 upNow = inv * (s.Rotation * Vector3.up);  // where the lift points now, seen from the predicted attitude
                Vector2 liftDir = new Vector2(upNow.x, upNow.y);
                float lm = liftDir.magnitude;
                if (lm > 1e-3f)
                {
                    Vector2 aLag = liftDir * (p.TurnGain * speedK * lag * Mathf.Deg2Rad / lm);
                    aB += aLag;
                    aOwn += aLag;                                 // ... and the lift already being pulled
                }
                // To the side it lags by the sideslip. With a steep bank that takes the nose up and down, and the aim seemed to lie
                // higher or lower: a KR-67 turning as hard as it could at 500 to 700 km/h rolled after it, late, with a quarter of its
                // ailerons left at 26 deg of angle of attack, and at such an angle rolling makes sideslip. It went from 50 to 110 deg
                // of bank and back every 4 to 5 s, the nose up and down by 50 deg, for as long as the turn lasted. Counted once, the
                // swinging of the nose means nothing to the bank any more, and dies out slowly. Counted more than once, the roll works
                // against the sideslip: the rudders of a KR-67 are too weak for that.
                Vector3 rightNow = inv * (s.Rotation * Vector3.right);
                Vector2 sideDir = new Vector2(rightNow.x, rightNow.y);
                float sm = sideDir.magnitude;
                if (slipAhead != 0f && sm > 1e-3f)
                {
                    Vector2 aSlip = sideDir * (-p.TurnGain * speedK * p.SlipGain * slipAhead * SmoothStep(SlipFrom, SlipFull, lag) / sm);
                    aB += aSlip;
                    aOwn += aSlip;
                }
            }
            if (aB.sqrMagnitude > aMax * aMax) aB = aB * (aMax / aB.magnitude);

            // In the level frame (y = world up seen around the nose) gravity can be added.
            Vector2 aL = RotateRoll(aB, -phiLevel);
            float gl = 9.81f * levelMag;
            lift = new Vector2(aL.x, gl + aL.y);
            errorLiftY = gl + RotateRoll(aOwn, -phiLevel).y;
        }

        private float LiftVectorRollGoal(AircraftState s, InstructorParams p, Vector2 liftWanted, float errorLiftY, Vector2 aB, float levelMag, float phiLevel, float aimElev, bool law140)
        {
            float gl = 9.81f * levelMag;
            Vector2 lift = liftWanted;
            bool fixes = !p.Legacy131;
            // Only the error itself may ask for an inverted roll-and-pull, and not while pushing. Faded in over
            // +-0.1 g of the error's own vertical demand: switched on and off at 0, it flicked the roll goal by
            // ~7 deg back and forth in a steady steep turn.
            bool smoothFloor = fixes && !p.Legacy132 && !p.Legacy110;
            float floorW = pushMode ? 1f : smoothFloor ? SmoothStep(-0.1f * gl, 0.1f * gl, errorLiftY) : (errorLiftY > 0f ? 1f : 0f);
            if (floorW > 0f) lift.y = Mathf.Lerp(lift.y, Mathf.Max(lift.y, 0.3f * gl), floorW);
            // A slow-rolling aircraft (a PB-22 rolls ~35 deg/s at full stick) needs seconds to come back from
            // past 90 deg; flight records showed it rolling to 123 deg to bring the nose down to an aim on the
            // horizon, then sinking 500 m while it rolled back. For an aim near the horizon such aircraft keep the
            // lift at or above horizontal and let gravity lower the nose; for an aim well below they may still roll
            // over and pull.
            if (p.SlowRollBankLimit && !pushMode && lift.y < 0f)
            {
                float rMax = s.RollRatePerStick > 0.1f ? s.RollRatePerStick : 3f;
                if (s.RollRateEff > 0.05f) rMax = Mathf.Min(rMax, s.RollRateEff);
                float slow = 1f - SmoothStep(0.6f, 1.5f, rMax);
                float nearHorizon = SmoothStep(-35f, -10f, aimElev * Mathf.Rad2Deg);
                lift.y *= 1f - slow * nearHorizon;
            }
            float phiGoal = lift.sqrMagnitude > 1e-6f ? Mathf.Atan2(lift.x, lift.y) : 0f;
            if (fixes)
            {
                // Lift wanted nearly straight down: which way to roll over is a coin toss that flipped with every
                // tenth of a degree of sideways error. Keep the side already chosen until the sideways part is clear.
                if (lift.y < 0f)
                {
                    // An aircraft already rolled well over comes back the way it went: where the side is a toss-up,
                    // and where little lift is wanted at all (the goal is then on its way back to wings level, and
                    // must not swap sides on the way).
                    bool over = law140 && Mathf.Abs(phiLevel) > 60f * Mathf.Deg2Rad;
                    if (Mathf.Abs(lift.x) < 0.15f * -lift.y || (over && lift.magnitude < 0.75f * 9.81f))
                    {
                        if (over) goalSide = -Mathf.Sign(phiLevel);
                        phiGoal = goalSide * Mathf.Abs(phiGoal);
                    }
                    else goalSide = Mathf.Sign(phiGoal);
                }
                else if (Mathf.Abs(lift.x) > 0.05f * 9.81f) goalSide = Mathf.Sign(lift.x);
                // Little lift wanted (diving at an aim just below the path, which has to curve down at about the
                // 1 g gravity gives anyway): its direction means nothing then, and following it rolled an F-16 from
                // wings level to inverted and back several times a second. Below ~0.75 g the goal eases to wings
                // level; the pitch channel and the rudder do the rest.
                phiGoal *= SmoothStep(0.25f * 9.81f, 0.75f * 9.81f, lift.magnitude);
            }
            float rollLevel = WrapPi(phiLevel + phiGoal);

            // Near the vertical the horizon is no reference: put the lift on the wanted acceleration directly.
            float rollBody = !pushMode && aB.sqrMagnitude > 1e-4f ? Mathf.Atan2(aB.x, aB.y) : 0f;
            float wv = SmoothStep(0.1f, 0.3f, levelMag);
            return WrapPi(rollBody + WrapPi(rollLevel - rollBody) * wv);
        }

        /// <summary>The 1.1.0 roll goal (threshold blend between wings level and lift on the target), for the tests.</summary>
        private float LegacyRollGoal(Vector2 sideN, Vector2 levelN, float phiLevel, float bankW, InstructorParams p)
        {
            Vector2 liftGoal;
            if (pushMode) liftGoal = -sideN;
            else
            {
                liftGoal = sideN + levelN * p.GravityCompensation;
                liftGoal = liftGoal.sqrMagnitude > 1e-6f ? liftGoal.normalized : sideN;
            }
            float phiLift = Mathf.Atan2(liftGoal.x, liftGoal.y);
            float diff = WrapPi(phiLift - phiLevel);
            if (Mathf.Abs(diff) > 170f * Mathf.Deg2Rad) diff = blendSign * Mathf.Abs(diff);
            else if (Mathf.Abs(diff) > 1e-3f) blendSign = Mathf.Sign(diff);
            return WrapPi(phiLevel + diff * bankW);
        }

        /// <summary>Rotates a body x-y vector by a roll angle (rad, + = right), as roll angles are measured here.</summary>
        private static Vector2 RotateRoll(Vector2 v, float angle)
        {
            float c = Mathf.Cos(angle), sn = Mathf.Sin(angle);
            return new Vector2(v.x * c + v.y * sn, -v.x * sn + v.y * c);
        }

        /// <summary>
        /// Roll, flown as a roll-rate request. Flight records of the F-4E showed the game's roll response to be
        /// close to a pure integrator (roll acceleration ~ authority x aileron, authority ~ dynamic pressure, about
        /// 0.1 s delay) wrapped in a weak fly-by-wire rate loop. A fixed angle gain was far too fast at low speed
        /// (wing rock after take-off). So: the asked roll rate scales with dynamic pressure, the roll-out starts
        /// early enough for the aircraft to stop in time, and the stick is the asked rate divided by the roll rate
        /// the aircraft really gives per unit stick. That is the fly-by-wire's nominal value for aircraft that
        /// follow it (F-4E), but heavily damped ones with a weak fly-by-wire loop fall far short of it (PB-22:
        /// ~0.5 rad/s per unit stick against a nominal 3), so the learned steady roll rate per stick is used when
        /// it is lower - otherwise such aircraft got a fifth of the stick they needed and rolled out at 10 deg/s.
        /// </summary>
        /// <param name="held">rad by which the bank limit falls short of the bank asked for</param>
        private static float RollCommand(AircraftState s, InstructorParams p, float rollErrPredicted, float rollRate, float qr, float hold, Descent down, ref InstructorOutput o, out float held)
        {
            // Back from the predicted to the current attitude: rolling right turns the predicted frame right by p*T.
            // (hold < 1: the bank is being kept - less of the error counts, down to none.)
            float e = (rollErrPredicted + rollRate * Mathf.Max(0f, p.LeadTime)) * hold;

            float authorityRef = s.RollAuthority > 0f ? s.RollAuthority : p.RollAuthority;
            bool fix132 = !p.Legacy131 && !p.Legacy132;
            float authority = Mathf.Max(0.2f, authorityRef * Mathf.Clamp(qr, 0.15f, fix132 ? 8f : 2.5f)); // rad/s^2 at full aileron
            float k = p.RollGain;
            if (p.SpeedScheduling) k *= Mathf.Clamp(qr, 0.3f, 1.5f) * Mathf.Clamp(authorityRef / 5f, 0.5f, 1f);
            float perStick = s.RollRatePerStick > 0.1f ? s.RollRatePerStick : 3f;
            if (s.RollRateEff > 0.05f) perStick = Mathf.Min(perStick, s.RollRateEff);

            float side = 0f, steady = 0f;           // on which side the bank is limited (+ = right), and how firmly a roll that way is kept to the rate asked for
            held = 0f;
            // Near the ground the bank is limited so the lower wing tip keeps WingtipClearance (take-off, low flying, landing).
            if (p.WingtipClearance > 0f && s.HalfSpan > 0.5f && !(s.OnGround && p.LateBankLimit))
            {
                float bank = BankAngle(s.Rotation), sink = 0f;
                if (!p.LateBankLimit)
                {
                    // On the way down it is the height at which the wings can be level that counts: a C-75 takes 5 s to come back from a
                    // steep bank, and with a limit for the height it had it put a wing into the sea. Its fly-by-wire asks for 290 deg/s,
                    // but no wing rolls faster than its tips can move, a share of the airspeed. Until the roll response has been
                    // learned the aircraft is taken for a slow one.
                    bool known = s.RollAuthority > 0f;
                    float wings = (known ? 0.15f : 0.1f) * Mathf.Max(s.Velocity.magnitude, 30f) / s.HalfSpan, quick = Mathf.Min(perStick, wings);
                    steady = LimitHold / quick * (1f - SmoothStep(3f, 8f, wings));
                    sink = down.Sunk + Mathf.Max(0f, down.Rate) * (p.RollLagTime + (known ? 1f : 2f) / Mathf.Max(k, LimitGain) + Mathf.Abs(bank) / quick);
                    // (it goes no lower than onto its wheels: the metre is for a bank that is beyond the limit even so)
                    sink = Mathf.Min(sink, Mathf.Max(0f, s.RadarAltitude) + 1f);
                }
                float maxBank = BankLimit(s, p.WingtipClearance + sink);
                if (!p.LateBankLimit) maxBank = Mathf.Min(maxBank, HoldingBank(s, p.WingtipClearance + sink, down, k));
                if (maxBank < Mathf.PI && Mathf.Abs(bank) < 120f * Mathf.Deg2Rad)
                {
                    // The short way to a bank on the other side can be the one through inverted, which is barred here: go there the other
                    // way round. (Sent to the limit on the side it was on, an aircraft hung there for up to 4 s, and did not pull.)
                    float goal = bank + e;
                    if (!p.LateBankLimit && Mathf.Abs(goal) > Mathf.PI) goal -= 2f * Mathf.PI * Mathf.Sign(goal);
                    float target = Mathf.Clamp(goal, -maxBank, maxBank);
                    o.BankLimit = maxBank * Mathf.Rad2Deg;
                    if (!p.LateBankLimit)
                    {
                        held = Mathf.Max(0f, Mathf.Abs(goal) - maxBank);
                        if (held > 0f) side = Mathf.Sign(goal);
                        float over = Mathf.Abs(bank) - maxBank;
                        if (over > 0f)
                        {
                            // Too steep already: back to the limit first, the steeper, the quicker, and to the other side only after that.
                            // (The gain goes up and not the error, or the aircraft would stop rolling too late.)
                            side = Mathf.Sign(bank);
                            if (target * bank < 0f) target = 0f;
                            k = Mathf.Max(k, LimitGain) * (1f + over / (15f * Mathf.Deg2Rad));
                        }
                    }
                    e = target - bank;
                }
            }

            // Effective error: what is left once the actuation lag and the stopping distance are taken off.
            float stop = rollRate * Mathf.Abs(rollRate) / (2f * authority * Mathf.Clamp(p.RollStopMargin, 0.2f, 1f));
            float eEff = e - rollRate * p.RollLagTime - stop;
            float rateCmd = Mathf.Clamp(k * eEff, -perStick, perStick);
            o.RollGainScale = k;
            o.RollRateCmd = rateCmd * Mathf.Rad2Deg;

            if (s.FlyByWire && s.FbwActive && s.RollRatePerStick > 0.1f)
            {
                // Fast: the fly-by-wire's rate loop fades out with dynamic pressure (remap ~ 1 / q), leaving a
                // nearly direct aileron on an undamped airframe. There the aircraft settles at several times the
                // nominal rate per unit stick, so "asked rate / nominal rate" made a roll loop with far too much
                // gain - an F-16 at 384 m/s rolled +-150 deg/s back and forth twice a second. With the learned roll
                // response the stick is worked out to reach the asked rate in RollRateTau instead:
                //   d(p)/dt = Aq (c1 stick - c2 p) - Bq p,  c1 = (1 - remap) + remap tight R,  c2 = remap tight
                float stick = rateCmd / perStick;            // what the aircraft settles at per unit stick
                if (fix132 && s.FbwRemap > 0f)
                {
                    float c1 = (1f - s.FbwRemap) + s.FbwRemap * s.FbwRollTightness * s.RollRatePerStick;
                    float c2 = s.FbwRemap * s.FbwRollTightness;
                    if (s.RollAuthority > 0f && s.RollRateEff > 0f && p.RollRateTau > 0f)
                    {
                        // blended in as the fly-by-wire lets the rate run away: settled rate 1.5 -> 3 x the nominal
                        float w = SmoothStep(1.5f, 3f, s.RollRateEff / s.RollRatePerStick);
                        float aq = s.RollAuthority * Mathf.Max(qr, 0.05f);
                        if (w > 0f && aq * c1 > 1e-3f)
                            stick = Mathf.Lerp(stick, ((rateCmd - rollRate) / p.RollRateTau + (aq * c2 + s.RollDamping) * rollRate) / (aq * c1), w);
                    }
                    if (!p.Before153 && s.AileronPower > 0f && s.AileronSpeed > 0f)
                        stick = LateAilerons(s, p, e, k, rollRate, qr, c1, c2, stick, ref o);
                }
                // Where the bank is limited the nose is brought to the aim with the rudder, and the sideslip rolls the aircraft on into the
                // turn: at 7 deg/s with the stick in the middle a C-75 went 6 deg beyond the limit, 4 m at the wing tip. And what the
                // fly-by-wire calls full stick is no guide to how much it takes against that: five times more roll than a C-75 can do.
                // (Less and less of it, the faster the wings can roll: at 330 m/s it threw an FS-20 back by 40 deg, and its nose off the
                // target of a gun run. But let go too early an FS-12 rocked in a turn held low, at 130 m/s from 73 to 84 deg and back.)
                if (side != 0f) stick -= side * steady * Mathf.Max(0f, side * (rollRate - o.RollRateCmd * Mathf.Deg2Rad));
                return stick;
            }
            // direct aileron: hold the asked rate against the aircraft's own roll damping, close the rate loop here
            return (s.RollDamping * rateCmd + (rateCmd - rollRate) / 0.3f) / authority;
        }

        /// <summary>
        /// The stick for a roll where the ailerons are late: they take 0.7 s from stop to stop on an FS-20 or an F-16M, 1.3 s on a
        /// KR-67. Against their commands alone (RollLearner) an aircraft that uses them hard seems to have a third to a fifth of its
        /// roll power and at most a quarter of its damping, so the stick came out far too large, and the ailerons ran after it: beyond
        /// about 270 m/s an F-16M, but also an FS-12, FS-20 or KR-67 with little on board, rolled 100 to 200 deg/s to and fro for
        /// seconds after a hard turn. With what AileronLearner finds the same equation gives a stick that the ailerons can follow.
        /// It is a gentle one, so what else rolls the aircraft has to be in it: the trim the fly-by-wire has built up on the straight
        /// and holds in the turn (0.15 on an F-16M: its bank stayed 30 deg short, and the nose climbed), or a load on one side.
        /// </summary>
        /// <param name="error">rad, of the bank</param>
        /// <param name="gain">1/s</param>
        /// <param name="stick">what it would be otherwise</param>
        private static float LateAilerons(AircraftState s, InstructorParams p, float error, float gain, float rollRate, float qr, float c1, float c2, float stick, ref InstructorOutput o)
        {
            float aq = s.AileronPower * Mathf.Max(qr, 0.05f), settle = aq * c2 + s.AileronDamping;      // rad/s^2, 1/s
            if (aq * c1 < 1e-3f) return stick;
            float full = Mathf.Min(s.RollRatePerStick, aq * c1 / Mathf.Max(settle, 1e-3f));             // rad/s at full stick
            // On the way to a stop they are late by half of the time that takes, on average. Is the aircraft slower than that, nothing changes.
            float late = SmoothStep(0.5f, 1f, 0.5f / s.AileronSpeed * aq * c1 / full);
            if (late <= 0f) return stick;
            // What is left of the error once the roll has been stopped, with the power it really has.
            error -= rollRate * p.RollLagTime + rollRate * Mathf.Abs(rollRate) / (2f * aq * Mathf.Clamp(p.RollStopMargin, 0.2f, 1f));
            float rate = Mathf.Clamp(gain * error, -3f * full, 3f * full);
            // The damping has to be made up for, or the rate stays behind. Beyond the asked rate only as much of it as cannot
            // keep the roll going: with too much damping learned the aircraft would roll on and on.
            float tau = Mathf.Max(0.2f, LateRollTau * p.RollRateTau / 0.5f);      // the player's choice, but the ailerons have to keep up
            float sure = Mathf.Min(settle, 1f / tau), within = Mathf.Clamp(rollRate, Mathf.Min(0f, rate), Mathf.Max(0f, rate));
            float better = ((rate - rollRate) / tau + sure * rollRate + (settle - sure) * within - s.RollPush) / (aq * c1) - s.RollTrim / c1;
            o.RollRateCmd = Mathf.Lerp(o.RollRateCmd, rate * Mathf.Rad2Deg, late);
            return Mathf.Lerp(stick, better, late);
        }

        /// <summary>
        /// Whether the fly-by-wire still asks for the pitch rates it has without the flight assist. It changes over within seconds,
        /// both ways, and only while it runs: not on the ground. In a new aircraft it starts as if the assist had been off.
        /// </summary>
        /// <param name="was">what this returned a step ago; true in a new aircraft</param>
        /// <param name="limited">how much of the change to the rates with the assist will be done after this step, 0..1</param>
        /// <param name="lastLimited">... and a step ago</param>
        /// <param name="ran">the filter ran in the last step</param>
        public static bool StillUnassisted(bool assist, bool was, float limited, float lastLimited, bool ran)
        {
            // (where another mod flies the aircraft, that filter never runs and nothing changes over)
            return !assist || was && limited < 0.99f && (limited > lastLimited || !ran);
        }

        /// <summary>
        /// Nose-wheel steering. Asks for a gentle yaw rate toward the aim from the CURRENT heading error, without
        /// the prediction and damping terms: on the ground they made the game's own yaw-rate loop saw back and forth.
        /// </summary>
        private float GroundSteer(AircraftState s, InstructorParams p, Vector3 aim, float yawRate, float dt)
        {
            Vector3 dc = Quaternion.Inverse(s.Rotation) * aim;
            float headingErr = Mathf.Atan2(dc.x, Mathf.Max(dc.z, 1e-3f));
            float rateCmd = Mathf.Clamp(p.GroundYawGain * headingErr, -p.GroundYawRateMax, p.GroundYawRateMax);
            float cmd = s.FbwActive ? rateCmd : Mathf.Clamp(p.GroundSteerGain * (rateCmd - yawRate), -1f, 1f);
            float k = p.GroundYawSmoothing > 0f ? 1f - Mathf.Exp(-dt / p.GroundYawSmoothing) : 1f;
            groundYaw = Mathf.Lerp(groundYaw, cmd, k);
            return groundYaw;
        }

        /// <summary>The way down to the ground, for the bank limit.</summary>
        private struct Descent
        {
            public float Rate;      // m/s at which the aircraft loses height above the ground (below 0: it gains some)
            public float Growth;    // m/s^2 at which that rate goes up
            public float Sunk;      // m it has lost since the game measured the radar altitude, which it does ten times a second only
            public float Lift;      // g the wings can be counted on to carry (1 in level flight), at most 2
            public float Pull;      // g they do carry, or will
            public float Held;      // g they have carried over the last seconds
            public float Wanted;    // m/s at which the player's own aim goes down, as far as the ground guard lets it
            public float Off;       // deg from the nose to that aim
        }

        /// <summary>
        /// How the aircraft loses height above the ground by going down. Down a mountainside that falls away as steeply it
        /// loses none, though it sinks at 80 m/s, and may bank as in level flight. (Ground that comes up is left out: over hilly
        /// country it would take the bank out of every turn.)
        /// </summary>
        private Descent Sinking(AircraftState s, Vector3 aim, float dt)
        {
            if (!hasGround)
            {
                hasGround = true;
                groundAlt = s.RadarAltitude;
                climbed = groundAge = groundRise = groundLong = lastRise = riseBefore = climbGrowth = 0f;
                lastVelocity = s.Velocity;
                liftCarried = 1f;
                liftHoped = 2f;
                liftHeld = 1f;
            }
            Vector3 change = (s.Velocity - lastVelocity) / Mathf.Max(dt, 1e-3f), up = s.Rotation * Vector3.up;
            lastVelocity = s.Velocity;
            climbGrowth = Mathf.Lerp(climbGrowth, change.y, 1f - Mathf.Exp(-dt / 0.2f));
            // (the game's own g leaves gravity out: it is 0 in level flight)
            liftCarried = Mathf.Lerp(liftCarried, Vector3.Dot(change, up) / 9.81f + up.y, 1f - Mathf.Exp(-dt / 0.3f));
            // At the start of a turn 2 g are taken for granted, the wings will carry them in a moment. In the turn, what they do carry
            // counts: a slow aircraft has no 2 g to give, and one with the aim a few degrees aside does not ask for them. With a limit
            // that counted on 2 g all the same they sank, levelled their wings in a hurry, came up and banked again, round after round.
            // (More than 2 g are not counted on: the turns were no quicker for it, but two to four times lower.)
            bool turning = Mathf.Abs(BankAngle(s.Rotation)) > 0.35f;
            liftHoped = Mathf.Lerp(liftHoped, turning ? Mathf.Min(liftCarried, 2f) : 2f, 1f - Mathf.Exp(-dt / (turning ? 1f : 0.5f)));
            liftHeld = Mathf.Lerp(liftHeld, Mathf.Max(1f, liftCarried), 1f - Mathf.Exp(-dt / 1.5f));
            climbed += s.Velocity.y * dt;
            groundAge += dt;
            if (s.RadarAltitude != groundAlt || groundAge > 0.3f)
            {
                float rise = (climbed - (s.RadarAltitude - groundAlt)) / Mathf.Max(groundAge, 1e-3f);
                // the middle one of the last three: a step - a building, a cliff, a ship - is no slope
                float slope = Mathf.Max(Mathf.Min(rise, lastRise), Mathf.Min(Mathf.Max(rise, lastRise), riseBefore));
                riseBefore = lastRise;
                lastRise = rise;
                if (Mathf.Abs(slope) < 0.85f * s.Velocity.magnitude)
                {
                    groundRise = Mathf.Lerp(groundRise, slope, 1f - Mathf.Exp(-groundAge / GroundRiseTime));
                    groundLong = Mathf.Lerp(groundLong, slope, 1f - Mathf.Exp(-groundAge / GroundLongTime));
                }
                groundAlt = s.RadarAltitude;
                climbed = groundAge = 0f;
            }
            float falls = Mathf.Min(0f, groundRise);
            Descent d;
            d.Rate = falls - s.Velocity.y;
            d.Growth = -climbGrowth;
            d.Sunk = Mathf.Max(0f, falls * groundAge - climbed);
            d.Lift = liftHoped;
            d.Pull = Mathf.Max(liftCarried, liftHoped);
            d.Held = liftHeld;
            d.Wanted = Mathf.Max(0f, -aim.y * s.Velocity.magnitude);
            d.Off = Vector3.Angle(s.Rotation * Vector3.forward, aim);
            return d;
        }

        /// <summary>Bank angle relative to the horizon (rad, + = right wing down).</summary>
        private static float BankAngle(Quaternion rot)
        {
            Vector3 f = rot * Vector3.forward, u = rot * Vector3.up;
            Vector3 rh = Vector3.Cross(Vector3.up, f);
            if (rh.sqrMagnitude < 1e-6f) return 0f;
            rh = rh.normalized;
            return Mathf.Atan2(Vector3.Dot(u, rh), Vector3.Dot(u, Vector3.up));
        }

        /// <summary>
        /// The steepest bank (rad, pi = any) at which the lower wing tip stays this high above level ground. With the bank b, the
        /// pitch angle a and the tip x to the side, y above and z before the aircraft's origin, the tip is
        ///   (x sin b - y cos b) cos a - z sin a   below the origin, and x sin b - y cos b = r sin(b - atan(y / x)), r^2 = x^2 + y^2.
        /// A high wing (or one that bends up) may bank more than its span says, a swept one less with the nose up.
        /// </summary>
        internal static float BankLimit(AircraftState s, float clearance)
        {
            float up = (s.Rotation * Vector3.forward).y;
            float room = s.RadarAltitude + s.OriginHeight - clearance + Mathf.Min(0f, s.TipAhead * up);
            room /= Mathf.Max(0.2f, Mathf.Sqrt(Mathf.Max(0f, 1f - up * up)));
            float r = Mathf.Sqrt(s.HalfSpan * s.HalfSpan + s.TipUp * s.TipUp);
            if (room >= r) return Mathf.PI;
            return Mathf.Max(Mathf.Atan2(s.TipUp, s.HalfSpan) + Mathf.Asin(Mathf.Clamp(room / r, -1f, 1f)), 2f * Mathf.Deg2Rad);
        }

        /// <summary>
        /// The steepest bank (rad, pi = any) with which the descent still comes to an end above that height. Levelling the wings at the
        /// last moment is enough to keep the tip off the ground, but in a turn held low the aircraft rocked: on down at 85 deg of
        /// bank, back to 25 deg in a hurry, up again with all the lift it had pulled, and so on every ten seconds. So the sink rate
        /// may be the smaller, the less height there is left until that moment, and the bank only as steep as lets the lift
        /// bring it down to that: a few degrees less in good time, and the turn goes on at one height.
        /// (Where the player aims below the horizon he wants to go down, and only what goes beyond that counts, as long as there is height
        /// left for it: with the aim 4 deg down all the way round it would be the last moment again that ends the descent. In a hard turn
        /// that has to begin in good time as well: with the aim 12 deg down an aircraft at 330 m/s sinks at 69, and no wing takes
        /// that away in the last second. So the descent may be only as quick as a part of the lift brings to an end in the height
        /// there is, and that part is asked for all the way. With the wings carrying little, in an approach or at the
        /// start of a gun run, it is the player who pulls up, and so it is with the nose nearly on the aim, or with the aim far below
        /// the horizon, on something on the ground: held back like that, a dive at a target far to the side never came onto it.
        /// In a steep dive the lift has to be turned to the aim before anything else: with the wings held nearly level, 2500 m
        /// up, an aircraft neither turned to an aim on the horizon nor pulled out. A dive is what goes down much more steeply than
        /// the player aims: with the aim 10 deg down and 120 deg aside the path came to 18, and with the limit gone from there on
        /// to 45, into the ground. With the aim far down it is a dive in any case.
        /// Except where the aim is not far down and the wings have carried all they can for some seconds: held on and on with the aim far to
        /// the side, a hard turn can become a spiral dive by itself. An FS-12 that had lost its speed went from 2200 m into the sea at
        /// 59 deg, with the aim 9 deg down all the way. There the bank may only be as steep as leaves room for the arc back to level flight.)
        /// </summary>
        /// <param name="clearance">m, with what is lost until the wings are level</param>
        /// <param name="gain">1/s: how firmly the aircraft is rolled to the bank it is to have</param>
        private static float HoldingBank(AircraftState s, float clearance, Descent down, float gain)
        {
            float speed = Mathf.Max(s.Velocity.magnitude, 1f), shallow = 1f - SmoothStep(0.24f, 0.42f, down.Wanted / speed);    // the aim from 14 to 25 deg down
            float steep = SmoothStep(0.26f, 0.5f, (down.Rate - shallow * down.Wanted) / speed);     // from 15 to 30 deg down, or more than a shallow aim
            float spiral = shallow * SmoothStep(1.2f, 1.8f, down.Held) * SmoothStep(0.75f, 0.95f, down.Held / Mathf.Max(down.Pull, 1f)), free = steep * (1f - spiral);
            if (free >= 1f) return Mathf.PI;
            float fall = Mathf.Clamp01(down.Rate / speed), arc = 1f - Mathf.Sqrt(1f - fall * fall);
            float up = (s.Rotation * Vector3.forward).y, tilt = Mathf.Atan2(s.TipUp, s.HalfSpan);
            float r = Mathf.Max(0.2f, Mathf.Sqrt(Mathf.Max(0f, 1f - up * up))) * Mathf.Sqrt(s.HalfSpan * s.HalfSpan + s.TipUp * s.TipUp);
            float room = s.RadarAltitude + s.OriginHeight - clearance + Mathf.Min(0f, s.TipAhead * up);
            // What the sink rate will be by the time a roll tells is what counts: in a second, or later where the aircraft is rolled
            // gently. With a second for all of them an AB-4 rocked by 10 deg every five seconds in a turn held low at 145 m/s (its
            // ailerons have little left at the angle of attack it turned with), and one at 100 m/s by up to 70.
            float late = Mathf.Max(1f, 1f / Mathf.Max(gain, 0.3f));
            float lift = Mathf.Max(down.Lift, 1.05f), brake = 9.81f * Mathf.Max(0.2f * (lift - 1f), 0.1f);
            // The more the wings carry, the more each degree of bank does. With the bank worked out for 2 g an aircraft that pulled 9 was
            // sent to and fro in a turn held low: the model of an FS-20 at 250 m/s between 75 and 90 deg, nearly once a second (in the
            // game, at 270 m/s and 7 g, it was steady). So it goes by the lift there is, less a reserve with which the turn goes on at
            // the same height as with 2 g.
            float pull = Mathf.Max(down.Pull, lift), reserve = 9.81f * (1f - lift / pull);
            float stop = 9.81f * Mathf.Max(StopShare * (pull - 1f), 0.1f), way = stop * late;
            float hard = SmoothStep(2f, 7f, down.Held) * shallow * SmoothStep(4f, 10f, down.Off);
            // (at the start of a turn the aircraft drops for a moment, until the wings carry what they will)
            float rate = down.Rate + Mathf.Min(down.Growth, 5f) * late;
            float least = 30f * Mathf.Deg2Rad, most = 120f * Mathf.Deg2Rad;
            for (int i = 0; i < 12; i++)
            {
                float bank = i == 0 ? most : 0.5f * (least + most);
                float left = room - r * Mathf.Sin(Mathf.Min(bank - tilt, 0.5f * Mathf.PI));
                float may = left > 0f ? Mathf.Min(Mathf.Sqrt(2f * brake * left), left / SinkTime) : -Mathf.Sqrt(-2f * brake * left);
                float slows = brake * Mathf.Clamp01(rate / Mathf.Max(may, 1f)), wanted = 0f;
                if (left > 0f)
                {
                    // the sink rate from which the descent still ends in the height that is left if that begins only when a roll tells
                    float can = Mathf.Sqrt(way * way + 2f * stop * left) - way;
                    wanted = Mathf.Lerp(Mathf.Min(down.Wanted, left / late), Mathf.Min(down.Wanted, can), hard);
                    if (can < down.Wanted) slows += hard * stop / (can + way) * Mathf.Clamp(rate, 0f, can);
                }
                float need = slows + SinkGain * (rate - wanted - may) + reserve;
                if (steep * spiral > 0f)
                {
                    // how many g beyond 1 the arc takes in the height that is left (it is no matter yet while that is a tenth of what the wings carry)
                    float beyond = left > 0f ? arc / Mathf.Max(Mathf.Exp(9.81f * left / (speed * speed)) - 1f, 1e-3f) : 1e3f;
                    float counts = SmoothStep(0.1f, StopShare, beyond / Mathf.Max(pull - 1f, 0.05f));
                    need = Mathf.Lerp(need, Mathf.Lerp(-9.81f * (pull + 1f), 9.81f * beyond, counts), steep * spiral);
                }
                bool enough = 9.81f * (pull * Mathf.Cos(bank) - 1f) >= need;
                if (i == 0 && enough) return Mathf.PI;
                if (enough) least = bank;
                else most = bank;
            }
            return Mathf.Lerp(least, Mathf.PI, free);
        }

        /// <summary>
        /// How far the nose has to stand above the flight path for the wings to carry 1 g: what it takes to hold a path. Measured, and
        /// what a pull or a push has on top is taken out of it, or the aim that is to hold the path would run after the nose.
        /// </summary>
        private void NoseLead(AircraftState s, float dt)
        {
            if (s.Velocity.magnitude < 20f || s.OnGround)
            {
                hasNoseLead = false;
                return;
            }
            float carried = Mathf.Clamp(1f + climbGrowth / 9.81f, 0.4f, 3f);
            float now = Mathf.Clamp((Elevation(s.Rotation * Vector3.forward) - Elevation(s.Velocity)) / carried, -5f, PathLeadMost);
            float time = NoseLeadTime * (1f + 3f * SmoothStep(0.2f, 0.8f, Mathf.Abs(carried - 1f)));
            Vector3 v = Quaternion.Inverse(s.Rotation) * s.Velocity;
            float alpha = Mathf.Atan2(-v.y, v.z) * Mathf.Rad2Deg;
            if (!hasNoseLead)
            {
                noseLead = now;
                alphaCarried = alphaPerG = alpha;
                hasNoseLead = true;
                return;
            }
            noseLead = Mathf.Lerp(noseLead, now, 1f - Mathf.Exp(-dt / time));
            alphaCarried = Mathf.Lerp(alphaCarried, alpha, 1f - Mathf.Exp(-dt / 0.3f));
            if (liftCarried > 0.7f) alphaPerG = Mathf.Lerp(alphaPerG, alphaCarried / liftCarried, 1f - Mathf.Exp(-dt / NoseLeadTime));
        }

        /// <summary>Degrees above the horizon.</summary>
        private static float Elevation(Vector3 v)
        {
            return Mathf.Asin(Mathf.Clamp(v.y / Mathf.Max(v.magnitude, 1e-3f), -1f, 1f)) * Mathf.Rad2Deg;
        }

        /// <summary>The same heading, that many degrees above the horizon.</summary>
        private static Vector3 AtElevation(Vector3 aim, float elevation, AircraftState s)
        {
            Vector3 flat = new Vector3(aim.x, 0f, aim.z);
            if (flat.sqrMagnitude < 1e-6f) flat = new Vector3(s.Velocity.x, 0f, s.Velocity.z);
            if (flat.sqrMagnitude < 1e-6f)
            {
                flat = s.Rotation * Vector3.forward;
                flat.y = 0f;
            }
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
            flat.Normalize();
            float e = Mathf.Clamp(elevation, -89f, 89f) * Mathf.Deg2Rad;
            return (flat * Mathf.Cos(e) + Vector3.up * Mathf.Sin(e)).normalized;
        }

        /// <summary>
        /// Ground-collision guard: the fastest the aircraft may sink with the height that is left above GroundClearance, and the aim
        /// is raised until the flight path - not just the nose - keeps to it. High up that is the steepest dive from which a pull-out
        /// still fits (the arc at GroundPullG, or at what the aircraft can do, plus the sink during GroundReactionTime, times
        /// GroundMargin). Close to GroundClearance it is the height left over SettleTime, so that the aircraft comes down to it ever
        /// slower and stays there, and below it the same rule takes it back up at the same gentle rate: with the aim left alone it
        /// flies on at that height. (Up to 1.5.4 it was let down as fast as the pull-out allowed, went through, and was thrown up
        /// again with up to GroundPullUpDeg, over and over, like a dolphin.)
        /// It looks straight down, not ahead. Ground that rises gently is followed, and only from below GroundClearance: with the aim left
        /// on the horizon a beach of 1 deg is flown up, where the height left over SettleTime alone ended in the ground after 400 m. A
        /// hillside is not: it takes the pilot to get over that, and to take the side of a ship, a cliff or a roof for a slope and fly
        /// it up at 7 g is worse than to leave the hill ahead to him.
        /// It does not ask what the aim is meant for. Up to 1.5.4 an aim on the ground within 3 km was taken for an attack, and nothing was
        /// done. From 5 m that is every aim 0.1 deg below the horizon, and from higher up no angle tells the player who attacks from the
        /// one who only wants to go down a little. He tells it himself, with GroundAvoidanceKey.
        /// </summary>
        private Vector3 AvoidTerrain(Vector3 aim, AircraftState s, InstructorParams p, ref Descent down, out float urgency)
        {
            urgency = 0f;
            float speed = s.Velocity.magnitude;
            if (speed < 20f) return aim;
            // (the game measures the radar altitude ten times a second only)
            float reaction = Mathf.Max(0f, p.GroundReactionTime), margin = Mathf.Max(1f, p.GroundMargin);
            float last = Mathf.Max(lastRise, riseBefore), falls = Mathf.Min(0f, Mathf.Min(groundRise, last));     // m/s at which the ground falls away along the way
            float lasting = Mathf.Min(0f, Mathf.Max(Mathf.Max(groundLong, groundRise), last));      // ... and at which it has done so for a while: down a hillside, not in a hollow
            // ... and at which it comes up, in two measurements running: a single step is the side of a ship or of a house
            float rises = Mathf.Max(0f, Mathf.Min(lastRise, riseBefore) - SlopeQuiet);
            rises = Mathf.Min(rises, speed * Mathf.Sin(SlopeMost * Mathf.Deg2Rad)) * (1f - SmoothStep(SlopeMost, 2f * SlopeMost, Mathf.Asin(Mathf.Clamp01(rises / speed)) * Mathf.Rad2Deg));
            float room = s.RadarAltitude + climbed - (falls + rises) * groundAge - p.GroundClearance;
            float sink = room / Mathf.Max(SettleTime, reaction * margin), rolls = 0f;
            if (room > 0f)
            {
                float pull = p.GroundPullG;
                if (s.PitchRatePerStick > 0.02f) pull = Mathf.Min(pull, PullShare * s.PitchRatePerStick * speed / 9.81f);
                if (p.AoALimit > 0f && alphaPerG > 1f) pull = Mathf.Min(pull, PullShare * p.AoALimit / alphaPerG);
                rolls = Mathf.Max(0f, Mathf.Abs(BankAngle(s.Rotation)) - RollUpBank * Mathf.Deg2Rad) / RollQuick(s);
                reaction += rolls;
                float dive = SafeDive(room / margin, speed, speed * speed / (9.81f * (Mathf.Max(1.3f, pull) - 1f)), reaction);
                if (dive > 89f) return aim;
                sink = Mathf.Min(sink * (1f + room / SettleRoom), speed * Mathf.Sin(dive * Mathf.Deg2Rad));
                sink -= Mathf.Lerp(lasting, falls, room / SettleFalls);
            }
            else sink -= lasting + rises * Mathf.Clamp01(-room / SlopeDepth);
            down.Wanted = Mathf.Min(down.Wanted, Mathf.Max(0f, sink));
            float path = Mathf.Min(Mathf.Asin(Mathf.Clamp(-sink / speed, -1f, 1f)) * Mathf.Rad2Deg, p.GroundPullUpDeg);
            // The nose flies above the flight path by about the angle of attack, and goes further up as long as the path is too low.
            float gain = Mathf.Lerp(PathGain, PathGainHigh, room / PathGainRoom);
            // (a SFB-81 at 90 m/s has 0.7 g to spare and a slow nose: it swung up and down by 9 deg, and into the ground)
            if (p.AoALimit > 0f && alphaPerG > 1f) gain *= Mathf.Clamp((p.AoALimit / alphaPerG - 1f) / PathGainLift, 0.25f, 1f);
            float falling = Mathf.Min(0f, climbGrowth) * RollUpFall * rolls * SmoothStep(0.05f, 0.15f, -s.Velocity.y / speed);     // (in a turn that is held low the bank limit sees to that)
            float deep = path - Mathf.Asin(Mathf.Clamp((s.Velocity.y + falling) / speed, -1f, 1f)) * Mathf.Rad2Deg, least = path + Mathf.Min(noseLead + gain * deep, PathLeadMost), now = Elevation(aim);
            float late = SmoothStep(LateFrom, LateFull, deep);
            if (now >= least && late <= 0f) return aim;
            urgency = Mathf.Max(Mathf.Clamp01((least - now) / 15f), late);
            if (late > 0f)
            {
                // Far too steep by now: up first, and on with the turn afterwards. (Where the aircraft dives straight down, up is where its lift points.)
                Vector3 ahead = s.Velocity / speed + 0.5f * SmoothStep(0.85f, 0.98f, -s.Velocity.y / speed) * (s.Rotation * Vector3.up);
                float turn = WrapPi(Mathf.Atan2(ahead.x, ahead.z) - Mathf.Atan2(aim.x, aim.z)) * Mathf.Rad2Deg;
                aim = Quaternion.AngleAxis(late * turn, Vector3.up) * aim;
            }
            aim = AtElevation(aim, Mathf.Max(now, least), s);
            down.Off = Vector3.Angle(s.Rotation * Vector3.forward, aim);
            return aim;
        }

        /// <summary>rad/s with which the aircraft can be counted on to roll.</summary>
        private static float RollQuick(AircraftState s)
        {
            float perStick = s.RollRatePerStick > 0.1f ? s.RollRatePerStick : 3f;
            if (s.RollRateEff > 0.05f) perStick = Mathf.Min(perStick, s.RollRateEff);
            if (s.HalfSpan > 0.5f) perStick = Mathf.Min(perStick, (s.RollAuthority > 0f ? 0.15f : 0.1f) * Mathf.Max(s.Velocity.magnitude, 30f) / s.HalfSpan);
            return Mathf.Max(perStick, 0.2f);
        }

        /// <summary>The ground guard up to 1.5.4, for the tests.</summary>
        private static Vector3 AvoidTerrain154(Vector3 aim, Vector3 rawAim, AircraftState s, InstructorParams p, out float urgency)
        {
            urgency = 0f;
            if (p.GroundAimYieldDistance > 0f && rawAim.y < -1e-3f &&
                Mathf.Max(s.RadarAltitude, 0f) / -rawAim.y < p.GroundAimYieldDistance) return aim;
            float speed = s.Velocity.magnitude;
            if (speed < 20f) return aim;
            float hAvail = s.RadarAltitude - p.GroundClearance;
            float minPathDeg;
            if (hAvail <= 0f)
            {
                minPathDeg = p.GroundPullUpDeg * Mathf.Clamp01(-hAvail / Mathf.Max(p.GroundClearance, 1f));
            }
            else
            {
                float radius = speed * speed / (9.81f * (Mathf.Max(1.5f, p.GroundPullG) - 1f));
                minPathDeg = -SafeDive(hAvail / Mathf.Max(1f, p.GroundMargin), speed, radius, Mathf.Max(0f, p.GroundReactionTime));
            }
            if (minPathDeg <= -89f) return aim;

            float minElev = minPathDeg + Mathf.Clamp(Elevation(s.Rotation * Vector3.forward) - Elevation(s.Velocity), 0f, 15f);
            float aimElev = Elevation(aim);
            if (aimElev >= minElev) return aim;
            urgency = Mathf.Clamp01((minElev - aimElev) / 15f);
            return AtElevation(aim, minElev, s);
        }

        /// <summary>Steepest dive angle (deg) whose pull-out needs no more than <paramref name="height"/> metres.</summary>
        private static float SafeDive(float height, float speed, float radius, float reaction)
        {
            // altitude used: arc radius * (1 - cos g) + sink during the reaction time; grows with the dive angle g
            float lo = 0f, hi = 0.5f * Mathf.PI;
            if (radius + speed * reaction <= height) return 90f;
            for (int i = 0; i < 14; i++)
            {
                float mid = 0.5f * (lo + hi);
                float need = radius * (1f - Mathf.Cos(mid)) + speed * Mathf.Sin(mid) * reaction;
                if (need > height) hi = mid; else lo = mid;
            }
            return lo * Mathf.Rad2Deg;
        }

        private static float WrapPi(float a)
        {
            while (a > Mathf.PI) a -= 2f * Mathf.PI;
            while (a <= -Mathf.PI) a += 2f * Mathf.PI;
            return a;
        }

        internal static float SmoothStep(float a, float b, float x)
        {
            if (b <= a) return x >= b ? 1f : 0f;
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// The part of a measured aim motion that the longer average confirms: its direction, at most as large as
        /// the long average along it. Steady tracking keeps all of it; a flick keeps a fraction, a jiggle nothing.
        /// </summary>
        private static Vector3 Sustained(Vector3 rate, Vector3 sustained)
        {
            float m = rate.magnitude;
            if (m < 1e-6f) return Vector3.zero;
            float along = Vector3.Dot(sustained, rate / m);
            return rate * (Mathf.Clamp(along, 0f, m) / m);
        }

        internal static float Bank(Quaternion rot)
        {
            return BankAngle(rot);
        }

        internal static float Wrap(float a)
        {
            return WrapPi(a);
        }
    }

    /// <summary>
    /// Learns how an aircraft rolls from what it does in flight:
    ///   d(p)/dt = A * q * aileron(t - delay) - B * sqrt(q) * p
    /// q = dynamic pressure relative to corner speed, aileron = the control-surface command after the game's
    /// fly-by-wire, p = roll rate. A is the roll authority at corner-speed dynamic pressure (rad/s^2 per unit
    /// aileron), B the aerodynamic roll damping there (1/s). Exponentially weighted least squares over about
    /// Memory seconds of flight. Fitted on flight records: F-4E A ~ 5, B ~ 0 (an integrator: the fly-by-wire does
    /// the damping); PB-22 A ~ 1.1, B ~ 2.2 (a heavily damped airframe that settles at ~35 deg/s at full aileron).
    /// </summary>
    public sealed class RollLearner
    {
        public float Memory = 8f;
        public float Most = 60f;     // the largest A that is believed
        public float Follow = 0.02f; // share of a new result taken over in each step
        public float Soon = float.PositiveInfinity;  // the first result may come with so much aileron: its square, summed up over the steps
        // weighted sums for the regressors x1 = q * aileron, x2 = -sqrt(q) * p, x3 = 1 (a small constant roll
        // moment - trim, asymmetric stores - that would otherwise leak into the other two)
        private float s11, s12, s13, s22, s23, s33, s1y, s2y, s3y;
        public float A, B;     // learned values (valid when Valid)
        public bool Valid;

        public void Reset()
        {
            s11 = s12 = s13 = s22 = s23 = s33 = s1y = s2y = s3y = 0f;
            A = B = 0f;
            Valid = false;
        }

        /// <param name="aileronDelayed">control-surface command a few physics steps before</param>
        /// <param name="rollRate">rad/s, + = right</param>
        /// <param name="rollAccel">rad/s^2, measured</param>
        /// <param name="qr">dynamic pressure / corner-speed dynamic pressure</param>
        public void Add(float aileronDelayed, float rollRate, float rollAccel, float qr, float dt)
        {
            if (qr < 0.05f || dt <= 0f) return;
            float x1 = qr * aileronDelayed, x2 = -Mathf.Sqrt(qr) * rollRate, y = rollAccel;
            float l = Mathf.Exp(-dt / Mathf.Max(1f, Memory));
            s11 = l * s11 + x1 * x1; s12 = l * s12 + x1 * x2; s13 = l * s13 + x1;
            s22 = l * s22 + x2 * x2; s23 = l * s23 + x2; s33 = l * s33 + 1f;
            s1y = l * s1y + x1 * y; s2y = l * s2y + x2 * y; s3y = l * s3y + y;
            if (s11 < (Valid ? 2f : Mathf.Min(2f, Soon * qr * qr)) || s22 < 0.3f) return;   // not enough aileron / roll-rate activity yet
            // Cramer's rule on the 3x3 normal equations
            float c11 = s22 * s33 - s23 * s23, c12 = s12 * s33 - s23 * s13, c13 = s12 * s23 - s22 * s13;
            float det = s11 * c11 - s12 * c12 + s13 * c13;
            if (det < 0.02f * s11 * s22 * s33) return;     // aileron and roll rate too alike to tell authority from damping
            float a = (s1y * c11 - s12 * (s2y * s33 - s23 * s3y) + s13 * (s2y * s23 - s22 * s3y)) / det;
            float b = (s11 * (s2y * s33 - s23 * s3y) - s1y * c12 + s13 * (s12 * s3y - s2y * s13)) / det;
            if (a < 0.2f || a > Most) return;
            b = Mathf.Clamp(b, 0f, 20f);
            if (!Valid)
            {
                A = a;
                B = b;
                Valid = true;
            }
            else
            {
                A = Mathf.Lerp(A, a, Follow);
                B = Mathf.Lerp(B, b, Follow);
            }
        }

        /// <summary>
        /// The roll rate (rad/s) the aircraft settles at per unit stick, through the fly-by-wire roll channel when
        /// there is one: aileron = (1 - remap) * stick + remap * tightness * (ratePerStick * stick - p). 0 = no
        /// fixed value (an undamped airframe keeps accelerating: the fly-by-wire's own value applies).
        /// </summary>
        public static float SteadyRatePerStick(float a, float b, float qr, bool fbw, float remap, float tightness, float ratePerStick)
        {
            float aq = a * qr, bq = b * Mathf.Sqrt(Mathf.Max(qr, 0f));
            if (aq <= 0f) return 0f;
            float c1 = 1f, c2 = 0f;
            if (fbw)
            {
                c1 = (1f - remap) + remap * tightness * ratePerStick;
                c2 = remap * tightness;
            }
            float den = aq * c2 + bq;
            if (den < 1e-3f) return 0f;
            return aq * c1 / den;
        }
    }

    /// <summary>
    /// The same against where the ailerons are, instead of what they were told a few steps ago: the game turns them toward their
    /// command at a fixed speed (ControlSurface.servoSpeed). In the records of the F-16M, FS-12, FS-20 and KR-67 this accounts for 75
    /// to 98 % of the roll acceleration (SFB-81 two thirds, C-75 half), the commands alone for 50 to 90 %, with a fifth to a third of
    /// the power and at most a quarter of the damping. What it leaves over, smoothed, is what else rolls the aircraft (Push): a load
    /// on one side, the more the harder it pulls; sideslip; damage.
    /// </summary>
    public sealed class AileronLearner
    {
        private const float PushTime = 0.25f;   // s
        public float Speed;                 // 1/s: how often they could turn from neutral to a stop in a second (0 = unknown, nothing is learned)
        public float Push;                  // rad/s^2, + = right
        internal float WrongA = 1f, WrongB = 1f;    // test hook: what it learns is wrong by these factors
        // deg of angle of attack: beyond it the outer wings have stalled, and the ailerons with them. An FS-12, FS-20 or KR-67 has a
        // quarter of its aileron power left there. Learned in hard turns at low speed (4 instead of 20 on a KR-67) that spoiled the next
        // ones: the bank stayed 5 to 7 deg too steep, and the nose sank 7 to 14 deg below the horizon.
        private float mostAoA = 16f;
        private float at, before;           // where they are, and were a step ago: -1..1
        // (Soon: the slower it flies, the less the ailerons do, and the longer it took until anything was known of them. A KR-67 that
        // had flown straight on until then made its first turn at 500 km/h with the nose 15 to 33 deg below the horizon, 80 m/s down.
        // Now the first second of the roll into the turn is enough, and what that gives hardly differs from the later results.)
        private readonly RollLearner fit = new RollLearner { Most = 200f, Follow = 0.1f, Soon = 1.1f };

        public bool Valid { get { return Speed > 0f && fit.Valid; } }
        public float A { get { return fit.A * WrongA; } }
        public float B { get { return fit.B * WrongB; } }

        public void Reset()
        {
            fit.Reset();
            Speed = Push = at = before = 0f;
        }

        /// <summary>Test hook: learns as up to 1.5.4, also from stalled wings, and nothing from the first roll of a slow flight.</summary>
        internal void AsIn154()
        {
            mostAoA = 180f;
            fit.Soon = float.PositiveInfinity;
        }

        /// <summary>For every physics step, with the command of the last one.</summary>
        public void Turn(float command, float dt)
        {
            before = at;
            at += Mathf.Clamp(command - at, -Speed * dt, Speed * dt);
        }

        /// <summary>After Turn, in flight: roll rate a step ago, the acceleration around it, and the rest as for RollLearner.Add.</summary>
        /// <param name="aoa">deg</param>
        /// <param name="learn">false: nothing to learn power and damping from (a hard pull, rough air)</param>
        public void Add(float rollRate, float rollAccel, float qr, float aoa, float dt, bool learn)
        {
            if (learn && Speed > 0f && Mathf.Abs(aoa) <= mostAoA) fit.Add(before, rollRate, rollAccel, qr, dt);
            if (!Valid) return;
            float power = A * qr;
            Push += (rollAccel - (power * before - B * Mathf.Sqrt(qr) * rollRate) - Push) * Mathf.Min(1f, dt / PushTime);
            // A limit in case power or damping were learned wrongly. With a wing tip shot off or a heavy load on one side a hard
            // pull needs more than that; the bank then stays short, though less so than without Push.
            Push = Mathf.Clamp(Push, -0.5f * power, 0.5f * power);
        }
    }

    /// <summary>Tuning values of the helicopter instructor.</summary>
    public sealed class HeloParams
    {
        public float MaxPitchDown = 30f;      // deg of nose-down attitude the aim may ask for (that is what drives a helicopter forward)
        public float MaxPitchUp = 20f;        // deg of nose-up attitude
        public float MaxBank = 35f;           // deg of bank for turns at speed
        public float TurnRate = 45f;          // deg/s, top heading rate (hover); at speed the bank limit caps it
        public float HeadingGain = 1.5f;      // 1/s: heading rate asked per rad of heading error
        public float AttitudeGain = 3f;       // 1/s: pitch / bank rate asked per rad of attitude error
        public float CoordinatedSpeed = 35f;  // m/s from which turns are banked like an aeroplane's (flat pedal turns below a third of it)
        public float TrackGain = 0.8f;        // 1/s at speed: turn rate of the flight path asked per rad of its bearing error
        public float SlipGain = 1f;           // 1/s at speed: how fast the pedals bring the nose onto the flight path
        public float AttitudeLead = 0.2f;     // s: pitch and bank are judged where the current rates take them this much later
        public float RateFilterTime = 0.05f;  // s, low-pass on the measured angular velocity
        // Test hook (not in the config): the 1.3.0 law, which banked on the NOSE heading error at speed.
        internal bool Legacy130 = false;
    }

    /// <summary>
    /// Helicopter instructor, as in War Thunder's helicopter mouse aim: the player points where the helicopter
    /// should go and keeps the collective (Nuclear Option's throttle), the instructor works cyclic and pedals.
    /// The nose is turned to the aim's bearing (pedals in the hover, banked turns at speed) and pitched to the
    /// aim's elevation within limits - nose down to fly forward or to bring the guns onto a ground target, nose
    /// up to slow down. Nuclear Option's helicopter fly-by-wire (HeloControlsFilter.HeloFlyByWire) takes body
    /// angular rates (stick x maxAngularVel), so the wanted attitude change is turned into body rates.
    /// </summary>
    public sealed class HeloInstructor
    {
        private const float DirectRateGain = 0.8f; // stick per rad/s of rate error when there is no fly-by-wire
        private Vector3 omegaFiltered;
        private bool hasPrev;

        public void Reset()
        {
            hasPrev = false;
        }

        /// <param name="rateScale">rad/s per unit stick of the fly-by-wire (x pitch, y yaw, z roll); zero = none</param>
        public InstructorOutput Step(AircraftState s, Vector3 desired, HeloParams p, Vector3 rateScale, float dt)
        {
            InstructorOutput o = new InstructorOutput();
            o.PullLimit = 1f;
            if (!hasPrev || p.RateFilterTime <= 0f) omegaFiltered = s.AngularVelocity;
            else omegaFiltered = Vector3.Lerp(omegaFiltered, s.AngularVelocity, 1f - Mathf.Exp(-dt / p.RateFilterTime));
            hasPrev = true;

            Vector3 aim = desired.sqrMagnitude > 1e-8f ? desired.normalized : s.Rotation * Vector3.forward;
            o.EffectiveAim = aim;
            Vector3 f = s.Rotation * Vector3.forward;
            o.OffAngle = Vector3.Angle(f, aim);
            if (s.OnGround) return o; // on the skids or wheels: cyclic and pedals centred, the collective lifts off

            float heading = Mathf.Atan2(f.x, f.z);
            float pitch = Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f));
            float bank = Instructor.Bank(s.Rotation);
            Vector3 hf = new Vector3(f.x, 0f, f.z);
            float vf = hf.sqrMagnitude > 1e-6f ? Vector3.Dot(s.Velocity, hf.normalized) : 0f;
            float coord = Instructor.SmoothStep(p.CoordinatedSpeed / 3f, p.CoordinatedSpeed, vf);

            // Heading. In the hover the pedals turn the nose to the aim's bearing.
            float maxTurn = p.TurnRate * Mathf.Deg2Rad;
            float maxBank = p.MaxBank * Mathf.Deg2Rad;
            float bankTurn = 9.81f * Mathf.Tan(maxBank) / Mathf.Max(vf, 1f);
            Vector3 ah = new Vector3(aim.x, 0f, aim.z);
            float aimBearing = Mathf.Atan2(aim.x, aim.z);
            float headErr = ah.sqrMagnitude > 1e-6f ? Instructor.Wrap(aimBearing - heading) : 0f;
            float psiDot, bankGoal;
            if (p.Legacy130)
            {
                maxTurn = Mathf.Lerp(maxTurn, Mathf.Min(maxTurn, bankTurn), coord);
                psiDot = Mathf.Clamp(p.HeadingGain * headErr, -maxTurn, maxTurn);
                bankGoal = coord * Mathf.Clamp(Mathf.Atan(Mathf.Max(vf, 0f) * psiDot / 9.81f), -maxBank, maxBank);
            }
            else
            {
                // At speed the bank turns the FLIGHT PATH toward the aim's bearing - the path follows the bank at
                // once (the rotor's lift is tilted), while the nose only follows the path through weathervaning,
                // about a second later. Banking on the nose heading put that lag inside the loop: at 66 m/s a 3 deg
                // heading error asked for 26 deg of bank and the SAH-46 rocked +-38 deg every 4-5 s. The pedals keep
                // the nose on the path (sideslip to zero), so the nose still ends up on the aim.
                float psiHover = Mathf.Clamp(p.HeadingGain * headErr, -maxTurn, maxTurn);
                Vector3 vh = new Vector3(s.Velocity.x, 0f, s.Velocity.z);
                float track = vh.sqrMagnitude > 25f ? Mathf.Atan2(vh.x, vh.z) : heading;
                float trackErr = ah.sqrMagnitude > 1e-6f ? Instructor.Wrap(aimBearing - track) : 0f;
                float speedTurn = Mathf.Min(maxTurn, bankTurn);
                float psiTrack = Mathf.Clamp(p.TrackGain * trackErr, -speedTurn, speedTurn);
                bankGoal = coord * Mathf.Clamp(Mathf.Atan(Mathf.Max(vf, 0f) * psiTrack / 9.81f), -maxBank, maxBank);
                Vector3 vb = Quaternion.Inverse(s.Rotation) * s.Velocity;
                float slip = vb.sqrMagnitude > 25f ? Mathf.Atan2(vb.x, Mathf.Max(vb.z, 1f)) : 0f; // + = moving right of the nose
                psiDot = Mathf.Lerp(psiHover, Mathf.Clamp(psiTrack + p.SlipGain * slip, -maxTurn, maxTurn), coord);
            }

            // Attitude: nose to the aim's elevation within the limits. Pitch and bank are judged a little ahead
            // (AttitudeLead) from the measured rates: the fly-by-wire's PI loop and the rotor lag the asked rate,
            // and without the lead the attitude overshot its goal.
            float sphi = Mathf.Sin(bank), cphi = Mathf.Cos(bank), sth = Mathf.Sin(pitch), cth = Mathf.Cos(pitch);
            Vector3 wl = Quaternion.Inverse(s.Rotation) * omegaFiltered;   // x nose-down, y nose-right, z roll-left
            float pM = -wl.z, qM = -wl.x, rM = wl.y;
            float thetaDotM = qM * cphi - rM * sphi;
            float phiDotM = pM + (qM * sphi + rM * cphi) * sth / Mathf.Max(cth, 0.2f);
            float lead = Mathf.Max(0f, p.AttitudeLead);
            float pitchGoal = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)), -p.MaxPitchDown * Mathf.Deg2Rad, p.MaxPitchUp * Mathf.Deg2Rad);
            float thetaDot = Mathf.Clamp(p.AttitudeGain * (pitchGoal - pitch - thetaDotM * lead), -1f, 1f);
            float phiDot = Mathf.Clamp(p.AttitudeGain * Instructor.Wrap(bankGoal - bank - phiDotM * lead), -1.5f, 1.5f);
            o.RollError = Instructor.Wrap(bankGoal - bank) * Mathf.Rad2Deg;

            // Euler rates -> body rates (p roll right, q pitch up, r yaw right).
            float pb = phiDot - psiDot * sth;
            float qb = thetaDot * cphi + psiDot * sphi * cth;
            float rb = -thetaDot * sphi + psiDot * cphi * cth;
            o.RollRateCmd = pb * Mathf.Rad2Deg;

            // Local angular velocity wanted, Unity frame: x nose-down, y nose-right, z roll-left.
            Vector3 want = new Vector3(-qb, rb, -pb);
            if (rateScale.x > 0.01f && rateScale.y > 0.01f && rateScale.z > 0.01f)
            {
                // HeloFlyByWire: target rate = (pitch * max.x, yaw * max.y, -roll * max.z)
                o.Pitch = Mathf.Clamp(want.x / rateScale.x, -1f, 1f);
                o.Yaw = Mathf.Clamp(want.y / rateScale.y, -1f, 1f);
                o.Roll = Mathf.Clamp(-want.z / rateScale.z, -1f, 1f);
            }
            else
            {
                Vector3 have = Quaternion.Inverse(s.Rotation) * omegaFiltered;
                Vector3 err = want - have;
                o.Pitch = Mathf.Clamp(DirectRateGain * err.x, -1f, 1f);
                o.Yaw = Mathf.Clamp(DirectRateGain * err.y, -1f, 1f);
                o.Roll = Mathf.Clamp(-DirectRateGain * err.z, -1f, 1f);
            }
            return o;
        }
    }
}
