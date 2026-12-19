// Settings.cs - BepInEx config entries (BepInEx\config\mouseaim.flight.instructor.cfg). Every value is read live,
// so changes made in the ConfigurationManager window (F1) apply immediately.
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
        private const int CurrentConfigVersion = 4;

        // 0. Internal
        public static ConfigEntry<int> ConfigVersion;
        // 1. General
        public static ConfigEntry<bool> EnabledOnStart;
        public static ConfigEntry<KeyboardShortcut> ToggleKey;
        public static ConfigEntry<bool> FirstPersonMouseAim;
        public static ConfigEntry<bool> HoldAimInOtherViews;
        public static ConfigEntry<bool> RotorcraftMouseAim;
        // 2. View
        public static ConfigEntry<KeyboardShortcut> ThirdPersonKey;
        public static ConfigEntry<bool> ThirdPersonGameHud;
        public static ConfigEntry<HudLayout> ThirdPersonHudLayout;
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
        public static ConfigEntry<float> MouseSensitivity;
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
        public static ConfigEntry<float> ManualOverrideDeadzone, PitchRateSlew;
        public static ConfigEntry<bool> ManualPitchHoldsBank;
        // 7. Protection
        public static ConfigEntry<AoAProtectionMode> AoAProtection;
        public static ConfigEntry<float> AoALimit, AoAHoldGain;
        public static ConfigEntry<bool> GroundAvoidance;
        public static ConfigEntry<float> GroundClearance, GroundPullG, GroundReactionTime, GroundMargin, GroundPullUpDeg;
        public static ConfigEntry<float> GroundAimYieldDistance;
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

            ConfigVersion = c.Bind(Z, "ConfigVersion", 1, "配置版本，用于升级时重置改过默认值的参数。不要手动修改。");

            EnabledOnStart = c.Bind(G, "EnabledOnStart", true,
                "进入游戏时飞控就处于“鼠标指引员”模式（战雷式鼠标瞄准）。运行中用 ToggleKey 切换。");
            ToggleKey = c.Bind(G, "ToggleKey", new KeyboardShortcut(KeyCode.I),
                "切换飞控：鼠标指引员 ⇄ 原版飞控（键盘/摇杆直接操纵，游戏自己的电传照常工作）。视角不受影响。");
            FirstPersonMouseAim = c.Bind(G, "FirstPersonMouseAim", true,
                "指引员模式下，座舱（第一人称）视角也用鼠标瞄准：视线跟着鼠标走，飞机跟着视线飞。关掉则座舱视角用原版鼠标看。");
            HoldAimInOtherViews = c.Bind(G, "HoldAimInOtherViews", true,
                "指引员模式下切到游戏原版视角（L 键的外部视角、TV 视角等）时，飞机继续飞向最后的瞄准方向（相当于自由视角）。关掉则那些视角里交还原版飞控。");
            RotorcraftMouseAim = c.Bind(G, "RotorcraftMouseAim", true,
                "直升机也用鼠标指引员（同战雷的直升机鼠标瞄准）：鼠标指方向，指引员操纵周期变距和脚舵——机头转向瞄准方位，并按瞄准仰角俯仰（低头前飞、抬头减速）；总距（油门）仍由你控制。调参见“8. Helicopter”。");

            ThirdPersonKey = c.Bind(V, "ThirdPersonKey", new KeyboardShortcut(KeyCode.F5),
                "进入 / 退出战雷式第三人称视角（带游戏 HUD 与小地图）。退出时回到进入前的视角。游戏自己的“切换视角”（L）在此视角下回到座舱。");
            ThirdPersonGameHud = c.Bind(V, "ThirdPersonGameHud", true,
                "第三人称视角里显示游戏自己的飞行 HUD（高度、速度、过载、航向、武器与弹药、对抗措施与数量、告警、目标框等）。游戏 0.35 起默认的座舱投影 HUD 只在座舱视角里绘制，所以进入本视角时会自动切到游戏的经典屏幕 HUD，退出时切回；关掉本项则不切换，本视角里也就没有游戏 HUD。在地面出生后要等座舱开机流程（第一次动油门时开始）走完，本视角里才会出现游戏 HUD。");
            ThirdPersonHudLayout = c.Bind(V, "ThirdPersonHudLayout", HudLayout.Fixed,
                "第三人称视角里游戏 HUD 的摆放。Fixed = 固定在屏幕中央且始终正立（机动时也看得清；游戏的机头符号隐藏，改由模组的机头十字标出机头；选中机炮时不画机头十字，由游戏的机炮准星标出机头）；Upright = 跟随机头位置但不随飞机滚转；Stock = 与游戏一致（跟随机头并随飞机滚转）。");
            ThirdPersonGEffects = c.Bind(V, "ThirdPersonGEffects", true,
                "第三人称视角里也显示游戏座舱里的过载效果：过载过大、血压下降时画面逐渐变暗、视野收窄、褪色、声音发闷，而不是毫无预兆地突然黑屏。");
            ThirdPersonMinimap = c.Bind(V, "ThirdPersonMinimap", true,
                "第三人称视角里显示小地图（含雷达接触与威胁范围）。");
            FreeLookKey = c.Bind(V, "FreeLookKey", new KeyboardShortcut(KeyCode.LeftAlt),
                "按住 = 自由视角：飞行方向锁定不变，鼠标只转镜头环视；松开后镜头回到瞄准方向（同战雷的“自由视角”）。");
            FreeLookUsesGameBinding = c.Bind(V, "FreeLookUsesGameBinding", true,
                "游戏控制设置里的“Free Look”按键也能触发自由视角。");
            ViewLockKey = c.Bind(V, "ViewLockKey", new KeyboardShortcut(KeyCode.H),
                "固定视角：镜头不再跟随鼠标转动，鼠标改为在画面内移动瞄准圈，飞机照样飞向瞄准圈。");
            ViewLockHold = c.Bind(V, "ViewLockHold", false,
                "true = 按住固定；false = 按一下切换固定/解除。");
            ViewLock = c.Bind(V, "ViewLockMode", ViewLockMode.Aircraft,
                "固定视角时镜头固定在哪里。Aircraft = 相对飞机固定（随机身转动，类似追尾镜头）；World = 朝向固定在世界空间。");
            CenterRecentersAim = c.Bind(V, "CenterRecentersAim", true,
                "游戏的“Center”（视角回中）键把瞄准方向重置到机头当前指向（原版飞控时把镜头转回机头方向）。");

            Mouse = c.Bind(M, "MouseSource", MouseSource.Unity,
                "Unity = 直接读取鼠标位移（与帧率无关，推荐）；GameBinding = 读取游戏绑定的 Pan View / Tilt View 轴（与原版镜头手感一致，也能用摇杆帽控制瞄准）。");
            MouseSensitivity = F(c, M, "Sensitivity", 1f, 0.1f, 5f, "鼠标灵敏度倍数。");
            InvertMouseY = c.Bind(M, "InvertY", false, "上下反转（在游戏自身的“视角俯仰反转”之外再反转一次）。");

            CameraDistance = F(c, C, "ThirdPersonDistance", 1f, 0.3f, 4f, "第三人称镜头距离倍数。鼠标滚轮 / 游戏缩放键可在飞行中实时调节。");
            CameraHeight = F(c, C, "ThirdPersonHeight", 0.18f, 0f, 0.6f, "第三人称镜头高出瞄准线的比例，越大飞机在画面里越靠下。");
            CameraSmoothing = F(c, C, "ThirdPersonSmoothing", 10f, 1f, 40f, "第三人称镜头追随瞄准方向的速度，越大越跟手。");
            FirstPersonSmoothing = F(c, C, "FirstPersonSmoothing", 14f, 1f, 40f, "第一人称视线追随瞄准方向的速度。");
            LookReturnDelay = F(c, C, "LookReturnDelay", 1.5f, 0.2f, 10f,
                "原版飞控 + 第三人称时，鼠标环视停止多少秒后镜头自动回到飞机后方（按住自由视角键可保持）。");

            ShowMarkers = c.Bind(H, "ShowMarkers", true, "显示瞄准圈（你要飞去的方向）和机头十字（飞机当前指向）。");
            NoseCrossWithGameHud = c.Bind(H, "NoseCrossWithGameHud", false,
                "游戏 HUD 显示时也画机头十字。默认不画：游戏 HUD 的中心（水线符号）已经标出机头方向。第三人称 HUD 为 Fixed 布局时水线符号隐藏，机头十字总会画出。选中机炮时例外（本项打开时也一样）：游戏的机炮准星已经标出机头，机头十字不画，免得把它挡住。");
            ShowStatus = c.Bind(H, "ShowStatus", true, "显示状态：飞控模式 / 视角 / 自由视角 / 固定视角 / 手动接管 / 防撞地。");
            StatusCorner = c.Bind(H, "StatusCorner", ScreenCorner.BottomLeft, "状态文字所在的屏幕角落。");
            MarkerScale = F(c, H, "MarkerScale", 1f, 0.5f, 3f, "标记大小倍数（按 1080p 计）。");
            AimColor = c.Bind(H, "AimColor", "#FFFFFFD9", "瞄准圈颜色（HTML 格式 #RRGGBBAA）。");
            NoseColor = c.Bind(H, "NoseColor", "#8CFF8CE6", "机头十字颜色（HTML 格式 #RRGGBBAA）。");
            DebugOverlay = c.Bind(H, "DebugOverlay", false, "显示指引员内部数值（偏差角、滚转误差、三轴输出、迎角、增益缩放等），调参用。");
            RecorderKey = c.Bind(H, "RecorderKey", new KeyboardShortcut(KeyCode.F10),
                "把最近 60 秒的飞行数据（姿态、角速度、指引员与手动输入、电传输出）存成 CSV，存到 BepInEx\\MouseAimFlight\\。遇到抖动、迟钝时按一下，把文件发给作者调参用。");

            LeadTime = F(c, I, "LeadTime", 0.25f, 0f, 1f,
                "预测时长（秒），即专利流程 303A 的 NumberOfSteps×步长：先用当前角速度推算这么久之后的姿态，再按那个姿态算舵量。越大越稳、越迟钝。");
            PredictionSteps = c.Bind(I, "PredictionSteps", 4, new ConfigDescription("预测积分步数（专利 403 循环次数）。", new AcceptableValueRange<int>(1, 16)));
            AngularAccelWeight = F(c, I, "AngularAccelWeight", 0f, 0f, 1f,
                "预测时计入的角加速度比例（专利 408 步）。默认 0：角加速度是二阶导数，射击后坐力、抖振都会被放大成杆量抖动。");
            RateFilterTime = F(c, I, "RateFilterTime", 0.06f, 0f, 0.3f, "对测得的角速度做低通滤波的时间常数（秒），抑制物理抖动和后坐力引起的杆量抖动。");
            AimLeadTime = F(c, I, "AimLeadTime", 0.3f, 0f, 1f,
                "瞄准前馈（秒）：按你移动鼠标的速度把瞄准点向前外推这么久，跟踪横向移动的目标时不再“追着跑”。0 = 关闭。");
            AimPersistence = F(c, I, "AimPersistence", 0.5f, 0f, 2f,
                "瞄准外推和坡度前馈只跟随持续约这么多秒的鼠标移动：稳定跟踪移动目标时不变，短促地拨一下鼠标（0.1–0.3 秒）几乎不再被当成目标在移动，飞机不会因此先冲过头再拉回来。越大越平稳、跟踪起步越慢。0 = 关闭（1.3.3 及以前的行为）。");
            SpeedScheduling = c.Bind(I, "SpeedScheduling", true,
                "按速度调整增益：超过角速度最佳速度后游戏的滚转变成直接副翼（降低滚转增益防止晃动），电传俯仰是过载指令（高速时提高俯仰增益保持跟手）。");
            PitchGain = F(c, I, "PitchGain", 4f, 0.5f, 15f, "俯仰增益：每弧度偏差给多少杆量（专利 406 步的 ElevatorCoefficient）。");
            YawGain = F(c, I, "YawGain", 3f, 0f, 10f, "方向舵增益（专利 407 步的 RudderCoefficient），小角度横向修正主要靠它。");
            PitchDamping = F(c, I, "PitchDamping", 0.05f, 0f, 1f, "按俯仰角速度额外加的阻尼（预测之外）。飞机上下点头时加大。");
            YawDamping = F(c, I, "YawDamping", 0.2f, 0f, 2f, "按偏航角速度额外加的阻尼。");
            TurnGain = F(c, I, "TurnGain", 0.6f, 0.1f, 3f,
                "压坡度多少由“升力向量律”决定：偏差 × TurnGain（1/秒）= 想要的转弯角速度，乘速度得到想要的加速度，再加上重力，飞机滚转到升力指向这个合成方向。小偏差 → 小坡度的协调转弯，大偏差 → 压大坡度拉杆，没有偏差 → 机翼水平，全程连续，没有会来回切换的阈值。加大则横向修正更积极（坡度更大）。");
            AimRateFeedForward = F(c, I, "AimRateFeedForward", 1f, 0f, 1.5f,
                "跟踪前馈：把你移动瞄准圈的横向速度直接换算成需要的坡度（跟踪横向移动的目标时不再落后）。快速甩鼠标不算跟踪，只计入最多 10°/s、1.5 g。");
            MaxTurnG = F(c, I, "MaxTurnG", 6f, 2f, 9f, "选择坡度时假定的最大转弯过载（g）。");
            FineAimAngle = F(c, I, "FineAimAngle", 3f, 0f, 10f,
                "精确瞄准区（度）：偏差小于此值时，横向修正主要交给方向舵和俯仰，坡度、瞄准前馈和外推随偏差逐渐加入。高速俯冲攻击时小幅修正瞄准点不会让飞机左右摇摆。越大越稳，跟踪横向移动目标越慢。0 = 关闭。");
            TurnSpeedCap = F(c, I, "TurnSpeedCap", 1.2f, 0f, 3f,
                "速度上限（角速度最佳速度的倍数）：超过此速度后，偏差和瞄准前馈要求的横向加速度不再随速度增大（高速时同样的偏差不会要求越来越大的坡度）。0 = 不限制。");
            RollGain = F(c, I, "RollGain", 1.8f, 0.2f, 6f,
                "滚转响应：每弧度滚转误差要求的滚转角速度（1/秒，按角速度最佳速度时的动压计）。实际值随动压缩放：低速时游戏的滚转响应很慢，增益随之降低，避免起飞后左右摇晃。");
            RollAuthority = F(c, I, "RollAuthority", 5f, 0.5f, 30f,
                "副翼满偏时的滚转角加速度（rad/s²，按角速度最佳速度时的动压计，F-4E 飞行记录拟合值约为 5）。用来提前收杆，让滚转在目标坡度处停住而不冲过头。开启 LearnRollAuthority 时会在飞行中自动估计。");
            LearnRollAuthority = c.Bind(I, "LearnRollAuthority", true,
                "飞行中根据舵面指令与滚转响应自动估计每架飞机的滚转能力和气动滚转阻尼，据此算出压杆量和提前收杆的时机。阻尼大、电传滚转回路弱的飞机（如 PB-22）滚转很慢，学到后会给足压杆量。");
            RollStopMargin = F(c, I, "RollStopMargin", 0.7f, 0.3f, 1f, "估算刹住滚转时假定可用的滚转能力比例，越小越早收杆。");
            RollLagTime = F(c, I, "RollLagTime", 0.12f, 0f, 0.4f, "从压杆到滚转加速度出现的延迟（秒）。");
            RollRateTau = F(c, I, "RollRateTau", 0.5f, 0.05f, 1.5f,
                "高速时（电传的滚转角速度回路随动压减弱、几乎变成直接副翼）按学到的滚转响应计算压杆量，在这么多秒内达到要求的滚转角速度。越大越柔和；太小时高速下滚转、方向舵与偏航互相耦合，机头会左右来回摆。");
            PitchLeadFbw = F(c, I, "PitchLeadFbw", 0.1f, 0f, 0.5f,
                "有电传的飞机高速时（从角速度最佳速度起逐渐生效，1.4 倍时完全生效）俯仰只往前预判这么多秒：电传本身就在稳定俯仰角速度，预判过长会叠加过多的俯仰角速度反馈，尾翼会以电传自己的频率来回抖。0 = 旧行为（与 LeadTime 相同）。");
            PitchSmoothing = F(c, I, "PitchSmoothing", 0.05f, 0f, 0.3f, "有电传的飞机高速时（同上）俯仰杆量的平滑时间（秒），滤掉高频抖动。0 = 不平滑。");
            WingtipClearance = F(c, I, "WingtipClearance", 1.5f, 0f, 10f,
                "贴地时下侧翼尖至少保留的离地高度（米）：按翼展算出此高度下的最大坡度，离地越高允许越大，高过半翼展后不再限制。0 = 不限制。");
            SlowRollBankLimit = c.Bind(I, "SlowRollBankLimit", true,
                "滚转慢的飞机（满杆不到约 85°/s）在瞄准点接近地平线时，坡度不超过 90°（不为了压低机头而滚过头倒飞拉杆，改由重力压低机头），避免回滚太慢而大量掉高度。瞄准点在地平线以下很多时照常可以滚转倒飞俯冲。");
            BankStartAngle = F(c, I, "BankStartAngle", 1f, 0f, 30f,
                "偏差角小于此值时方向舵和推杆按小角度设置工作（精确瞄准）；与 BankFullAngle 之间过渡到大角度设置。");
            BankFullAngle = F(c, I, "BankFullAngle", 7f, 1f, 60f,
                "偏差角大于此值时方向舵按 RudderLargeAngleFactor 减弱、推杆量按大角度设置。");
            MaxPush = F(c, I, "MaxPush", 0.4f, 0f, 1f, "最大推杆量（负过载）。0 = 永远滚转后拉杆。");
            PushAngle = F(c, I, "PushAngle", 25f, 0f, 90f, "目标在机头下方且偏差小于此角度时用推杆压机头，否则先滚转再拉杆。");
            PushRollLimit = F(c, I, "PushRollLimit", 35f, 0f, 90f, "只有把目标放到机头正下方所需滚转小于此角度时才推杆。");
            RudderLargeAngleFactor = F(c, I, "RudderLargeAngleFactor", 0.3f, 0f, 1f, "大偏差转弯时保留的方向舵比例。");
            RudderMaxError = F(c, I, "RudderMaxError", 6f, 0f, 45f,
                "方向舵只负责最后几度的精确指向：横向偏差按最多这么多度计算（度）。电传把方向舵当作偏航角速度指令，大偏差转弯时满舵会造成大侧滑。0 = 不限制（旧行为）。");
            GroundYawGain = F(c, I, "GroundYawGain", 1f, 0f, 5f,
                "地面滑跑：每弧度航向偏差要求的偏航角速度（1/秒）。只用当前航向，不做预测，避免前轮来回摆。");
            GroundYawRateMax = F(c, I, "GroundYawRateMax", 0.3f, 0.05f, 1f, "地面滑跑时要求的最大偏航角速度（rad/s，0.3 ≈ 17°/s）。");
            GroundSteerGain = F(c, I, "GroundSteerGain", 2f, 0f, 10f, "地面上电传不工作的飞机：每 rad/s 偏航角速度误差给多少方向舵。");
            GroundYawSmoothing = F(c, I, "GroundYawSmoothing", 0.15f, 0f, 1f, "地面转向指令的平滑时间（秒）。");
            ManualOverrideDeadzone = F(c, I, "ManualOverrideDeadzone", 0.15f, 0.02f, 0.9f,
                "键盘/摇杆的俯仰、滚转、偏航输入超过此值时接管对应的轴（与战雷相同），松开后指引员接回。摇杆回中有漂移时调大。");
            ManualPitchHoldsBank = c.Bind(I, "ManualPitchHoldsBank", true,
                "你自己用键盘/摇杆拉杆或推杆时，机头接近或越过瞄准点后保持当前坡度（飞机沿原来的方向继续转），不再只靠滚转去追瞄准点；瞄准点还在前方较远处时照常滚转对准。松开按键后指引员接回俯仰。关掉 = 1.3.4 及以前的行为（按住拉杆越过瞄准点后飞机会绕着瞄准点连续滚转）。");
            PitchRateSlew = F(c, I, "PitchRateSlew", 1.2f, 0f, 5f,
                "俯仰指令的变化率上限（按电传的俯仰角速度指令计，rad/s²）。游戏的电传驱动升降舵的速度有限，俯仰指令突变会让实际俯仰角速度冲过头、机头上下摆。0 = 不限制。");

            AoAProtection = c.Bind(P, "AoAProtection", AoAProtectionMode.Auto,
                "迎角保护。Auto = 有电传的飞机按它自己电传的迎角限制（alphaLimiter，如 PB-22 为 15°、F-4E 为 27°）收住拉杆——游戏的迎角限制器很软，满杆仍会拉过头导致失速滚转；没有电传的飞机按 AoALimit。On = 总是按 AoALimit；Off = 关闭。");
            AoALimit = F(c, P, "AoALimit", 18f, 5f, 40f, "迎角上限（度）。");
            AoAHoldGain = F(c, P, "AoAHoldGain", 2.5f, 0.5f, 6f,
                "迎角保护的力度（1/秒）：迎角每低于上限 1°，允许的俯仰角速度比飞行轨迹自身的转弯角速度多这么多度/秒；到达上限时机头只随轨迹转，迎角保持不变。越小越早、越柔和地收杆；过大会在上限附近上下点头。");
            GroundAvoidance = c.Bind(P, "GroundAvoidance", true,
                "防撞地：按雷达高度和速度算出仍能安全改出的最陡俯冲角，把瞄准方向抬到它之上，防止转弯掉高度等非本意的下沉撞地。瞄准点本身落在附近地面上时（攻击地面目标、开无人机撞目标）不干预，见 GroundAimYieldDistance。放下起落架时自动停用（方便降落）。");
            GroundClearance = F(c, P, "GroundClearance", 5f, 0f, 300f, "防撞地保留的最低离地高度（米）。贴地飞行躲雷达弹时可以再调低。");
            GroundPullG = F(c, P, "GroundPullG", 4f, 2f, 9f, "估算改出弧线所用的过载（g），越小越保守。");
            GroundReactionTime = F(c, P, "GroundReactionTime", 1f, 0f, 5f, "估算中滚转改平、建立俯仰角速度所需的时间（秒）。越大越早拉起。");
            GroundMargin = F(c, P, "GroundMargin", 1.5f, 1f, 5f, "改出高度的安全系数。越大越早拉起。");
            GroundPullUpDeg = F(c, P, "GroundPullUpDeg", 8f, 0f, 30f, "低于保留高度时要求的爬升角（度）。");
            GroundAimYieldDistance = F(c, P, "GroundAimYieldDistance", 3000f, 0f, 20000f,
                "瞄准线在这个距离（米）以内碰到地面时，认为你就是要飞向地面那一点（对地攻击、开无人机撞目标），防撞地不干预，飞机会一直飞到瞄准点（同战雷）。瞄准点在地平线上或更远时防撞地照常工作。0 = 总是干预（旧行为）。");
            GLocProtection = c.Bind(P, "GLocProtection", true,
                "防黑视：按游戏的血压模型，血压开始下降时限制指引员的拉杆过载，避免飞行员昏迷失控（过载由指引员决定，所以由它来避免黑视）。手动按键/摇杆拉杆不受限制。");

            HeloMaxPitchDown = F(c, R, "MaxPitchDown", 30f, 5f, 60f, "瞄准点在下方时机头最多低头多少度（直升机靠低头前飞，也用来让机炮/火箭对准地面目标）。");
            HeloMaxPitchUp = F(c, R, "MaxPitchUp", 20f, 5f, 45f, "瞄准点在上方时机头最多抬头多少度（抬头减速）。");
            HeloMaxBank = F(c, R, "MaxBank", 35f, 5f, 70f, "有速度时转弯的最大坡度（度）。");
            HeloTurnRate = F(c, R, "TurnRate", 45f, 5f, 120f, "悬停时最大转向角速度（度/秒）；有速度时受坡度限制。");
            HeloHeadingGain = F(c, R, "HeadingGain", 1.5f, 0.2f, 5f, "悬停 / 低速时：每弧度航向偏差要求的转向角速度（1/秒，脚舵原地转向）。");
            HeloTrackGain = F(c, R, "TrackGain", 0.8f, 0.2f, 3f,
                "前飞时：每弧度航迹（速度方向）偏差要求的航迹转向角速度（1/秒），据此压坡度；脚舵让机头跟上航迹。越大转向越快，过大会左右摇。");
            HeloAttitudeGain = F(c, R, "AttitudeGain", 3f, 0.5f, 8f, "每弧度俯仰/坡度偏差要求的角速度（1/秒），越大越跟手，过大会晃。");
            HeloAttitudeLead = F(c, R, "AttitudeLead", 0.2f, 0f, 0.6f, "按当前角速度往前预判多少秒的姿态来算偏差（秒），抑制俯仰/坡度冲过头。");
            HeloCoordinatedSpeed = F(c, R, "CoordinatedSpeed", 35f, 10f, 100f, "从这个前飞速度（米/秒）起像固定翼一样压坡度协调转弯；低于其三分之一时只用脚舵原地转向。");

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
            p.AoAHoldGain = AoAHoldGain.Value;
            p.GroundAvoidance = GroundAvoidance.Value;
            p.GroundClearance = GroundClearance.Value;
            p.GroundPullG = GroundPullG.Value;
            p.GroundReactionTime = GroundReactionTime.Value;
            p.GroundMargin = GroundMargin.Value;
            p.GroundPullUpDeg = GroundPullUpDeg.Value;
            p.GroundAimYieldDistance = GroundAimYieldDistance.Value;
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
