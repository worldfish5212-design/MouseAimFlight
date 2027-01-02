// Settings.cs - BepInEx config entries (BepInEx\config\mouseaim.flight.instructor.cfg). Every value is read live,
// so changes made in the ConfigurationManager window (F1) apply immediately (EnabledOnStart and Language: at the next start of the game).
using BepInEx.Configuration;
using UnityEngine;

namespace MouseAimFlight
{
    public enum AoAProtectionMode { Auto, On, Off }
    public enum ViewLockMode { Aircraft, World }
    public enum MouseSource { Unity, GameBinding }
    public enum ScreenCorner { BottomLeft, TopLeft, TopRight, BottomRight }
    public enum HudLayout { Fixed, Upright, Stock }

    internal static class Settings
    {
        private const int CurrentConfigVersion = 5;

        /// <summary>The config file itself, for the HUD editor: it saves when the mouse button is let go.</summary>
        public static ConfigFile File;

        // 0. Internal
        public static ConfigEntry<int> ConfigVersion;
        // 1. General
        public static ConfigEntry<TextLanguage> Language;
        public static ConfigEntry<bool> EnabledOnStart;
        public static ConfigEntry<KeyboardShortcut> ToggleKey;
        public static ConfigEntry<bool> FirstPersonMouseAim;
        public static ConfigEntry<bool> HoldAimInOtherViews;
        public static ConfigEntry<bool> RotorcraftMouseAim;
        // 2. View
        public static ConfigEntry<KeyboardShortcut> ThirdPersonKey;
        public static ConfigEntry<bool> ThirdPersonGameHud;
        public static ConfigEntry<HudLayout> ThirdPersonHudLayout;
        public static ConfigEntry<float> ThirdPersonHudScale, ThirdPersonPanelScale;
        public static ConfigEntry<KeyboardShortcut> HudEditorKey;
        public static ConfigEntry<string> ThirdPersonHudArrangement;
        public static ConfigEntry<bool> ThirdPersonGEffects;
        public static ConfigEntry<bool> ThirdPersonMinimap;
        public static ConfigEntry<KeyboardShortcut> FreeLookKey;
        public static ConfigEntry<bool> FreeLookUsesGameBinding;
        public static ConfigEntry<KeyboardShortcut> ViewLockKey;
        public static ConfigEntry<bool> ViewLockHold;
        public static ConfigEntry<ViewLockMode> ViewLock;
        public static ConfigEntry<bool> CenterRecentersAim;
        // 3. Mouse
        public static ConfigEntry<MouseSource> Mouse;
        public static ConfigEntry<float> MouseSensitivity, FreeLookSensitivity;
        public static ConfigEntry<bool> InvertMouseY;
        // 4. Camera
        public static ConfigEntry<float> CameraDistance;
        public static ConfigEntry<float> CameraHeight;
        public static ConfigEntry<float> CameraSmoothing;
        public static ConfigEntry<float> FirstPersonSmoothing;
        public static ConfigEntry<float> LookReturnDelay;
        // 5. HUD
        public static ConfigEntry<bool> ShowMarkers;
        public static ConfigEntry<bool> NoseCrossWithGameHud;
        public static ConfigEntry<bool> ShowStatus;
        public static ConfigEntry<ScreenCorner> StatusCorner;
        public static ConfigEntry<float> MarkerScale;
        public static ConfigEntry<string> AimColor;
        public static ConfigEntry<string> NoseColor;
        public static ConfigEntry<bool> DebugOverlay;
        public static ConfigEntry<KeyboardShortcut> RecorderKey;
        // 6. Instructor
        public static ConfigEntry<float> LeadTime;
        public static ConfigEntry<int> PredictionSteps;
        public static ConfigEntry<float> AngularAccelWeight;
        public static ConfigEntry<float> RateFilterTime;
        public static ConfigEntry<float> AimLeadTime, AimPersistence;
        public static ConfigEntry<bool> SpeedScheduling;
        public static ConfigEntry<float> PitchGain, YawGain;
        public static ConfigEntry<float> PitchDamping, YawDamping;
        public static ConfigEntry<float> TurnGain, AimRateFeedForward, MaxTurnG, FineAimAngle, TurnSpeedCap;
        public static ConfigEntry<float> RollGain, RollAuthority, RollStopMargin, RollLagTime, RollRateTau, PitchLeadFbw, PitchSmoothing;
        public static ConfigEntry<bool> LearnRollAuthority;
        public static ConfigEntry<float> WingtipClearance;
        public static ConfigEntry<bool> SlowRollBankLimit;
        public static ConfigEntry<float> BankStartAngle, BankFullAngle;
        public static ConfigEntry<float> MaxPush, PushAngle, PushRollLimit;
        public static ConfigEntry<float> RudderLargeAngleFactor, RudderMaxError;
        public static ConfigEntry<float> GroundYawGain, GroundYawRateMax, GroundSteerGain, GroundYawSmoothing;
        public static ConfigEntry<float> ManualOverrideDeadzone, PitchRateSlew, PitchBrake;
        public static ConfigEntry<bool> ManualPitchHoldsBank;
        // 7. Protection
        public static ConfigEntry<AoAProtectionMode> AoAProtection;
        public static ConfigEntry<float> AoALimit, AoAHoldGain;
        public static ConfigEntry<bool> GroundAvoidance;
        public static ConfigEntry<KeyboardShortcut> GroundAvoidanceKey;
        public static ConfigEntry<float> GroundClearance, GroundPullG, GroundReactionTime, GroundMargin, GroundPullUpDeg;
        public static ConfigEntry<bool> GLocProtection;
        // 8. Helicopter
        public static ConfigEntry<float> HeloMaxPitchDown, HeloMaxPitchUp, HeloMaxBank, HeloTurnRate, HeloHeadingGain, HeloAttitudeGain, HeloCoordinatedSpeed;
        public static ConfigEntry<float> HeloTrackGain, HeloAttitudeLead;

        private static ConfigEntry<float> F(ConfigFile c, string section, string key, float def, float min, float max, string desc)
        {
            return c.Bind(section, key, def, new ConfigDescription(desc, new AcceptableValueRange<float>(min, max)));
        }

        public static void Bind(ConfigFile c)
        {
            const string Z = "0. Internal", G = "1. General", V = "2. View", M = "3. Mouse", C = "4. Camera", H = "5. HUD", I = "6. Instructor", P = "7. Protection", R = "8. Helicopter";

            File = c;
            // before all the others: their descriptions follow it
            Language = c.Bind(G, "Language", TextLanguage.Auto,
                "Language of the HUD layout window and of these descriptions. Auto = Chinese on a Chinese Windows, English on any other. A change shows the next time the game is started.  /  " +
                "HUD 排布界面和这些说明所用的语言。Auto = 中文系统用中文，其他系统用英文。改动在下次启动游戏时生效。");
            Lang.Use(Language.Value);
            ConfigVersion = c.Bind(Z, "ConfigVersion", 1, Lang.T(
                "配置版本，用于升级时重置改过默认值的参数。不要手动修改。",
                "Version of this file. An update uses it to reset the settings whose defaults have changed. Do not edit."));

            EnabledOnStart = c.Bind(G, "EnabledOnStart", true, Lang.T(
                "进入游戏时飞控就处于“鼠标指引员”模式（战雷式鼠标瞄准）。运行中用 ToggleKey 切换。",
                "The game starts with mouse aim on (War Thunder style: the \"instructor\" flies the aircraft to where the mouse points). ToggleKey switches it in flight."));
            ToggleKey = c.Bind(G, "ToggleKey", new KeyboardShortcut(KeyCode.I), Lang.T(
                "切换飞控：鼠标指引员 ⇄ 原版飞控（键盘/摇杆直接操纵，游戏自己的电传照常工作）。视角不受影响。",
                "Switches the flight controls: mouse aim or stock (keyboard / joystick fly the aircraft directly, with the game's own fly-by-wire as usual). The view does not change."));
            FirstPersonMouseAim = c.Bind(G, "FirstPersonMouseAim", true, Lang.T(
                "指引员模式下，座舱（第一人称）视角也用鼠标瞄准：视线跟着鼠标走，飞机跟着视线飞。关掉则座舱视角用原版鼠标看。",
                "With mouse aim on, the cockpit (first-person) view aims with the mouse too: the view follows the mouse, and the aircraft follows the view. Off = the cockpit view has the game's own mouse look."));
            HoldAimInOtherViews = c.Bind(G, "HoldAimInOtherViews", true, Lang.T(
                "指引员模式下切到游戏原版视角（L 键的外部视角、TV 视角等）时，飞机继续飞向最后的瞄准方向（相当于自由视角）。关掉则那些视角里交还原版飞控。",
                "With mouse aim on, the aircraft keeps flying in the last aim direction (as in free look) while you are in one of the game's own views (the outside views on L, the TV view and so on). Off = those views have the stock flight controls."));
            RotorcraftMouseAim = c.Bind(G, "RotorcraftMouseAim", true, Lang.T(
                "直升机也用鼠标指引员（同战雷的直升机鼠标瞄准）：鼠标指方向，指引员操纵周期变距和脚舵——机头转向瞄准方位，并按瞄准仰角俯仰（低头前飞、抬头减速）；总距（油门）仍由你控制。调参见“8. Helicopter”。",
                "Mouse aim for helicopters too (as in War Thunder): the mouse gives the direction, and the instructor works the cyclic and the pedals. The nose turns to the heading of the aim and pitches with its elevation (nose down = fly forward, nose up = slow down). The collective (throttle) stays yours. For tuning see \"8. Helicopter\"."));

            ThirdPersonKey = c.Bind(V, "ThirdPersonKey", new KeyboardShortcut(KeyCode.F5), Lang.T(
                "进入 / 退出战雷式第三人称视角（带游戏 HUD 与小地图）。退出时回到进入前的视角。游戏自己的“切换视角”（L）在此视角下回到座舱。",
                "Enters / leaves the War Thunder style third-person view (with the game's HUD and minimap). Leaving it brings back the view you came from. The game's own Switch View key (L) goes from this view to the cockpit."));
            ThirdPersonGameHud = c.Bind(V, "ThirdPersonGameHud", true, Lang.T(
                "第三人称视角里显示游戏自己的飞行 HUD（高度、速度、过载、航向、武器与弹药、对抗措施与数量、告警、目标框等）。游戏 0.35 起默认的座舱投影 HUD 只在座舱视角里绘制，所以进入本视角时会自动切到游戏的经典屏幕 HUD，退出时切回；关掉本项则不切换，本视角里也就没有游戏 HUD。在地面出生后要等座舱开机流程（第一次动油门时开始）走完，本视角里才会出现游戏 HUD。",
                "Shows the game's own flight HUD in the third-person view (altitude, speed, g, heading, weapons and ammunition, countermeasures and how many are left, warnings, target boxes and so on). Since game 0.35 the default HUD is projected in the cockpit and drawn in the cockpit view only, so this view switches the game to its classic screen HUD and switches back when you leave. Off = nothing is switched, and this view has no game HUD. After spawning on the ground, the HUD appears in this view once the cockpit start-up sequence is through (it begins with the first throttle input)."));
            ThirdPersonHudLayout = c.Bind(V, "ThirdPersonHudLayout", HudLayout.Fixed, Lang.T(
                "第三人称视角里游戏 HUD 的摆放。Fixed = 固定在屏幕中央且始终正立（机动时也看得清；游戏的机头符号隐藏，改由模组的机头十字标出机头；选中机炮时不画机头十字，由游戏的机炮准星标出机头）；Upright = 跟随机头位置但不随飞机滚转；Stock = 与游戏一致（跟随机头并随飞机滚转）。",
                "Where the game's HUD stands in the third-person view. Fixed = in the middle of the screen and always upright (readable while manoeuvring; the game's nose symbol is hidden and the mod's nose cross marks the nose; with a gun selected there is no cross, and the game's gun reticle marks the nose). Upright = follows the nose but does not roll with the aircraft. Stock = as in the game (follows the nose and rolls with the aircraft)."));
            HudEditorKey = c.Bind(V, "HudEditorKey", new KeyboardShortcut(KeyCode.F11), Lang.T(
                "在第三人称视角里打开 / 关闭 HUD 排布界面：每个可以挪动的部件外面有一个方框，拖动方框就移动它，滚轮改大小，右键还原；窗口里还有整体大小和自由视角灵敏度的滑条、撤销和全部还原。编辑时鼠标归这个界面用，飞机由模组保持平飞，开火键不起作用。",
                "Opens / closes the HUD layout window in the third-person view: every part that can be moved has a frame. Drag the frame to move the part, turn the wheel to resize it, right click to put it back. The window has sliders for the overall sizes and the free-look sensitivity, Undo and Reset all. Meanwhile the mouse belongs to this window, the mod keeps the aircraft in level flight, and the fire button does nothing."));
            ThirdPersonHudArrangement = c.Bind(V, "ThirdPersonHudArrangement", "", Lang.T(
                "HUD 排布界面（HudEditorKey）保存的排布，所有飞机共用，只影响第三人称视角；留空 = 游戏原来的排布。每项的格式是“名称 向右 向上 大小”，用分号隔开，例如 map 0 40 0.8; fuel -100 0 1。距离从游戏原来的位置算起，单位是屏幕高度的 1/1080。整行可以复制给别的玩家用（两个整体大小是另外的配置项：ThirdPersonHudScale、ThirdPersonPanelScale）。",
                "What the HUD layout window (HudEditorKey) saves: one arrangement for all aircraft, for the third-person view only. Empty = every part where the game has it. Each entry is \"name right up size\", separated by semicolons, for example map 0 40 0.8; fuel -100 0 1. Distances count from the game's own place, in 1/1080 of the screen height. You can pass the whole line on to other players (the two overall sizes are settings of their own: ThirdPersonHudScale and ThirdPersonPanelScale)."));
            ThirdPersonHudScale = F(c, V, "ThirdPersonHudScale", 1f, 0.5f, 1.5f, Lang.T(
                "第三人称视角里画面中间那部分游戏 HUD 的大小倍数：速度、高度、迎角 / 马赫数 / 过载、油量和油门弧、航向带、俯仰梯。1 = 游戏原来的大小，越小越向屏幕中央收拢。武器准星、目标框、飞行路径标记标的是实际位置，不缩放。不是 1 时俯仰梯的刻度间距不再对应画面里的真实角度。只影响第三人称视角，座舱视角不变。",
                "Size of the game HUD's flight data in the middle of the third-person view: speed, altitude, angle of attack / Mach number / g, the fuel and throttle arcs, the heading tape and the pitch ladder. 1 = the game's own size; smaller also draws them in towards the middle of the screen. Weapon reticles, target boxes and the flight path marker show real places and are not scaled. Unless this is 1, the spacing of the pitch ladder no longer matches the real angles in the picture. The cockpit view is not affected."));
            ThirdPersonPanelScale = F(c, V, "ThirdPersonPanelScale", 1f, 0.5f, 1.5f, Lang.T(
                "第三人称视角里屏幕角落的游戏面板的大小倍数：右上的武器与对抗措施、左下的小地图和来袭导弹列表、右下的机体损伤图。1 = 游戏原来的大小，各自贴着所在的屏幕角缩放。只影响第三人称视角，座舱视角不变。",
                "Size of the game's panels in the corners of the third-person view: weapons and countermeasures (top right), minimap and incoming missiles (bottom left), damage figure (bottom right). 1 = the game's own size; each panel keeps to its corner. The cockpit view is not affected."));
            ThirdPersonGEffects = c.Bind(V, "ThirdPersonGEffects", true, Lang.T(
                "第三人称视角里也显示游戏座舱里的过载效果：过载过大、血压下降时画面逐渐变暗、视野收窄、褪色、声音发闷，而不是毫无预兆地突然黑屏。",
                "Shows the cockpit's g effects in the third-person view too: when high g makes the pilot's blood pressure drop, the picture darkens, narrows and loses its colours and the sound gets muffled, instead of a blackout without warning."));
            ThirdPersonMinimap = c.Bind(V, "ThirdPersonMinimap", true, Lang.T(
                "第三人称视角里显示小地图（含雷达接触与威胁范围）。",
                "Shows the minimap in the third-person view (with radar contacts and threat ranges)."));
            FreeLookKey = c.Bind(V, "FreeLookKey", new KeyboardShortcut(KeyCode.LeftAlt), Lang.T(
                "按住 = 自由视角：飞行方向锁定不变，鼠标只转镜头环视；松开后镜头回到瞄准方向（同战雷的“自由视角”）。",
                "Hold for free look: the flight direction is locked, and the mouse only turns the camera. When you let go, the camera returns to the aim direction (as in War Thunder)."));
            FreeLookUsesGameBinding = c.Bind(V, "FreeLookUsesGameBinding", true, Lang.T(
                "游戏控制设置里的“Free Look”按键也能触发自由视角。",
                "The key bound to \"Free Look\" in the game's control settings works for free look as well."));
            ViewLockKey = c.Bind(V, "ViewLockKey", new KeyboardShortcut(KeyCode.H), Lang.T(
                "固定视角：镜头不再跟随鼠标转动，鼠标改为在画面内移动瞄准圈，飞机照样飞向瞄准圈。",
                "View lock: the camera no longer follows the mouse. The mouse moves the aim circle across the picture instead, and the aircraft still flies to the circle."));
            ViewLockHold = c.Bind(V, "ViewLockHold", false, Lang.T(
                "true = 按住固定；false = 按一下切换固定/解除。",
                "true = locked while the key is held; false = each press locks or unlocks."));
            ViewLock = c.Bind(V, "ViewLockMode", ViewLockMode.Aircraft, Lang.T(
                "固定视角时镜头固定在哪里。Aircraft = 相对飞机固定（随机身转动，类似追尾镜头）；World = 朝向固定在世界空间。",
                "What the locked camera is fixed to. Aircraft = to the aircraft (turns with it, like a chase camera); World = keeps facing the same way in the world."));
            CenterRecentersAim = c.Bind(V, "CenterRecentersAim", true, Lang.T(
                "游戏的“Center”（视角回中）键把瞄准方向重置到机头当前指向（原版飞控时把镜头转回机头方向）。",
                "The game's \"Center\" key (recentre the view) puts the aim where the nose points now (with the stock controls it turns the camera back to the nose)."));

            Mouse = c.Bind(M, "MouseSource", MouseSource.Unity, Lang.T(
                "Unity = 直接读取鼠标位移（与帧率无关，推荐）；GameBinding = 读取游戏绑定的 Pan View / Tilt View 轴（与原版镜头手感一致，也能用摇杆帽控制瞄准）。",
                "Unity = reads the movement of the mouse directly (does not depend on the frame rate, recommended). GameBinding = reads the game's Pan View / Tilt View axes (feels like the stock camera, and a joystick hat can move the aim too)."));
            MouseSensitivity = F(c, M, "Sensitivity", 1f, 0.1f, 5f, Lang.T(
                "鼠标灵敏度倍数。瞄准和自由视角都按它算；自由视角还会再乘 FreeLookSensitivity。",
                "Mouse sensitivity (a factor), for aiming and for free look; free look is multiplied by FreeLookSensitivity on top."));
            FreeLookSensitivity = F(c, M, "FreeLookSensitivity", 1f, 0.1f, 5f, Lang.T(
                "鼠标只转镜头、不改变飞行方向时的灵敏度，在 Sensitivity 的基础上再乘这个倍数：1 = 和瞄准时一样，0.5 = 慢一半，2 = 快一倍。对按住自由视角键（第三人称和座舱视角）和原版飞控下第三人称视角的鼠标环视生效。",
                "Sensitivity while the mouse only turns the camera and not the flight direction, a factor on top of Sensitivity: 1 = the same as for aiming, 0.5 = half as fast, 2 = twice as fast. It counts while the free-look key is held (third-person and cockpit view) and for looking around in the third-person view with the stock controls."));
            InvertMouseY = c.Bind(M, "InvertY", false, Lang.T(
                "上下反转（在游戏自身的“视角俯仰反转”之外再反转一次）。",
                "Inverts up and down (on top of the game's own setting for inverted view pitch)."));

            CameraDistance = F(c, C, "ThirdPersonDistance", 1f, 0.3f, 4f, Lang.T(
                "第三人称镜头距离倍数。鼠标滚轮 / 游戏缩放键可在飞行中实时调节。",
                "Distance of the third-person camera (a factor). The mouse wheel / the game's zoom keys adjust it in flight."));
            CameraHeight = F(c, C, "ThirdPersonHeight", 0.18f, 0f, 0.6f, Lang.T(
                "第三人称镜头高出瞄准线的比例，越大飞机在画面里越靠下。",
                "How far the third-person camera stands above the aim line, as a share of its distance. Larger = the aircraft is lower in the picture."));
            CameraSmoothing = F(c, C, "ThirdPersonSmoothing", 10f, 1f, 40f, Lang.T(
                "第三人称镜头追随瞄准方向的速度，越大越跟手。",
                "How fast the third-person camera follows the aim direction. Larger = more direct."));
            FirstPersonSmoothing = F(c, C, "FirstPersonSmoothing", 14f, 1f, 40f, Lang.T(
                "第一人称视线追随瞄准方向的速度。",
                "How fast the first-person view follows the aim direction. Larger = more direct."));
            LookReturnDelay = F(c, C, "LookReturnDelay", 1.5f, 0.2f, 10f, Lang.T(
                "原版飞控 + 第三人称时，鼠标环视停止多少秒后镜头自动回到飞机后方（按住自由视角键可保持）。",
                "Third-person view with the stock controls: seconds after you stop looking around with the mouse until the camera returns to its place behind the aircraft (hold the free-look key to keep it where it is)."));

            ShowMarkers = c.Bind(H, "ShowMarkers", true, Lang.T(
                "显示瞄准圈（你要飞去的方向）和机头十字（飞机当前指向）。",
                "Shows the aim circle (where you want to fly) and the nose cross (where the aircraft points now)."));
            NoseCrossWithGameHud = c.Bind(H, "NoseCrossWithGameHud", false, Lang.T(
                "游戏 HUD 显示时也画机头十字。默认不画：游戏 HUD 的中心（水线符号）已经标出机头方向。第三人称 HUD 为 Fixed 布局时水线符号隐藏，机头十字总会画出。选中机炮时例外（本项打开时也一样）：游戏的机炮准星已经标出机头，机头十字不画，免得把它挡住。",
                "Draws the nose cross also while the game's HUD is shown. Off by default: the middle of the game's HUD (the waterline symbol) marks the nose already. With the Fixed layout of the third-person HUD that symbol is hidden, and the cross is always drawn. The exception, with this on or off, is a selected gun: the game's gun reticle marks the nose then, and the cross would cover it."));
            ShowStatus = c.Bind(H, "ShowStatus", false, Lang.T(
                "在屏幕角落显示状态文字（英文）：飞控模式 / 视角 / 自由视角 / 固定视角 / 手动接管 / 近地保护 / 过载和迎角限制。默认关闭；关闭时不影响任何功能，只是不显示这些文字。",
                "Shows status text in a corner of the screen: flight control mode / view / free look / view lock / manual override / ground avoidance / g and angle-of-attack limits. Off by default; that only hides the text and changes nothing else."));
            StatusCorner = c.Bind(H, "StatusCorner", ScreenCorner.BottomLeft, Lang.T(
                "状态文字所在的屏幕角落。",
                "The corner of the screen for the status text."));
            MarkerScale = F(c, H, "MarkerScale", 1f, 0.5f, 3f, Lang.T(
                "瞄准圈、机头十字和模组自己的屏幕文字的大小倍数（1 = 正常；占屏幕的比例不随分辨率变化）。",
                "Size of the aim circle, the nose cross and the mod's own texts on the screen (1 = normal; the same share of the screen at every resolution)."));
            AimColor = c.Bind(H, "AimColor", "#FFFFFFD9", Lang.T(
                "瞄准圈颜色（HTML 格式 #RRGGBBAA）。",
                "Colour of the aim circle (HTML format #RRGGBBAA)."));
            NoseColor = c.Bind(H, "NoseColor", "#8CFF8CE6", Lang.T(
                "机头十字颜色（HTML 格式 #RRGGBBAA）。",
                "Colour of the nose cross (HTML format #RRGGBBAA)."));
            DebugOverlay = c.Bind(H, "DebugOverlay", false, Lang.T(
                "显示指引员内部数值（偏差角、滚转误差、三轴输出、迎角、增益缩放等），调参用。",
                "Shows the instructor's internal values (error angle, roll error, the three stick outputs, angle of attack, gain scaling and so on), for tuning."));
            RecorderKey = c.Bind(H, "RecorderKey", new KeyboardShortcut(KeyCode.F10), Lang.T(
                "把最近 60 秒的飞行数据（姿态、角速度、指引员与手动输入、电传输出）存成 CSV，存到 BepInEx\\MouseAimFlight\\。遇到抖动、迟钝时按一下，把文件发给作者调参用。",
                "Saves the last 60 seconds of flight data (attitude, angular rates, the instructor's and your own inputs, fly-by-wire output) as a CSV file in BepInEx\\MouseAimFlight\\. Press it when the aircraft shakes or feels sluggish, and send the file to the author for tuning."));

            LeadTime = F(c, I, "LeadTime", 0.25f, 0f, 1f, Lang.T(
                "预测时长（秒），即 Gaijin 专利 US8770979B2 流程 303A 的 NumberOfSteps×步长：先用当前角速度推算这么久之后的姿态，再按那个姿态算舵量。越大越稳、越迟钝。",
                "Prediction time in seconds (NumberOfSteps x step size in process 303A of Gaijin's patent US8770979B2): the current angular rates give the attitude this far ahead, and the stick inputs are made for that attitude. Larger = steadier and slower to respond."));
            PredictionSteps = c.Bind(I, "PredictionSteps", 4, new ConfigDescription(Lang.T(
                "预测积分步数（Gaijin 专利 403 步的循环次数）。",
                "Integration steps of the prediction (how often step 403 of Gaijin's patent is repeated)."), new AcceptableValueRange<int>(1, 16)));
            AngularAccelWeight = F(c, I, "AngularAccelWeight", 0f, 0f, 1f, Lang.T(
                "预测时计入的角加速度比例（Gaijin 专利 408 步）。默认 0：角加速度是二阶导数，射击后坐力、抖振都会被放大成杆量抖动。",
                "How much of the angular acceleration the prediction counts (step 408 of Gaijin's patent). 0 by default: it is a second derivative, and gun recoil or buffeting would turn into stick jitter."));
            RateFilterTime = F(c, I, "RateFilterTime", 0.06f, 0f, 0.3f, Lang.T(
                "对测得的角速度做低通滤波的时间常数（秒），抑制物理抖动和后坐力引起的杆量抖动。",
                "Time constant in seconds of the low-pass filter on the measured angular rates. It keeps physics jitter and gun recoil out of the stick."));
            AimLeadTime = F(c, I, "AimLeadTime", 0.3f, 0f, 1f, Lang.T(
                "瞄准前馈（秒）：按你移动鼠标的速度把瞄准点向前外推这么久，跟踪横向移动的目标时不再“追着跑”。0 = 关闭。",
                "Aim lead in seconds: the aim point is moved ahead by this long at the speed at which you move the mouse, so that the nose does not lag behind a crossing target. 0 = off."));
            AimPersistence = F(c, I, "AimPersistence", 0.5f, 0f, 2f, Lang.T(
                "瞄准外推和坡度前馈只跟随持续约这么多秒的鼠标移动：稳定跟踪移动目标时不变，短促地拨一下鼠标（0.1–0.3 秒）几乎不再被当成目标在移动，飞机不会因此先冲过头再拉回来。越大越平稳、跟踪起步越慢。0 = 关闭（1.3.3 及以前的行为）。",
                "The aim lead and the bank feed-forward follow only mouse movement that lasts about this many seconds: steady tracking of a moving target stays the same, and a short flick (0.1-0.3 s) is hardly taken for a moving target any more, so the aircraft does not overshoot and come back. Larger = calmer, but slower to start tracking. 0 = off (as in 1.3.3 and earlier)."));
            SpeedScheduling = c.Bind(I, "SpeedScheduling", true, Lang.T(
                "按速度调整增益。滚转：低速时游戏的滚转响应很慢，要求的滚转角速度随动压一起降低（避免起飞后左右摇晃），超过角速度最佳速度后最多升到 RollGain 的 1.5 倍。俯仰：电传把杆量当作过载指令，所以高速时提高俯仰增益保持跟手；没有电传的飞机高速时反而降低。",
                "Adapts the gains to the speed. Roll: at low speed the game's roll response is slow, so less roll rate is asked for (this keeps the aircraft from rocking after take-off); above corner speed it is up to 1.5 times RollGain. Pitch: the fly-by-wire takes the stick as a g command, so the pitch gain is raised at high speed to stay responsive; on aircraft without fly-by-wire it is lowered instead."));
            PitchGain = F(c, I, "PitchGain", 4f, 0.5f, 15f, Lang.T(
                "俯仰增益：每弧度偏差给多少杆量（Gaijin 专利 406 步的 ElevatorCoefficient）。",
                "Pitch gain: stick per radian of error (ElevatorCoefficient in step 406 of Gaijin's patent)."));
            YawGain = F(c, I, "YawGain", 3f, 0f, 10f, Lang.T(
                "方向舵增益（Gaijin 专利 407 步的 RudderCoefficient），小角度横向修正主要靠它。",
                "Rudder gain (RudderCoefficient in step 407 of Gaijin's patent). Small sideways corrections are mostly the rudder's work."));
            PitchDamping = F(c, I, "PitchDamping", 0.05f, 0f, 1f, Lang.T(
                "按俯仰角速度额外加的阻尼（预测之外）。飞机上下点头时加大。",
                "Extra damping by the pitch rate (on top of the prediction). Increase it if the nose bobs up and down."));
            YawDamping = F(c, I, "YawDamping", 0.2f, 0f, 2f, Lang.T(
                "按偏航角速度额外加的阻尼。",
                "Extra damping by the yaw rate."));
            TurnGain = F(c, I, "TurnGain", 0.6f, 0.1f, 3f, Lang.T(
                "压坡度多少由“升力向量律”决定：偏差 × TurnGain（1/秒）= 想要的转弯角速度，乘速度得到想要的加速度，再加上重力，飞机滚转到升力指向这个合成方向。小偏差 → 小坡度的协调转弯，大偏差 → 压大坡度拉杆，没有偏差 → 机翼水平，全程连续，没有会来回切换的阈值。加大则横向修正更积极（坡度更大）。",
                "How far the aircraft banks: error x TurnGain (1/s) = the turn rate it wants; times the speed, that is the acceleration it wants; gravity is added, and it rolls until its lift points that way. Small error = coordinated turn with little bank, large error = steep bank and pull, no error = wings level, all of it continuous, with no threshold to switch back and forth across. Larger = keener sideways corrections (more bank)."));
            AimRateFeedForward = F(c, I, "AimRateFeedForward", 1f, 0f, 1.5f, Lang.T(
                "跟踪前馈：把你移动瞄准圈的横向速度直接换算成需要的坡度（跟踪横向移动的目标时不再落后）。快速甩鼠标不算跟踪，只计入最多 10°/s、1.5 g。",
                "Tracking feed-forward: the sideways speed at which you move the aim circle is turned straight into the bank it needs, so that the aircraft does not fall behind a crossing target. Flicking the mouse does not count as tracking: at most 10°/s and 1.5 g of it are used."));
            MaxTurnG = F(c, I, "MaxTurnG", 6f, 2f, 9f, Lang.T(
                "选择坡度时假定的最大转弯过载（g）。",
                "The most g a turn is assumed to pull when the bank is chosen."));
            FineAimAngle = F(c, I, "FineAimAngle", 3f, 0f, 10f, Lang.T(
                "精确瞄准区（度）：偏差小于此值时，横向修正主要交给方向舵和俯仰，坡度、瞄准前馈和外推随偏差逐渐加入。高速俯冲攻击时小幅修正瞄准点不会让飞机左右摇摆。越大越稳，跟踪横向移动目标越慢。0 = 关闭。",
                "Fine-aim zone in degrees: with an error smaller than this, sideways corrections are mostly made with rudder and pitch, and bank, feed-forward and aim lead fade in as the error grows. Small corrections in a fast dive attack then do not rock the wings. Larger = steadier, but slower on a crossing target. 0 = off."));
            TurnSpeedCap = F(c, I, "TurnSpeedCap", 1.2f, 0f, 3f, Lang.T(
                "速度上限（角速度最佳速度的倍数）：超过此速度后，偏差和瞄准前馈要求的横向加速度不再随速度增大（高速时同样的偏差不会要求越来越大的坡度）。0 = 不限制。",
                "Speed cap, as a multiple of corner speed: faster than this, the sideways acceleration that the error and the feed-forward ask for no longer grows with speed (the same error does not ask for more and more bank). 0 = no cap."));
            RollGain = F(c, I, "RollGain", 1.8f, 0.2f, 6f, Lang.T(
                "滚转响应：每弧度滚转误差要求的滚转角速度（1/秒，按角速度最佳速度时的动压计）。实际值随动压缩放：低速时游戏的滚转响应很慢，增益随之降低，避免起飞后左右摇晃。",
                "Roll response: roll rate asked for per radian of roll error (1/s, at the dynamic pressure of corner speed). It is scaled with the dynamic pressure: at low speed the game's roll response is slow, and the gain drops with it, so that the aircraft does not rock after take-off."));
            RollAuthority = F(c, I, "RollAuthority", 5f, 0.5f, 30f, Lang.T(
                "副翼满偏时的滚转角加速度（rad/s²，按角速度最佳速度时的动压计，F-4E 飞行记录拟合值约为 5）。用来提前收杆，让滚转在目标坡度处停住而不冲过头。开启 LearnRollAuthority 时会在飞行中自动估计。",
                "Roll acceleration at full aileron (rad/s², at the dynamic pressure of corner speed; about 5 in F-4E flight records). It is used to ease the aileron off early enough for the roll to stop at the wanted bank without overshooting. With LearnRollAuthority on it is estimated in flight."));
            LearnRollAuthority = c.Bind(I, "LearnRollAuthority", true, Lang.T(
                "飞行中根据舵面指令与滚转响应自动估计每架飞机的滚转能力和气动滚转阻尼，据此算出压杆量和提前收杆的时机。阻尼大、电传滚转回路弱的飞机（如 PB-22）滚转很慢，学到后会给足压杆量。",
                "Estimates in flight, from the control-surface commands and the roll response, how strongly each aircraft can roll and how strong its aerodynamic roll damping is, and works out from that how much aileron to give and when to ease it off. Aircraft with strong damping and a weak fly-by-wire roll loop (such as the PB-22) roll slowly; once that is learned they get enough aileron."));
            RollStopMargin = F(c, I, "RollStopMargin", 0.7f, 0.3f, 1f, Lang.T(
                "估算刹住滚转时假定可用的滚转能力比例，越小越早收杆。",
                "Share of the roll acceleration that is assumed to be there for stopping a roll. Smaller = the aileron is eased off earlier."));
            RollLagTime = F(c, I, "RollLagTime", 0.12f, 0f, 0.4f, Lang.T(
                "从压杆到滚转加速度出现的延迟（秒）。",
                "Delay in seconds between a stick movement and the roll acceleration it causes."));
            RollRateTau = F(c, I, "RollRateTau", 0.5f, 0.05f, 1.5f, Lang.T(
                "高速时（电传的滚转角速度回路随动压减弱、几乎变成直接副翼），以及副翼跟不上的时候（多数飞机除低速外都是这样），按学到的滚转响应计算压杆量，这一项决定大约多少秒达到要求的滚转角速度。越小越快，越大越柔和；太小时高速下滚转、方向舵与偏航互相耦合，机头会左右来回摆；明显大于默认值时，低空改出也会变慢。",
                "At high speed (where the fly-by-wire's roll-rate loop gets weaker with the dynamic pressure, until it is almost direct aileron), and wherever the ailerons cannot keep up (most aircraft at all but low speeds), the stick is worked out from the learned roll response; this is roughly how many seconds it takes to reach the wanted roll rate. Smaller = quicker, larger = softer. If it is too small, roll, rudder and yaw work on each other at high speed and the nose swings from side to side. Far above the default, recoveries near the ground take longer too."));
            PitchLeadFbw = F(c, I, "PitchLeadFbw", 0.1f, 0f, 0.5f, Lang.T(
                "有电传的飞机高速时（从角速度最佳速度起逐渐生效，1.4 倍时完全生效）俯仰只往前预判这么多秒：电传本身就在稳定俯仰角速度，预判过长会叠加过多的俯仰角速度反馈，尾翼会以电传自己的频率来回抖。0 = 旧行为（与 LeadTime 相同）。",
                "Aircraft with fly-by-wire at high speed (fades in from corner speed, full at 1.4 times that): pitch is predicted only this many seconds ahead. The fly-by-wire steadies the pitch rate by itself; a longer prediction adds too much pitch-rate feedback, and the tail flutters at the fly-by-wire's own frequency. 0 = old behaviour (same as LeadTime)."));
            PitchSmoothing = F(c, I, "PitchSmoothing", 0.05f, 0f, 0.3f, Lang.T(
                "有电传的飞机高速时（同上）俯仰杆量的平滑时间（秒），滤掉高频抖动。0 = 不平滑。",
                "Aircraft with fly-by-wire at high speed (as for PitchLeadFbw): smoothing time of the pitch stick in seconds, against fast jitter. 0 = no smoothing."));
            WingtipClearance = F(c, I, "WingtipClearance", 1.5f, 0f, 10f, Lang.T(
                "贴地时下侧翼尖至少保留的离地高度（米）：按翼尖的实际位置和当前高度算出最大坡度，离地越高允许越大。机翼改平需要时间，坡度太大时飞机又会往下沉，所以下沉时限制得更早，滚转慢的大飞机尤其如此。用 GroundAvoidanceKey 关掉近地保护后，收着起落架时不限制。0 = 一直不限制。",
                "Height in metres that the lower wing tip keeps above the ground: the steepest bank follows from where the wing tips are and from the current height. The higher, the more bank is allowed. It takes time to level the wings, and in too steep a bank the aircraft sinks, so on the way down the limit comes earlier, above all for large aircraft that roll slowly. There is no limit while ground avoidance is switched off (GroundAvoidanceKey) and the landing gear is up. 0 = never a limit."));
            SlowRollBankLimit = c.Bind(I, "SlowRollBankLimit", true, Lang.T(
                "滚转慢的飞机（满杆不到约 85°/s）在瞄准点接近地平线时，坡度不超过 90°（不为了压低机头而滚过头倒飞拉杆，改由重力压低机头），避免回滚太慢而大量掉高度。瞄准点在地平线以下很多时照常可以滚转倒飞俯冲。",
                "Aircraft that roll slowly (less than about 85°/s at full stick) do not bank past 90° while the aim is near the horizon: they let gravity lower the nose instead of rolling over and pulling, because rolling back takes them too long and costs a lot of altitude. With the aim far below the horizon they still roll over into a dive."));
            BankStartAngle = F(c, I, "BankStartAngle", 1f, 0f, 30f, Lang.T(
                "偏差角小于此值时方向舵和推杆按小角度设置工作（精确瞄准）；与 BankFullAngle 之间过渡到大角度设置。",
                "With an error below this angle (degrees), rudder and push work with the settings for small angles (fine aim); from here to BankFullAngle they change over to those for large angles."));
            BankFullAngle = F(c, I, "BankFullAngle", 7f, 1f, 60f, Lang.T(
                "偏差角大于此值时方向舵按 RudderLargeAngleFactor 减弱、推杆量按大角度设置。",
                "With an error above this angle (degrees), the rudder is reduced by RudderLargeAngleFactor, and the push has its setting for large angles."));
            MaxPush = F(c, I, "MaxPush", 0.4f, 0f, 1f, Lang.T(
                "最大推杆量（负过载）。0 = 永远滚转后拉杆。排布 HUD 时由模组代飞，MaxPush、PushAngle、PushRollLimit 低于默认值的按默认值算。",
                "The most the stick is pushed forward (negative g). 0 = never push, always roll and pull. While you arrange the HUD the mod does the flying, and MaxPush, PushAngle and PushRollLimit then count as no less than their defaults."));
            PushAngle = F(c, I, "PushAngle", 25f, 0f, 90f, Lang.T(
                "目标在机头下方且偏差小于此角度时用推杆压机头，否则先滚转再拉杆。",
                "An aim below the nose with an error smaller than this angle (degrees) is reached by pushing; otherwise the aircraft rolls first and then pulls."));
            PushRollLimit = F(c, I, "PushRollLimit", 35f, 0f, 90f, Lang.T(
                "只有把目标放到机头正下方所需滚转小于此角度时才推杆。",
                "Push only if a roll of less than this angle (degrees) puts the aim straight below the nose."));
            RudderLargeAngleFactor = F(c, I, "RudderLargeAngleFactor", 0.3f, 0f, 1f, Lang.T(
                "大偏差转弯时保留的方向舵比例。",
                "Share of the rudder that is left in turns with a large error."));
            RudderMaxError = F(c, I, "RudderMaxError", 6f, 0f, 45f, Lang.T(
                "方向舵只负责最后几度的精确指向：横向偏差按最多这么多度计算（度）。电传把方向舵当作偏航角速度指令，大偏差转弯时满舵会造成大侧滑。0 = 不限制（旧行为）。",
                "The rudder only does the last few degrees of pointing the nose: it counts no more than this many degrees of sideways error. The fly-by-wire takes the rudder as a yaw-rate command, and full rudder in a turn with a large error would cause a lot of sideslip. 0 = no limit (old behaviour)."));
            GroundYawGain = F(c, I, "GroundYawGain", 1f, 0f, 5f, Lang.T(
                "地面滑跑：每弧度航向偏差要求的偏航角速度（1/秒）。只用当前航向，不做预测，避免前轮来回摆。",
                "Steering on the ground (taxiing, take-off and landing run): yaw rate asked for per radian of heading error (1/s). Only the current heading is used, without prediction, so that the nose wheel does not swing back and forth."));
            GroundYawRateMax = F(c, I, "GroundYawRateMax", 0.3f, 0.05f, 1f, Lang.T(
                "地面滑跑时要求的最大偏航角速度（rad/s，0.3 ≈ 17°/s）。",
                "Steering on the ground (taxiing, take-off and landing run): the highest yaw rate asked for (rad/s; 0.3 is about 17°/s)."));
            GroundSteerGain = F(c, I, "GroundSteerGain", 2f, 0f, 10f, Lang.T(
                "地面上电传不工作的飞机：每 rad/s 偏航角速度误差给多少方向舵。",
                "Aircraft whose fly-by-wire does not work on the ground: rudder per rad/s of yaw-rate error."));
            GroundYawSmoothing = F(c, I, "GroundYawSmoothing", 0.15f, 0f, 1f, Lang.T(
                "地面转向指令的平滑时间（秒）。",
                "Smoothing time of the steering on the ground, in seconds."));
            ManualOverrideDeadzone = F(c, I, "ManualOverrideDeadzone", 0.15f, 0.02f, 0.9f, Lang.T(
                "键盘/摇杆的俯仰、滚转、偏航输入超过此值时接管对应的轴（与战雷相同），松开后指引员接回。摇杆回中有漂移时调大。",
                "Pitch, roll or yaw input from keyboard or joystick above this value takes over that axis (as in War Thunder); when you let go, the instructor has it back. Increase it if your joystick drifts around its centre."));
            ManualPitchHoldsBank = c.Bind(I, "ManualPitchHoldsBank", true, Lang.T(
                "你自己用键盘/摇杆拉杆或推杆时，机头接近或越过瞄准点后保持当前坡度（飞机沿原来的方向继续转），不再只靠滚转去追瞄准点；瞄准点还在前方较远处时照常滚转对准。松开按键后指引员接回俯仰。关掉 = 1.3.4 及以前的行为（按住拉杆越过瞄准点后飞机会绕着瞄准点连续滚转）。",
                "While you pull or push with the keyboard or joystick yourself, the instructor keeps the bank once the nose is near or past the aim circle (the aircraft simply keeps turning) instead of chasing the circle by rolling. While the circle is still well ahead it rolls towards it as usual. When you let go, the instructor has pitch back. Off = as in 1.3.4 and earlier (if you go on pulling past the circle, the aircraft keeps rolling around it)."));
            PitchRateSlew = F(c, I, "PitchRateSlew", 1.2f, 0f, 5f, Lang.T(
                "俯仰指令的变化率上限（按电传的俯仰角速度指令计，rad/s²）。游戏的电传驱动升降舵的速度有限，俯仰指令突变会让实际俯仰角速度冲过头、机头上下摆。0 = 不限制。",
                "How fast the pitch command may change (in terms of the fly-by-wire's pitch-rate command, rad/s²). The game's fly-by-wire moves the elevator at a limited speed, and a sudden pitch command makes the real pitch rate overshoot and the nose bob. 0 = no limit."));
            PitchBrake = F(c, I, "PitchBrake", 0.055f, 0f, 0.15f, Lang.T(
                "有电传的飞机：机头越转越快时提前多少收杆（每 1 rad/s² 俯仰角加速度提前这么多秒）。升降舵的速度有限，收晚了机头会冲过头，灵活的飞机在角速度最佳速度附近和以下猛拉后会一直上下摆。平稳飞行时几乎不起作用；动压超过角速度最佳速度时的 1.35 倍后迅速减弱。0 = 关闭（1.5.1 及以前的行为）。",
                "Aircraft with fly-by-wire: how early the stick is taken back while the nose turns faster and faster (this many seconds ahead per rad/s² of pitch acceleration). The elevator moves at a limited speed; taken back too late, the nose goes past the mark, and after a hard pull near or below corner speed an agile aircraft keeps swinging up and down. Next to nothing in steady flight, and it fades quickly above 1.35 times the dynamic pressure at corner speed. 0 = off (as in 1.5.1 and earlier)."));

            AoAProtection = c.Bind(P, "AoAProtection", AoAProtectionMode.Auto, Lang.T(
                "迎角保护。Auto = 有电传的飞机按它自己电传的迎角限制（alphaLimiter，如 PB-22 为 15°、F-4E 为 27°）收住拉杆——游戏的迎角限制器很软，满杆仍会拉过头导致失速滚转；没有电传的飞机按 AoALimit。On = 总是按 AoALimit；Off = 关闭。",
                "Angle-of-attack protection. Auto = aircraft with fly-by-wire are held to the limit of their own fly-by-wire (alphaLimiter, for example 15° for the PB-22 and 27° for the F-4E): the game's limiter is soft, and full stick still pulls past it into a stall and an uncontrolled roll; aircraft without fly-by-wire are held to AoALimit. On = always AoALimit. Off = no protection."));
            AoALimit = F(c, P, "AoALimit", 18f, 5f, 40f, Lang.T(
                "迎角上限（度）。",
                "Angle-of-attack limit in degrees."));
            AoAHoldGain = F(c, P, "AoAHoldGain", 2.5f, 0.5f, 6f, Lang.T(
                "迎角保护的力度（1/秒）：迎角每低于上限 1°，允许的俯仰角速度比飞行轨迹自身的转弯角速度多这么多度/秒；到达上限时机头只随轨迹转，迎角保持不变。越小越早、越柔和地收杆；过大会在上限附近上下点头。",
                "How firmly the angle of attack is held (1/s): for every degree below the limit, the nose may pitch this many degrees per second faster than the flight path itself turns; at the limit the nose only turns with the path, and the angle stays where it is. Smaller = the pull is eased off earlier and more gently; too large and the nose bobs around the limit."));
            GroundAvoidance = c.Bind(P, "GroundAvoidance", true, Lang.T(
                "近地保护（防撞地）：按雷达高度和速度算出仍能安全改出的最陡俯冲角，把瞄准方向抬到它之上，所以圈一直放在地面或海面上，飞机也不会撞上去，而是稳稳停在 GroundClearance 的高度。它只看正下方，不看前方的山。开着时对地俯冲也会被提前拉起：要俯冲攻击、开无人机撞目标时，先用 GroundAvoidanceKey 关掉。这一项是每架新飞机开始时的状态。放下起落架时自动停用（方便降落）。",
                "Ground avoidance: radar altitude and speed give the steepest dive that can still be pulled out of, and the aim direction is raised above it. So the aircraft does not fly into the ground or the sea even with the aim left on it, but settles at GroundClearance and stays there. It looks straight down, not at the hill ahead. While it is on, a dive at a target on the ground is pulled out of early too: switch it off with GroundAvoidanceKey to attack in a dive or to fly a drone into its target. This setting is what each new aircraft starts with. Off while the landing gear is down, for landing."));
            GroundAvoidanceKey = c.Bind(P, "GroundAvoidanceKey", new KeyboardShortcut(KeyCode.P), Lang.T(
                "开 / 关当前这架飞机的近地保护（换一架飞机后恢复 GroundAvoidance 的设置）。关掉后完全不干预：不拉起，收着起落架时也不再按翼尖高度限制坡度（WingtipClearance）。直升机没有近地保护。",
                "Switches the ground avoidance of the aircraft you are flying on / off (the next one starts with what GroundAvoidance says again). Off, nothing interferes: no pull-up and, with the landing gear up, no limit on the bank for the height of the wing tips (WingtipClearance) either. Helicopters have no ground avoidance."));
            GroundClearance = F(c, P, "GroundClearance", 5f, 0f, 300f, Lang.T(
                "近地保护守住的离地高度（米），就是 HUD 上 R[ ] 里的雷达高度（另一个高度数字是海拔，会多 2 米左右）。贴地飞行躲雷达弹时可以再调低。",
                "The lowest height above the ground that ground avoidance keeps, in metres: the radar altitude, which the HUD shows in R[ ] (the other number is the altitude above the sea and reads about 2 m more). Set it lower still if you fly low to hide from radar-guided missiles."));
            GroundPullG = F(c, P, "GroundPullG", 4f, 2f, 9f, Lang.T(
                "估算改出弧线所用的过载（g），越小越保守。",
                "The g assumed for the pull-out. Smaller = more cautious."));
            GroundReactionTime = F(c, P, "GroundReactionTime", 1f, 0f, 5f, Lang.T(
                "估算中滚转改平、建立俯仰角速度所需的时间（秒）。越大越早拉起。",
                "Seconds assumed for rolling level and starting the pull. Larger = pulls up earlier."));
            GroundMargin = F(c, P, "GroundMargin", 1.5f, 1f, 5f, Lang.T(
                "改出高度的安全系数。越大越早拉起。",
                "Safety factor on the height needed for the pull-out. Larger = pulls up earlier."));
            GroundPullUpDeg = F(c, P, "GroundPullUpDeg", 8f, 0f, 30f, Lang.T(
                "低于保留高度时最多用多大的爬升角回去（度）。",
                "The steepest climb back to the height to be kept from below it, in degrees."));
            GLocProtection = c.Bind(P, "GLocProtection", true, Lang.T(
                "防黑视：按游戏的血压模型，血压开始下降时限制指引员的拉杆过载，避免飞行员昏迷失控（过载由指引员决定，所以由它来避免黑视）。手动按键/摇杆拉杆不受限制。",
                "G-LOC protection: when the pilot's blood pressure starts to drop (by the game's own model), the instructor pulls less g, so that the pilot does not pass out (the instructor decides how hard to pull, so it has to avoid the blackout). When you pull with the keyboard or joystick yourself, the g is not limited."));

            HeloMaxPitchDown = F(c, R, "MaxPitchDown", 30f, 5f, 60f, Lang.T(
                "瞄准点在下方时机头最多低头多少度（直升机靠低头前飞，也用来让机炮/火箭对准地面目标）。",
                "The most the nose goes down for an aim below, in degrees (a helicopter flies forward by lowering its nose; this also points guns and rockets at targets on the ground)."));
            HeloMaxPitchUp = F(c, R, "MaxPitchUp", 20f, 5f, 45f, Lang.T(
                "瞄准点在上方时机头最多抬头多少度（抬头减速）。",
                "The most the nose goes up for an aim above, in degrees (raising the nose slows down)."));
            HeloMaxBank = F(c, R, "MaxBank", 35f, 5f, 70f, Lang.T(
                "有速度时转弯的最大坡度（度）。",
                "The steepest bank in turns with forward speed, in degrees."));
            HeloTurnRate = F(c, R, "TurnRate", 45f, 5f, 120f, Lang.T(
                "悬停时最大转向角速度（度/秒）；有速度时受坡度限制。",
                "The fastest turn in the hover (degrees per second); with forward speed the bank sets the limit."));
            HeloHeadingGain = F(c, R, "HeadingGain", 1.5f, 0.2f, 5f, Lang.T(
                "悬停 / 低速时：每弧度航向偏差要求的转向角速度（1/秒，脚舵原地转向）。",
                "Hover / low speed: turn rate asked for per radian of heading error (1/s; turning on the spot with the pedals)."));
            HeloTrackGain = F(c, R, "TrackGain", 0.8f, 0.2f, 3f, Lang.T(
                "前飞时：每弧度航迹（速度方向）偏差要求的航迹转向角速度（1/秒），据此压坡度；脚舵让机头跟上航迹。越大转向越快，过大会左右摇。",
                "Forward flight: turn rate of the flight path asked for per radian of its error (1/s), which sets the bank; the pedals make the nose follow the path. Larger = turns faster; too large and it rocks from side to side."));
            HeloAttitudeGain = F(c, R, "AttitudeGain", 3f, 0.5f, 8f, Lang.T(
                "每弧度俯仰/坡度偏差要求的角速度（1/秒），越大越跟手，过大会晃。",
                "Angular rate asked for per radian of pitch / bank error (1/s). Larger = more direct; too large and it wobbles."));
            HeloAttitudeLead = F(c, R, "AttitudeLead", 0.2f, 0f, 0.6f, Lang.T(
                "按当前角速度往前预判多少秒的姿态来算偏差（秒），抑制俯仰/坡度冲过头。",
                "The pitch / bank error is taken for the attitude this many seconds ahead, predicted from the current angular rates, so that pitch and bank do not overshoot."));
            HeloCoordinatedSpeed = F(c, R, "CoordinatedSpeed", 35f, 10f, 100f, Lang.T(
                "从这个前飞速度（米/秒）起像固定翼一样压坡度协调转弯；低于其三分之一时只用脚舵原地转向。",
                "From this forward speed (m/s) on it banks into coordinated turns like an aeroplane; below a third of it, it only turns on the spot with the pedals."));

            Migrate();
        }

        /// <summary>Resets the values whose defaults changed since the config file was written.</summary>
        private static void Migrate()
        {
            if (ConfigVersion.Value >= CurrentConfigVersion) return;
            if (ConfigVersion.Value < 2)
            {
                // 1.0.0 -> 1.1.0: the angular-acceleration prediction caused stick jitter, and small sideways
                // corrections were too gentle (wings kept level up to 2 deg, weak rudder).
                Reset(AngularAccelWeight);
                Reset(YawGain);
                Reset(PitchDamping);
                Reset(YawDamping);
                Reset(BankStartAngle);
                Reset(BankFullAngle);
                Reset(RudderLargeAngleFactor);
            }
            if (ConfigVersion.Value < 3)
            {
                // 1.1.0 -> 1.2.0: RollGain now means roll RATE per rad of roll error (was stick per rad), ground
                // steering asks for a yaw rate instead of deflecting the nose wheel by the error.
                Reset(RollGain);
                Reset(GroundYawGain);
            }
            if (ConfigVersion.Value < 4)
            {
                // 1.2.0 -> 1.3.0: the ground guard held ~30 m (players fly at 10 m and below to stay under radar
                // missiles), and helicopters now have their own instructor and use it by default.
                Reset(GroundClearance);
                Reset(GroundReactionTime);
                Reset(GroundMargin);
                Reset(RotorcraftMouseAim);
            }
            if (ConfigVersion.Value < 5)
            {
                // 1.5.1 -> 1.5.2: the status text is off by default (players asked for a way to remove it, and it
                // sat on the corner of the game's map); whoever wants it turns it on again and it stays on.
                Reset(ShowStatus);
            }
            ConfigVersion.Value = CurrentConfigVersion;
        }

        private static void Reset<T>(ConfigEntry<T> e)
        {
            e.Value = (T)e.DefaultValue;
        }

        /// <summary>Copies the instructor tuning into <paramref name="p"/> (AoALimit is set by the caller).</summary>
        public static void CopyTo(InstructorParams p)
        {
            p.LeadTime = LeadTime.Value;
            p.PredictionSteps = PredictionSteps.Value;
            p.AngularAccelWeight = AngularAccelWeight.Value;
            p.RateFilterTime = RateFilterTime.Value;
            p.AimLeadTime = AimLeadTime.Value;
            p.AimPersistence = AimPersistence.Value;
            p.SpeedScheduling = SpeedScheduling.Value;
            p.PitchGain = PitchGain.Value;
            p.YawGain = YawGain.Value;
            p.PitchDamping = PitchDamping.Value;
            p.YawDamping = YawDamping.Value;
            p.TurnGain = TurnGain.Value;
            p.AimRateFeedForward = AimRateFeedForward.Value;
            p.MaxTurnG = MaxTurnG.Value;
            p.FineAimAngle = FineAimAngle.Value;
            p.TurnSpeedCap = TurnSpeedCap.Value;
            p.RollGain = RollGain.Value;
            p.RollAuthority = RollAuthority.Value;
            p.RollStopMargin = RollStopMargin.Value;
            p.RollLagTime = RollLagTime.Value;
            p.RollRateTau = RollRateTau.Value;
            p.PitchLeadFbw = PitchLeadFbw.Value;
            p.PitchSmoothing = PitchSmoothing.Value;
            p.WingtipClearance = WingtipClearance.Value;
            p.SlowRollBankLimit = SlowRollBankLimit.Value;
            p.BankStartAngle = BankStartAngle.Value;
            p.BankFullAngle = Mathf.Max(BankFullAngle.Value, BankStartAngle.Value + 0.5f);
            p.MaxPush = MaxPush.Value;
            p.PushAngle = PushAngle.Value;
            p.PushRollLimit = PushRollLimit.Value;
            p.RudderLargeAngleFactor = RudderLargeAngleFactor.Value;
            p.RudderMaxError = RudderMaxError.Value;
            p.GroundYawGain = GroundYawGain.Value;
            p.GroundYawRateMax = GroundYawRateMax.Value;
            p.GroundSteerGain = GroundSteerGain.Value;
            p.GroundYawSmoothing = GroundYawSmoothing.Value;
            p.ManualPitchHoldsBank = ManualPitchHoldsBank.Value;
            p.PitchRateSlew = PitchRateSlew.Value;
            p.PitchBrake = PitchBrake.Value;
            p.AoAHoldGain = AoAHoldGain.Value;
            p.GroundAvoidance = GroundAvoidance.Value;
            p.GroundClearance = GroundClearance.Value;
            p.GroundPullG = GroundPullG.Value;
            p.GroundReactionTime = GroundReactionTime.Value;
            p.GroundMargin = GroundMargin.Value;
            p.GroundPullUpDeg = GroundPullUpDeg.Value;
        }

        /// <summary>Copies the helicopter instructor tuning into <paramref name="p"/>.</summary>
        public static void CopyTo(HeloParams p)
        {
            p.MaxPitchDown = HeloMaxPitchDown.Value;
            p.MaxPitchUp = HeloMaxPitchUp.Value;
            p.MaxBank = HeloMaxBank.Value;
            p.TurnRate = HeloTurnRate.Value;
            p.HeadingGain = HeloHeadingGain.Value;
            p.AttitudeGain = HeloAttitudeGain.Value;
            p.CoordinatedSpeed = HeloCoordinatedSpeed.Value;
            p.TrackGain = HeloTrackGain.Value;
            p.AttitudeLead = HeloAttitudeLead.Value;
        }
    }
}
