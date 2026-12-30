using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using WinTimer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("空格键模拟器")]
[assembly: System.Reflection.AssemblyProduct("空格键模拟器")]
[assembly: System.Reflection.AssemblyDescription("自动连发空格键的小工具")]
[assembly: System.Reflection.AssemblyVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("V1.4")]

namespace SpaceSimulator
{
    // ======================= 版本信息 =======================

    internal static class AppInfo
    {
        public const string Version = "1.4";
        public const string Display = "V1.4";
    }
    // ======================= 原生调用 =======================

    internal static class Native
    {
        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_SCANCODE = 0x0008;
        public const ushort VK_SPACE = 0x20;
        public const ushort SCAN_SPACE = 0x39;
        public const int VK_F8 = 0x77;
        public const int VK_F9 = 0x78;

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        /// <summary>自检开关：true 时只跑计时逻辑，不真的敲键盘（正式运行恒为 false）。</summary>
        public static bool DryRun = false;

        private static INPUT MakeKey(bool isDown, bool scanMode)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.U.ki = new KEYBDINPUT();
            if (scanMode)
            {
                inp.U.ki.wVk = 0;
                inp.U.ki.wScan = SCAN_SPACE;
                inp.U.ki.dwFlags = KEYEVENTF_SCANCODE;
            }
            else
            {
                inp.U.ki.wVk = VK_SPACE;
                inp.U.ki.wScan = 0;
                inp.U.ki.dwFlags = 0;
            }
            if (!isDown) inp.U.ki.dwFlags |= KEYEVENTF_KEYUP;
            inp.U.ki.time = 0;
            inp.U.ki.dwExtraInfo = IntPtr.Zero;
            return inp;
        }

        /// <summary>按下 -> 保持 holdMs -> 抬起，返回是否发送成功。</summary>
        public static bool SendSpace(int holdMs, bool scanMode)
        {
            if (DryRun) return true;   // 离屏自检用：只跑计时逻辑，不真敲键盘
            INPUT[] down = new INPUT[] { MakeKey(true, scanMode) };
            INPUT[] up = new INPUT[] { MakeKey(false, scanMode) };
            int size = Marshal.SizeOf(typeof(INPUT));
            uint a = SendInput(1, down, size);
            if (holdMs > 0) Thread.Sleep(holdMs);
            uint b = SendInput(1, up, size);
            return a == 1 && b == 1;
        }

        public static bool IsDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public static void DragWindow(IntPtr handle)
        {
            ReleaseCapture();
            SendMessage(handle, 0xA1 /*WM_NCLBUTTONDOWN*/, 0x2 /*HTCAPTION*/, 0);
        }
    }

    // ======================= 毛玻璃（系统亚克力） =======================

    internal static class Glass
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinCompAttrData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WinCompAttrData data);

        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_DISABLED = 0;
        private const int ACCENT_BLURBEHIND = 3;
        private const int ACCENT_ACRYLICBLURBEHIND = 4;

        /// <summary>给窗口加上亚克力/模糊背景。tint 的 Alpha 决定染色浓度。</summary>
        public static bool Apply(IntPtr hwnd, Color tint, bool acrylic)
        {
            try
            {
                AccentPolicy p = new AccentPolicy();
                p.AccentState = acrylic ? ACCENT_ACRYLICBLURBEHIND : ACCENT_BLURBEHIND;
                p.AccentFlags = 2;
                // GradientColor 是 ABGR 顺序
                p.GradientColor = (tint.A << 24) | (tint.B << 16) | (tint.G << 8) | tint.R;
                return Push(hwnd, p);
            }
            catch { return false; }
        }

        public static void Clear(IntPtr hwnd)
        {
            try
            {
                AccentPolicy p = new AccentPolicy();
                p.AccentState = ACCENT_DISABLED;
                Push(hwnd, p);
            }
            catch { }
        }

        private static bool Push(IntPtr hwnd, AccentPolicy policy)
        {
            int size = Marshal.SizeOf(typeof(AccentPolicy));
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, buf, false);
                WinCompAttrData d = new WinCompAttrData();
                d.Attribute = WCA_ACCENT_POLICY;
                d.Data = buf;
                d.SizeOfData = size;
                return SetWindowCompositionAttribute(hwnd, ref d) != 0;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }

    // ======================= 画图与主题 =======================

    internal static class Gfx
    {
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>只有上面两个角是圆的（用于顶部标题条）。</summary>
        public static GraphicsPath TopRound(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            p.CloseFigure();
            return p;
        }

        /// <summary>很轻的投影，模拟浮起的卡片。</summary>
        public static void Shadow(Graphics g, RectangleF r, float rad, int strength)
        {
            for (int i = 4; i >= 1; i--)
            {
                using (GraphicsPath p = Round(new RectangleF(r.X - i, r.Y + i * 1.2f, r.Width + i * 2, r.Height + i * 2), rad + i))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(Math.Max(3, strength / (i * 2)), 60, 80, 120)))
                    g.FillPath(b, p);
            }
        }

        public static void FillRound(Graphics g, Brush b, RectangleF r, float rad)
        {
            using (GraphicsPath p = Round(r, rad)) g.FillPath(b, p);
        }

        /// <summary>色相旋转 + 明度微调，用来从主色派生出渐变第二色。</summary>
        public static Color Shift(Color c, float hueDeg, float lightAdd)
        {
            float h, s, l;
            ToHsl(c, out h, out s, out l);
            h = (h + hueDeg) % 360f;
            if (h < 0f) h += 360f;
            l = Math.Max(0.08f, Math.Min(0.94f, l + lightAdd));
            return FromHsl(h, s, l);
        }

        public static void ToHsl(Color c, out float h, out float s, out float l)
        {
            float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2f;
            if (Math.Abs(max - min) < 0.0001f) { h = 0f; s = 0f; return; }
            float d = max - min;
            s = l > 0.5f ? d / (2f - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6f : 0f);
            else if (max == g) h = (b - r) / d + 2f;
            else h = (r - g) / d + 4f;
            h *= 60f;
        }

        public static Color FromHsl(float h, float s, float l)
        {
            if (s <= 0f) { int v = (int)Math.Round(l * 255f); return Color.FromArgb(v, v, v); }
            float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
            float p = 2f * l - q;
            return Color.FromArgb(Hue2Rgb(p, q, h / 360f + 1f / 3f),
                                  Hue2Rgb(p, q, h / 360f),
                                  Hue2Rgb(p, q, h / 360f - 1f / 3f));
        }

        private static int Hue2Rgb(float p, float q, float t)
        {
            if (t < 0f) t += 1f;
            if (t > 1f) t -= 1f;
            float v;
            if (t < 1f / 6f) v = p + (q - p) * 6f * t;
            else if (t < 0.5f) v = q;
            else if (t < 2f / 3f) v = p + (q - p) * (2f / 3f - t) * 6f;
            else v = p;
            return (int)Math.Round(Math.Max(0f, Math.Min(1f, v)) * 255f);
        }

        // 保色相提亮：保证颜色在深色玻璃底上足够可读（换任何主题都不会“看不见”）
        public static Color Lift(Color c, float minLum)
        {
            float l = (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;
            if (l >= minLum) return c;
            float t = (minLum - l) / Math.Max(0.02f, 1f - l);
            return Mix(c, Color.White, t);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }
    }

    internal static class Theme
    {
        public static Color Accent1 = Color.FromArgb(74, 126, 255);
        /// <summary>小窗自己的主色，和主窗颜色互不影响。</summary>
        public static Color MiniAccent = Color.FromArgb(74, 126, 255);
        public static Color Accent2 = Color.FromArgb(128, 88, 246);

        // ---- 天气动效主题：一套颜色 + 一层背景动效（雨 / 雾 / 太阳，可用 + 组合）----
        public static string Motion = "none";
        /// <summary>整窗不透明度：普通 1.0；打开「整窗透明」开关后调低，能看见后面的窗口和桌面。</summary>
        public static float GlassAlpha = 1f;
        /// <summary>没有桌面 DC 的离屏渲染（截图工具）里，ClearType 会糊成彩色噪点，这时退回灰度抗锯齿。</summary>
        internal static bool SoftText;
        /// <summary>「整窗透明」分级：0 关 / 1 淡透明（磨砂玻璃）/ 2 真透明（底色和卡片都让开，几乎只剩字和颜色）。</summary>
        public static int GlassLevel;
        /// <summary>「整窗透明」是独立开关，和天气主题互不干扰。</summary>
        public static bool Clear;
        // 雨分四档：毛毛雨 / 小雨 / 中雨 / 大雨；「随机雨」在运行中自己换档
        public static readonly string[] WeatherNames = { "毛毛雨", "小雨", "中雨", "大雨", "随机雨", "雾", "太阳", "雨 · 雾", "雾 · 阳光", "雨 · 阳光" };
        public static readonly string[] WeatherKinds = { "rain1", "rain2", "rain3", "rain4", "rain?", "fog", "sun", "rain3+fog", "fog+sun", "rain3+sun" };
        // 每套天气主题的主色（天气本身着色）/ 辅色（界面冷暖）
        public static readonly Color[] WeatherA =
        {
            Color.FromArgb(96, 126, 146), Color.FromArgb(74, 110, 136), Color.FromArgb(56, 94, 120), Color.FromArgb(40, 70, 94),
            Color.FromArgb(58, 96, 122),
            Color.FromArgb(106, 132, 140), Color.FromArgb(194, 138, 60),
            Color.FromArgb(70, 102, 118), Color.FromArgb(136, 142, 124), Color.FromArgb(94, 122, 144)
        };
        public static readonly Color[] WeatherB =
        {
            Color.FromArgb(241, 246, 250), Color.FromArgb(236, 243, 249), Color.FromArgb(231, 241, 248), Color.FromArgb(220, 232, 242),
            Color.FromArgb(230, 240, 247),
            Color.FromArgb(237, 242, 244), Color.FromArgb(255, 243, 217),
            Color.FromArgb(233, 240, 244), Color.FromArgb(246, 242, 230), Color.FromArgb(252, 240, 223)
        };
        /// <summary>随机雨：当前这档是随手挑的，隔一阵还要再换。</summary>
        public static bool RainRandom;

        // 雾分三档：1 薄雾 / 2 雾 / 3 浓雾；0 代表没雾
        public static int FogLevel = 2;
        public static readonly string[] FogNames = { "雾", "薄雾", "雾", "浓雾" };
        /// <summary>雾的浓度系数：薄雾只敢铺一层纱，浓雾要糊住半扇窗。</summary>
        public static float FogK
        {
            get { return FogLevel <= 0 ? 0f : FogLevel == 1 ? 0.50f : FogLevel == 2 ? 1.0f : 1.75f; }
        }

        // 风：连续值，-1 全向左 … 0 无风 … +1 全向右，在「选项」卡片里拖滑杆调
        // 和鼠标模拟器是同一套：基础风 + 五个不成倍数的正弦叠出的阵风，风本身看不见，
        // 只能从雨丝斜度、雾的流向、水汽的倒向看出来
        public static float Wind = 0.35f;

        /// <summary>这一帧真正吹的风：杆在哪，风就多大 —— 只在这个量上下轻轻呼吸一点点，
        /// 不会自己跑到别的方向，也不会比杆更大。无风则一动不动。</summary>
        public static float WindNow(double t)
        {
            float a = Math.Abs(Wind);
            if (a < 0.004f) return 0f;              // 无风就是真无风：雨直着下，雾不飘，一丝都不动
            float tt = (float)t;
            float s1 = 0.5f + 0.5f * (float)Math.Sin(tt * 0.23f + 1.3f);
            float s2 = 0.5f + 0.5f * (float)Math.Sin(tt * 0.61f + 0.4f);
            float k = 0.97f + 0.06f * s1 * (0.55f + 0.45f * s2);   // 0.97 … 1.03 倍：几乎就是杆的位置，只留一丝呼吸
            float v = Wind * k;
            return v > 1f ? 1f : (v < -1f ? -1f : v);
        }

        /// <summary>风的上下分量：正 = 往上托（雨会慢下来、汽窜得快），负 = 往下压。
        /// 不按固定节奏摆——把时间切成不定长的阵风段，段与段之间的方向、力度、长短都是随机的，
        /// 有的段干脆就停着不动，段中间再随机"吹一口"，所以是吹一下、停一下、翻个方向再吹。</summary>
        public static float WindRise(double t)
        {
            float a = Math.Abs(Wind);
            if (a < 0.004f) return 0f;
            float tt = (float)t;
            if (tt < 0f) tt = 0f;
            const float cell = 0.85f;                 // 一个格子的长度，格子会被随机合并成一段
            int gi = (int)(tt / cell);
            if (gi < 0) gi = 0;
            int k = RiseSegStart(gi);                 // 这一段从哪格开始
            int e = RiseSegEnd(k);                    // 到哪格结束
            int pv = k > 0 ? RiseSegStart(k - 1) : 0; // 上一段从哪格开始（用来接得上）
            float L = (e - k + 1) * cell;
            float p = (tt - k * cell) / L;
            if (p < 0f) p = 0f;
            if (p > 1f) p = 1f;

            float from = RiseTarget(pv), to = RiseTarget(k);
            float e2;
            if (Math.Abs(to) > Math.Abs(from)) e2 = (float)Math.Pow(p, 0.55);   // 起风快
            else e2 = (float)Math.Pow(p, 1.65);                                  // 收风慢，像泄掉
            float v = from + (to - from) * e2;

            // 段中间再吹一口：位置、方向、软硬都是随机的，也有整段就不吹的
            if (Gh(k, 59) > 0.42f)
            {
                float bA = (Gh(k, 53) * 2f - 1f) * 0.60f;
                double at = 0.18 + 0.64 * Gh(k, 61);
                double w = 0.07 + 0.15 * Gh(k, 67);
                double d = (p - at) / w;
                v += bA * (float)Math.Exp(-d * d);
            }

            if (v > 1f) v = 1f;
            if (v < -1f) v = -1f;
            return a * 0.66f * v;
        }

        /// <summary>这一格是不是一段的最后一格（随机，所以段落长短不一）。</summary>
        private static bool RiseCellEnd(int i)
        {
            return Gh(i, 41) < 0.55f;
        }

        private static int RiseSegStart(int gi)
        {
            int k = gi, guard = 0;
            while (k > 0 && guard < 80)
            {
                if (RiseCellEnd(k - 1)) break;
                k--; guard++;
            }
            if (k < 0) k = 0;
            return k;
        }

        private static int RiseSegEnd(int k)
        {
            int e = k, guard = 0;
            while (guard < 80 && !RiseCellEnd(e)) { e++; guard++; }
            return e;
        }

        /// <summary>一段阵风的目标值：三成概率就是"停着"，其余按随机方向、随机力度。</summary>
        private static float RiseTarget(int seg)
        {
            if (Gh(seg, 71) < 0.44f) return (Gh(seg, 73) - 0.5f) * 0.10f;
            float mag = (float)Math.Pow(0.30 + 0.70 * Gh(seg, 77), 1.4);
            return (Gh(seg, 79) < 0.5 ? -1f : 1f) * mag;
        }

        private static float Gh(int a, int b)
        {
            unchecked
            {
                uint n = (uint)(a * 1973 + b * 9277 + 26699);
                n ^= n >> 15;
                n *= 2246822519u;
                n ^= n >> 13;
                n *= 3266489917u;
                n ^= n >> 16;
                return (n & 0xffffff) / 16777215f;
            }
        }

        /// <summary>风在面板上怎么写：无风 / → 微风 0.12 / ← 强风 0.86（箭头 = 吹向，数字 = 连续值）。</summary>
        public static string WindText
        {
            get
            {
                float aw = Math.Abs(Wind);
                if (aw < 0.02f) return "无风";
                if (aw > 1f) aw = 1f;
                string lvl = aw < 0.34f ? "微风" : (aw < 0.68f ? "中风" : "强风");
                return (Wind > 0 ? "→ " : "← ") + lvl + " " + aw.ToString("0.00", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>当前雨的档位：1 毛毛雨 / 2 小雨 / 3 中雨 / 4 大雨；0 代表没雨。</summary>
        public static int RainLevel
        {
            get
            {
                if (Motion == null) return 0;
                if (Motion.IndexOf("rain4") >= 0) return 4;
                if (Motion.IndexOf("rain3") >= 0) return 3;
                if (Motion.IndexOf("rain2") >= 0) return 2;
                if (Motion.IndexOf("rain1") >= 0) return 1;
                if (Motion.IndexOf("rain") >= 0) return 3;
                return 0;
            }
        }
        public static bool HasRain { get { return RainLevel > 0; } }
        public static string RainName
        {
            get { return RainLevel == 4 ? "大雨" : RainLevel == 3 ? "中雨" : RainLevel == 2 ? "小雨" : RainLevel == 1 ? "毛毛雨" : ""; }
        }
        /// <summary>透明开关打开时，默认给一套干净的浅色天气色板。</summary>
        public static readonly Color ClearA = Color.FromArgb(118, 146, 166);
        public static readonly Color ClearB = Color.FromArgb(250, 252, 255);

        /// <summary>某个天气效果是否开着。</summary>
        public static bool MotionOn(string k)
        {
            if (string.IsNullOrEmpty(Motion) || Motion == "none") return false;
            return ("+" + Motion + "+").IndexOf("+" + k + "+") >= 0;
        }

        public static void MotionSet(string combo)
        {
            Motion = string.IsNullOrEmpty(combo) ? "none" : combo;
        }

        // 可选主色调（“自己调节颜色”用）：一套整合好的色库，共 89 个
        // 蓝 9 / 青 9 / 绿 9 / 黄橙 9 / 红粉 9 / 紫 9 / 棕灰 9 / 霓虹 9 / 莫兰迪 8 / 国风 9（每行固定 9 格）
        public static readonly Color[] Swatches = new Color[]
        {
            Color.FromArgb(36, 59, 143),   // 单色 深空蓝
            Color.FromArgb(74, 90, 214),   // 单色 藏青
            Color.FromArgb(91, 98, 224),   // 单色 靛蓝
            Color.FromArgb(74, 126, 255),   // 单色 电光蓝
            Color.FromArgb(46, 143, 245),   // 单色 亮蓝
            Color.FromArgb(169, 214, 255),   // 单色 冰蓝
            Color.FromArgb(127, 196, 240),   // 单色 夏日晴空
            Color.FromArgb(22, 41, 79),   // 单色 深海蓝
            Color.FromArgb(16, 24, 52),   // 单色 午夜蓝
            Color.FromArgb(14, 116, 144),   // 单色 深海青
            Color.FromArgb(0, 150, 168),   // 单色 孔雀青
            Color.FromArgb(24, 176, 204),   // 单色 天青
            Color.FromArgb(23, 191, 160),   // 单色 青碧
            Color.FromArgb(72, 198, 182),   // 单色 松石绿
            Color.FromArgb(92, 190, 215),   // 单色 碧蓝
            Color.FromArgb(134, 215, 200),   // 单色 湖水薄荷
            Color.FromArgb(168, 206, 200),   // 单色 瓷青
            Color.FromArgb(132, 162, 158),   // 单色 灰青
            Color.FromArgb(47, 93, 80),   // 单色 松针墨绿
            Color.FromArgb(34, 110, 72),   // 单色 森林绿
            Color.FromArgb(107, 142, 35),   // 单色 苔藓绿
            Color.FromArgb(46, 178, 118),   // 单色 翡翠
            Color.FromArgb(95, 194, 74),   // 单色 草绿
            Color.FromArgb(110, 170, 110),   // 单色 竹青
            Color.FromArgb(146, 168, 130),   // 单色 鼠尾草
            Color.FromArgb(127, 224, 176),   // 单色 薄荷绿
            Color.FromArgb(168, 198, 60),   // 单色 黄绿
            Color.FromArgb(232, 98, 12),   // 单色 南瓜橙
            Color.FromArgb(250, 138, 61),   // 单色 琥珀橙
            Color.FromArgb(234, 152, 100),   // 单色 杏橘
            Color.FromArgb(231, 176, 46),   // 单色 银杏金
            Color.FromArgb(226, 179, 60),   // 单色 金黄
            Color.FromArgb(245, 213, 71),   // 单色 柠檬黄
            Color.FromArgb(222, 190, 140),   // 单色 香槟金
            Color.FromArgb(200, 161, 90),   // 单色 麦穗金褐
            Color.FromArgb(249, 231, 166),   // 单色 奶油黄
            Color.FromArgb(150, 40, 60),   // 单色 酒红
            Color.FromArgb(188, 48, 40),   // 单色 枫叶红
            Color.FromArgb(176, 74, 58),   // 单色 砖红
            Color.FromArgb(242, 96, 78),   // 单色 珊瑚红
            Color.FromArgb(226, 58, 107),   // 单色 玫红
            Color.FromArgb(240, 84, 152),   // 单色 玫瑰粉
            Color.FromArgb(232, 131, 122),   // 单色 珊瑚粉
            Color.FromArgb(217, 161, 154),   // 单色 玫瑰金
            Color.FromArgb(255, 179, 199),   // 单色 桃粉
            Color.FromArgb(72, 40, 96),   // 单色 暗紫
            Color.FromArgb(123, 63, 160),   // 单色 葡萄紫
            Color.FromArgb(110, 78, 122),   // 单色 暮紫
            Color.FromArgb(194, 77, 232),   // 单色 品紫
            Color.FromArgb(138, 92, 246),   // 单色 紫罗兰
            Color.FromArgb(104, 96, 222),   // 单色 兰紫
            Color.FromArgb(150, 62, 116),   // 单色 梅子紫
            Color.FromArgb(195, 165, 240),   // 单色 紫丁香
            Color.FromArgb(188, 158, 196),   // 单色 藕荷
            Color.FromArgb(100, 62, 46),   // 单色 栗壳棕
            Color.FromArgb(150, 82, 46),   // 单色 赭石
            Color.FromArgb(201, 123, 74),   // 单色 焦糖
            Color.FromArgb(186, 160, 132),   // 单色 驼色
            Color.FromArgb(124, 122, 48),   // 单色 橄榄褐
            Color.FromArgb(96, 108, 138),   // 单色 石墨灰
            Color.FromArgb(108, 116, 126),   // 单色 铁灰
            Color.FromArgb(184, 203, 224),   // 单色 霜雪蓝灰
            Color.FromArgb(196, 186, 170),   // 单色 米灰
            Color.FromArgb(0, 229, 255),   // 单色 电光青
            Color.FromArgb(162, 235, 120),   // 单色 荧光绿
            Color.FromArgb(255, 179, 0),   // 单色 金橙
            Color.FromArgb(255, 122, 6),   // 单色 荧光橙
            Color.FromArgb(255, 71, 17),   // 单色 朱红
            Color.FromArgb(255, 14, 67),   // 单色 猩红
            Color.FromArgb(250, 16, 149),   // 单色 洋红
            Color.FromArgb(242, 34, 216),   // 单色 品红
            Color.FromArgb(226, 24, 250),   // 单色 霓虹紫
            Color.FromArgb(74, 90, 110),   // 单色 黛蓝
            Color.FromArgb(122, 144, 168),   // 单色 雾霾蓝
            Color.FromArgb(152, 138, 166),   // 单色 烟紫
            Color.FromArgb(198, 166, 166),   // 单色 藕粉
            Color.FromArgb(182, 138, 120),   // 单色 陶土
            Color.FromArgb(206, 190, 166),   // 单色 燕麦
            Color.FromArgb(144, 164, 142),   // 单色 灰绿
            Color.FromArgb(150, 150, 148),   // 单色 岩石灰
            Color.FromArgb(201, 224, 232),   // 单色 月白
            Color.FromArgb(191, 220, 196),   // 单色 玉色
            Color.FromArgb(188, 230, 114),   // 单色 松花
            Color.FromArgb(75, 142, 139),   // 单色 空青
            Color.FromArgb(23, 124, 176),   // 单色 靛青
            Color.FromArgb(61, 59, 79),   // 单色 玄色
            Color.FromArgb(86, 0, 79),   // 单色 紫棠
            Color.FromArgb(140, 67, 86),   // 单色 绛紫
            Color.FromArgb(179, 109, 97),   // 单色 檀色
            Color.FromArgb(23, 124, 176),   // 青花瓷
            Color.FromArgb(226, 58, 107),   // 胭脂
            Color.FromArgb(61, 59, 79),   // 黛山
            Color.FromArgb(110, 170, 110),   // 竹月
            Color.FromArgb(179, 109, 97),   // 檀烟
            Color.FromArgb(86, 0, 79),   // 紫棠夜
            Color.FromArgb(75, 142, 139),   // 青瓷
            Color.FromArgb(176, 74, 58),   // 朱砂
            Color.FromArgb(188, 230, 114),   // 松花笺
            Color.FromArgb(168, 206, 200),   // 龙泉
            Color.FromArgb(242, 96, 78),   // 海棠
            Color.FromArgb(100, 62, 46),   // 沉香
            Color.FromArgb(74, 90, 110),   // 月下
            Color.FromArgb(140, 67, 86),   // 绛雪
            Color.FromArgb(196, 186, 170),   // 荼白
            Color.FromArgb(34, 110, 72),   // 碧山
            Color.FromArgb(250, 138, 61),   // 琥珀
            Color.FromArgb(132, 162, 158),   // 烟雨
            Color.FromArgb(32, 84, 147),   // 靛青·月白
            Color.FromArgb(32, 84, 147),   // 靛青·玉色
            Color.FromArgb(32, 84, 147),   // 靛青·松花
            Color.FromArgb(32, 84, 147),   // 靛青·藕荷
            Color.FromArgb(32, 84, 147),   // 靛青·桃粉
            Color.FromArgb(32, 84, 147),   // 靛青·奶油黄
            Color.FromArgb(32, 84, 147),   // 靛青·香槟金
            Color.FromArgb(32, 84, 147),   // 靛青·米灰
            Color.FromArgb(32, 84, 147),   // 靛青·燕麦
            Color.FromArgb(14, 58, 99),   // 深海蓝·月白
            Color.FromArgb(14, 58, 99),   // 深海蓝·玉色
            Color.FromArgb(14, 58, 99),   // 深海蓝·松花
            Color.FromArgb(14, 58, 99),   // 深海蓝·藕荷
            Color.FromArgb(14, 58, 99),   // 深海蓝·桃粉
            Color.FromArgb(14, 58, 99),   // 深海蓝·奶油黄
            Color.FromArgb(14, 58, 99),   // 深海蓝·香槟金
            Color.FromArgb(14, 58, 99),   // 深海蓝·米灰
            Color.FromArgb(14, 58, 99),   // 深海蓝·燕麦
            Color.FromArgb(13, 110, 118),   // 孔雀青·月白
            Color.FromArgb(13, 110, 118),   // 孔雀青·玉色
            Color.FromArgb(13, 110, 118),   // 孔雀青·松花
            Color.FromArgb(13, 110, 118),   // 孔雀青·藕荷
            Color.FromArgb(13, 110, 118),   // 孔雀青·桃粉
            Color.FromArgb(13, 110, 118),   // 孔雀青·奶油黄
            Color.FromArgb(13, 110, 118),   // 孔雀青·香槟金
            Color.FromArgb(13, 110, 118),   // 孔雀青·米灰
            Color.FromArgb(13, 110, 118),   // 孔雀青·燕麦
            Color.FromArgb(32, 44, 72),   // 藏青·月白
            Color.FromArgb(32, 44, 72),   // 藏青·玉色
            Color.FromArgb(32, 44, 72),   // 藏青·松花
            Color.FromArgb(32, 44, 72),   // 藏青·藕荷
            Color.FromArgb(32, 44, 72),   // 藏青·桃粉
            Color.FromArgb(32, 44, 72),   // 藏青·奶油黄
            Color.FromArgb(32, 44, 72),   // 藏青·香槟金
            Color.FromArgb(32, 44, 72),   // 藏青·米灰
            Color.FromArgb(32, 44, 72),   // 藏青·燕麦
            Color.FromArgb(58, 92, 120),   // 石青·月白
            Color.FromArgb(58, 92, 120),   // 石青·玉色
            Color.FromArgb(58, 92, 120),   // 石青·松花
            Color.FromArgb(58, 92, 120),   // 石青·藕荷
            Color.FromArgb(58, 92, 120),   // 石青·桃粉
            Color.FromArgb(58, 92, 120),   // 石青·奶油黄
            Color.FromArgb(58, 92, 120),   // 石青·香槟金
            Color.FromArgb(58, 92, 120),   // 石青·米灰
            Color.FromArgb(58, 92, 120),   // 石青·燕麦
            Color.FromArgb(74, 128, 160),   // 天青·月白
            Color.FromArgb(74, 128, 160),   // 天青·玉色
            Color.FromArgb(74, 128, 160),   // 天青·松花
            Color.FromArgb(74, 128, 160),   // 天青·藕荷
            Color.FromArgb(74, 128, 160),   // 天青·桃粉
            Color.FromArgb(74, 128, 160),   // 天青·奶油黄
            Color.FromArgb(74, 128, 160),   // 天青·香槟金
            Color.FromArgb(74, 128, 160),   // 天青·米灰
            Color.FromArgb(74, 128, 160),   // 天青·燕麦
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·月白
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·玉色
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·松花
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·藕荷
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·桃粉
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·奶油黄
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·香槟金
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·米灰
            Color.FromArgb(92, 116, 142),   // 雾霾蓝·燕麦
            Color.FromArgb(36, 59, 143),   // 深空蓝·月白
            Color.FromArgb(36, 59, 143),   // 深空蓝·玉色
            Color.FromArgb(36, 59, 143),   // 深空蓝·松花
            Color.FromArgb(36, 59, 143),   // 深空蓝·藕荷
            Color.FromArgb(36, 59, 143),   // 深空蓝·桃粉
            Color.FromArgb(36, 59, 143),   // 深空蓝·奶油黄
            Color.FromArgb(36, 59, 143),   // 深空蓝·香槟金
            Color.FromArgb(36, 59, 143),   // 深空蓝·米灰
            Color.FromArgb(36, 59, 143),   // 深空蓝·燕麦
            Color.FromArgb(25, 25, 112),   // 午夜蓝·月白
            Color.FromArgb(25, 25, 112),   // 午夜蓝·玉色
            Color.FromArgb(25, 25, 112),   // 午夜蓝·松花
            Color.FromArgb(25, 25, 112),   // 午夜蓝·藕荷
            Color.FromArgb(25, 25, 112),   // 午夜蓝·桃粉
            Color.FromArgb(25, 25, 112),   // 午夜蓝·奶油黄
            Color.FromArgb(25, 25, 112),   // 午夜蓝·香槟金
            Color.FromArgb(25, 25, 112),   // 午夜蓝·米灰
            Color.FromArgb(25, 25, 112),   // 午夜蓝·燕麦
            Color.FromArgb(14, 116, 144),   // 深海青·月白
            Color.FromArgb(14, 116, 144),   // 深海青·玉色
            Color.FromArgb(14, 116, 144),   // 深海青·松花
            Color.FromArgb(14, 116, 144),   // 深海青·藕荷
            Color.FromArgb(14, 116, 144),   // 深海青·桃粉
            Color.FromArgb(14, 116, 144),   // 深海青·奶油黄
            Color.FromArgb(14, 116, 144),   // 深海青·香槟金
            Color.FromArgb(14, 116, 144),   // 深海青·米灰
            Color.FromArgb(14, 116, 144),   // 深海青·燕麦
            Color.FromArgb(0, 132, 136),   // 青碧·月白
            Color.FromArgb(0, 132, 136),   // 青碧·玉色
            Color.FromArgb(0, 132, 136),   // 青碧·松花
            Color.FromArgb(0, 132, 136),   // 青碧·藕荷
            Color.FromArgb(0, 132, 136),   // 青碧·桃粉
            Color.FromArgb(0, 132, 136),   // 青碧·奶油黄
            Color.FromArgb(0, 132, 136),   // 青碧·香槟金
            Color.FromArgb(0, 132, 136),   // 青碧·米灰
            Color.FromArgb(0, 132, 136),   // 青碧·燕麦
            Color.FromArgb(92, 190, 215),   // 碧蓝·月白
            Color.FromArgb(92, 190, 215),   // 碧蓝·玉色
            Color.FromArgb(92, 190, 215),   // 碧蓝·松花
            Color.FromArgb(92, 190, 215),   // 碧蓝·藕荷
            Color.FromArgb(92, 190, 215),   // 碧蓝·桃粉
            Color.FromArgb(92, 190, 215),   // 碧蓝·奶油黄
            Color.FromArgb(92, 190, 215),   // 碧蓝·香槟金
            Color.FromArgb(92, 190, 215),   // 碧蓝·米灰
            Color.FromArgb(92, 190, 215),   // 碧蓝·燕麦
            Color.FromArgb(168, 206, 200),   // 瓷青·月白
            Color.FromArgb(168, 206, 200),   // 瓷青·玉色
            Color.FromArgb(168, 206, 200),   // 瓷青·松花
            Color.FromArgb(168, 206, 200),   // 瓷青·藕荷
            Color.FromArgb(168, 206, 200),   // 瓷青·桃粉
            Color.FromArgb(168, 206, 200),   // 瓷青·奶油黄
            Color.FromArgb(168, 206, 200),   // 瓷青·香槟金
            Color.FromArgb(168, 206, 200),   // 瓷青·米灰
            Color.FromArgb(168, 206, 200),   // 瓷青·燕麦
            Color.FromArgb(52, 168, 158),   // 松石绿·月白
            Color.FromArgb(52, 168, 158),   // 松石绿·玉色
            Color.FromArgb(52, 168, 158),   // 松石绿·松花
            Color.FromArgb(52, 168, 158),   // 松石绿·藕荷
            Color.FromArgb(52, 168, 158),   // 松石绿·桃粉
            Color.FromArgb(52, 168, 158),   // 松石绿·奶油黄
            Color.FromArgb(52, 168, 158),   // 松石绿·香槟金
            Color.FromArgb(52, 168, 158),   // 松石绿·米灰
            Color.FromArgb(52, 168, 158),   // 松石绿·燕麦
            Color.FromArgb(63, 72, 204),   // 群青·月白
            Color.FromArgb(63, 72, 204),   // 群青·玉色
            Color.FromArgb(63, 72, 204),   // 群青·松花
            Color.FromArgb(63, 72, 204),   // 群青·藕荷
            Color.FromArgb(63, 72, 204),   // 群青·桃粉
            Color.FromArgb(63, 72, 204),   // 群青·奶油黄
            Color.FromArgb(63, 72, 204),   // 群青·香槟金
            Color.FromArgb(63, 72, 204),   // 群青·米灰
            Color.FromArgb(63, 72, 204),   // 群青·燕麦
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·月白
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·玉色
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·松花
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·藕荷
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·桃粉
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·奶油黄
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·香槟金
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·米灰
            Color.FromArgb(0, 52, 88),   // 普鲁士蓝·燕麦
            Color.FromArgb(38, 84, 124),   // 青金·月白
            Color.FromArgb(38, 84, 124),   // 青金·玉色
            Color.FromArgb(38, 84, 124),   // 青金·松花
            Color.FromArgb(38, 84, 124),   // 青金·藕荷
            Color.FromArgb(38, 84, 124),   // 青金·桃粉
            Color.FromArgb(38, 84, 124),   // 青金·奶油黄
            Color.FromArgb(38, 84, 124),   // 青金·香槟金
            Color.FromArgb(38, 84, 124),   // 青金·米灰
            Color.FromArgb(38, 84, 124),   // 青金·燕麦
            Color.FromArgb(64, 148, 190),   // 湖蓝·月白
            Color.FromArgb(64, 148, 190),   // 湖蓝·玉色
            Color.FromArgb(64, 148, 190),   // 湖蓝·松花
            Color.FromArgb(64, 148, 190),   // 湖蓝·藕荷
            Color.FromArgb(64, 148, 190),   // 湖蓝·桃粉
            Color.FromArgb(64, 148, 190),   // 湖蓝·奶油黄
            Color.FromArgb(64, 148, 190),   // 湖蓝·香槟金
            Color.FromArgb(64, 148, 190),   // 湖蓝·米灰
            Color.FromArgb(64, 148, 190),   // 湖蓝·燕麦
            Color.FromArgb(52, 72, 102),   // 砚蓝·月白
            Color.FromArgb(52, 72, 102),   // 砚蓝·玉色
            Color.FromArgb(52, 72, 102),   // 砚蓝·松花
            Color.FromArgb(52, 72, 102),   // 砚蓝·藕荷
            Color.FromArgb(52, 72, 102),   // 砚蓝·桃粉
            Color.FromArgb(52, 72, 102),   // 砚蓝·奶油黄
            Color.FromArgb(52, 72, 102),   // 砚蓝·香槟金
            Color.FromArgb(52, 72, 102),   // 砚蓝·米灰
            Color.FromArgb(52, 72, 102),   // 砚蓝·燕麦
            Color.FromArgb(64, 92, 97),   // 霁青·月白
            Color.FromArgb(64, 92, 97),   // 霁青·玉色
            Color.FromArgb(64, 92, 97),   // 霁青·松花
            Color.FromArgb(64, 92, 97),   // 霁青·藕荷
            Color.FromArgb(64, 92, 97),   // 霁青·桃粉
            Color.FromArgb(64, 92, 97),   // 霁青·奶油黄
            Color.FromArgb(64, 92, 97),   // 霁青·香槟金
            Color.FromArgb(64, 92, 97),   // 霁青·米灰
            Color.FromArgb(64, 92, 97),   // 霁青·燕麦
            Color.FromArgb(161, 216, 227),   // 晴蓝·月白
            Color.FromArgb(161, 216, 227),   // 晴蓝·玉色
            Color.FromArgb(161, 216, 227),   // 晴蓝·松花
            Color.FromArgb(161, 216, 227),   // 晴蓝·藕荷
            Color.FromArgb(161, 216, 227),   // 晴蓝·桃粉
            Color.FromArgb(161, 216, 227),   // 晴蓝·奶油黄
            Color.FromArgb(161, 216, 227),   // 晴蓝·香槟金
            Color.FromArgb(161, 216, 227),   // 晴蓝·米灰
            Color.FromArgb(161, 216, 227),   // 晴蓝·燕麦
            Color.FromArgb(39, 73, 82),   // 沉蓝·月白
            Color.FromArgb(39, 73, 82),   // 沉蓝·玉色
            Color.FromArgb(39, 73, 82),   // 沉蓝·松花
            Color.FromArgb(39, 73, 82),   // 沉蓝·藕荷
            Color.FromArgb(39, 73, 82),   // 沉蓝·桃粉
            Color.FromArgb(39, 73, 82),   // 沉蓝·奶油黄
            Color.FromArgb(39, 73, 82),   // 沉蓝·香槟金
            Color.FromArgb(39, 73, 82),   // 沉蓝·米灰
            Color.FromArgb(39, 73, 82),   // 沉蓝·燕麦
            Color.FromArgb(55, 84, 92),   // 幽蓝·月白
            Color.FromArgb(55, 84, 92),   // 幽蓝·玉色
            Color.FromArgb(55, 84, 92),   // 幽蓝·松花
            Color.FromArgb(55, 84, 92),   // 幽蓝·藕荷
            Color.FromArgb(55, 84, 92),   // 幽蓝·桃粉
            Color.FromArgb(55, 84, 92),   // 幽蓝·奶油黄
            Color.FromArgb(55, 84, 92),   // 幽蓝·香槟金
            Color.FromArgb(55, 84, 92),   // 幽蓝·米灰
            Color.FromArgb(55, 84, 92),   // 幽蓝·燕麦
            Color.FromArgb(161, 209, 227),   // 冰青·月白
            Color.FromArgb(161, 209, 227),   // 冰青·玉色
            Color.FromArgb(161, 209, 227),   // 冰青·松花
            Color.FromArgb(161, 209, 227),   // 冰青·藕荷
            Color.FromArgb(161, 209, 227),   // 冰青·桃粉
            Color.FromArgb(161, 209, 227),   // 冰青·奶油黄
            Color.FromArgb(161, 209, 227),   // 冰青·香槟金
            Color.FromArgb(161, 209, 227),   // 冰青·米灰
            Color.FromArgb(161, 209, 227),   // 冰青·燕麦
            Color.FromArgb(155, 211, 235),   // 雪青·月白
            Color.FromArgb(155, 211, 235),   // 雪青·玉色
            Color.FromArgb(155, 211, 235),   // 雪青·松花
            Color.FromArgb(155, 211, 235),   // 雪青·藕荷
            Color.FromArgb(155, 211, 235),   // 雪青·桃粉
            Color.FromArgb(155, 211, 235),   // 雪青·奶油黄
            Color.FromArgb(155, 211, 235),   // 雪青·香槟金
            Color.FromArgb(155, 211, 235),   // 雪青·米灰
            Color.FromArgb(155, 211, 235),   // 雪青·燕麦
            Color.FromArgb(49, 71, 82),   // 苍青·月白
            Color.FromArgb(49, 71, 82),   // 苍青·玉色
            Color.FromArgb(49, 71, 82),   // 苍青·松花
            Color.FromArgb(49, 71, 82),   // 苍青·藕荷
            Color.FromArgb(49, 71, 82),   // 苍青·桃粉
            Color.FromArgb(49, 71, 82),   // 苍青·奶油黄
            Color.FromArgb(49, 71, 82),   // 苍青·香槟金
            Color.FromArgb(49, 71, 82),   // 苍青·米灰
            Color.FromArgb(49, 71, 82),   // 苍青·燕麦
            Color.FromArgb(50, 77, 92),   // 苍蓝·月白
            Color.FromArgb(50, 77, 92),   // 苍蓝·玉色
            Color.FromArgb(50, 77, 92),   // 苍蓝·松花
            Color.FromArgb(50, 77, 92),   // 苍蓝·藕荷
            Color.FromArgb(50, 77, 92),   // 苍蓝·桃粉
            Color.FromArgb(50, 77, 92),   // 苍蓝·奶油黄
            Color.FromArgb(50, 77, 92),   // 苍蓝·香槟金
            Color.FromArgb(50, 77, 92),   // 苍蓝·米灰
            Color.FromArgb(50, 77, 92),   // 苍蓝·燕麦
            Color.FromArgb(29, 49, 61),   // 黛青·月白
            Color.FromArgb(29, 49, 61),   // 黛青·玉色
            Color.FromArgb(29, 49, 61),   // 黛青·松花
            Color.FromArgb(29, 49, 61),   // 黛青·藕荷
            Color.FromArgb(29, 49, 61),   // 黛青·桃粉
            Color.FromArgb(29, 49, 61),   // 黛青·奶油黄
            Color.FromArgb(29, 49, 61),   // 黛青·香槟金
            Color.FromArgb(29, 49, 61),   // 黛青·米灰
            Color.FromArgb(29, 49, 61),   // 黛青·燕麦
            Color.FromArgb(43, 60, 71),   // 玄蓝·月白
            Color.FromArgb(43, 60, 71),   // 玄蓝·玉色
            Color.FromArgb(43, 60, 71),   // 玄蓝·松花
            Color.FromArgb(43, 60, 71),   // 玄蓝·藕荷
            Color.FromArgb(43, 60, 71),   // 玄蓝·桃粉
            Color.FromArgb(43, 60, 71),   // 玄蓝·奶油黄
            Color.FromArgb(43, 60, 71),   // 玄蓝·香槟金
            Color.FromArgb(43, 60, 71),   // 玄蓝·米灰
            Color.FromArgb(43, 60, 71),   // 玄蓝·燕麦
            Color.FromArgb(161, 198, 227),   // 雾青·月白
            Color.FromArgb(161, 198, 227),   // 雾青·玉色
            Color.FromArgb(161, 198, 227),   // 雾青·松花
            Color.FromArgb(161, 198, 227),   // 雾青·藕荷
            Color.FromArgb(161, 198, 227),   // 雾青·桃粉
            Color.FromArgb(161, 198, 227),   // 雾青·奶油黄
            Color.FromArgb(161, 198, 227),   // 雾青·香槟金
            Color.FromArgb(161, 198, 227),   // 雾青·米灰
            Color.FromArgb(161, 198, 227),   // 雾青·燕麦
            Color.FromArgb(44, 70, 92),   // 玄青·月白
            Color.FromArgb(44, 70, 92),   // 玄青·玉色
            Color.FromArgb(44, 70, 92),   // 玄青·松花
            Color.FromArgb(44, 70, 92),   // 玄青·藕荷
            Color.FromArgb(44, 70, 92),   // 玄青·桃粉
            Color.FromArgb(44, 70, 92),   // 玄青·奶油黄
            Color.FromArgb(44, 70, 92),   // 玄青·香槟金
            Color.FromArgb(44, 70, 92),   // 玄青·米灰
            Color.FromArgb(44, 70, 92),   // 玄青·燕麦
            Color.FromArgb(64, 81, 97),   // 澄蓝·月白
            Color.FromArgb(64, 81, 97),   // 澄蓝·玉色
            Color.FromArgb(64, 81, 97),   // 澄蓝·松花
            Color.FromArgb(64, 81, 97),   // 澄蓝·藕荷
            Color.FromArgb(64, 81, 97),   // 澄蓝·桃粉
            Color.FromArgb(64, 81, 97),   // 澄蓝·奶油黄
            Color.FromArgb(64, 81, 97),   // 澄蓝·香槟金
            Color.FromArgb(64, 81, 97),   // 澄蓝·米灰
            Color.FromArgb(64, 81, 97),   // 澄蓝·燕麦
            Color.FromArgb(69, 97, 128),   // 松蓝·月白
            Color.FromArgb(69, 97, 128),   // 松蓝·玉色
            Color.FromArgb(69, 97, 128),   // 松蓝·松花
            Color.FromArgb(69, 97, 128),   // 松蓝·藕荷
            Color.FromArgb(69, 97, 128),   // 松蓝·桃粉
            Color.FromArgb(69, 97, 128),   // 松蓝·奶油黄
            Color.FromArgb(69, 97, 128),   // 松蓝·香槟金
            Color.FromArgb(69, 97, 128),   // 松蓝·米灰
            Color.FromArgb(69, 97, 128),   // 松蓝·燕麦
            Color.FromArgb(71, 116, 168),   // 冷青·月白
            Color.FromArgb(71, 116, 168),   // 冷青·玉色
            Color.FromArgb(71, 116, 168),   // 冷青·松花
            Color.FromArgb(71, 116, 168),   // 冷青·藕荷
            Color.FromArgb(71, 116, 168),   // 冷青·桃粉
            Color.FromArgb(71, 116, 168),   // 冷青·奶油黄
            Color.FromArgb(71, 116, 168),   // 冷青·香槟金
            Color.FromArgb(71, 116, 168),   // 冷青·米灰
            Color.FromArgb(71, 116, 168),   // 冷青·燕麦
            Color.FromArgb(113, 146, 189),   // 海青·月白
            Color.FromArgb(113, 146, 189),   // 海青·玉色
            Color.FromArgb(113, 146, 189),   // 海青·松花
            Color.FromArgb(113, 146, 189),   // 海青·藕荷
            Color.FromArgb(113, 146, 189),   // 海青·桃粉
            Color.FromArgb(113, 146, 189),   // 海青·奶油黄
            Color.FromArgb(113, 146, 189),   // 海青·香槟金
            Color.FromArgb(113, 146, 189),   // 海青·米灰
            Color.FromArgb(113, 146, 189),   // 海青·燕麦
            Color.FromArgb(33, 44, 61),   // 幽青·月白
            Color.FromArgb(33, 44, 61),   // 幽青·玉色
            Color.FromArgb(33, 44, 61),   // 幽青·松花
            Color.FromArgb(33, 44, 61),   // 幽青·藕荷
            Color.FromArgb(33, 44, 61),   // 幽青·桃粉
            Color.FromArgb(33, 44, 61),   // 幽青·奶油黄
            Color.FromArgb(33, 44, 61),   // 幽青·香槟金
            Color.FromArgb(33, 44, 61),   // 幽青·米灰
            Color.FromArgb(33, 44, 61),   // 幽青·燕麦
            Color.FromArgb(56, 91, 148),   // 静蓝·月白
            Color.FromArgb(56, 91, 148),   // 静蓝·玉色
            Color.FromArgb(56, 91, 148),   // 静蓝·松花
            Color.FromArgb(56, 91, 148),   // 静蓝·藕荷
            Color.FromArgb(56, 91, 148),   // 静蓝·桃粉
            Color.FromArgb(56, 91, 148),   // 静蓝·奶油黄
            Color.FromArgb(56, 91, 148),   // 静蓝·香槟金
            Color.FromArgb(56, 91, 148),   // 静蓝·米灰
            Color.FromArgb(56, 91, 148),   // 静蓝·燕麦
            Color.FromArgb(49, 60, 82),   // 墨青·月白
            Color.FromArgb(49, 60, 82),   // 墨青·玉色
            Color.FromArgb(49, 60, 82),   // 墨青·松花
            Color.FromArgb(49, 60, 82),   // 墨青·藕荷
            Color.FromArgb(49, 60, 82),   // 墨青·桃粉
            Color.FromArgb(49, 60, 82),   // 墨青·奶油黄
            Color.FromArgb(49, 60, 82),   // 墨青·香槟金
            Color.FromArgb(49, 60, 82),   // 墨青·米灰
            Color.FromArgb(49, 60, 82),   // 墨青·燕麦
            Color.FromArgb(69, 88, 128),   // 秋蓝·月白
            Color.FromArgb(69, 88, 128),   // 秋蓝·玉色
            Color.FromArgb(69, 88, 128),   // 秋蓝·松花
            Color.FromArgb(69, 88, 128),   // 秋蓝·藕荷
            Color.FromArgb(69, 88, 128),   // 秋蓝·桃粉
            Color.FromArgb(69, 88, 128),   // 秋蓝·奶油黄
            Color.FromArgb(69, 88, 128),   // 秋蓝·香槟金
            Color.FromArgb(69, 88, 128),   // 秋蓝·米灰
            Color.FromArgb(69, 88, 128),   // 秋蓝·燕麦
            Color.FromArgb(155, 177, 235),   // 云青·月白
            Color.FromArgb(155, 177, 235),   // 云青·玉色
            Color.FromArgb(155, 177, 235),   // 云青·松花
            Color.FromArgb(155, 177, 235),   // 云青·藕荷
            Color.FromArgb(155, 177, 235),   // 云青·桃粉
            Color.FromArgb(155, 177, 235),   // 云青·奶油黄
            Color.FromArgb(155, 177, 235),   // 云青·香槟金
            Color.FromArgb(155, 177, 235),   // 云青·米灰
            Color.FromArgb(155, 177, 235),   // 云青·燕麦
            Color.FromArgb(113, 132, 189),   // 莲青·月白
            Color.FromArgb(113, 132, 189),   // 莲青·玉色
            Color.FromArgb(113, 132, 189),   // 莲青·松花
            Color.FromArgb(113, 132, 189),   // 莲青·藕荷
            Color.FromArgb(113, 132, 189),   // 莲青·桃粉
            Color.FromArgb(113, 132, 189),   // 莲青·奶油黄
            Color.FromArgb(113, 132, 189),   // 莲青·香槟金
            Color.FromArgb(113, 132, 189),   // 莲青·米灰
            Color.FromArgb(113, 132, 189),   // 莲青·燕麦
            Color.FromArgb(161, 176, 227),   // 汀蓝·月白
            Color.FromArgb(161, 176, 227),   // 汀蓝·玉色
            Color.FromArgb(161, 176, 227),   // 汀蓝·松花
            Color.FromArgb(161, 176, 227),   // 汀蓝·藕荷
            Color.FromArgb(161, 176, 227),   // 汀蓝·桃粉
            Color.FromArgb(161, 176, 227),   // 汀蓝·奶油黄
            Color.FromArgb(161, 176, 227),   // 汀蓝·香槟金
            Color.FromArgb(161, 176, 227),   // 汀蓝·米灰
            Color.FromArgb(161, 176, 227),   // 汀蓝·燕麦
            Color.FromArgb(155, 170, 235),   // 浅青·月白
            Color.FromArgb(155, 170, 235),   // 浅青·玉色
            Color.FromArgb(155, 170, 235),   // 浅青·松花
            Color.FromArgb(155, 170, 235),   // 浅青·藕荷
            Color.FromArgb(155, 170, 235),   // 浅青·桃粉
            Color.FromArgb(155, 170, 235),   // 浅青·奶油黄
            Color.FromArgb(155, 170, 235),   // 浅青·香槟金
            Color.FromArgb(155, 170, 235),   // 浅青·米灰
            Color.FromArgb(155, 170, 235),   // 浅青·燕麦
            Color.FromArgb(37, 41, 61),   // 深靛·月白
            Color.FromArgb(37, 41, 61),   // 深靛·玉色
            Color.FromArgb(37, 41, 61),   // 深靛·松花
            Color.FromArgb(37, 41, 61),   // 深靛·藕荷
            Color.FromArgb(37, 41, 61),   // 深靛·桃粉
            Color.FromArgb(37, 41, 61),   // 深靛·奶油黄
            Color.FromArgb(37, 41, 61),   // 深靛·香槟金
            Color.FromArgb(37, 41, 61),   // 深靛·米灰
            Color.FromArgb(37, 41, 61),   // 深靛·燕麦
            Color.FromArgb(39, 43, 71),   // 绀青·月白
            Color.FromArgb(39, 43, 71),   // 绀青·玉色
            Color.FromArgb(39, 43, 71),   // 绀青·松花
            Color.FromArgb(39, 43, 71),   // 绀青·藕荷
            Color.FromArgb(39, 43, 71),   // 绀青·桃粉
            Color.FromArgb(39, 43, 71),   // 绀青·奶油黄
            Color.FromArgb(39, 43, 71),   // 绀青·香槟金
            Color.FromArgb(39, 43, 71),   // 绀青·米灰
            Color.FromArgb(39, 43, 71),   // 绀青·燕麦
            Color.FromArgb(71, 83, 168),   // 石蓝·月白
            Color.FromArgb(71, 83, 168),   // 石蓝·玉色
            Color.FromArgb(71, 83, 168),   // 石蓝·松花
            Color.FromArgb(71, 83, 168),   // 石蓝·藕荷
            Color.FromArgb(71, 83, 168),   // 石蓝·桃粉
            Color.FromArgb(71, 83, 168),   // 石蓝·奶油黄
            Color.FromArgb(71, 83, 168),   // 石蓝·香槟金
            Color.FromArgb(71, 83, 168),   // 石蓝·米灰
            Color.FromArgb(71, 83, 168),   // 石蓝·燕麦
            Color.FromArgb(113, 120, 189),   // 蓝碧·月白
            Color.FromArgb(113, 120, 189),   // 蓝碧·玉色
            Color.FromArgb(113, 120, 189),   // 蓝碧·松花
            Color.FromArgb(113, 120, 189),   // 蓝碧·藕荷
            Color.FromArgb(113, 120, 189),   // 蓝碧·桃粉
            Color.FromArgb(113, 120, 189),   // 蓝碧·奶油黄
            Color.FromArgb(113, 120, 189),   // 蓝碧·香槟金
            Color.FromArgb(113, 120, 189),   // 蓝碧·米灰
            Color.FromArgb(113, 120, 189),   // 蓝碧·燕麦
            Color.FromArgb(54, 57, 112),   // 潭青·月白
            Color.FromArgb(54, 57, 112),   // 潭青·玉色
            Color.FromArgb(54, 57, 112),   // 潭青·松花
            Color.FromArgb(54, 57, 112),   // 潭青·藕荷
            Color.FromArgb(54, 57, 112),   // 潭青·桃粉
            Color.FromArgb(54, 57, 112),   // 潭青·奶油黄
            Color.FromArgb(54, 57, 112),   // 潭青·香槟金
            Color.FromArgb(54, 57, 112),   // 潭青·米灰
            Color.FromArgb(54, 57, 112),   // 潭青·燕麦
            Color.FromArgb(56, 59, 148),   // 涧青·月白
            Color.FromArgb(56, 59, 148),   // 涧青·玉色
            Color.FromArgb(56, 59, 148),   // 涧青·松花
            Color.FromArgb(56, 59, 148),   // 涧青·藕荷
            Color.FromArgb(56, 59, 148),   // 涧青·桃粉
            Color.FromArgb(56, 59, 148),   // 涧青·奶油黄
            Color.FromArgb(56, 59, 148),   // 涧青·香槟金
            Color.FromArgb(56, 59, 148),   // 涧青·米灰
            Color.FromArgb(56, 59, 148),   // 涧青·燕麦
            Color.FromArgb(167, 167, 219),   // 汀青·月白
            Color.FromArgb(167, 167, 219),   // 汀青·玉色
            Color.FromArgb(167, 167, 219),   // 汀青·松花
            Color.FromArgb(167, 167, 219),   // 汀青·藕荷
            Color.FromArgb(167, 167, 219),   // 汀青·桃粉
            Color.FromArgb(167, 167, 219),   // 汀青·奶油黄
            Color.FromArgb(167, 167, 219),   // 汀青·香槟金
            Color.FromArgb(167, 167, 219),   // 汀青·米灰
            Color.FromArgb(167, 167, 219),   // 汀青·燕麦
            Color.FromArgb(71, 69, 128),   // 寒青·月白
            Color.FromArgb(71, 69, 128),   // 寒青·玉色
            Color.FromArgb(71, 69, 128),   // 寒青·松花
            Color.FromArgb(71, 69, 128),   // 寒青·藕荷
            Color.FromArgb(71, 69, 128),   // 寒青·桃粉
            Color.FromArgb(71, 69, 128),   // 寒青·奶油黄
            Color.FromArgb(71, 69, 128),   // 寒青·香槟金
            Color.FromArgb(71, 69, 128),   // 寒青·米灰
            Color.FromArgb(71, 69, 128),   // 寒青·燕麦
            Color.FromArgb(76, 71, 168),   // 蓝烟·月白
            Color.FromArgb(76, 71, 168),   // 蓝烟·玉色
            Color.FromArgb(76, 71, 168),   // 蓝烟·松花
            Color.FromArgb(76, 71, 168),   // 蓝烟·藕荷
            Color.FromArgb(76, 71, 168),   // 蓝烟·桃粉
            Color.FromArgb(76, 71, 168),   // 蓝烟·奶油黄
            Color.FromArgb(76, 71, 168),   // 蓝烟·香槟金
            Color.FromArgb(76, 71, 168),   // 蓝烟·米灰
            Color.FromArgb(76, 71, 168),   // 蓝烟·燕麦
            Color.FromArgb(119, 113, 189),   // 烟青·月白
            Color.FromArgb(119, 113, 189),   // 烟青·玉色
            Color.FromArgb(119, 113, 189),   // 烟青·松花
            Color.FromArgb(119, 113, 189),   // 烟青·藕荷
            Color.FromArgb(119, 113, 189),   // 烟青·桃粉
            Color.FromArgb(119, 113, 189),   // 烟青·奶油黄
            Color.FromArgb(119, 113, 189),   // 烟青·香槟金
            Color.FromArgb(119, 113, 189),   // 烟青·米灰
            Color.FromArgb(119, 113, 189),   // 烟青·燕麦
            Color.FromArgb(60, 54, 112),   // 玉青·月白
            Color.FromArgb(60, 54, 112),   // 玉青·玉色
            Color.FromArgb(60, 54, 112),   // 玉青·松花
            Color.FromArgb(60, 54, 112),   // 玉青·藕荷
            Color.FromArgb(60, 54, 112),   // 玉青·桃粉
            Color.FromArgb(60, 54, 112),   // 玉青·奶油黄
            Color.FromArgb(60, 54, 112),   // 玉青·香槟金
            Color.FromArgb(60, 54, 112),   // 玉青·米灰
            Color.FromArgb(60, 54, 112),   // 玉青·燕麦
            Color.FromArgb(166, 155, 235),   // 露青·月白
            Color.FromArgb(166, 155, 235),   // 露青·玉色
            Color.FromArgb(166, 155, 235),   // 露青·松花
            Color.FromArgb(166, 155, 235),   // 露青·藕荷
            Color.FromArgb(166, 155, 235),   // 露青·桃粉
            Color.FromArgb(166, 155, 235),   // 露青·奶油黄
            Color.FromArgb(166, 155, 235),   // 露青·香槟金
            Color.FromArgb(166, 155, 235),   // 露青·米灰
            Color.FromArgb(166, 155, 235),   // 露青·燕麦
            Color.FromArgb(175, 167, 219),   // 望青·月白
            Color.FromArgb(175, 167, 219),   // 望青·玉色
            Color.FromArgb(175, 167, 219),   // 望青·松花
            Color.FromArgb(175, 167, 219),   // 望青·藕荷
            Color.FromArgb(175, 167, 219),   // 望青·桃粉
            Color.FromArgb(175, 167, 219),   // 望青·奶油黄
            Color.FromArgb(175, 167, 219),   // 望青·香槟金
            Color.FromArgb(175, 167, 219),   // 望青·米灰
            Color.FromArgb(175, 167, 219),   // 望青·燕麦
            Color.FromArgb(81, 69, 128),   // 澜青·月白
            Color.FromArgb(81, 69, 128),   // 澜青·玉色
            Color.FromArgb(81, 69, 128),   // 澜青·松花
            Color.FromArgb(81, 69, 128),   // 澜青·藕荷
            Color.FromArgb(81, 69, 128),   // 澜青·桃粉
            Color.FromArgb(81, 69, 128),   // 澜青·奶油黄
            Color.FromArgb(81, 69, 128),   // 澜青·香槟金
            Color.FromArgb(81, 69, 128),   // 澜青·米灰
            Color.FromArgb(81, 69, 128),   // 澜青·燕麦
            Color.FromArgb(93, 71, 168),   // 汐蓝·月白
            Color.FromArgb(93, 71, 168),   // 汐蓝·玉色
            Color.FromArgb(93, 71, 168),   // 汐蓝·松花
            Color.FromArgb(93, 71, 168),   // 汐蓝·藕荷
            Color.FromArgb(93, 71, 168),   // 汐蓝·桃粉
            Color.FromArgb(93, 71, 168),   // 汐蓝·奶油黄
            Color.FromArgb(93, 71, 168),   // 汐蓝·香槟金
            Color.FromArgb(93, 71, 168),   // 汐蓝·米灰
            Color.FromArgb(93, 71, 168),   // 汐蓝·燕麦
            Color.FromArgb(132, 113, 189),   // 潮青·月白
            Color.FromArgb(132, 113, 189),   // 潮青·玉色
            Color.FromArgb(132, 113, 189),   // 潮青·松花
            Color.FromArgb(132, 113, 189),   // 潮青·藕荷
            Color.FromArgb(132, 113, 189),   // 潮青·桃粉
            Color.FromArgb(132, 113, 189),   // 潮青·奶油黄
            Color.FromArgb(132, 113, 189),   // 潮青·香槟金
            Color.FromArgb(132, 113, 189),   // 潮青·米灰
            Color.FromArgb(132, 113, 189),   // 潮青·燕麦
            Color.FromArgb(167, 212, 219),   // 霜青·月白
            Color.FromArgb(167, 212, 219),   // 霜青·玉色
            Color.FromArgb(167, 212, 219),   // 霜青·松花
            Color.FromArgb(167, 212, 219),   // 霜青·藕荷
            Color.FromArgb(167, 212, 219),   // 霜青·桃粉
            Color.FromArgb(167, 212, 219),   // 霜青·奶油黄
            Color.FromArgb(167, 212, 219),   // 霜青·香槟金
            Color.FromArgb(167, 212, 219),   // 霜青·米灰
            Color.FromArgb(167, 212, 219),   // 霜青·燕麦
            Color.FromArgb(161, 213, 227),   // 水青·月白
            Color.FromArgb(161, 213, 227),   // 水青·玉色
            Color.FromArgb(161, 213, 227),   // 水青·松花
            Color.FromArgb(161, 213, 227),   // 水青·藕荷
            Color.FromArgb(161, 213, 227),   // 水青·桃粉
            Color.FromArgb(161, 213, 227),   // 水青·奶油黄
            Color.FromArgb(161, 213, 227),   // 水青·香槟金
            Color.FromArgb(161, 213, 227),   // 水青·米灰
            Color.FromArgb(161, 213, 227),   // 水青·燕麦
            Color.FromArgb(71, 144, 168),   // 澄青·月白
            Color.FromArgb(71, 144, 168),   // 澄青·玉色
            Color.FromArgb(71, 144, 168),   // 澄青·松花
            Color.FromArgb(71, 144, 168),   // 澄青·藕荷
            Color.FromArgb(71, 144, 168),   // 澄青·桃粉
            Color.FromArgb(71, 144, 168),   // 澄青·奶油黄
            Color.FromArgb(71, 144, 168),   // 澄青·香槟金
            Color.FromArgb(71, 144, 168),   // 澄青·米灰
            Color.FromArgb(71, 144, 168),   // 澄青·燕麦
            Color.FromArgb(167, 204, 219),   // 天蓝·月白
            Color.FromArgb(167, 204, 219),   // 天蓝·玉色
            Color.FromArgb(167, 204, 219),   // 天蓝·松花
            Color.FromArgb(167, 204, 219),   // 天蓝·藕荷
            Color.FromArgb(167, 204, 219),   // 天蓝·桃粉
            Color.FromArgb(167, 204, 219),   // 天蓝·奶油黄
            Color.FromArgb(167, 204, 219),   // 天蓝·香槟金
            Color.FromArgb(167, 204, 219),   // 天蓝·米灰
            Color.FromArgb(167, 204, 219),   // 天蓝·燕麦
            Color.FromArgb(54, 93, 112),   // 湖青·月白
            Color.FromArgb(54, 93, 112),   // 湖青·玉色
            Color.FromArgb(54, 93, 112),   // 湖青·松花
            Color.FromArgb(54, 93, 112),   // 湖青·藕荷
            Color.FromArgb(54, 93, 112),   // 湖青·桃粉
            Color.FromArgb(54, 93, 112),   // 湖青·奶油黄
            Color.FromArgb(54, 93, 112),   // 湖青·香槟金
            Color.FromArgb(54, 93, 112),   // 湖青·米灰
            Color.FromArgb(54, 93, 112),   // 湖青·燕麦
            Color.FromArgb(34, 57, 71),   // 石黛·月白
            Color.FromArgb(34, 57, 71),   // 石黛·玉色
            Color.FromArgb(34, 57, 71),   // 石黛·松花
            Color.FromArgb(34, 57, 71),   // 石黛·藕荷
            Color.FromArgb(34, 57, 71),   // 石黛·桃粉
            Color.FromArgb(34, 57, 71),   // 石黛·奶油黄
            Color.FromArgb(34, 57, 71),   // 石黛·香槟金
            Color.FromArgb(34, 57, 71),   // 石黛·米灰
            Color.FromArgb(34, 57, 71),   // 石黛·燕麦
            Color.FromArgb(49, 69, 82),   // 青墨·月白
            Color.FromArgb(49, 69, 82),   // 青墨·玉色
            Color.FromArgb(49, 69, 82),   // 青墨·松花
            Color.FromArgb(49, 69, 82),   // 青墨·藕荷
            Color.FromArgb(49, 69, 82),   // 青墨·桃粉
            Color.FromArgb(49, 69, 82),   // 青墨·奶油黄
            Color.FromArgb(49, 69, 82),   // 青墨·香槟金
            Color.FromArgb(49, 69, 82),   // 青墨·米灰
            Color.FromArgb(49, 69, 82),   // 青墨·燕麦
            Color.FromArgb(50, 73, 92),   // 深苍·月白
            Color.FromArgb(50, 73, 92),   // 深苍·玉色
            Color.FromArgb(50, 73, 92),   // 深苍·松花
            Color.FromArgb(50, 73, 92),   // 深苍·藕荷
            Color.FromArgb(50, 73, 92),   // 深苍·桃粉
            Color.FromArgb(50, 73, 92),   // 深苍·奶油黄
            Color.FromArgb(50, 73, 92),   // 深苍·香槟金
            Color.FromArgb(50, 73, 92),   // 深苍·米灰
            Color.FromArgb(50, 73, 92),   // 深苍·燕麦
            Color.FromArgb(29, 46, 61),   // 苍黛·月白
            Color.FromArgb(29, 46, 61),   // 苍黛·玉色
            Color.FromArgb(29, 46, 61),   // 苍黛·松花
            Color.FromArgb(29, 46, 61),   // 苍黛·藕荷
            Color.FromArgb(29, 46, 61),   // 苍黛·桃粉
            Color.FromArgb(29, 46, 61),   // 苍黛·奶油黄
            Color.FromArgb(29, 46, 61),   // 苍黛·香槟金
            Color.FromArgb(29, 46, 61),   // 苍黛·米灰
            Color.FromArgb(29, 46, 61),   // 苍黛·燕麦
            Color.FromArgb(113, 148, 189),   // 烟蓝·月白
            Color.FromArgb(113, 148, 189),   // 烟蓝·玉色
            Color.FromArgb(113, 148, 189),   // 烟蓝·松花
            Color.FromArgb(113, 148, 189),   // 烟蓝·藕荷
            Color.FromArgb(113, 148, 189),   // 烟蓝·桃粉
            Color.FromArgb(113, 148, 189),   // 烟蓝·奶油黄
            Color.FromArgb(113, 148, 189),   // 烟蓝·香槟金
            Color.FromArgb(113, 148, 189),   // 烟蓝·米灰
            Color.FromArgb(113, 148, 189),   // 烟蓝·燕麦
            Color.FromArgb(54, 79, 112),   // 蓝灰·月白
            Color.FromArgb(54, 79, 112),   // 蓝灰·玉色
            Color.FromArgb(54, 79, 112),   // 蓝灰·松花
            Color.FromArgb(54, 79, 112),   // 蓝灰·藕荷
            Color.FromArgb(54, 79, 112),   // 蓝灰·桃粉
            Color.FromArgb(54, 79, 112),   // 蓝灰·奶油黄
            Color.FromArgb(54, 79, 112),   // 蓝灰·香槟金
            Color.FromArgb(54, 79, 112),   // 蓝灰·米灰
            Color.FromArgb(54, 79, 112),   // 蓝灰·燕麦
            Color.FromArgb(56, 91, 148),   // 静青·月白
            Color.FromArgb(56, 91, 148),   // 静青·玉色
            Color.FromArgb(56, 91, 148),   // 静青·松花
            Color.FromArgb(56, 91, 148),   // 静青·藕荷
            Color.FromArgb(56, 91, 148),   // 静青·桃粉
            Color.FromArgb(56, 91, 148),   // 静青·奶油黄
            Color.FromArgb(56, 91, 148),   // 静青·香槟金
            Color.FromArgb(56, 91, 148),   // 静青·米灰
            Color.FromArgb(56, 91, 148),   // 静青·燕麦
            Color.FromArgb(37, 45, 61),   // 幽黛·月白
            Color.FromArgb(37, 45, 61),   // 幽黛·玉色
            Color.FromArgb(37, 45, 61),   // 幽黛·松花
            Color.FromArgb(37, 45, 61),   // 幽黛·藕荷
            Color.FromArgb(37, 45, 61),   // 幽黛·桃粉
            Color.FromArgb(37, 45, 61),   // 幽黛·奶油黄
            Color.FromArgb(37, 45, 61),   // 幽黛·香槟金
            Color.FromArgb(37, 45, 61),   // 幽黛·米灰
            Color.FromArgb(37, 45, 61),   // 幽黛·燕麦
            Color.FromArgb(69, 86, 128),   // 海蓝·月白
            Color.FromArgb(69, 86, 128),   // 海蓝·玉色
            Color.FromArgb(69, 86, 128),   // 海蓝·松花
            Color.FromArgb(69, 86, 128),   // 海蓝·藕荷
            Color.FromArgb(69, 86, 128),   // 海蓝·桃粉
            Color.FromArgb(69, 86, 128),   // 海蓝·奶油黄
            Color.FromArgb(69, 86, 128),   // 海蓝·香槟金
            Color.FromArgb(69, 86, 128),   // 海蓝·米灰
            Color.FromArgb(69, 86, 128),   // 海蓝·燕麦
            Color.FromArgb(71, 95, 168),   // 涛青·月白
            Color.FromArgb(71, 95, 168),   // 涛青·玉色
            Color.FromArgb(71, 95, 168),   // 涛青·松花
            Color.FromArgb(71, 95, 168),   // 涛青·藕荷
            Color.FromArgb(71, 95, 168),   // 涛青·桃粉
            Color.FromArgb(71, 95, 168),   // 涛青·奶油黄
            Color.FromArgb(71, 95, 168),   // 涛青·香槟金
            Color.FromArgb(71, 95, 168),   // 涛青·米灰
            Color.FromArgb(71, 95, 168),   // 涛青·燕麦
            Color.FromArgb(55, 63, 92),   // 沉青·月白
            Color.FromArgb(55, 63, 92),   // 沉青·玉色
            Color.FromArgb(55, 63, 92),   // 沉青·松花
            Color.FromArgb(55, 63, 92),   // 沉青·藕荷
            Color.FromArgb(55, 63, 92),   // 沉青·桃粉
            Color.FromArgb(55, 63, 92),   // 沉青·奶油黄
            Color.FromArgb(55, 63, 92),   // 沉青·香槟金
            Color.FromArgb(55, 63, 92),   // 沉青·米灰
            Color.FromArgb(55, 63, 92),   // 沉青·燕麦
            Color.FromArgb(161, 172, 227),   // 素青·月白
            Color.FromArgb(161, 172, 227),   // 素青·玉色
            Color.FromArgb(161, 172, 227),   // 素青·松花
            Color.FromArgb(161, 172, 227),   // 素青·藕荷
            Color.FromArgb(161, 172, 227),   // 素青·桃粉
            Color.FromArgb(161, 172, 227),   // 素青·奶油黄
            Color.FromArgb(161, 172, 227),   // 素青·香槟金
            Color.FromArgb(161, 172, 227),   // 素青·米灰
            Color.FromArgb(161, 172, 227),   // 素青·燕麦
            Color.FromArgb(56, 67, 148),   // 寒蓝·月白
            Color.FromArgb(56, 67, 148),   // 寒蓝·玉色
            Color.FromArgb(56, 67, 148),   // 寒蓝·松花
            Color.FromArgb(56, 67, 148),   // 寒蓝·藕荷
            Color.FromArgb(56, 67, 148),   // 寒蓝·桃粉
            Color.FromArgb(56, 67, 148),   // 寒蓝·奶油黄
            Color.FromArgb(56, 67, 148),   // 寒蓝·香槟金
            Color.FromArgb(56, 67, 148),   // 寒蓝·米灰
            Color.FromArgb(56, 67, 148),   // 寒蓝·燕麦
            Color.FromArgb(64, 67, 97),   // 沁蓝·月白
            Color.FromArgb(64, 67, 97),   // 沁蓝·玉色
            Color.FromArgb(64, 67, 97),   // 沁蓝·松花
            Color.FromArgb(64, 67, 97),   // 沁蓝·藕荷
            Color.FromArgb(64, 67, 97),   // 沁蓝·桃粉
            Color.FromArgb(64, 67, 97),   // 沁蓝·奶油黄
            Color.FromArgb(64, 67, 97),   // 沁蓝·香槟金
            Color.FromArgb(64, 67, 97),   // 沁蓝·米灰
            Color.FromArgb(64, 67, 97),   // 沁蓝·燕麦
            Color.FromArgb(69, 72, 128),   // 霁蓝·月白
            Color.FromArgb(69, 72, 128),   // 霁蓝·玉色
            Color.FromArgb(69, 72, 128),   // 霁蓝·松花
            Color.FromArgb(69, 72, 128),   // 霁蓝·藕荷
            Color.FromArgb(69, 72, 128),   // 霁蓝·桃粉
            Color.FromArgb(69, 72, 128),   // 霁蓝·奶油黄
            Color.FromArgb(69, 72, 128),   // 霁蓝·香槟金
            Color.FromArgb(69, 72, 128),   // 霁蓝·米灰
            Color.FromArgb(69, 72, 128),   // 霁蓝·燕麦
            Color.FromArgb(155, 155, 235),   // 天碧·月白
            Color.FromArgb(155, 155, 235),   // 天碧·玉色
            Color.FromArgb(155, 155, 235),   // 天碧·松花
            Color.FromArgb(155, 155, 235),   // 天碧·藕荷
            Color.FromArgb(155, 155, 235),   // 天碧·桃粉
            Color.FromArgb(155, 155, 235),   // 天碧·奶油黄
            Color.FromArgb(155, 155, 235),   // 天碧·香槟金
            Color.FromArgb(155, 155, 235),   // 天碧·米灰
            Color.FromArgb(155, 155, 235),   // 天碧·燕麦
            Color.FromArgb(117, 113, 189),   // 碧青·月白
            Color.FromArgb(117, 113, 189),   // 碧青·玉色
            Color.FromArgb(117, 113, 189),   // 碧青·松花
            Color.FromArgb(117, 113, 189),   // 碧青·藕荷
            Color.FromArgb(117, 113, 189),   // 碧青·桃粉
            Color.FromArgb(117, 113, 189),   // 碧青·奶油黄
            Color.FromArgb(117, 113, 189),   // 碧青·香槟金
            Color.FromArgb(117, 113, 189),   // 碧青·米灰
            Color.FromArgb(117, 113, 189),   // 碧青·燕麦
            Color.FromArgb(58, 54, 112),   // 砚青·月白
            Color.FromArgb(58, 54, 112),   // 砚青·玉色
            Color.FromArgb(58, 54, 112),   // 砚青·松花
            Color.FromArgb(58, 54, 112),   // 砚青·藕荷
            Color.FromArgb(58, 54, 112),   // 砚青·桃粉
            Color.FromArgb(58, 54, 112),   // 砚青·奶油黄
            Color.FromArgb(58, 54, 112),   // 砚青·香槟金
            Color.FromArgb(58, 54, 112),   // 砚青·米灰
            Color.FromArgb(58, 54, 112),   // 砚青·燕麦
            Color.FromArgb(67, 56, 148),   // 冷蓝·月白
            Color.FromArgb(67, 56, 148),   // 冷蓝·玉色
            Color.FromArgb(67, 56, 148),   // 冷蓝·松花
            Color.FromArgb(67, 56, 148),   // 冷蓝·藕荷
            Color.FromArgb(67, 56, 148),   // 冷蓝·桃粉
            Color.FromArgb(67, 56, 148),   // 冷蓝·奶油黄
            Color.FromArgb(67, 56, 148),   // 冷蓝·香槟金
            Color.FromArgb(67, 56, 148),   // 冷蓝·米灰
            Color.FromArgb(67, 56, 148),   // 冷蓝·燕麦
            Color.FromArgb(70, 64, 97),   // 秋青·月白
            Color.FromArgb(70, 64, 97),   // 秋青·玉色
            Color.FromArgb(70, 64, 97),   // 秋青·松花
            Color.FromArgb(70, 64, 97),   // 秋青·藕荷
            Color.FromArgb(70, 64, 97),   // 秋青·桃粉
            Color.FromArgb(70, 64, 97),   // 秋青·奶油黄
            Color.FromArgb(70, 64, 97),   // 秋青·香槟金
            Color.FromArgb(70, 64, 97),   // 秋青·米灰
            Color.FromArgb(70, 64, 97),   // 秋青·燕麦
            Color.FromArgb(173, 161, 227),   // 云蓝·月白
            Color.FromArgb(173, 161, 227),   // 云蓝·玉色
            Color.FromArgb(173, 161, 227),   // 云蓝·松花
            Color.FromArgb(173, 161, 227),   // 云蓝·藕荷
            Color.FromArgb(173, 161, 227),   // 云蓝·桃粉
            Color.FromArgb(173, 161, 227),   // 云蓝·奶油黄
            Color.FromArgb(173, 161, 227),   // 云蓝·香槟金
            Color.FromArgb(173, 161, 227),   // 云蓝·米灰
            Color.FromArgb(173, 161, 227),   // 云蓝·燕麦
            Color.FromArgb(175, 155, 235),   // 露蓝·月白
            Color.FromArgb(175, 155, 235),   // 露蓝·玉色
            Color.FromArgb(175, 155, 235),   // 露蓝·松花
            Color.FromArgb(175, 155, 235),   // 露蓝·藕荷
            Color.FromArgb(175, 155, 235),   // 露蓝·桃粉
            Color.FromArgb(175, 155, 235),   // 露蓝·奶油黄
            Color.FromArgb(175, 155, 235),   // 露蓝·香槟金
            Color.FromArgb(175, 155, 235),   // 露蓝·米灰
            Color.FromArgb(175, 155, 235),   // 露蓝·燕麦
            Color.FromArgb(43, 84, 64),   // 松针墨绿·月白
            Color.FromArgb(43, 84, 64),   // 松针墨绿·玉色
            Color.FromArgb(43, 84, 64),   // 松针墨绿·松花
            Color.FromArgb(43, 84, 64),   // 松针墨绿·藕荷
            Color.FromArgb(43, 84, 64),   // 松针墨绿·桃粉
            Color.FromArgb(43, 84, 64),   // 松针墨绿·奶油黄
            Color.FromArgb(43, 84, 64),   // 松针墨绿·香槟金
            Color.FromArgb(43, 84, 64),   // 松针墨绿·米灰
            Color.FromArgb(43, 84, 64),   // 松针墨绿·燕麦
            Color.FromArgb(34, 104, 72),   // 森林绿·月白
            Color.FromArgb(34, 104, 72),   // 森林绿·玉色
            Color.FromArgb(34, 104, 72),   // 森林绿·松花
            Color.FromArgb(34, 104, 72),   // 森林绿·藕荷
            Color.FromArgb(34, 104, 72),   // 森林绿·桃粉
            Color.FromArgb(34, 104, 72),   // 森林绿·奶油黄
            Color.FromArgb(34, 104, 72),   // 森林绿·香槟金
            Color.FromArgb(34, 104, 72),   // 森林绿·米灰
            Color.FromArgb(34, 104, 72),   // 森林绿·燕麦
            Color.FromArgb(94, 110, 58),   // 苔绿·月白
            Color.FromArgb(94, 110, 58),   // 苔绿·玉色
            Color.FromArgb(94, 110, 58),   // 苔绿·松花
            Color.FromArgb(94, 110, 58),   // 苔绿·藕荷
            Color.FromArgb(94, 110, 58),   // 苔绿·桃粉
            Color.FromArgb(94, 110, 58),   // 苔绿·奶油黄
            Color.FromArgb(94, 110, 58),   // 苔绿·香槟金
            Color.FromArgb(94, 110, 58),   // 苔绿·米灰
            Color.FromArgb(94, 110, 58),   // 苔绿·燕麦
            Color.FromArgb(26, 74, 58),   // 墨绿·月白
            Color.FromArgb(26, 74, 58),   // 墨绿·玉色
            Color.FromArgb(26, 74, 58),   // 墨绿·松花
            Color.FromArgb(26, 74, 58),   // 墨绿·藕荷
            Color.FromArgb(26, 74, 58),   // 墨绿·桃粉
            Color.FromArgb(26, 74, 58),   // 墨绿·奶油黄
            Color.FromArgb(26, 74, 58),   // 墨绿·香槟金
            Color.FromArgb(26, 74, 58),   // 墨绿·米灰
            Color.FromArgb(26, 74, 58),   // 墨绿·燕麦
            Color.FromArgb(78, 118, 92),   // 竹青·月白
            Color.FromArgb(78, 118, 92),   // 竹青·玉色
            Color.FromArgb(78, 118, 92),   // 竹青·松花
            Color.FromArgb(78, 118, 92),   // 竹青·藕荷
            Color.FromArgb(78, 118, 92),   // 竹青·桃粉
            Color.FromArgb(78, 118, 92),   // 竹青·奶油黄
            Color.FromArgb(78, 118, 92),   // 竹青·香槟金
            Color.FromArgb(78, 118, 92),   // 竹青·米灰
            Color.FromArgb(78, 118, 92),   // 竹青·燕麦
            Color.FromArgb(108, 116, 52),   // 橄榄绿·月白
            Color.FromArgb(108, 116, 52),   // 橄榄绿·玉色
            Color.FromArgb(108, 116, 52),   // 橄榄绿·松花
            Color.FromArgb(108, 116, 52),   // 橄榄绿·藕荷
            Color.FromArgb(108, 116, 52),   // 橄榄绿·桃粉
            Color.FromArgb(108, 116, 52),   // 橄榄绿·奶油黄
            Color.FromArgb(108, 116, 52),   // 橄榄绿·香槟金
            Color.FromArgb(108, 116, 52),   // 橄榄绿·米灰
            Color.FromArgb(108, 116, 52),   // 橄榄绿·燕麦
            Color.FromArgb(107, 142, 35),   // 苔藓绿·月白
            Color.FromArgb(107, 142, 35),   // 苔藓绿·玉色
            Color.FromArgb(107, 142, 35),   // 苔藓绿·松花
            Color.FromArgb(107, 142, 35),   // 苔藓绿·藕荷
            Color.FromArgb(107, 142, 35),   // 苔藓绿·桃粉
            Color.FromArgb(107, 142, 35),   // 苔藓绿·奶油黄
            Color.FromArgb(107, 142, 35),   // 苔藓绿·香槟金
            Color.FromArgb(107, 142, 35),   // 苔藓绿·米灰
            Color.FromArgb(107, 142, 35),   // 苔藓绿·燕麦
            Color.FromArgb(46, 178, 118),   // 翡翠·月白
            Color.FromArgb(46, 178, 118),   // 翡翠·玉色
            Color.FromArgb(46, 178, 118),   // 翡翠·松花
            Color.FromArgb(46, 178, 118),   // 翡翠·藕荷
            Color.FromArgb(46, 178, 118),   // 翡翠·桃粉
            Color.FromArgb(46, 178, 118),   // 翡翠·奶油黄
            Color.FromArgb(46, 178, 118),   // 翡翠·香槟金
            Color.FromArgb(46, 178, 118),   // 翡翠·米灰
            Color.FromArgb(46, 178, 118),   // 翡翠·燕麦
            Color.FromArgb(95, 194, 74),   // 草绿·月白
            Color.FromArgb(95, 194, 74),   // 草绿·玉色
            Color.FromArgb(95, 194, 74),   // 草绿·松花
            Color.FromArgb(95, 194, 74),   // 草绿·藕荷
            Color.FromArgb(95, 194, 74),   // 草绿·桃粉
            Color.FromArgb(95, 194, 74),   // 草绿·奶油黄
            Color.FromArgb(95, 194, 74),   // 草绿·香槟金
            Color.FromArgb(95, 194, 74),   // 草绿·米灰
            Color.FromArgb(95, 194, 74),   // 草绿·燕麦
            Color.FromArgb(146, 168, 130),   // 鼠尾草·月白
            Color.FromArgb(146, 168, 130),   // 鼠尾草·玉色
            Color.FromArgb(146, 168, 130),   // 鼠尾草·松花
            Color.FromArgb(146, 168, 130),   // 鼠尾草·藕荷
            Color.FromArgb(146, 168, 130),   // 鼠尾草·桃粉
            Color.FromArgb(146, 168, 130),   // 鼠尾草·奶油黄
            Color.FromArgb(146, 168, 130),   // 鼠尾草·香槟金
            Color.FromArgb(146, 168, 130),   // 鼠尾草·米灰
            Color.FromArgb(146, 168, 130),   // 鼠尾草·燕麦
            Color.FromArgb(127, 224, 176),   // 薄荷绿·月白
            Color.FromArgb(127, 224, 176),   // 薄荷绿·玉色
            Color.FromArgb(127, 224, 176),   // 薄荷绿·松花
            Color.FromArgb(127, 224, 176),   // 薄荷绿·藕荷
            Color.FromArgb(127, 224, 176),   // 薄荷绿·桃粉
            Color.FromArgb(127, 224, 176),   // 薄荷绿·奶油黄
            Color.FromArgb(127, 224, 176),   // 薄荷绿·香槟金
            Color.FromArgb(127, 224, 176),   // 薄荷绿·米灰
            Color.FromArgb(127, 224, 176),   // 薄荷绿·燕麦
            Color.FromArgb(168, 198, 60),   // 黄绿·月白
            Color.FromArgb(168, 198, 60),   // 黄绿·玉色
            Color.FromArgb(168, 198, 60),   // 黄绿·松花
            Color.FromArgb(168, 198, 60),   // 黄绿·藕荷
            Color.FromArgb(168, 198, 60),   // 黄绿·桃粉
            Color.FromArgb(168, 198, 60),   // 黄绿·奶油黄
            Color.FromArgb(168, 198, 60),   // 黄绿·香槟金
            Color.FromArgb(168, 198, 60),   // 黄绿·米灰
            Color.FromArgb(168, 198, 60),   // 黄绿·燕麦
            Color.FromArgb(96, 140, 110),   // 苍绿·月白
            Color.FromArgb(96, 140, 110),   // 苍绿·玉色
            Color.FromArgb(96, 140, 110),   // 苍绿·松花
            Color.FromArgb(96, 140, 110),   // 苍绿·藕荷
            Color.FromArgb(96, 140, 110),   // 苍绿·桃粉
            Color.FromArgb(96, 140, 110),   // 苍绿·奶油黄
            Color.FromArgb(96, 140, 110),   // 苍绿·香槟金
            Color.FromArgb(96, 140, 110),   // 苍绿·米灰
            Color.FromArgb(96, 140, 110),   // 苍绿·燕麦
            Color.FromArgb(74, 110, 64),   // 青苔·月白
            Color.FromArgb(74, 110, 64),   // 青苔·玉色
            Color.FromArgb(74, 110, 64),   // 青苔·松花
            Color.FromArgb(74, 110, 64),   // 青苔·藕荷
            Color.FromArgb(74, 110, 64),   // 青苔·桃粉
            Color.FromArgb(74, 110, 64),   // 青苔·奶油黄
            Color.FromArgb(74, 110, 64),   // 青苔·香槟金
            Color.FromArgb(74, 110, 64),   // 青苔·米灰
            Color.FromArgb(74, 110, 64),   // 青苔·燕麦
            Color.FromArgb(28, 66, 52),   // 深松·月白
            Color.FromArgb(28, 66, 52),   // 深松·玉色
            Color.FromArgb(28, 66, 52),   // 深松·松花
            Color.FromArgb(28, 66, 52),   // 深松·藕荷
            Color.FromArgb(28, 66, 52),   // 深松·桃粉
            Color.FromArgb(28, 66, 52),   // 深松·奶油黄
            Color.FromArgb(28, 66, 52),   // 深松·香槟金
            Color.FromArgb(28, 66, 52),   // 深松·米灰
            Color.FromArgb(28, 66, 52),   // 深松·燕麦
            Color.FromArgb(0, 128, 110),   // 孔雀绿·月白
            Color.FromArgb(0, 128, 110),   // 孔雀绿·玉色
            Color.FromArgb(0, 128, 110),   // 孔雀绿·松花
            Color.FromArgb(0, 128, 110),   // 孔雀绿·藕荷
            Color.FromArgb(0, 128, 110),   // 孔雀绿·桃粉
            Color.FromArgb(0, 128, 110),   // 孔雀绿·奶油黄
            Color.FromArgb(0, 128, 110),   // 孔雀绿·香槟金
            Color.FromArgb(0, 128, 110),   // 孔雀绿·米灰
            Color.FromArgb(0, 128, 110),   // 孔雀绿·燕麦
            Color.FromArgb(132, 148, 96),   // 苔痕·月白
            Color.FromArgb(132, 148, 96),   // 苔痕·玉色
            Color.FromArgb(132, 148, 96),   // 苔痕·松花
            Color.FromArgb(132, 148, 96),   // 苔痕·藕荷
            Color.FromArgb(132, 148, 96),   // 苔痕·桃粉
            Color.FromArgb(132, 148, 96),   // 苔痕·奶油黄
            Color.FromArgb(132, 148, 96),   // 苔痕·香槟金
            Color.FromArgb(132, 148, 96),   // 苔痕·米灰
            Color.FromArgb(132, 148, 96),   // 苔痕·燕麦
            Color.FromArgb(89, 97, 64),   // 松绿·月白
            Color.FromArgb(89, 97, 64),   // 松绿·玉色
            Color.FromArgb(89, 97, 64),   // 松绿·松花
            Color.FromArgb(89, 97, 64),   // 松绿·藕荷
            Color.FromArgb(89, 97, 64),   // 松绿·桃粉
            Color.FromArgb(89, 97, 64),   // 松绿·奶油黄
            Color.FromArgb(89, 97, 64),   // 松绿·香槟金
            Color.FromArgb(89, 97, 64),   // 松绿·米灰
            Color.FromArgb(89, 97, 64),   // 松绿·燕麦
            Color.FromArgb(109, 128, 69),   // 杉绿·月白
            Color.FromArgb(109, 128, 69),   // 杉绿·玉色
            Color.FromArgb(109, 128, 69),   // 杉绿·松花
            Color.FromArgb(109, 128, 69),   // 杉绿·藕荷
            Color.FromArgb(109, 128, 69),   // 杉绿·桃粉
            Color.FromArgb(109, 128, 69),   // 杉绿·奶油黄
            Color.FromArgb(109, 128, 69),   // 杉绿·香槟金
            Color.FromArgb(109, 128, 69),   // 杉绿·米灰
            Color.FromArgb(109, 128, 69),   // 杉绿·燕麦
            Color.FromArgb(132, 168, 71),   // 柳绿·月白
            Color.FromArgb(132, 168, 71),   // 柳绿·玉色
            Color.FromArgb(132, 168, 71),   // 柳绿·松花
            Color.FromArgb(132, 168, 71),   // 柳绿·藕荷
            Color.FromArgb(132, 168, 71),   // 柳绿·桃粉
            Color.FromArgb(132, 168, 71),   // 柳绿·奶油黄
            Color.FromArgb(132, 168, 71),   // 柳绿·香槟金
            Color.FromArgb(132, 168, 71),   // 柳绿·米灰
            Color.FromArgb(132, 168, 71),   // 柳绿·燕麦
            Color.FromArgb(157, 189, 113),   // 豆绿·月白
            Color.FromArgb(157, 189, 113),   // 豆绿·玉色
            Color.FromArgb(157, 189, 113),   // 豆绿·松花
            Color.FromArgb(157, 189, 113),   // 豆绿·藕荷
            Color.FromArgb(157, 189, 113),   // 豆绿·桃粉
            Color.FromArgb(157, 189, 113),   // 豆绿·奶油黄
            Color.FromArgb(157, 189, 113),   // 豆绿·香槟金
            Color.FromArgb(157, 189, 113),   // 豆绿·米灰
            Color.FromArgb(157, 189, 113),   // 豆绿·燕麦
            Color.FromArgb(85, 112, 54),   // 茶绿·月白
            Color.FromArgb(85, 112, 54),   // 茶绿·玉色
            Color.FromArgb(85, 112, 54),   // 茶绿·松花
            Color.FromArgb(85, 112, 54),   // 茶绿·藕荷
            Color.FromArgb(85, 112, 54),   // 茶绿·桃粉
            Color.FromArgb(85, 112, 54),   // 茶绿·奶油黄
            Color.FromArgb(85, 112, 54),   // 茶绿·香槟金
            Color.FromArgb(85, 112, 54),   // 茶绿·米灰
            Color.FromArgb(85, 112, 54),   // 茶绿·燕麦
            Color.FromArgb(99, 148, 56),   // 葱绿·月白
            Color.FromArgb(99, 148, 56),   // 葱绿·玉色
            Color.FromArgb(99, 148, 56),   // 葱绿·松花
            Color.FromArgb(99, 148, 56),   // 葱绿·藕荷
            Color.FromArgb(99, 148, 56),   // 葱绿·桃粉
            Color.FromArgb(99, 148, 56),   // 葱绿·奶油黄
            Color.FromArgb(99, 148, 56),   // 葱绿·香槟金
            Color.FromArgb(99, 148, 56),   // 葱绿·米灰
            Color.FromArgb(99, 148, 56),   // 葱绿·燕麦
            Color.FromArgb(78, 97, 64),   // 苔青·月白
            Color.FromArgb(78, 97, 64),   // 苔青·玉色
            Color.FromArgb(78, 97, 64),   // 苔青·松花
            Color.FromArgb(78, 97, 64),   // 苔青·藕荷
            Color.FromArgb(78, 97, 64),   // 苔青·桃粉
            Color.FromArgb(78, 97, 64),   // 苔青·奶油黄
            Color.FromArgb(78, 97, 64),   // 苔青·香槟金
            Color.FromArgb(78, 97, 64),   // 苔青·米灰
            Color.FromArgb(78, 97, 64),   // 苔青·燕麦
            Color.FromArgb(90, 128, 69),   // 碧绿·月白
            Color.FromArgb(90, 128, 69),   // 碧绿·玉色
            Color.FromArgb(90, 128, 69),   // 碧绿·松花
            Color.FromArgb(90, 128, 69),   // 碧绿·藕荷
            Color.FromArgb(90, 128, 69),   // 碧绿·桃粉
            Color.FromArgb(90, 128, 69),   // 碧绿·奶油黄
            Color.FromArgb(90, 128, 69),   // 碧绿·香槟金
            Color.FromArgb(90, 128, 69),   // 碧绿·米灰
            Color.FromArgb(90, 128, 69),   // 碧绿·燕麦
            Color.FromArgb(180, 235, 155),   // 浅绿·月白
            Color.FromArgb(180, 235, 155),   // 浅绿·玉色
            Color.FromArgb(180, 235, 155),   // 浅绿·松花
            Color.FromArgb(180, 235, 155),   // 浅绿·藕荷
            Color.FromArgb(180, 235, 155),   // 浅绿·桃粉
            Color.FromArgb(180, 235, 155),   // 浅绿·奶油黄
            Color.FromArgb(180, 235, 155),   // 浅绿·香槟金
            Color.FromArgb(180, 235, 155),   // 浅绿·米灰
            Color.FromArgb(180, 235, 155),   // 浅绿·燕麦
            Color.FromArgb(181, 219, 167),   // 嫩绿·月白
            Color.FromArgb(181, 219, 167),   // 嫩绿·玉色
            Color.FromArgb(181, 219, 167),   // 嫩绿·松花
            Color.FromArgb(181, 219, 167),   // 嫩绿·藕荷
            Color.FromArgb(181, 219, 167),   // 嫩绿·桃粉
            Color.FromArgb(181, 219, 167),   // 嫩绿·奶油黄
            Color.FromArgb(181, 219, 167),   // 嫩绿·香槟金
            Color.FromArgb(181, 219, 167),   // 嫩绿·米灰
            Color.FromArgb(181, 219, 167),   // 嫩绿·燕麦
            Color.FromArgb(175, 227, 161),   // 新绿·月白
            Color.FromArgb(175, 227, 161),   // 新绿·玉色
            Color.FromArgb(175, 227, 161),   // 新绿·松花
            Color.FromArgb(175, 227, 161),   // 新绿·藕荷
            Color.FromArgb(175, 227, 161),   // 新绿·桃粉
            Color.FromArgb(175, 227, 161),   // 新绿·奶油黄
            Color.FromArgb(175, 227, 161),   // 新绿·香槟金
            Color.FromArgb(175, 227, 161),   // 新绿·米灰
            Color.FromArgb(175, 227, 161),   // 新绿·燕麦
            Color.FromArgb(69, 148, 56),   // 春绿·月白
            Color.FromArgb(69, 148, 56),   // 春绿·玉色
            Color.FromArgb(69, 148, 56),   // 春绿·松花
            Color.FromArgb(69, 148, 56),   // 春绿·藕荷
            Color.FromArgb(69, 148, 56),   // 春绿·桃粉
            Color.FromArgb(69, 148, 56),   // 春绿·奶油黄
            Color.FromArgb(69, 148, 56),   // 春绿·香槟金
            Color.FromArgb(69, 148, 56),   // 春绿·米灰
            Color.FromArgb(69, 148, 56),   // 春绿·燕麦
            Color.FromArgb(39, 61, 37),   // 苍翠·月白
            Color.FromArgb(39, 61, 37),   // 苍翠·玉色
            Color.FromArgb(39, 61, 37),   // 苍翠·松花
            Color.FromArgb(39, 61, 37),   // 苍翠·藕荷
            Color.FromArgb(39, 61, 37),   // 苍翠·桃粉
            Color.FromArgb(39, 61, 37),   // 苍翠·奶油黄
            Color.FromArgb(39, 61, 37),   // 苍翠·香槟金
            Color.FromArgb(39, 61, 37),   // 苍翠·米灰
            Color.FromArgb(39, 61, 37),   // 苍翠·燕麦
            Color.FromArgb(71, 128, 69),   // 翠青·月白
            Color.FromArgb(71, 128, 69),   // 翠青·玉色
            Color.FromArgb(71, 128, 69),   // 翠青·松花
            Color.FromArgb(71, 128, 69),   // 翠青·藕荷
            Color.FromArgb(71, 128, 69),   // 翠青·桃粉
            Color.FromArgb(71, 128, 69),   // 翠青·奶油黄
            Color.FromArgb(71, 128, 69),   // 翠青·香槟金
            Color.FromArgb(71, 128, 69),   // 翠青·米灰
            Color.FromArgb(71, 128, 69),   // 翠青·燕麦
            Color.FromArgb(72, 168, 71),   // 玉绿·月白
            Color.FromArgb(72, 168, 71),   // 玉绿·玉色
            Color.FromArgb(72, 168, 71),   // 玉绿·松花
            Color.FromArgb(72, 168, 71),   // 玉绿·藕荷
            Color.FromArgb(72, 168, 71),   // 玉绿·桃粉
            Color.FromArgb(72, 168, 71),   // 玉绿·奶油黄
            Color.FromArgb(72, 168, 71),   // 玉绿·香槟金
            Color.FromArgb(72, 168, 71),   // 玉绿·米灰
            Color.FromArgb(72, 168, 71),   // 玉绿·燕麦
            Color.FromArgb(55, 92, 57),   // 墨翠·月白
            Color.FromArgb(55, 92, 57),   // 墨翠·玉色
            Color.FromArgb(55, 92, 57),   // 墨翠·松花
            Color.FromArgb(55, 92, 57),   // 墨翠·藕荷
            Color.FromArgb(55, 92, 57),   // 墨翠·桃粉
            Color.FromArgb(55, 92, 57),   // 墨翠·奶油黄
            Color.FromArgb(55, 92, 57),   // 墨翠·香槟金
            Color.FromArgb(55, 92, 57),   // 墨翠·米灰
            Color.FromArgb(55, 92, 57),   // 墨翠·燕麦
            Color.FromArgb(54, 112, 61),   // 石松·月白
            Color.FromArgb(54, 112, 61),   // 石松·玉色
            Color.FromArgb(54, 112, 61),   // 石松·松花
            Color.FromArgb(54, 112, 61),   // 石松·藕荷
            Color.FromArgb(54, 112, 61),   // 石松·桃粉
            Color.FromArgb(54, 112, 61),   // 石松·奶油黄
            Color.FromArgb(54, 112, 61),   // 石松·香槟金
            Color.FromArgb(54, 112, 61),   // 石松·米灰
            Color.FromArgb(54, 112, 61),   // 石松·燕麦
            Color.FromArgb(56, 148, 72),   // 竹绿·月白
            Color.FromArgb(56, 148, 72),   // 竹绿·玉色
            Color.FromArgb(56, 148, 72),   // 竹绿·松花
            Color.FromArgb(56, 148, 72),   // 竹绿·藕荷
            Color.FromArgb(56, 148, 72),   // 竹绿·桃粉
            Color.FromArgb(56, 148, 72),   // 竹绿·奶油黄
            Color.FromArgb(56, 148, 72),   // 竹绿·香槟金
            Color.FromArgb(56, 148, 72),   // 竹绿·米灰
            Color.FromArgb(56, 148, 72),   // 竹绿·燕麦
            Color.FromArgb(64, 97, 71),   // 苇绿·月白
            Color.FromArgb(64, 97, 71),   // 苇绿·玉色
            Color.FromArgb(64, 97, 71),   // 苇绿·松花
            Color.FromArgb(64, 97, 71),   // 苇绿·藕荷
            Color.FromArgb(64, 97, 71),   // 苇绿·桃粉
            Color.FromArgb(64, 97, 71),   // 苇绿·奶油黄
            Color.FromArgb(64, 97, 71),   // 苇绿·香槟金
            Color.FromArgb(64, 97, 71),   // 苇绿·米灰
            Color.FromArgb(64, 97, 71),   // 苇绿·燕麦
            Color.FromArgb(161, 227, 180),   // 水绿·月白
            Color.FromArgb(161, 227, 180),   // 水绿·玉色
            Color.FromArgb(161, 227, 180),   // 水绿·松花
            Color.FromArgb(161, 227, 180),   // 水绿·藕荷
            Color.FromArgb(161, 227, 180),   // 水绿·桃粉
            Color.FromArgb(161, 227, 180),   // 水绿·奶油黄
            Color.FromArgb(161, 227, 180),   // 水绿·香槟金
            Color.FromArgb(161, 227, 180),   // 水绿·米灰
            Color.FromArgb(161, 227, 180),   // 水绿·燕麦
            Color.FromArgb(71, 168, 103),   // 石绿·月白
            Color.FromArgb(71, 168, 103),   // 石绿·玉色
            Color.FromArgb(71, 168, 103),   // 石绿·松花
            Color.FromArgb(71, 168, 103),   // 石绿·藕荷
            Color.FromArgb(71, 168, 103),   // 石绿·桃粉
            Color.FromArgb(71, 168, 103),   // 石绿·奶油黄
            Color.FromArgb(71, 168, 103),   // 石绿·香槟金
            Color.FromArgb(71, 168, 103),   // 石绿·米灰
            Color.FromArgb(71, 168, 103),   // 石绿·燕麦
            Color.FromArgb(113, 189, 141),   // 橄榄青·月白
            Color.FromArgb(113, 189, 141),   // 橄榄青·玉色
            Color.FromArgb(113, 189, 141),   // 橄榄青·松花
            Color.FromArgb(113, 189, 141),   // 橄榄青·藕荷
            Color.FromArgb(113, 189, 141),   // 橄榄青·桃粉
            Color.FromArgb(113, 189, 141),   // 橄榄青·奶油黄
            Color.FromArgb(113, 189, 141),   // 橄榄青·香槟金
            Color.FromArgb(113, 189, 141),   // 橄榄青·米灰
            Color.FromArgb(113, 189, 141),   // 橄榄青·燕麦
            Color.FromArgb(54, 112, 79),   // 苹果绿·月白
            Color.FromArgb(54, 112, 79),   // 苹果绿·玉色
            Color.FromArgb(54, 112, 79),   // 苹果绿·松花
            Color.FromArgb(54, 112, 79),   // 苹果绿·藕荷
            Color.FromArgb(54, 112, 79),   // 苹果绿·桃粉
            Color.FromArgb(54, 112, 79),   // 苹果绿·奶油黄
            Color.FromArgb(54, 112, 79),   // 苹果绿·香槟金
            Color.FromArgb(54, 112, 79),   // 苹果绿·米灰
            Color.FromArgb(54, 112, 79),   // 苹果绿·燕麦
            Color.FromArgb(56, 148, 102),   // 抹茶·月白
            Color.FromArgb(56, 148, 102),   // 抹茶·玉色
            Color.FromArgb(56, 148, 102),   // 抹茶·松花
            Color.FromArgb(56, 148, 102),   // 抹茶·藕荷
            Color.FromArgb(56, 148, 102),   // 抹茶·桃粉
            Color.FromArgb(56, 148, 102),   // 抹茶·奶油黄
            Color.FromArgb(56, 148, 102),   // 抹茶·香槟金
            Color.FromArgb(56, 148, 102),   // 抹茶·米灰
            Color.FromArgb(56, 148, 102),   // 抹茶·燕麦
            Color.FromArgb(64, 97, 82),   // 芦绿·月白
            Color.FromArgb(64, 97, 82),   // 芦绿·玉色
            Color.FromArgb(64, 97, 82),   // 芦绿·松花
            Color.FromArgb(64, 97, 82),   // 芦绿·藕荷
            Color.FromArgb(64, 97, 82),   // 芦绿·桃粉
            Color.FromArgb(64, 97, 82),   // 芦绿·奶油黄
            Color.FromArgb(64, 97, 82),   // 芦绿·香槟金
            Color.FromArgb(64, 97, 82),   // 芦绿·米灰
            Color.FromArgb(64, 97, 82),   // 芦绿·燕麦
            Color.FromArgb(69, 128, 103),   // 桉绿·月白
            Color.FromArgb(69, 128, 103),   // 桉绿·玉色
            Color.FromArgb(69, 128, 103),   // 桉绿·松花
            Color.FromArgb(69, 128, 103),   // 桉绿·藕荷
            Color.FromArgb(69, 128, 103),   // 桉绿·桃粉
            Color.FromArgb(69, 128, 103),   // 桉绿·奶油黄
            Color.FromArgb(69, 128, 103),   // 桉绿·香槟金
            Color.FromArgb(69, 128, 103),   // 桉绿·米灰
            Color.FromArgb(69, 128, 103),   // 桉绿·燕麦
            Color.FromArgb(71, 168, 132),   // 松烟·月白
            Color.FromArgb(71, 168, 132),   // 松烟·玉色
            Color.FromArgb(71, 168, 132),   // 松烟·松花
            Color.FromArgb(71, 168, 132),   // 松烟·藕荷
            Color.FromArgb(71, 168, 132),   // 松烟·桃粉
            Color.FromArgb(71, 168, 132),   // 松烟·奶油黄
            Color.FromArgb(71, 168, 132),   // 松烟·香槟金
            Color.FromArgb(71, 168, 132),   // 松烟·米灰
            Color.FromArgb(71, 168, 132),   // 松烟·燕麦
            Color.FromArgb(113, 189, 166),   // 苇青·月白
            Color.FromArgb(113, 189, 166),   // 苇青·玉色
            Color.FromArgb(113, 189, 166),   // 苇青·松花
            Color.FromArgb(113, 189, 166),   // 苇青·藕荷
            Color.FromArgb(113, 189, 166),   // 苇青·桃粉
            Color.FromArgb(113, 189, 166),   // 苇青·奶油黄
            Color.FromArgb(113, 189, 166),   // 苇青·香槟金
            Color.FromArgb(113, 189, 166),   // 苇青·米灰
            Color.FromArgb(113, 189, 166),   // 苇青·燕麦
            Color.FromArgb(54, 112, 97),   // 蕨绿·月白
            Color.FromArgb(54, 112, 97),   // 蕨绿·玉色
            Color.FromArgb(54, 112, 97),   // 蕨绿·松花
            Color.FromArgb(54, 112, 97),   // 蕨绿·藕荷
            Color.FromArgb(54, 112, 97),   // 蕨绿·桃粉
            Color.FromArgb(54, 112, 97),   // 蕨绿·奶油黄
            Color.FromArgb(54, 112, 97),   // 蕨绿·香槟金
            Color.FromArgb(54, 112, 97),   // 蕨绿·米灰
            Color.FromArgb(54, 112, 97),   // 蕨绿·燕麦
            Color.FromArgb(56, 148, 129),   // 苔灰·月白
            Color.FromArgb(56, 148, 129),   // 苔灰·玉色
            Color.FromArgb(56, 148, 129),   // 苔灰·松花
            Color.FromArgb(56, 148, 129),   // 苔灰·藕荷
            Color.FromArgb(56, 148, 129),   // 苔灰·桃粉
            Color.FromArgb(56, 148, 129),   // 苔灰·奶油黄
            Color.FromArgb(56, 148, 129),   // 苔灰·香槟金
            Color.FromArgb(56, 148, 129),   // 苔灰·米灰
            Color.FromArgb(56, 148, 129),   // 苔灰·燕麦
            Color.FromArgb(88, 97, 64),   // 松青·月白
            Color.FromArgb(88, 97, 64),   // 松青·玉色
            Color.FromArgb(88, 97, 64),   // 松青·松花
            Color.FromArgb(88, 97, 64),   // 松青·藕荷
            Color.FromArgb(88, 97, 64),   // 松青·桃粉
            Color.FromArgb(88, 97, 64),   // 松青·奶油黄
            Color.FromArgb(88, 97, 64),   // 松青·香槟金
            Color.FromArgb(88, 97, 64),   // 松青·米灰
            Color.FromArgb(88, 97, 64),   // 松青·燕麦
            Color.FromArgb(106, 128, 69),   // 杉青·月白
            Color.FromArgb(106, 128, 69),   // 杉青·玉色
            Color.FromArgb(106, 128, 69),   // 杉青·松花
            Color.FromArgb(106, 128, 69),   // 杉青·藕荷
            Color.FromArgb(106, 128, 69),   // 杉青·桃粉
            Color.FromArgb(106, 128, 69),   // 杉青·奶油黄
            Color.FromArgb(106, 128, 69),   // 杉青·香槟金
            Color.FromArgb(106, 128, 69),   // 杉青·米灰
            Color.FromArgb(106, 128, 69),   // 杉青·燕麦
            Color.FromArgb(126, 168, 71),   // 柳青·月白
            Color.FromArgb(126, 168, 71),   // 柳青·玉色
            Color.FromArgb(126, 168, 71),   // 柳青·松花
            Color.FromArgb(126, 168, 71),   // 柳青·藕荷
            Color.FromArgb(126, 168, 71),   // 柳青·桃粉
            Color.FromArgb(126, 168, 71),   // 柳青·奶油黄
            Color.FromArgb(126, 168, 71),   // 柳青·香槟金
            Color.FromArgb(126, 168, 71),   // 柳青·米灰
            Color.FromArgb(126, 168, 71),   // 柳青·燕麦
            Color.FromArgb(151, 189, 113),   // 豆青·月白
            Color.FromArgb(151, 189, 113),   // 豆青·玉色
            Color.FromArgb(151, 189, 113),   // 豆青·松花
            Color.FromArgb(151, 189, 113),   // 豆青·藕荷
            Color.FromArgb(151, 189, 113),   // 豆青·桃粉
            Color.FromArgb(151, 189, 113),   // 豆青·奶油黄
            Color.FromArgb(151, 189, 113),   // 豆青·香槟金
            Color.FromArgb(151, 189, 113),   // 豆青·米灰
            Color.FromArgb(151, 189, 113),   // 豆青·燕麦
            Color.FromArgb(78, 112, 54),   // 茶青·月白
            Color.FromArgb(78, 112, 54),   // 茶青·玉色
            Color.FromArgb(78, 112, 54),   // 茶青·松花
            Color.FromArgb(78, 112, 54),   // 茶青·藕荷
            Color.FromArgb(78, 112, 54),   // 茶青·桃粉
            Color.FromArgb(78, 112, 54),   // 茶青·奶油黄
            Color.FromArgb(78, 112, 54),   // 茶青·香槟金
            Color.FromArgb(78, 112, 54),   // 茶青·米灰
            Color.FromArgb(78, 112, 54),   // 茶青·燕麦
            Color.FromArgb(86, 148, 56),   // 葱青·月白
            Color.FromArgb(86, 148, 56),   // 葱青·玉色
            Color.FromArgb(86, 148, 56),   // 葱青·松花
            Color.FromArgb(86, 148, 56),   // 葱青·藕荷
            Color.FromArgb(86, 148, 56),   // 葱青·桃粉
            Color.FromArgb(86, 148, 56),   // 葱青·奶油黄
            Color.FromArgb(86, 148, 56),   // 葱青·香槟金
            Color.FromArgb(86, 148, 56),   // 葱青·米灰
            Color.FromArgb(86, 148, 56),   // 葱青·燕麦
            Color.FromArgb(74, 97, 64),   // 竹翠·月白
            Color.FromArgb(74, 97, 64),   // 竹翠·玉色
            Color.FromArgb(74, 97, 64),   // 竹翠·松花
            Color.FromArgb(74, 97, 64),   // 竹翠·藕荷
            Color.FromArgb(74, 97, 64),   // 竹翠·桃粉
            Color.FromArgb(74, 97, 64),   // 竹翠·奶油黄
            Color.FromArgb(74, 97, 64),   // 竹翠·香槟金
            Color.FromArgb(74, 97, 64),   // 竹翠·米灰
            Color.FromArgb(74, 97, 64),   // 竹翠·燕麦
            Color.FromArgb(80, 128, 69),   // 翠绿·月白
            Color.FromArgb(80, 128, 69),   // 翠绿·玉色
            Color.FromArgb(80, 128, 69),   // 翠绿·松花
            Color.FromArgb(80, 128, 69),   // 翠绿·藕荷
            Color.FromArgb(80, 128, 69),   // 翠绿·桃粉
            Color.FromArgb(80, 128, 69),   // 翠绿·奶油黄
            Color.FromArgb(80, 128, 69),   // 翠绿·香槟金
            Color.FromArgb(80, 128, 69),   // 翠绿·米灰
            Color.FromArgb(80, 128, 69),   // 翠绿·燕麦
            Color.FromArgb(163, 235, 155),   // 浅翠·月白
            Color.FromArgb(163, 235, 155),   // 浅翠·玉色
            Color.FromArgb(163, 235, 155),   // 浅翠·松花
            Color.FromArgb(163, 235, 155),   // 浅翠·藕荷
            Color.FromArgb(163, 235, 155),   // 浅翠·桃粉
            Color.FromArgb(163, 235, 155),   // 浅翠·奶油黄
            Color.FromArgb(163, 235, 155),   // 浅翠·香槟金
            Color.FromArgb(163, 235, 155),   // 浅翠·米灰
            Color.FromArgb(163, 235, 155),   // 浅翠·燕麦
            Color.FromArgb(119, 189, 113),   // 春碧·月白
            Color.FromArgb(119, 189, 113),   // 春碧·玉色
            Color.FromArgb(119, 189, 113),   // 春碧·松花
            Color.FromArgb(119, 189, 113),   // 春碧·藕荷
            Color.FromArgb(119, 189, 113),   // 春碧·桃粉
            Color.FromArgb(119, 189, 113),   // 春碧·奶油黄
            Color.FromArgb(119, 189, 113),   // 春碧·香槟金
            Color.FromArgb(119, 189, 113),   // 春碧·米灰
            Color.FromArgb(119, 189, 113),   // 春碧·燕麦
            Color.FromArgb(161, 227, 165),   // 新碧·月白
            Color.FromArgb(161, 227, 165),   // 新碧·玉色
            Color.FromArgb(161, 227, 165),   // 新碧·松花
            Color.FromArgb(161, 227, 165),   // 新碧·藕荷
            Color.FromArgb(161, 227, 165),   // 新碧·桃粉
            Color.FromArgb(161, 227, 165),   // 新碧·奶油黄
            Color.FromArgb(161, 227, 165),   // 新碧·香槟金
            Color.FromArgb(161, 227, 165),   // 新碧·米灰
            Color.FromArgb(161, 227, 165),   // 新碧·燕麦
            Color.FromArgb(56, 148, 64),   // 芦青·月白
            Color.FromArgb(56, 148, 64),   // 芦青·玉色
            Color.FromArgb(56, 148, 64),   // 芦青·松花
            Color.FromArgb(56, 148, 64),   // 芦青·藕荷
            Color.FromArgb(56, 148, 64),   // 芦青·桃粉
            Color.FromArgb(56, 148, 64),   // 芦青·奶油黄
            Color.FromArgb(56, 148, 64),   // 芦青·香槟金
            Color.FromArgb(56, 148, 64),   // 芦青·米灰
            Color.FromArgb(56, 148, 64),   // 芦青·燕麦
            Color.FromArgb(64, 97, 70),   // 苇翠·月白
            Color.FromArgb(64, 97, 70),   // 苇翠·玉色
            Color.FromArgb(64, 97, 70),   // 苇翠·松花
            Color.FromArgb(64, 97, 70),   // 苇翠·藕荷
            Color.FromArgb(64, 97, 70),   // 苇翠·桃粉
            Color.FromArgb(64, 97, 70),   // 苇翠·奶油黄
            Color.FromArgb(64, 97, 70),   // 苇翠·香槟金
            Color.FromArgb(64, 97, 70),   // 苇翠·米灰
            Color.FromArgb(64, 97, 70),   // 苇翠·燕麦
            Color.FromArgb(69, 128, 84),   // 蕨青·月白
            Color.FromArgb(69, 128, 84),   // 蕨青·玉色
            Color.FromArgb(69, 128, 84),   // 蕨青·松花
            Color.FromArgb(69, 128, 84),   // 蕨青·藕荷
            Color.FromArgb(69, 128, 84),   // 蕨青·桃粉
            Color.FromArgb(69, 128, 84),   // 蕨青·奶油黄
            Color.FromArgb(69, 128, 84),   // 蕨青·香槟金
            Color.FromArgb(69, 128, 84),   // 蕨青·米灰
            Color.FromArgb(69, 128, 84),   // 蕨青·燕麦
            Color.FromArgb(71, 168, 104),   // 桉青·月白
            Color.FromArgb(71, 168, 104),   // 桉青·玉色
            Color.FromArgb(71, 168, 104),   // 桉青·松花
            Color.FromArgb(71, 168, 104),   // 桉青·藕荷
            Color.FromArgb(71, 168, 104),   // 桉青·桃粉
            Color.FromArgb(71, 168, 104),   // 桉青·奶油黄
            Color.FromArgb(71, 168, 104),   // 桉青·香槟金
            Color.FromArgb(71, 168, 104),   // 桉青·米灰
            Color.FromArgb(71, 168, 104),   // 桉青·燕麦
            Color.FromArgb(113, 189, 144),   // 苹果青·月白
            Color.FromArgb(113, 189, 144),   // 苹果青·玉色
            Color.FromArgb(113, 189, 144),   // 苹果青·松花
            Color.FromArgb(113, 189, 144),   // 苹果青·藕荷
            Color.FromArgb(113, 189, 144),   // 苹果青·桃粉
            Color.FromArgb(113, 189, 144),   // 苹果青·奶油黄
            Color.FromArgb(113, 189, 144),   // 苹果青·香槟金
            Color.FromArgb(113, 189, 144),   // 苹果青·米灰
            Color.FromArgb(113, 189, 144),   // 苹果青·燕麦
            Color.FromArgb(54, 112, 81),   // 抹茶绿·月白
            Color.FromArgb(54, 112, 81),   // 抹茶绿·玉色
            Color.FromArgb(54, 112, 81),   // 抹茶绿·松花
            Color.FromArgb(54, 112, 81),   // 抹茶绿·藕荷
            Color.FromArgb(54, 112, 81),   // 抹茶绿·桃粉
            Color.FromArgb(54, 112, 81),   // 抹茶绿·奶油黄
            Color.FromArgb(54, 112, 81),   // 抹茶绿·香槟金
            Color.FromArgb(54, 112, 81),   // 抹茶绿·米灰
            Color.FromArgb(54, 112, 81),   // 抹茶绿·燕麦
            Color.FromArgb(56, 148, 110),   // 草青·月白
            Color.FromArgb(56, 148, 110),   // 草青·玉色
            Color.FromArgb(56, 148, 110),   // 草青·松花
            Color.FromArgb(56, 148, 110),   // 草青·藕荷
            Color.FromArgb(56, 148, 110),   // 草青·桃粉
            Color.FromArgb(56, 148, 110),   // 草青·奶油黄
            Color.FromArgb(56, 148, 110),   // 草青·香槟金
            Color.FromArgb(56, 148, 110),   // 草青·米灰
            Color.FromArgb(56, 148, 110),   // 草青·燕麦
            Color.FromArgb(167, 219, 200),   // 嫩青·月白
            Color.FromArgb(167, 219, 200),   // 嫩青·玉色
            Color.FromArgb(167, 219, 200),   // 嫩青·松花
            Color.FromArgb(167, 219, 200),   // 嫩青·藕荷
            Color.FromArgb(167, 219, 200),   // 嫩青·桃粉
            Color.FromArgb(167, 219, 200),   // 嫩青·奶油黄
            Color.FromArgb(167, 219, 200),   // 嫩青·香槟金
            Color.FromArgb(167, 219, 200),   // 嫩青·米灰
            Color.FromArgb(167, 219, 200),   // 嫩青·燕麦
            Color.FromArgb(69, 128, 112),   // 苔碧·月白
            Color.FromArgb(69, 128, 112),   // 苔碧·玉色
            Color.FromArgb(69, 128, 112),   // 苔碧·松花
            Color.FromArgb(69, 128, 112),   // 苔碧·藕荷
            Color.FromArgb(69, 128, 112),   // 苔碧·桃粉
            Color.FromArgb(69, 128, 112),   // 苔碧·奶油黄
            Color.FromArgb(69, 128, 112),   // 苔碧·香槟金
            Color.FromArgb(69, 128, 112),   // 苔碧·米灰
            Color.FromArgb(69, 128, 112),   // 苔碧·燕麦
            Color.FromArgb(29, 61, 55),   // 苍碧·月白
            Color.FromArgb(29, 61, 55),   // 苍碧·玉色
            Color.FromArgb(29, 61, 55),   // 苍碧·松花
            Color.FromArgb(29, 61, 55),   // 苍碧·藕荷
            Color.FromArgb(29, 61, 55),   // 苍碧·桃粉
            Color.FromArgb(29, 61, 55),   // 苍碧·奶油黄
            Color.FromArgb(29, 61, 55),   // 苍碧·香槟金
            Color.FromArgb(29, 61, 55),   // 苍碧·米灰
            Color.FromArgb(29, 61, 55),   // 苍碧·燕麦
            Color.FromArgb(140, 42, 58),   // 酒红·月白
            Color.FromArgb(140, 42, 58),   // 酒红·玉色
            Color.FromArgb(140, 42, 58),   // 酒红·松花
            Color.FromArgb(140, 42, 58),   // 酒红·藕荷
            Color.FromArgb(140, 42, 58),   // 酒红·桃粉
            Color.FromArgb(140, 42, 58),   // 酒红·奶油黄
            Color.FromArgb(140, 42, 58),   // 酒红·香槟金
            Color.FromArgb(140, 42, 58),   // 酒红·米灰
            Color.FromArgb(140, 42, 58),   // 酒红·燕麦
            Color.FromArgb(150, 44, 64),   // 胭脂红·月白
            Color.FromArgb(150, 44, 64),   // 胭脂红·玉色
            Color.FromArgb(150, 44, 64),   // 胭脂红·松花
            Color.FromArgb(150, 44, 64),   // 胭脂红·藕荷
            Color.FromArgb(150, 44, 64),   // 胭脂红·桃粉
            Color.FromArgb(150, 44, 64),   // 胭脂红·奶油黄
            Color.FromArgb(150, 44, 64),   // 胭脂红·香槟金
            Color.FromArgb(150, 44, 64),   // 胭脂红·米灰
            Color.FromArgb(150, 44, 64),   // 胭脂红·燕麦
            Color.FromArgb(168, 62, 48),   // 朱砂·月白
            Color.FromArgb(168, 62, 48),   // 朱砂·玉色
            Color.FromArgb(168, 62, 48),   // 朱砂·松花
            Color.FromArgb(168, 62, 48),   // 朱砂·藕荷
            Color.FromArgb(168, 62, 48),   // 朱砂·桃粉
            Color.FromArgb(168, 62, 48),   // 朱砂·奶油黄
            Color.FromArgb(168, 62, 48),   // 朱砂·香槟金
            Color.FromArgb(168, 62, 48),   // 朱砂·米灰
            Color.FromArgb(168, 62, 48),   // 朱砂·燕麦
            Color.FromArgb(186, 74, 92),   // 海棠红·月白
            Color.FromArgb(186, 74, 92),   // 海棠红·玉色
            Color.FromArgb(186, 74, 92),   // 海棠红·松花
            Color.FromArgb(186, 74, 92),   // 海棠红·藕荷
            Color.FromArgb(186, 74, 92),   // 海棠红·桃粉
            Color.FromArgb(186, 74, 92),   // 海棠红·奶油黄
            Color.FromArgb(186, 74, 92),   // 海棠红·香槟金
            Color.FromArgb(186, 74, 92),   // 海棠红·米灰
            Color.FromArgb(186, 74, 92),   // 海棠红·燕麦
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·月白
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·玉色
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·松花
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·藕荷
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·桃粉
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·奶油黄
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·香槟金
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·米灰
            Color.FromArgb(196, 104, 104),   // 珊瑚粉·燕麦
            Color.FromArgb(188, 48, 40),   // 枫叶红·月白
            Color.FromArgb(188, 48, 40),   // 枫叶红·玉色
            Color.FromArgb(188, 48, 40),   // 枫叶红·松花
            Color.FromArgb(188, 48, 40),   // 枫叶红·藕荷
            Color.FromArgb(188, 48, 40),   // 枫叶红·桃粉
            Color.FromArgb(188, 48, 40),   // 枫叶红·奶油黄
            Color.FromArgb(188, 48, 40),   // 枫叶红·香槟金
            Color.FromArgb(188, 48, 40),   // 枫叶红·米灰
            Color.FromArgb(188, 48, 40),   // 枫叶红·燕麦
            Color.FromArgb(176, 74, 58),   // 砖红·月白
            Color.FromArgb(176, 74, 58),   // 砖红·玉色
            Color.FromArgb(176, 74, 58),   // 砖红·松花
            Color.FromArgb(176, 74, 58),   // 砖红·藕荷
            Color.FromArgb(176, 74, 58),   // 砖红·桃粉
            Color.FromArgb(176, 74, 58),   // 砖红·奶油黄
            Color.FromArgb(176, 74, 58),   // 砖红·香槟金
            Color.FromArgb(176, 74, 58),   // 砖红·米灰
            Color.FromArgb(176, 74, 58),   // 砖红·燕麦
            Color.FromArgb(242, 96, 78),   // 珊瑚红·月白
            Color.FromArgb(242, 96, 78),   // 珊瑚红·玉色
            Color.FromArgb(242, 96, 78),   // 珊瑚红·松花
            Color.FromArgb(242, 96, 78),   // 珊瑚红·藕荷
            Color.FromArgb(242, 96, 78),   // 珊瑚红·桃粉
            Color.FromArgb(242, 96, 78),   // 珊瑚红·奶油黄
            Color.FromArgb(242, 96, 78),   // 珊瑚红·香槟金
            Color.FromArgb(242, 96, 78),   // 珊瑚红·米灰
            Color.FromArgb(242, 96, 78),   // 珊瑚红·燕麦
            Color.FromArgb(226, 58, 107),   // 玫红·月白
            Color.FromArgb(226, 58, 107),   // 玫红·玉色
            Color.FromArgb(226, 58, 107),   // 玫红·松花
            Color.FromArgb(226, 58, 107),   // 玫红·藕荷
            Color.FromArgb(226, 58, 107),   // 玫红·桃粉
            Color.FromArgb(226, 58, 107),   // 玫红·奶油黄
            Color.FromArgb(226, 58, 107),   // 玫红·香槟金
            Color.FromArgb(226, 58, 107),   // 玫红·米灰
            Color.FromArgb(226, 58, 107),   // 玫红·燕麦
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·月白
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·玉色
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·松花
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·藕荷
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·桃粉
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·奶油黄
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·香槟金
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·米灰
            Color.FromArgb(240, 84, 152),   // 玫瑰粉·燕麦
            Color.FromArgb(200, 32, 48),   // 猩红·月白
            Color.FromArgb(200, 32, 48),   // 猩红·玉色
            Color.FromArgb(200, 32, 48),   // 猩红·松花
            Color.FromArgb(200, 32, 48),   // 猩红·藕荷
            Color.FromArgb(200, 32, 48),   // 猩红·桃粉
            Color.FromArgb(200, 32, 48),   // 猩红·奶油黄
            Color.FromArgb(200, 32, 48),   // 猩红·香槟金
            Color.FromArgb(200, 32, 48),   // 猩红·米灰
            Color.FromArgb(200, 32, 48),   // 猩红·燕麦
            Color.FromArgb(160, 40, 60),   // 石榴红·月白
            Color.FromArgb(160, 40, 60),   // 石榴红·玉色
            Color.FromArgb(160, 40, 60),   // 石榴红·松花
            Color.FromArgb(160, 40, 60),   // 石榴红·藕荷
            Color.FromArgb(160, 40, 60),   // 石榴红·桃粉
            Color.FromArgb(160, 40, 60),   // 石榴红·奶油黄
            Color.FromArgb(160, 40, 60),   // 石榴红·香槟金
            Color.FromArgb(160, 40, 60),   // 石榴红·米灰
            Color.FromArgb(160, 40, 60),   // 石榴红·燕麦
            Color.FromArgb(150, 90, 96),   // 豆沙·月白
            Color.FromArgb(150, 90, 96),   // 豆沙·玉色
            Color.FromArgb(150, 90, 96),   // 豆沙·松花
            Color.FromArgb(150, 90, 96),   // 豆沙·藕荷
            Color.FromArgb(150, 90, 96),   // 豆沙·桃粉
            Color.FromArgb(150, 90, 96),   // 豆沙·奶油黄
            Color.FromArgb(150, 90, 96),   // 豆沙·香槟金
            Color.FromArgb(150, 90, 96),   // 豆沙·米灰
            Color.FromArgb(150, 90, 96),   // 豆沙·燕麦
            Color.FromArgb(190, 96, 74),   // 赤陶·月白
            Color.FromArgb(190, 96, 74),   // 赤陶·玉色
            Color.FromArgb(190, 96, 74),   // 赤陶·松花
            Color.FromArgb(190, 96, 74),   // 赤陶·藕荷
            Color.FromArgb(190, 96, 74),   // 赤陶·桃粉
            Color.FromArgb(190, 96, 74),   // 赤陶·奶油黄
            Color.FromArgb(190, 96, 74),   // 赤陶·香槟金
            Color.FromArgb(190, 96, 74),   // 赤陶·米灰
            Color.FromArgb(190, 96, 74),   // 赤陶·燕麦
            Color.FromArgb(198, 166, 166),   // 藕粉·月白
            Color.FromArgb(198, 166, 166),   // 藕粉·玉色
            Color.FromArgb(198, 166, 166),   // 藕粉·松花
            Color.FromArgb(198, 166, 166),   // 藕粉·藕荷
            Color.FromArgb(198, 166, 166),   // 藕粉·桃粉
            Color.FromArgb(198, 166, 166),   // 藕粉·奶油黄
            Color.FromArgb(198, 166, 166),   // 藕粉·香槟金
            Color.FromArgb(198, 166, 166),   // 藕粉·米灰
            Color.FromArgb(198, 166, 166),   // 藕粉·燕麦
            Color.FromArgb(232, 150, 170),   // 樱粉·月白
            Color.FromArgb(232, 150, 170),   // 樱粉·玉色
            Color.FromArgb(232, 150, 170),   // 樱粉·松花
            Color.FromArgb(232, 150, 170),   // 樱粉·藕荷
            Color.FromArgb(232, 150, 170),   // 樱粉·桃粉
            Color.FromArgb(232, 150, 170),   // 樱粉·奶油黄
            Color.FromArgb(232, 150, 170),   // 樱粉·香槟金
            Color.FromArgb(232, 150, 170),   // 樱粉·米灰
            Color.FromArgb(232, 150, 170),   // 樱粉·燕麦
            Color.FromArgb(97, 64, 79),   // 绯红·月白
            Color.FromArgb(97, 64, 79),   // 绯红·玉色
            Color.FromArgb(97, 64, 79),   // 绯红·松花
            Color.FromArgb(97, 64, 79),   // 绯红·藕荷
            Color.FromArgb(97, 64, 79),   // 绯红·桃粉
            Color.FromArgb(97, 64, 79),   // 绯红·奶油黄
            Color.FromArgb(97, 64, 79),   // 绯红·香槟金
            Color.FromArgb(97, 64, 79),   // 绯红·米灰
            Color.FromArgb(97, 64, 79),   // 绯红·燕麦
            Color.FromArgb(128, 69, 93),   // 桃红·月白
            Color.FromArgb(128, 69, 93),   // 桃红·玉色
            Color.FromArgb(128, 69, 93),   // 桃红·松花
            Color.FromArgb(128, 69, 93),   // 桃红·藕荷
            Color.FromArgb(128, 69, 93),   // 桃红·桃粉
            Color.FromArgb(128, 69, 93),   // 桃红·奶油黄
            Color.FromArgb(128, 69, 93),   // 桃红·香槟金
            Color.FromArgb(128, 69, 93),   // 桃红·米灰
            Color.FromArgb(128, 69, 93),   // 桃红·燕麦
            Color.FromArgb(82, 39, 55),   // 枣红·月白
            Color.FromArgb(82, 39, 55),   // 枣红·玉色
            Color.FromArgb(82, 39, 55),   // 枣红·松花
            Color.FromArgb(82, 39, 55),   // 枣红·藕荷
            Color.FromArgb(82, 39, 55),   // 枣红·桃粉
            Color.FromArgb(82, 39, 55),   // 枣红·奶油黄
            Color.FromArgb(82, 39, 55),   // 枣红·香槟金
            Color.FromArgb(82, 39, 55),   // 枣红·米灰
            Color.FromArgb(82, 39, 55),   // 枣红·燕麦
            Color.FromArgb(92, 55, 68),   // 铁锈红·月白
            Color.FromArgb(92, 55, 68),   // 铁锈红·玉色
            Color.FromArgb(92, 55, 68),   // 铁锈红·松花
            Color.FromArgb(92, 55, 68),   // 铁锈红·藕荷
            Color.FromArgb(92, 55, 68),   // 铁锈红·桃粉
            Color.FromArgb(92, 55, 68),   // 铁锈红·奶油黄
            Color.FromArgb(92, 55, 68),   // 铁锈红·香槟金
            Color.FromArgb(92, 55, 68),   // 铁锈红·米灰
            Color.FromArgb(92, 55, 68),   // 铁锈红·燕麦
            Color.FromArgb(112, 54, 72),   // 珊瑚·月白
            Color.FromArgb(112, 54, 72),   // 珊瑚·玉色
            Color.FromArgb(112, 54, 72),   // 珊瑚·松花
            Color.FromArgb(112, 54, 72),   // 珊瑚·藕荷
            Color.FromArgb(112, 54, 72),   // 珊瑚·桃粉
            Color.FromArgb(112, 54, 72),   // 珊瑚·奶油黄
            Color.FromArgb(112, 54, 72),   // 珊瑚·香槟金
            Color.FromArgb(112, 54, 72),   // 珊瑚·米灰
            Color.FromArgb(112, 54, 72),   // 珊瑚·燕麦
            Color.FromArgb(148, 56, 82),   // 玫瑰红·月白
            Color.FromArgb(148, 56, 82),   // 玫瑰红·玉色
            Color.FromArgb(148, 56, 82),   // 玫瑰红·松花
            Color.FromArgb(148, 56, 82),   // 玫瑰红·藕荷
            Color.FromArgb(148, 56, 82),   // 玫瑰红·桃粉
            Color.FromArgb(148, 56, 82),   // 玫瑰红·奶油黄
            Color.FromArgb(148, 56, 82),   // 玫瑰红·香槟金
            Color.FromArgb(148, 56, 82),   // 玫瑰红·米灰
            Color.FromArgb(148, 56, 82),   // 玫瑰红·燕麦
            Color.FromArgb(97, 64, 72),   // 苋红·月白
            Color.FromArgb(97, 64, 72),   // 苋红·玉色
            Color.FromArgb(97, 64, 72),   // 苋红·松花
            Color.FromArgb(97, 64, 72),   // 苋红·藕荷
            Color.FromArgb(97, 64, 72),   // 苋红·桃粉
            Color.FromArgb(97, 64, 72),   // 苋红·奶油黄
            Color.FromArgb(97, 64, 72),   // 苋红·香槟金
            Color.FromArgb(97, 64, 72),   // 苋红·米灰
            Color.FromArgb(97, 64, 72),   // 苋红·燕麦
            Color.FromArgb(128, 69, 81),   // 祭红·月白
            Color.FromArgb(128, 69, 81),   // 祭红·玉色
            Color.FromArgb(128, 69, 81),   // 祭红·松花
            Color.FromArgb(128, 69, 81),   // 祭红·藕荷
            Color.FromArgb(128, 69, 81),   // 祭红·桃粉
            Color.FromArgb(128, 69, 81),   // 祭红·奶油黄
            Color.FromArgb(128, 69, 81),   // 祭红·香槟金
            Color.FromArgb(128, 69, 81),   // 祭红·米灰
            Color.FromArgb(128, 69, 81),   // 祭红·燕麦
            Color.FromArgb(168, 71, 89),   // 妃色·月白
            Color.FromArgb(168, 71, 89),   // 妃色·玉色
            Color.FromArgb(168, 71, 89),   // 妃色·松花
            Color.FromArgb(168, 71, 89),   // 妃色·藕荷
            Color.FromArgb(168, 71, 89),   // 妃色·桃粉
            Color.FromArgb(168, 71, 89),   // 妃色·奶油黄
            Color.FromArgb(168, 71, 89),   // 妃色·香槟金
            Color.FromArgb(168, 71, 89),   // 妃色·米灰
            Color.FromArgb(168, 71, 89),   // 妃色·燕麦
            Color.FromArgb(71, 43, 47),   // 檀红·月白
            Color.FromArgb(71, 43, 47),   // 檀红·玉色
            Color.FromArgb(71, 43, 47),   // 檀红·松花
            Color.FromArgb(71, 43, 47),   // 檀红·藕荷
            Color.FromArgb(71, 43, 47),   // 檀红·桃粉
            Color.FromArgb(71, 43, 47),   // 檀红·奶油黄
            Color.FromArgb(71, 43, 47),   // 檀红·香槟金
            Color.FromArgb(71, 43, 47),   // 檀红·米灰
            Color.FromArgb(71, 43, 47),   // 檀红·燕麦
            Color.FromArgb(112, 54, 61),   // 茜红·月白
            Color.FromArgb(112, 54, 61),   // 茜红·玉色
            Color.FromArgb(112, 54, 61),   // 茜红·松花
            Color.FromArgb(112, 54, 61),   // 茜红·藕荷
            Color.FromArgb(112, 54, 61),   // 茜红·桃粉
            Color.FromArgb(112, 54, 61),   // 茜红·奶油黄
            Color.FromArgb(112, 54, 61),   // 茜红·香槟金
            Color.FromArgb(112, 54, 61),   // 茜红·米灰
            Color.FromArgb(112, 54, 61),   // 茜红·燕麦
            Color.FromArgb(92, 44, 49),   // 绛红·月白
            Color.FromArgb(92, 44, 49),   // 绛红·玉色
            Color.FromArgb(92, 44, 49),   // 绛红·松花
            Color.FromArgb(92, 44, 49),   // 绛红·藕荷
            Color.FromArgb(92, 44, 49),   // 绛红·桃粉
            Color.FromArgb(92, 44, 49),   // 绛红·奶油黄
            Color.FromArgb(92, 44, 49),   // 绛红·香槟金
            Color.FromArgb(92, 44, 49),   // 绛红·米灰
            Color.FromArgb(92, 44, 49),   // 绛红·燕麦
            Color.FromArgb(97, 64, 65),   // 蔷薇·月白
            Color.FromArgb(97, 64, 65),   // 蔷薇·玉色
            Color.FromArgb(97, 64, 65),   // 蔷薇·松花
            Color.FromArgb(97, 64, 65),   // 蔷薇·藕荷
            Color.FromArgb(97, 64, 65),   // 蔷薇·桃粉
            Color.FromArgb(97, 64, 65),   // 蔷薇·奶油黄
            Color.FromArgb(97, 64, 65),   // 蔷薇·香槟金
            Color.FromArgb(97, 64, 65),   // 蔷薇·米灰
            Color.FromArgb(97, 64, 65),   // 蔷薇·燕麦
            Color.FromArgb(128, 69, 70),   // 丹红·月白
            Color.FromArgb(128, 69, 70),   // 丹红·玉色
            Color.FromArgb(128, 69, 70),   // 丹红·松花
            Color.FromArgb(128, 69, 70),   // 丹红·藕荷
            Color.FromArgb(128, 69, 70),   // 丹红·桃粉
            Color.FromArgb(128, 69, 70),   // 丹红·奶油黄
            Color.FromArgb(128, 69, 70),   // 丹红·香槟金
            Color.FromArgb(128, 69, 70),   // 丹红·米灰
            Color.FromArgb(128, 69, 70),   // 丹红·燕麦
            Color.FromArgb(168, 73, 71),   // 赤丹·月白
            Color.FromArgb(168, 73, 71),   // 赤丹·玉色
            Color.FromArgb(168, 73, 71),   // 赤丹·松花
            Color.FromArgb(168, 73, 71),   // 赤丹·藕荷
            Color.FromArgb(168, 73, 71),   // 赤丹·桃粉
            Color.FromArgb(168, 73, 71),   // 赤丹·奶油黄
            Color.FromArgb(168, 73, 71),   // 赤丹·香槟金
            Color.FromArgb(168, 73, 71),   // 赤丹·米灰
            Color.FromArgb(168, 73, 71),   // 赤丹·燕麦
            Color.FromArgb(189, 118, 113),   // 火红·月白
            Color.FromArgb(189, 118, 113),   // 火红·玉色
            Color.FromArgb(189, 118, 113),   // 火红·松花
            Color.FromArgb(189, 118, 113),   // 火红·藕荷
            Color.FromArgb(189, 118, 113),   // 火红·桃粉
            Color.FromArgb(189, 118, 113),   // 火红·奶油黄
            Color.FromArgb(189, 118, 113),   // 火红·香槟金
            Color.FromArgb(189, 118, 113),   // 火红·米灰
            Color.FromArgb(189, 118, 113),   // 火红·燕麦
            Color.FromArgb(112, 59, 54),   // 胭脂粉·月白
            Color.FromArgb(112, 59, 54),   // 胭脂粉·玉色
            Color.FromArgb(112, 59, 54),   // 胭脂粉·松花
            Color.FromArgb(112, 59, 54),   // 胭脂粉·藕荷
            Color.FromArgb(112, 59, 54),   // 胭脂粉·桃粉
            Color.FromArgb(112, 59, 54),   // 胭脂粉·奶油黄
            Color.FromArgb(112, 59, 54),   // 胭脂粉·香槟金
            Color.FromArgb(112, 59, 54),   // 胭脂粉·米灰
            Color.FromArgb(112, 59, 54),   // 胭脂粉·燕麦
            Color.FromArgb(235, 164, 155),   // 樱花·月白
            Color.FromArgb(235, 164, 155),   // 樱花·玉色
            Color.FromArgb(235, 164, 155),   // 樱花·松花
            Color.FromArgb(235, 164, 155),   // 樱花·藕荷
            Color.FromArgb(235, 164, 155),   // 樱花·桃粉
            Color.FromArgb(235, 164, 155),   // 樱花·奶油黄
            Color.FromArgb(235, 164, 155),   // 樱花·香槟金
            Color.FromArgb(235, 164, 155),   // 樱花·米灰
            Color.FromArgb(235, 164, 155),   // 樱花·燕麦
            Color.FromArgb(97, 69, 64),   // 红梅·月白
            Color.FromArgb(97, 69, 64),   // 红梅·玉色
            Color.FromArgb(97, 69, 64),   // 红梅·松花
            Color.FromArgb(97, 69, 64),   // 红梅·藕荷
            Color.FromArgb(97, 69, 64),   // 红梅·桃粉
            Color.FromArgb(97, 69, 64),   // 红梅·奶油黄
            Color.FromArgb(97, 69, 64),   // 红梅·香槟金
            Color.FromArgb(97, 69, 64),   // 红梅·米灰
            Color.FromArgb(97, 69, 64),   // 红梅·燕麦
            Color.FromArgb(227, 173, 161),   // 朱樱·月白
            Color.FromArgb(227, 173, 161),   // 朱樱·玉色
            Color.FromArgb(227, 173, 161),   // 朱樱·松花
            Color.FromArgb(227, 173, 161),   // 朱樱·藕荷
            Color.FromArgb(227, 173, 161),   // 朱樱·桃粉
            Color.FromArgb(227, 173, 161),   // 朱樱·奶油黄
            Color.FromArgb(227, 173, 161),   // 朱樱·香槟金
            Color.FromArgb(227, 173, 161),   // 朱樱·米灰
            Color.FromArgb(227, 173, 161),   // 朱樱·燕麦
            Color.FromArgb(168, 92, 71),   // 薄红·月白
            Color.FromArgb(168, 92, 71),   // 薄红·玉色
            Color.FromArgb(168, 92, 71),   // 薄红·松花
            Color.FromArgb(168, 92, 71),   // 薄红·藕荷
            Color.FromArgb(168, 92, 71),   // 薄红·桃粉
            Color.FromArgb(168, 92, 71),   // 薄红·奶油黄
            Color.FromArgb(168, 92, 71),   // 薄红·香槟金
            Color.FromArgb(168, 92, 71),   // 薄红·米灰
            Color.FromArgb(168, 92, 71),   // 薄红·燕麦
            Color.FromArgb(189, 133, 113),   // 酡红·月白
            Color.FromArgb(189, 133, 113),   // 酡红·玉色
            Color.FromArgb(189, 133, 113),   // 酡红·松花
            Color.FromArgb(189, 133, 113),   // 酡红·藕荷
            Color.FromArgb(189, 133, 113),   // 酡红·桃粉
            Color.FromArgb(189, 133, 113),   // 酡红·奶油黄
            Color.FromArgb(189, 133, 113),   // 酡红·香槟金
            Color.FromArgb(189, 133, 113),   // 酡红·米灰
            Color.FromArgb(189, 133, 113),   // 酡红·燕麦
            Color.FromArgb(112, 70, 54),   // 嫣红·月白
            Color.FromArgb(112, 70, 54),   // 嫣红·玉色
            Color.FromArgb(112, 70, 54),   // 嫣红·松花
            Color.FromArgb(112, 70, 54),   // 嫣红·藕荷
            Color.FromArgb(112, 70, 54),   // 嫣红·桃粉
            Color.FromArgb(112, 70, 54),   // 嫣红·奶油黄
            Color.FromArgb(112, 70, 54),   // 嫣红·香槟金
            Color.FromArgb(112, 70, 54),   // 嫣红·米灰
            Color.FromArgb(112, 70, 54),   // 嫣红·燕麦
            Color.FromArgb(148, 86, 56),   // 红莲·月白
            Color.FromArgb(148, 86, 56),   // 红莲·玉色
            Color.FromArgb(148, 86, 56),   // 红莲·松花
            Color.FromArgb(148, 86, 56),   // 红莲·藕荷
            Color.FromArgb(148, 86, 56),   // 红莲·桃粉
            Color.FromArgb(148, 86, 56),   // 红莲·奶油黄
            Color.FromArgb(148, 86, 56),   // 红莲·香槟金
            Color.FromArgb(148, 86, 56),   // 红莲·米灰
            Color.FromArgb(148, 86, 56),   // 红莲·燕麦
            Color.FromArgb(97, 75, 64),   // 缇色·月白
            Color.FromArgb(97, 75, 64),   // 缇色·玉色
            Color.FromArgb(97, 75, 64),   // 缇色·松花
            Color.FromArgb(97, 75, 64),   // 缇色·藕荷
            Color.FromArgb(97, 75, 64),   // 缇色·桃粉
            Color.FromArgb(97, 75, 64),   // 缇色·奶油黄
            Color.FromArgb(97, 75, 64),   // 缇色·香槟金
            Color.FromArgb(97, 75, 64),   // 缇色·米灰
            Color.FromArgb(97, 75, 64),   // 缇色·燕麦
            Color.FromArgb(97, 64, 79),   // 杏粉·月白
            Color.FromArgb(97, 64, 79),   // 杏粉·玉色
            Color.FromArgb(97, 64, 79),   // 杏粉·松花
            Color.FromArgb(97, 64, 79),   // 杏粉·藕荷
            Color.FromArgb(97, 64, 79),   // 杏粉·桃粉
            Color.FromArgb(97, 64, 79),   // 杏粉·奶油黄
            Color.FromArgb(97, 64, 79),   // 杏粉·香槟金
            Color.FromArgb(97, 64, 79),   // 杏粉·米灰
            Color.FromArgb(97, 64, 79),   // 杏粉·燕麦
            Color.FromArgb(227, 161, 187),   // 樱红·月白
            Color.FromArgb(227, 161, 187),   // 樱红·玉色
            Color.FromArgb(227, 161, 187),   // 樱红·松花
            Color.FromArgb(227, 161, 187),   // 樱红·藕荷
            Color.FromArgb(227, 161, 187),   // 樱红·桃粉
            Color.FromArgb(227, 161, 187),   // 樱红·奶油黄
            Color.FromArgb(227, 161, 187),   // 樱红·香槟金
            Color.FromArgb(227, 161, 187),   // 樱红·米灰
            Color.FromArgb(227, 161, 187),   // 樱红·燕麦
            Color.FromArgb(168, 71, 103),   // 玫粉·月白
            Color.FromArgb(168, 71, 103),   // 玫粉·玉色
            Color.FromArgb(168, 71, 103),   // 玫粉·松花
            Color.FromArgb(168, 71, 103),   // 玫粉·藕荷
            Color.FromArgb(168, 71, 103),   // 玫粉·桃粉
            Color.FromArgb(168, 71, 103),   // 玫粉·奶油黄
            Color.FromArgb(168, 71, 103),   // 玫粉·香槟金
            Color.FromArgb(168, 71, 103),   // 玫粉·米灰
            Color.FromArgb(168, 71, 103),   // 玫粉·燕麦
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·月白
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·玉色
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·松花
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·藕荷
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·桃粉
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·奶油黄
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·香槟金
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·米灰
            Color.FromArgb(189, 113, 137),   // 珊瑚橘·燕麦
            Color.FromArgb(112, 54, 69),   // 柿红·月白
            Color.FromArgb(112, 54, 69),   // 柿红·玉色
            Color.FromArgb(112, 54, 69),   // 柿红·松花
            Color.FromArgb(112, 54, 69),   // 柿红·藕荷
            Color.FromArgb(112, 54, 69),   // 柿红·桃粉
            Color.FromArgb(112, 54, 69),   // 柿红·奶油黄
            Color.FromArgb(112, 54, 69),   // 柿红·香槟金
            Color.FromArgb(112, 54, 69),   // 柿红·米灰
            Color.FromArgb(112, 54, 69),   // 柿红·燕麦
            Color.FromArgb(71, 34, 42),   // 枣泥·月白
            Color.FromArgb(71, 34, 42),   // 枣泥·玉色
            Color.FromArgb(71, 34, 42),   // 枣泥·松花
            Color.FromArgb(71, 34, 42),   // 枣泥·藕荷
            Color.FromArgb(71, 34, 42),   // 枣泥·桃粉
            Color.FromArgb(71, 34, 42),   // 枣泥·奶油黄
            Color.FromArgb(71, 34, 42),   // 枣泥·香槟金
            Color.FromArgb(71, 34, 42),   // 枣泥·米灰
            Color.FromArgb(71, 34, 42),   // 枣泥·燕麦
            Color.FromArgb(97, 64, 69),   // 酒玫·月白
            Color.FromArgb(97, 64, 69),   // 酒玫·玉色
            Color.FromArgb(97, 64, 69),   // 酒玫·松花
            Color.FromArgb(97, 64, 69),   // 酒玫·藕荷
            Color.FromArgb(97, 64, 69),   // 酒玫·桃粉
            Color.FromArgb(97, 64, 69),   // 酒玫·奶油黄
            Color.FromArgb(97, 64, 69),   // 酒玫·香槟金
            Color.FromArgb(97, 64, 69),   // 酒玫·米灰
            Color.FromArgb(97, 64, 69),   // 酒玫·燕麦
            Color.FromArgb(128, 69, 75),   // 胭脂赤·月白
            Color.FromArgb(128, 69, 75),   // 胭脂赤·玉色
            Color.FromArgb(128, 69, 75),   // 胭脂赤·松花
            Color.FromArgb(128, 69, 75),   // 胭脂赤·藕荷
            Color.FromArgb(128, 69, 75),   // 胭脂赤·桃粉
            Color.FromArgb(128, 69, 75),   // 胭脂赤·奶油黄
            Color.FromArgb(128, 69, 75),   // 胭脂赤·香槟金
            Color.FromArgb(128, 69, 75),   // 胭脂赤·米灰
            Color.FromArgb(128, 69, 75),   // 胭脂赤·燕麦
            Color.FromArgb(168, 71, 78),   // 海棠粉·月白
            Color.FromArgb(168, 71, 78),   // 海棠粉·玉色
            Color.FromArgb(168, 71, 78),   // 海棠粉·松花
            Color.FromArgb(168, 71, 78),   // 海棠粉·藕荷
            Color.FromArgb(168, 71, 78),   // 海棠粉·桃粉
            Color.FromArgb(168, 71, 78),   // 海棠粉·奶油黄
            Color.FromArgb(168, 71, 78),   // 海棠粉·香槟金
            Color.FromArgb(168, 71, 78),   // 海棠粉·米灰
            Color.FromArgb(168, 71, 78),   // 海棠粉·燕麦
            Color.FromArgb(189, 113, 115),   // 桃夭·月白
            Color.FromArgb(189, 113, 115),   // 桃夭·玉色
            Color.FromArgb(189, 113, 115),   // 桃夭·松花
            Color.FromArgb(189, 113, 115),   // 桃夭·藕荷
            Color.FromArgb(189, 113, 115),   // 桃夭·桃粉
            Color.FromArgb(189, 113, 115),   // 桃夭·奶油黄
            Color.FromArgb(189, 113, 115),   // 桃夭·香槟金
            Color.FromArgb(189, 113, 115),   // 桃夭·米灰
            Color.FromArgb(189, 113, 115),   // 桃夭·燕麦
            Color.FromArgb(112, 54, 54),   // 榴红·月白
            Color.FromArgb(112, 54, 54),   // 榴红·玉色
            Color.FromArgb(112, 54, 54),   // 榴红·松花
            Color.FromArgb(112, 54, 54),   // 榴红·藕荷
            Color.FromArgb(112, 54, 54),   // 榴红·桃粉
            Color.FromArgb(112, 54, 54),   // 榴红·奶油黄
            Color.FromArgb(112, 54, 54),   // 榴红·香槟金
            Color.FromArgb(112, 54, 54),   // 榴红·米灰
            Color.FromArgb(112, 54, 54),   // 榴红·燕麦
            Color.FromArgb(235, 160, 155),   // 赤樱·月白
            Color.FromArgb(235, 160, 155),   // 赤樱·玉色
            Color.FromArgb(235, 160, 155),   // 赤樱·松花
            Color.FromArgb(235, 160, 155),   // 赤樱·藕荷
            Color.FromArgb(235, 160, 155),   // 赤樱·桃粉
            Color.FromArgb(235, 160, 155),   // 赤樱·奶油黄
            Color.FromArgb(235, 160, 155),   // 赤樱·香槟金
            Color.FromArgb(235, 160, 155),   // 赤樱·米灰
            Color.FromArgb(235, 160, 155),   // 赤樱·燕麦
            Color.FromArgb(97, 68, 64),   // 茜粉·月白
            Color.FromArgb(97, 68, 64),   // 茜粉·玉色
            Color.FromArgb(97, 68, 64),   // 茜粉·松花
            Color.FromArgb(97, 68, 64),   // 茜粉·藕荷
            Color.FromArgb(97, 68, 64),   // 茜粉·桃粉
            Color.FromArgb(97, 68, 64),   // 茜粉·奶油黄
            Color.FromArgb(97, 68, 64),   // 茜粉·香槟金
            Color.FromArgb(97, 68, 64),   // 茜粉·米灰
            Color.FromArgb(97, 68, 64),   // 茜粉·燕麦
            Color.FromArgb(128, 77, 69),   // 绯桃·月白
            Color.FromArgb(128, 77, 69),   // 绯桃·玉色
            Color.FromArgb(128, 77, 69),   // 绯桃·松花
            Color.FromArgb(128, 77, 69),   // 绯桃·藕荷
            Color.FromArgb(128, 77, 69),   // 绯桃·桃粉
            Color.FromArgb(128, 77, 69),   // 绯桃·奶油黄
            Color.FromArgb(128, 77, 69),   // 绯桃·香槟金
            Color.FromArgb(128, 77, 69),   // 绯桃·米灰
            Color.FromArgb(128, 77, 69),   // 绯桃·燕麦
            Color.FromArgb(82, 48, 39),   // 红檀·月白
            Color.FromArgb(82, 48, 39),   // 红檀·玉色
            Color.FromArgb(82, 48, 39),   // 红檀·松花
            Color.FromArgb(82, 48, 39),   // 红檀·藕荷
            Color.FromArgb(82, 48, 39),   // 红檀·桃粉
            Color.FromArgb(82, 48, 39),   // 红檀·奶油黄
            Color.FromArgb(82, 48, 39),   // 红檀·香槟金
            Color.FromArgb(82, 48, 39),   // 红檀·米灰
            Color.FromArgb(82, 48, 39),   // 红檀·燕麦
            Color.FromArgb(92, 65, 55),   // 绛桃·月白
            Color.FromArgb(92, 65, 55),   // 绛桃·玉色
            Color.FromArgb(92, 65, 55),   // 绛桃·松花
            Color.FromArgb(92, 65, 55),   // 绛桃·藕荷
            Color.FromArgb(92, 65, 55),   // 绛桃·桃粉
            Color.FromArgb(92, 65, 55),   // 绛桃·奶油黄
            Color.FromArgb(92, 65, 55),   // 绛桃·香槟金
            Color.FromArgb(92, 65, 55),   // 绛桃·米灰
            Color.FromArgb(92, 65, 55),   // 绛桃·燕麦
            Color.FromArgb(112, 70, 54),   // 朱槿·月白
            Color.FromArgb(112, 70, 54),   // 朱槿·玉色
            Color.FromArgb(112, 70, 54),   // 朱槿·松花
            Color.FromArgb(112, 70, 54),   // 朱槿·藕荷
            Color.FromArgb(112, 70, 54),   // 朱槿·桃粉
            Color.FromArgb(112, 70, 54),   // 朱槿·奶油黄
            Color.FromArgb(112, 70, 54),   // 朱槿·香槟金
            Color.FromArgb(112, 70, 54),   // 朱槿·米灰
            Color.FromArgb(112, 70, 54),   // 朱槿·燕麦
            Color.FromArgb(148, 87, 56),   // 藕红·月白
            Color.FromArgb(148, 87, 56),   // 藕红·玉色
            Color.FromArgb(148, 87, 56),   // 藕红·松花
            Color.FromArgb(148, 87, 56),   // 藕红·藕荷
            Color.FromArgb(148, 87, 56),   // 藕红·桃粉
            Color.FromArgb(148, 87, 56),   // 藕红·奶油黄
            Color.FromArgb(148, 87, 56),   // 藕红·香槟金
            Color.FromArgb(148, 87, 56),   // 藕红·米灰
            Color.FromArgb(148, 87, 56),   // 藕红·燕麦
            Color.FromArgb(108, 74, 132),   // 紫棠·月白
            Color.FromArgb(108, 74, 132),   // 紫棠·玉色
            Color.FromArgb(108, 74, 132),   // 紫棠·松花
            Color.FromArgb(108, 74, 132),   // 紫棠·藕荷
            Color.FromArgb(108, 74, 132),   // 紫棠·桃粉
            Color.FromArgb(108, 74, 132),   // 紫棠·奶油黄
            Color.FromArgb(108, 74, 132),   // 紫棠·香槟金
            Color.FromArgb(108, 74, 132),   // 紫棠·米灰
            Color.FromArgb(108, 74, 132),   // 紫棠·燕麦
            Color.FromArgb(126, 54, 94),   // 绛紫·月白
            Color.FromArgb(126, 54, 94),   // 绛紫·玉色
            Color.FromArgb(126, 54, 94),   // 绛紫·松花
            Color.FromArgb(126, 54, 94),   // 绛紫·藕荷
            Color.FromArgb(126, 54, 94),   // 绛紫·桃粉
            Color.FromArgb(126, 54, 94),   // 绛紫·奶油黄
            Color.FromArgb(126, 54, 94),   // 绛紫·香槟金
            Color.FromArgb(126, 54, 94),   // 绛紫·米灰
            Color.FromArgb(126, 54, 94),   // 绛紫·燕麦
            Color.FromArgb(74, 54, 96),   // 暗紫·月白
            Color.FromArgb(74, 54, 96),   // 暗紫·玉色
            Color.FromArgb(74, 54, 96),   // 暗紫·松花
            Color.FromArgb(74, 54, 96),   // 暗紫·藕荷
            Color.FromArgb(74, 54, 96),   // 暗紫·桃粉
            Color.FromArgb(74, 54, 96),   // 暗紫·奶油黄
            Color.FromArgb(74, 54, 96),   // 暗紫·香槟金
            Color.FromArgb(74, 54, 96),   // 暗紫·米灰
            Color.FromArgb(74, 54, 96),   // 暗紫·燕麦
            Color.FromArgb(128, 96, 140),   // 藕紫·月白
            Color.FromArgb(128, 96, 140),   // 藕紫·玉色
            Color.FromArgb(128, 96, 140),   // 藕紫·松花
            Color.FromArgb(128, 96, 140),   // 藕紫·藕荷
            Color.FromArgb(128, 96, 140),   // 藕紫·桃粉
            Color.FromArgb(128, 96, 140),   // 藕紫·奶油黄
            Color.FromArgb(128, 96, 140),   // 藕紫·香槟金
            Color.FromArgb(128, 96, 140),   // 藕紫·米灰
            Color.FromArgb(128, 96, 140),   // 藕紫·燕麦
            Color.FromArgb(104, 62, 124),   // 葡萄紫·月白
            Color.FromArgb(104, 62, 124),   // 葡萄紫·玉色
            Color.FromArgb(104, 62, 124),   // 葡萄紫·松花
            Color.FromArgb(104, 62, 124),   // 葡萄紫·藕荷
            Color.FromArgb(104, 62, 124),   // 葡萄紫·桃粉
            Color.FromArgb(104, 62, 124),   // 葡萄紫·奶油黄
            Color.FromArgb(104, 62, 124),   // 葡萄紫·香槟金
            Color.FromArgb(104, 62, 124),   // 葡萄紫·米灰
            Color.FromArgb(104, 62, 124),   // 葡萄紫·燕麦
            Color.FromArgb(134, 66, 104),   // 梅子紫·月白
            Color.FromArgb(134, 66, 104),   // 梅子紫·玉色
            Color.FromArgb(134, 66, 104),   // 梅子紫·松花
            Color.FromArgb(134, 66, 104),   // 梅子紫·藕荷
            Color.FromArgb(134, 66, 104),   // 梅子紫·桃粉
            Color.FromArgb(134, 66, 104),   // 梅子紫·奶油黄
            Color.FromArgb(134, 66, 104),   // 梅子紫·香槟金
            Color.FromArgb(134, 66, 104),   // 梅子紫·米灰
            Color.FromArgb(134, 66, 104),   // 梅子紫·燕麦
            Color.FromArgb(110, 78, 122),   // 暮紫·月白
            Color.FromArgb(110, 78, 122),   // 暮紫·玉色
            Color.FromArgb(110, 78, 122),   // 暮紫·松花
            Color.FromArgb(110, 78, 122),   // 暮紫·藕荷
            Color.FromArgb(110, 78, 122),   // 暮紫·桃粉
            Color.FromArgb(110, 78, 122),   // 暮紫·奶油黄
            Color.FromArgb(110, 78, 122),   // 暮紫·香槟金
            Color.FromArgb(110, 78, 122),   // 暮紫·米灰
            Color.FromArgb(110, 78, 122),   // 暮紫·燕麦
            Color.FromArgb(194, 77, 232),   // 品紫·月白
            Color.FromArgb(194, 77, 232),   // 品紫·玉色
            Color.FromArgb(194, 77, 232),   // 品紫·松花
            Color.FromArgb(194, 77, 232),   // 品紫·藕荷
            Color.FromArgb(194, 77, 232),   // 品紫·桃粉
            Color.FromArgb(194, 77, 232),   // 品紫·奶油黄
            Color.FromArgb(194, 77, 232),   // 品紫·香槟金
            Color.FromArgb(194, 77, 232),   // 品紫·米灰
            Color.FromArgb(194, 77, 232),   // 品紫·燕麦
            Color.FromArgb(138, 92, 246),   // 紫罗兰·月白
            Color.FromArgb(138, 92, 246),   // 紫罗兰·玉色
            Color.FromArgb(138, 92, 246),   // 紫罗兰·松花
            Color.FromArgb(138, 92, 246),   // 紫罗兰·藕荷
            Color.FromArgb(138, 92, 246),   // 紫罗兰·桃粉
            Color.FromArgb(138, 92, 246),   // 紫罗兰·奶油黄
            Color.FromArgb(138, 92, 246),   // 紫罗兰·香槟金
            Color.FromArgb(138, 92, 246),   // 紫罗兰·米灰
            Color.FromArgb(138, 92, 246),   // 紫罗兰·燕麦
            Color.FromArgb(104, 96, 222),   // 兰紫·月白
            Color.FromArgb(104, 96, 222),   // 兰紫·玉色
            Color.FromArgb(104, 96, 222),   // 兰紫·松花
            Color.FromArgb(104, 96, 222),   // 兰紫·藕荷
            Color.FromArgb(104, 96, 222),   // 兰紫·桃粉
            Color.FromArgb(104, 96, 222),   // 兰紫·奶油黄
            Color.FromArgb(104, 96, 222),   // 兰紫·香槟金
            Color.FromArgb(104, 96, 222),   // 兰紫·米灰
            Color.FromArgb(104, 96, 222),   // 兰紫·燕麦
            Color.FromArgb(195, 165, 240),   // 紫丁香·月白
            Color.FromArgb(195, 165, 240),   // 紫丁香·玉色
            Color.FromArgb(195, 165, 240),   // 紫丁香·松花
            Color.FromArgb(195, 165, 240),   // 紫丁香·藕荷
            Color.FromArgb(195, 165, 240),   // 紫丁香·桃粉
            Color.FromArgb(195, 165, 240),   // 紫丁香·奶油黄
            Color.FromArgb(195, 165, 240),   // 紫丁香·香槟金
            Color.FromArgb(195, 165, 240),   // 紫丁香·米灰
            Color.FromArgb(195, 165, 240),   // 紫丁香·燕麦
            Color.FromArgb(152, 138, 166),   // 烟紫·月白
            Color.FromArgb(152, 138, 166),   // 烟紫·玉色
            Color.FromArgb(152, 138, 166),   // 烟紫·松花
            Color.FromArgb(152, 138, 166),   // 烟紫·藕荷
            Color.FromArgb(152, 138, 166),   // 烟紫·桃粉
            Color.FromArgb(152, 138, 166),   // 烟紫·奶油黄
            Color.FromArgb(152, 138, 166),   // 烟紫·香槟金
            Color.FromArgb(152, 138, 166),   // 烟紫·米灰
            Color.FromArgb(152, 138, 166),   // 烟紫·燕麦
            Color.FromArgb(70, 44, 88),   // 墨紫·月白
            Color.FromArgb(70, 44, 88),   // 墨紫·玉色
            Color.FromArgb(70, 44, 88),   // 墨紫·松花
            Color.FromArgb(70, 44, 88),   // 墨紫·藕荷
            Color.FromArgb(70, 44, 88),   // 墨紫·桃粉
            Color.FromArgb(70, 44, 88),   // 墨紫·奶油黄
            Color.FromArgb(70, 44, 88),   // 墨紫·香槟金
            Color.FromArgb(70, 44, 88),   // 墨紫·米灰
            Color.FromArgb(70, 44, 88),   // 墨紫·燕麦
            Color.FromArgb(120, 70, 110),   // 紫檀·月白
            Color.FromArgb(120, 70, 110),   // 紫檀·玉色
            Color.FromArgb(120, 70, 110),   // 紫檀·松花
            Color.FromArgb(120, 70, 110),   // 紫檀·藕荷
            Color.FromArgb(120, 70, 110),   // 紫檀·桃粉
            Color.FromArgb(120, 70, 110),   // 紫檀·奶油黄
            Color.FromArgb(120, 70, 110),   // 紫檀·香槟金
            Color.FromArgb(120, 70, 110),   // 紫檀·米灰
            Color.FromArgb(120, 70, 110),   // 紫檀·燕麦
            Color.FromArgb(150, 110, 200),   // 紫晶·月白
            Color.FromArgb(150, 110, 200),   // 紫晶·玉色
            Color.FromArgb(150, 110, 200),   // 紫晶·松花
            Color.FromArgb(150, 110, 200),   // 紫晶·藕荷
            Color.FromArgb(150, 110, 200),   // 紫晶·桃粉
            Color.FromArgb(150, 110, 200),   // 紫晶·奶油黄
            Color.FromArgb(150, 110, 200),   // 紫晶·香槟金
            Color.FromArgb(150, 110, 200),   // 紫晶·米灰
            Color.FromArgb(150, 110, 200),   // 紫晶·燕麦
            Color.FromArgb(160, 60, 110),   // 绛珠·月白
            Color.FromArgb(160, 60, 110),   // 绛珠·玉色
            Color.FromArgb(160, 60, 110),   // 绛珠·松花
            Color.FromArgb(160, 60, 110),   // 绛珠·藕荷
            Color.FromArgb(160, 60, 110),   // 绛珠·桃粉
            Color.FromArgb(160, 60, 110),   // 绛珠·奶油黄
            Color.FromArgb(160, 60, 110),   // 绛珠·香槟金
            Color.FromArgb(160, 60, 110),   // 绛珠·米灰
            Color.FromArgb(160, 60, 110),   // 绛珠·燕麦
            Color.FromArgb(72, 64, 97),   // 青莲·月白
            Color.FromArgb(72, 64, 97),   // 青莲·玉色
            Color.FromArgb(72, 64, 97),   // 青莲·松花
            Color.FromArgb(72, 64, 97),   // 青莲·藕荷
            Color.FromArgb(72, 64, 97),   // 青莲·桃粉
            Color.FromArgb(72, 64, 97),   // 青莲·奶油黄
            Color.FromArgb(72, 64, 97),   // 青莲·香槟金
            Color.FromArgb(72, 64, 97),   // 青莲·米灰
            Color.FromArgb(72, 64, 97),   // 青莲·燕麦
            Color.FromArgb(179, 161, 227),   // 雪紫·月白
            Color.FromArgb(179, 161, 227),   // 雪紫·玉色
            Color.FromArgb(179, 161, 227),   // 雪紫·松花
            Color.FromArgb(179, 161, 227),   // 雪紫·藕荷
            Color.FromArgb(179, 161, 227),   // 雪紫·桃粉
            Color.FromArgb(179, 161, 227),   // 雪紫·奶油黄
            Color.FromArgb(179, 161, 227),   // 雪紫·香槟金
            Color.FromArgb(179, 161, 227),   // 雪紫·米灰
            Color.FromArgb(179, 161, 227),   // 雪紫·燕麦
            Color.FromArgb(102, 71, 168),   // 丁香紫·月白
            Color.FromArgb(102, 71, 168),   // 丁香紫·玉色
            Color.FromArgb(102, 71, 168),   // 丁香紫·松花
            Color.FromArgb(102, 71, 168),   // 丁香紫·藕荷
            Color.FromArgb(102, 71, 168),   // 丁香紫·桃粉
            Color.FromArgb(102, 71, 168),   // 丁香紫·奶油黄
            Color.FromArgb(102, 71, 168),   // 丁香紫·香槟金
            Color.FromArgb(102, 71, 168),   // 丁香紫·米灰
            Color.FromArgb(102, 71, 168),   // 丁香紫·燕麦
            Color.FromArgb(185, 167, 219),   // 淡紫·月白
            Color.FromArgb(185, 167, 219),   // 淡紫·玉色
            Color.FromArgb(185, 167, 219),   // 淡紫·松花
            Color.FromArgb(185, 167, 219),   // 淡紫·藕荷
            Color.FromArgb(185, 167, 219),   // 淡紫·桃粉
            Color.FromArgb(185, 167, 219),   // 淡紫·奶油黄
            Color.FromArgb(185, 167, 219),   // 淡紫·香槟金
            Color.FromArgb(185, 167, 219),   // 淡紫·米灰
            Color.FromArgb(185, 167, 219),   // 淡紫·燕麦
            Color.FromArgb(188, 161, 227),   // 浅紫·月白
            Color.FromArgb(188, 161, 227),   // 浅紫·玉色
            Color.FromArgb(188, 161, 227),   // 浅紫·松花
            Color.FromArgb(188, 161, 227),   // 浅紫·藕荷
            Color.FromArgb(188, 161, 227),   // 浅紫·桃粉
            Color.FromArgb(188, 161, 227),   // 浅紫·奶油黄
            Color.FromArgb(188, 161, 227),   // 浅紫·香槟金
            Color.FromArgb(188, 161, 227),   // 浅紫·米灰
            Color.FromArgb(188, 161, 227),   // 浅紫·燕麦
            Color.FromArgb(98, 56, 148),   // 紫藤·月白
            Color.FromArgb(98, 56, 148),   // 紫藤·玉色
            Color.FromArgb(98, 56, 148),   // 紫藤·松花
            Color.FromArgb(98, 56, 148),   // 紫藤·藕荷
            Color.FromArgb(98, 56, 148),   // 紫藤·桃粉
            Color.FromArgb(98, 56, 148),   // 紫藤·奶油黄
            Color.FromArgb(98, 56, 148),   // 紫藤·香槟金
            Color.FromArgb(98, 56, 148),   // 紫藤·米灰
            Color.FromArgb(98, 56, 148),   // 紫藤·燕麦
            Color.FromArgb(80, 64, 97),   // 藤紫·月白
            Color.FromArgb(80, 64, 97),   // 藤紫·玉色
            Color.FromArgb(80, 64, 97),   // 藤紫·松花
            Color.FromArgb(80, 64, 97),   // 藤紫·藕荷
            Color.FromArgb(80, 64, 97),   // 藤紫·桃粉
            Color.FromArgb(80, 64, 97),   // 藤紫·奶油黄
            Color.FromArgb(80, 64, 97),   // 藤紫·香槟金
            Color.FromArgb(80, 64, 97),   // 藤紫·米灰
            Color.FromArgb(80, 64, 97),   // 藤紫·燕麦
            Color.FromArgb(197, 161, 227),   // 紫云·月白
            Color.FromArgb(197, 161, 227),   // 紫云·玉色
            Color.FromArgb(197, 161, 227),   // 紫云·松花
            Color.FromArgb(197, 161, 227),   // 紫云·藕荷
            Color.FromArgb(197, 161, 227),   // 紫云·桃粉
            Color.FromArgb(197, 161, 227),   // 紫云·奶油黄
            Color.FromArgb(197, 161, 227),   // 紫云·香槟金
            Color.FromArgb(197, 161, 227),   // 紫云·米灰
            Color.FromArgb(197, 161, 227),   // 紫云·燕麦
            Color.FromArgb(127, 71, 168),   // 紫烟·月白
            Color.FromArgb(127, 71, 168),   // 紫烟·玉色
            Color.FromArgb(127, 71, 168),   // 紫烟·松花
            Color.FromArgb(127, 71, 168),   // 紫烟·藕荷
            Color.FromArgb(127, 71, 168),   // 紫烟·桃粉
            Color.FromArgb(127, 71, 168),   // 紫烟·奶油黄
            Color.FromArgb(127, 71, 168),   // 紫烟·香槟金
            Color.FromArgb(127, 71, 168),   // 紫烟·米灰
            Color.FromArgb(127, 71, 168),   // 紫烟·燕麦
            Color.FromArgb(160, 113, 189),   // 紫陌·月白
            Color.FromArgb(160, 113, 189),   // 紫陌·玉色
            Color.FromArgb(160, 113, 189),   // 紫陌·松花
            Color.FromArgb(160, 113, 189),   // 紫陌·藕荷
            Color.FromArgb(160, 113, 189),   // 紫陌·桃粉
            Color.FromArgb(160, 113, 189),   // 紫陌·奶油黄
            Color.FromArgb(160, 113, 189),   // 紫陌·香槟金
            Color.FromArgb(160, 113, 189),   // 紫陌·米灰
            Color.FromArgb(160, 113, 189),   // 紫陌·燕麦
            Color.FromArgb(93, 54, 112),   // 紫苑·月白
            Color.FromArgb(93, 54, 112),   // 紫苑·玉色
            Color.FromArgb(93, 54, 112),   // 紫苑·松花
            Color.FromArgb(93, 54, 112),   // 紫苑·藕荷
            Color.FromArgb(93, 54, 112),   // 紫苑·桃粉
            Color.FromArgb(93, 54, 112),   // 紫苑·奶油黄
            Color.FromArgb(93, 54, 112),   // 紫苑·香槟金
            Color.FromArgb(93, 54, 112),   // 紫苑·米灰
            Color.FromArgb(93, 54, 112),   // 紫苑·燕麦
            Color.FromArgb(123, 56, 148),   // 紫贝·月白
            Color.FromArgb(123, 56, 148),   // 紫贝·玉色
            Color.FromArgb(123, 56, 148),   // 紫贝·松花
            Color.FromArgb(123, 56, 148),   // 紫贝·藕荷
            Color.FromArgb(123, 56, 148),   // 紫贝·桃粉
            Color.FromArgb(123, 56, 148),   // 紫贝·奶油黄
            Color.FromArgb(123, 56, 148),   // 紫贝·香槟金
            Color.FromArgb(123, 56, 148),   // 紫贝·米灰
            Color.FromArgb(123, 56, 148),   // 紫贝·燕麦
            Color.FromArgb(89, 64, 97),   // 紫堇·月白
            Color.FromArgb(89, 64, 97),   // 紫堇·玉色
            Color.FromArgb(89, 64, 97),   // 紫堇·松花
            Color.FromArgb(89, 64, 97),   // 紫堇·藕荷
            Color.FromArgb(89, 64, 97),   // 紫堇·桃粉
            Color.FromArgb(89, 64, 97),   // 紫堇·奶油黄
            Color.FromArgb(89, 64, 97),   // 紫堇·香槟金
            Color.FromArgb(89, 64, 97),   // 紫堇·米灰
            Color.FromArgb(89, 64, 97),   // 紫堇·燕麦
            Color.FromArgb(65, 39, 71),   // 檀紫·月白
            Color.FromArgb(65, 39, 71),   // 檀紫·玉色
            Color.FromArgb(65, 39, 71),   // 檀紫·松花
            Color.FromArgb(65, 39, 71),   // 檀紫·藕荷
            Color.FromArgb(65, 39, 71),   // 檀紫·桃粉
            Color.FromArgb(65, 39, 71),   // 檀紫·奶油黄
            Color.FromArgb(65, 39, 71),   // 檀紫·香槟金
            Color.FromArgb(65, 39, 71),   // 檀紫·米灰
            Color.FromArgb(65, 39, 71),   // 檀紫·燕麦
            Color.FromArgb(156, 71, 168),   // 蓝紫·月白
            Color.FromArgb(156, 71, 168),   // 蓝紫·玉色
            Color.FromArgb(156, 71, 168),   // 蓝紫·松花
            Color.FromArgb(156, 71, 168),   // 蓝紫·藕荷
            Color.FromArgb(156, 71, 168),   // 蓝紫·桃粉
            Color.FromArgb(156, 71, 168),   // 蓝紫·奶油黄
            Color.FromArgb(156, 71, 168),   // 蓝紫·香槟金
            Color.FromArgb(156, 71, 168),   // 蓝紫·米灰
            Color.FromArgb(156, 71, 168),   // 蓝紫·燕麦
            Color.FromArgb(181, 113, 189),   // 霞紫·月白
            Color.FromArgb(181, 113, 189),   // 霞紫·玉色
            Color.FromArgb(181, 113, 189),   // 霞紫·松花
            Color.FromArgb(181, 113, 189),   // 霞紫·藕荷
            Color.FromArgb(181, 113, 189),   // 霞紫·桃粉
            Color.FromArgb(181, 113, 189),   // 霞紫·奶油黄
            Color.FromArgb(181, 113, 189),   // 霞紫·香槟金
            Color.FromArgb(181, 113, 189),   // 霞紫·米灰
            Color.FromArgb(181, 113, 189),   // 霞紫·燕麦
            Color.FromArgb(110, 54, 112),   // 葡萄·月白
            Color.FromArgb(110, 54, 112),   // 葡萄·玉色
            Color.FromArgb(110, 54, 112),   // 葡萄·松花
            Color.FromArgb(110, 54, 112),   // 葡萄·藕荷
            Color.FromArgb(110, 54, 112),   // 葡萄·桃粉
            Color.FromArgb(110, 54, 112),   // 葡萄·奶油黄
            Color.FromArgb(110, 54, 112),   // 葡萄·香槟金
            Color.FromArgb(110, 54, 112),   // 葡萄·米灰
            Color.FromArgb(110, 54, 112),   // 葡萄·燕麦
            Color.FromArgb(146, 56, 148),   // 梅紫·月白
            Color.FromArgb(146, 56, 148),   // 梅紫·玉色
            Color.FromArgb(146, 56, 148),   // 梅紫·松花
            Color.FromArgb(146, 56, 148),   // 梅紫·藕荷
            Color.FromArgb(146, 56, 148),   // 梅紫·桃粉
            Color.FromArgb(146, 56, 148),   // 梅紫·奶油黄
            Color.FromArgb(146, 56, 148),   // 梅紫·香槟金
            Color.FromArgb(146, 56, 148),   // 梅紫·米灰
            Color.FromArgb(146, 56, 148),   // 梅紫·燕麦
            Color.FromArgb(82, 49, 80),   // 乌紫·月白
            Color.FromArgb(82, 49, 80),   // 乌紫·玉色
            Color.FromArgb(82, 49, 80),   // 乌紫·松花
            Color.FromArgb(82, 49, 80),   // 乌紫·藕荷
            Color.FromArgb(82, 49, 80),   // 乌紫·桃粉
            Color.FromArgb(82, 49, 80),   // 乌紫·奶油黄
            Color.FromArgb(82, 49, 80),   // 乌紫·香槟金
            Color.FromArgb(82, 49, 80),   // 乌紫·米灰
            Color.FromArgb(82, 49, 80),   // 乌紫·燕麦
            Color.FromArgb(92, 50, 88),   // 夜紫·月白
            Color.FromArgb(92, 50, 88),   // 夜紫·玉色
            Color.FromArgb(92, 50, 88),   // 夜紫·松花
            Color.FromArgb(92, 50, 88),   // 夜紫·藕荷
            Color.FromArgb(92, 50, 88),   // 夜紫·桃粉
            Color.FromArgb(92, 50, 88),   // 夜紫·奶油黄
            Color.FromArgb(92, 50, 88),   // 夜紫·香槟金
            Color.FromArgb(92, 50, 88),   // 夜紫·米灰
            Color.FromArgb(92, 50, 88),   // 夜紫·燕麦
            Color.FromArgb(168, 71, 157),   // 紫萝·月白
            Color.FromArgb(168, 71, 157),   // 紫萝·玉色
            Color.FromArgb(168, 71, 157),   // 紫萝·松花
            Color.FromArgb(168, 71, 157),   // 紫萝·藕荷
            Color.FromArgb(168, 71, 157),   // 紫萝·桃粉
            Color.FromArgb(168, 71, 157),   // 紫萝·奶油黄
            Color.FromArgb(168, 71, 157),   // 紫萝·香槟金
            Color.FromArgb(168, 71, 157),   // 紫萝·米灰
            Color.FromArgb(168, 71, 157),   // 紫萝·燕麦
            Color.FromArgb(189, 113, 176),   // 紫珠·月白
            Color.FromArgb(189, 113, 176),   // 紫珠·玉色
            Color.FromArgb(189, 113, 176),   // 紫珠·松花
            Color.FromArgb(189, 113, 176),   // 紫珠·藕荷
            Color.FromArgb(189, 113, 176),   // 紫珠·桃粉
            Color.FromArgb(189, 113, 176),   // 紫珠·奶油黄
            Color.FromArgb(189, 113, 176),   // 紫珠·香槟金
            Color.FromArgb(189, 113, 176),   // 紫珠·米灰
            Color.FromArgb(189, 113, 176),   // 紫珠·燕麦
            Color.FromArgb(112, 54, 99),   // 紫萍·月白
            Color.FromArgb(112, 54, 99),   // 紫萍·玉色
            Color.FromArgb(112, 54, 99),   // 紫萍·松花
            Color.FromArgb(112, 54, 99),   // 紫萍·藕荷
            Color.FromArgb(112, 54, 99),   // 紫萍·桃粉
            Color.FromArgb(112, 54, 99),   // 紫萍·奶油黄
            Color.FromArgb(112, 54, 99),   // 紫萍·香槟金
            Color.FromArgb(112, 54, 99),   // 紫萍·米灰
            Color.FromArgb(112, 54, 99),   // 紫萍·燕麦
            Color.FromArgb(148, 56, 123),   // 紫茸·月白
            Color.FromArgb(148, 56, 123),   // 紫茸·玉色
            Color.FromArgb(148, 56, 123),   // 紫茸·松花
            Color.FromArgb(148, 56, 123),   // 紫茸·藕荷
            Color.FromArgb(148, 56, 123),   // 紫茸·桃粉
            Color.FromArgb(148, 56, 123),   // 紫茸·奶油黄
            Color.FromArgb(148, 56, 123),   // 紫茸·香槟金
            Color.FromArgb(148, 56, 123),   // 紫茸·米灰
            Color.FromArgb(148, 56, 123),   // 紫茸·燕麦
            Color.FromArgb(97, 64, 87),   // 紫茉莉·月白
            Color.FromArgb(97, 64, 87),   // 紫茉莉·玉色
            Color.FromArgb(97, 64, 87),   // 紫茉莉·松花
            Color.FromArgb(97, 64, 87),   // 紫茉莉·藕荷
            Color.FromArgb(97, 64, 87),   // 紫茉莉·桃粉
            Color.FromArgb(97, 64, 87),   // 紫茉莉·奶油黄
            Color.FromArgb(97, 64, 87),   // 紫茉莉·香槟金
            Color.FromArgb(97, 64, 87),   // 紫茉莉·米灰
            Color.FromArgb(97, 64, 87),   // 紫茉莉·燕麦
            Color.FromArgb(72, 64, 97),   // 紫薇·月白
            Color.FromArgb(72, 64, 97),   // 紫薇·玉色
            Color.FromArgb(72, 64, 97),   // 紫薇·松花
            Color.FromArgb(72, 64, 97),   // 紫薇·藕荷
            Color.FromArgb(72, 64, 97),   // 紫薇·桃粉
            Color.FromArgb(72, 64, 97),   // 紫薇·奶油黄
            Color.FromArgb(72, 64, 97),   // 紫薇·香槟金
            Color.FromArgb(72, 64, 97),   // 紫薇·米灰
            Color.FromArgb(72, 64, 97),   // 紫薇·燕麦
            Color.FromArgb(87, 69, 128),   // 紫葵·月白
            Color.FromArgb(87, 69, 128),   // 紫葵·玉色
            Color.FromArgb(87, 69, 128),   // 紫葵·松花
            Color.FromArgb(87, 69, 128),   // 紫葵·藕荷
            Color.FromArgb(87, 69, 128),   // 紫葵·桃粉
            Color.FromArgb(87, 69, 128),   // 紫葵·奶油黄
            Color.FromArgb(87, 69, 128),   // 紫葵·香槟金
            Color.FromArgb(87, 69, 128),   // 紫葵·米灰
            Color.FromArgb(87, 69, 128),   // 紫葵·燕麦
            Color.FromArgb(105, 71, 168),   // 紫荷·月白
            Color.FromArgb(105, 71, 168),   // 紫荷·玉色
            Color.FromArgb(105, 71, 168),   // 紫荷·松花
            Color.FromArgb(105, 71, 168),   // 紫荷·藕荷
            Color.FromArgb(105, 71, 168),   // 紫荷·桃粉
            Color.FromArgb(105, 71, 168),   // 紫荷·奶油黄
            Color.FromArgb(105, 71, 168),   // 紫荷·香槟金
            Color.FromArgb(105, 71, 168),   // 紫荷·米灰
            Color.FromArgb(105, 71, 168),   // 紫荷·燕麦
            Color.FromArgb(143, 113, 189),   // 紫鹃·月白
            Color.FromArgb(143, 113, 189),   // 紫鹃·玉色
            Color.FromArgb(143, 113, 189),   // 紫鹃·松花
            Color.FromArgb(143, 113, 189),   // 紫鹃·藕荷
            Color.FromArgb(143, 113, 189),   // 紫鹃·桃粉
            Color.FromArgb(143, 113, 189),   // 紫鹃·奶油黄
            Color.FromArgb(143, 113, 189),   // 紫鹃·香槟金
            Color.FromArgb(143, 113, 189),   // 紫鹃·米灰
            Color.FromArgb(143, 113, 189),   // 紫鹃·燕麦
            Color.FromArgb(83, 54, 112),   // 紫竹·月白
            Color.FromArgb(83, 54, 112),   // 紫竹·玉色
            Color.FromArgb(83, 54, 112),   // 紫竹·松花
            Color.FromArgb(83, 54, 112),   // 紫竹·藕荷
            Color.FromArgb(83, 54, 112),   // 紫竹·桃粉
            Color.FromArgb(83, 54, 112),   // 紫竹·奶油黄
            Color.FromArgb(83, 54, 112),   // 紫竹·香槟金
            Color.FromArgb(83, 54, 112),   // 紫竹·米灰
            Color.FromArgb(83, 54, 112),   // 紫竹·燕麦
            Color.FromArgb(106, 56, 148),   // 紫芸·月白
            Color.FromArgb(106, 56, 148),   // 紫芸·玉色
            Color.FromArgb(106, 56, 148),   // 紫芸·松花
            Color.FromArgb(106, 56, 148),   // 紫芸·藕荷
            Color.FromArgb(106, 56, 148),   // 紫芸·桃粉
            Color.FromArgb(106, 56, 148),   // 紫芸·奶油黄
            Color.FromArgb(106, 56, 148),   // 紫芸·香槟金
            Color.FromArgb(106, 56, 148),   // 紫芸·米灰
            Color.FromArgb(106, 56, 148),   // 紫芸·燕麦
            Color.FromArgb(83, 64, 97),   // 紫芝·月白
            Color.FromArgb(83, 64, 97),   // 紫芝·玉色
            Color.FromArgb(83, 64, 97),   // 紫芝·松花
            Color.FromArgb(83, 64, 97),   // 紫芝·藕荷
            Color.FromArgb(83, 64, 97),   // 紫芝·桃粉
            Color.FromArgb(83, 64, 97),   // 紫芝·奶油黄
            Color.FromArgb(83, 64, 97),   // 紫芝·香槟金
            Color.FromArgb(83, 64, 97),   // 紫芝·米灰
            Color.FromArgb(83, 64, 97),   // 紫芝·燕麦
            Color.FromArgb(108, 69, 128),   // 紫菱·月白
            Color.FromArgb(108, 69, 128),   // 紫菱·玉色
            Color.FromArgb(108, 69, 128),   // 紫菱·松花
            Color.FromArgb(108, 69, 128),   // 紫菱·藕荷
            Color.FromArgb(108, 69, 128),   // 紫菱·桃粉
            Color.FromArgb(108, 69, 128),   // 紫菱·奶油黄
            Color.FromArgb(108, 69, 128),   // 紫菱·香槟金
            Color.FromArgb(108, 69, 128),   // 紫菱·米灰
            Color.FromArgb(108, 69, 128),   // 紫菱·燕麦
            Color.FromArgb(141, 71, 168),   // 紫兰·月白
            Color.FromArgb(141, 71, 168),   // 紫兰·玉色
            Color.FromArgb(141, 71, 168),   // 紫兰·松花
            Color.FromArgb(141, 71, 168),   // 紫兰·藕荷
            Color.FromArgb(141, 71, 168),   // 紫兰·桃粉
            Color.FromArgb(141, 71, 168),   // 紫兰·奶油黄
            Color.FromArgb(141, 71, 168),   // 紫兰·香槟金
            Color.FromArgb(141, 71, 168),   // 紫兰·米灰
            Color.FromArgb(141, 71, 168),   // 紫兰·燕麦
            Color.FromArgb(172, 113, 189),   // 紫梅·月白
            Color.FromArgb(172, 113, 189),   // 紫梅·玉色
            Color.FromArgb(172, 113, 189),   // 紫梅·松花
            Color.FromArgb(172, 113, 189),   // 紫梅·藕荷
            Color.FromArgb(172, 113, 189),   // 紫梅·桃粉
            Color.FromArgb(172, 113, 189),   // 紫梅·奶油黄
            Color.FromArgb(172, 113, 189),   // 紫梅·香槟金
            Color.FromArgb(172, 113, 189),   // 紫梅·米灰
            Color.FromArgb(172, 113, 189),   // 紫梅·燕麦
            Color.FromArgb(217, 161, 227),   // 紫霜·月白
            Color.FromArgb(217, 161, 227),   // 紫霜·玉色
            Color.FromArgb(217, 161, 227),   // 紫霜·松花
            Color.FromArgb(217, 161, 227),   // 紫霜·藕荷
            Color.FromArgb(217, 161, 227),   // 紫霜·桃粉
            Color.FromArgb(217, 161, 227),   // 紫霜·奶油黄
            Color.FromArgb(217, 161, 227),   // 紫霜·香槟金
            Color.FromArgb(217, 161, 227),   // 紫霜·米灰
            Color.FromArgb(217, 161, 227),   // 紫霜·燕麦
            Color.FromArgb(140, 56, 148),   // 紫绡·月白
            Color.FromArgb(140, 56, 148),   // 紫绡·玉色
            Color.FromArgb(140, 56, 148),   // 紫绡·松花
            Color.FromArgb(140, 56, 148),   // 紫绡·藕荷
            Color.FromArgb(140, 56, 148),   // 紫绡·桃粉
            Color.FromArgb(140, 56, 148),   // 紫绡·奶油黄
            Color.FromArgb(140, 56, 148),   // 紫绡·香槟金
            Color.FromArgb(140, 56, 148),   // 紫绡·米灰
            Color.FromArgb(140, 56, 148),   // 紫绡·燕麦
            Color.FromArgb(96, 64, 97),   // 紫绫·月白
            Color.FromArgb(96, 64, 97),   // 紫绫·玉色
            Color.FromArgb(96, 64, 97),   // 紫绫·松花
            Color.FromArgb(96, 64, 97),   // 紫绫·藕荷
            Color.FromArgb(96, 64, 97),   // 紫绫·桃粉
            Color.FromArgb(96, 64, 97),   // 紫绫·奶油黄
            Color.FromArgb(96, 64, 97),   // 紫绫·香槟金
            Color.FromArgb(96, 64, 97),   // 紫绫·米灰
            Color.FromArgb(96, 64, 97),   // 紫绫·燕麦
            Color.FromArgb(128, 69, 125),   // 紫罗·月白
            Color.FromArgb(128, 69, 125),   // 紫罗·玉色
            Color.FromArgb(128, 69, 125),   // 紫罗·松花
            Color.FromArgb(128, 69, 125),   // 紫罗·藕荷
            Color.FromArgb(128, 69, 125),   // 紫罗·桃粉
            Color.FromArgb(128, 69, 125),   // 紫罗·奶油黄
            Color.FromArgb(128, 69, 125),   // 紫罗·香槟金
            Color.FromArgb(128, 69, 125),   // 紫罗·米灰
            Color.FromArgb(128, 69, 125),   // 紫罗·燕麦
            Color.FromArgb(168, 71, 160),   // 藤萝·月白
            Color.FromArgb(168, 71, 160),   // 藤萝·玉色
            Color.FromArgb(168, 71, 160),   // 藤萝·松花
            Color.FromArgb(168, 71, 160),   // 藤萝·藕荷
            Color.FromArgb(168, 71, 160),   // 藤萝·桃粉
            Color.FromArgb(168, 71, 160),   // 藤萝·奶油黄
            Color.FromArgb(168, 71, 160),   // 藤萝·香槟金
            Color.FromArgb(168, 71, 160),   // 藤萝·米灰
            Color.FromArgb(168, 71, 160),   // 藤萝·燕麦
            Color.FromArgb(92, 55, 84),   // 紫乌·月白
            Color.FromArgb(92, 55, 84),   // 紫乌·玉色
            Color.FromArgb(92, 55, 84),   // 紫乌·松花
            Color.FromArgb(92, 55, 84),   // 紫乌·藕荷
            Color.FromArgb(92, 55, 84),   // 紫乌·桃粉
            Color.FromArgb(92, 55, 84),   // 紫乌·奶油黄
            Color.FromArgb(92, 55, 84),   // 紫乌·香槟金
            Color.FromArgb(92, 55, 84),   // 紫乌·米灰
            Color.FromArgb(92, 55, 84),   // 紫乌·燕麦
            Color.FromArgb(61, 33, 54),   // 紫黛·月白
            Color.FromArgb(61, 33, 54),   // 紫黛·玉色
            Color.FromArgb(61, 33, 54),   // 紫黛·松花
            Color.FromArgb(61, 33, 54),   // 紫黛·藕荷
            Color.FromArgb(61, 33, 54),   // 紫黛·桃粉
            Color.FromArgb(61, 33, 54),   // 紫黛·奶油黄
            Color.FromArgb(61, 33, 54),   // 紫黛·香槟金
            Color.FromArgb(61, 33, 54),   // 紫黛·米灰
            Color.FromArgb(61, 33, 54),   // 紫黛·燕麦
            Color.FromArgb(235, 155, 209),   // 紫雾·月白
            Color.FromArgb(235, 155, 209),   // 紫雾·玉色
            Color.FromArgb(235, 155, 209),   // 紫雾·松花
            Color.FromArgb(235, 155, 209),   // 紫雾·藕荷
            Color.FromArgb(235, 155, 209),   // 紫雾·桃粉
            Color.FromArgb(235, 155, 209),   // 紫雾·奶油黄
            Color.FromArgb(235, 155, 209),   // 紫雾·香槟金
            Color.FromArgb(235, 155, 209),   // 紫雾·米灰
            Color.FromArgb(235, 155, 209),   // 紫雾·燕麦
            Color.FromArgb(172, 116, 44),   // 琥珀·月白
            Color.FromArgb(172, 116, 44),   // 琥珀·玉色
            Color.FromArgb(172, 116, 44),   // 琥珀·松花
            Color.FromArgb(172, 116, 44),   // 琥珀·藕荷
            Color.FromArgb(172, 116, 44),   // 琥珀·桃粉
            Color.FromArgb(172, 116, 44),   // 琥珀·奶油黄
            Color.FromArgb(172, 116, 44),   // 琥珀·香槟金
            Color.FromArgb(172, 116, 44),   // 琥珀·米灰
            Color.FromArgb(172, 116, 44),   // 琥珀·燕麦
            Color.FromArgb(162, 132, 44),   // 姜黄·月白
            Color.FromArgb(162, 132, 44),   // 姜黄·玉色
            Color.FromArgb(162, 132, 44),   // 姜黄·松花
            Color.FromArgb(162, 132, 44),   // 姜黄·藕荷
            Color.FromArgb(162, 132, 44),   // 姜黄·桃粉
            Color.FromArgb(162, 132, 44),   // 姜黄·奶油黄
            Color.FromArgb(162, 132, 44),   // 姜黄·香槟金
            Color.FromArgb(162, 132, 44),   // 姜黄·米灰
            Color.FromArgb(162, 132, 44),   // 姜黄·燕麦
            Color.FromArgb(156, 108, 62),   // 焦糖金·月白
            Color.FromArgb(156, 108, 62),   // 焦糖金·玉色
            Color.FromArgb(156, 108, 62),   // 焦糖金·松花
            Color.FromArgb(156, 108, 62),   // 焦糖金·藕荷
            Color.FromArgb(156, 108, 62),   // 焦糖金·桃粉
            Color.FromArgb(156, 108, 62),   // 焦糖金·奶油黄
            Color.FromArgb(156, 108, 62),   // 焦糖金·香槟金
            Color.FromArgb(156, 108, 62),   // 焦糖金·米灰
            Color.FromArgb(156, 108, 62),   // 焦糖金·燕麦
            Color.FromArgb(232, 98, 12),   // 南瓜橙·月白
            Color.FromArgb(232, 98, 12),   // 南瓜橙·玉色
            Color.FromArgb(232, 98, 12),   // 南瓜橙·松花
            Color.FromArgb(232, 98, 12),   // 南瓜橙·藕荷
            Color.FromArgb(232, 98, 12),   // 南瓜橙·桃粉
            Color.FromArgb(232, 98, 12),   // 南瓜橙·奶油黄
            Color.FromArgb(232, 98, 12),   // 南瓜橙·香槟金
            Color.FromArgb(232, 98, 12),   // 南瓜橙·米灰
            Color.FromArgb(232, 98, 12),   // 南瓜橙·燕麦
            Color.FromArgb(250, 138, 61),   // 琥珀橙·月白
            Color.FromArgb(250, 138, 61),   // 琥珀橙·玉色
            Color.FromArgb(250, 138, 61),   // 琥珀橙·松花
            Color.FromArgb(250, 138, 61),   // 琥珀橙·藕荷
            Color.FromArgb(250, 138, 61),   // 琥珀橙·桃粉
            Color.FromArgb(250, 138, 61),   // 琥珀橙·奶油黄
            Color.FromArgb(250, 138, 61),   // 琥珀橙·香槟金
            Color.FromArgb(250, 138, 61),   // 琥珀橙·米灰
            Color.FromArgb(250, 138, 61),   // 琥珀橙·燕麦
            Color.FromArgb(234, 152, 100),   // 杏橘·月白
            Color.FromArgb(234, 152, 100),   // 杏橘·玉色
            Color.FromArgb(234, 152, 100),   // 杏橘·松花
            Color.FromArgb(234, 152, 100),   // 杏橘·藕荷
            Color.FromArgb(234, 152, 100),   // 杏橘·桃粉
            Color.FromArgb(234, 152, 100),   // 杏橘·奶油黄
            Color.FromArgb(234, 152, 100),   // 杏橘·香槟金
            Color.FromArgb(234, 152, 100),   // 杏橘·米灰
            Color.FromArgb(234, 152, 100),   // 杏橘·燕麦
            Color.FromArgb(231, 176, 46),   // 银杏金·月白
            Color.FromArgb(231, 176, 46),   // 银杏金·玉色
            Color.FromArgb(231, 176, 46),   // 银杏金·松花
            Color.FromArgb(231, 176, 46),   // 银杏金·藕荷
            Color.FromArgb(231, 176, 46),   // 银杏金·桃粉
            Color.FromArgb(231, 176, 46),   // 银杏金·奶油黄
            Color.FromArgb(231, 176, 46),   // 银杏金·香槟金
            Color.FromArgb(231, 176, 46),   // 银杏金·米灰
            Color.FromArgb(231, 176, 46),   // 银杏金·燕麦
            Color.FromArgb(245, 213, 71),   // 柠檬黄·月白
            Color.FromArgb(245, 213, 71),   // 柠檬黄·玉色
            Color.FromArgb(245, 213, 71),   // 柠檬黄·松花
            Color.FromArgb(245, 213, 71),   // 柠檬黄·藕荷
            Color.FromArgb(245, 213, 71),   // 柠檬黄·桃粉
            Color.FromArgb(245, 213, 71),   // 柠檬黄·奶油黄
            Color.FromArgb(245, 213, 71),   // 柠檬黄·香槟金
            Color.FromArgb(245, 213, 71),   // 柠檬黄·米灰
            Color.FromArgb(245, 213, 71),   // 柠檬黄·燕麦
            Color.FromArgb(200, 161, 90),   // 麦穗·月白
            Color.FromArgb(200, 161, 90),   // 麦穗·玉色
            Color.FromArgb(200, 161, 90),   // 麦穗·松花
            Color.FromArgb(200, 161, 90),   // 麦穗·藕荷
            Color.FromArgb(200, 161, 90),   // 麦穗·桃粉
            Color.FromArgb(200, 161, 90),   // 麦穗·奶油黄
            Color.FromArgb(200, 161, 90),   // 麦穗·香槟金
            Color.FromArgb(200, 161, 90),   // 麦穗·米灰
            Color.FromArgb(200, 161, 90),   // 麦穗·燕麦
            Color.FromArgb(240, 160, 80),   // 蜜橘·月白
            Color.FromArgb(240, 160, 80),   // 蜜橘·玉色
            Color.FromArgb(240, 160, 80),   // 蜜橘·松花
            Color.FromArgb(240, 160, 80),   // 蜜橘·藕荷
            Color.FromArgb(240, 160, 80),   // 蜜橘·桃粉
            Color.FromArgb(240, 160, 80),   // 蜜橘·奶油黄
            Color.FromArgb(240, 160, 80),   // 蜜橘·香槟金
            Color.FromArgb(240, 160, 80),   // 蜜橘·米灰
            Color.FromArgb(240, 160, 80),   // 蜜橘·燕麦
            Color.FromArgb(196, 180, 70),   // 秋葵黄·月白
            Color.FromArgb(196, 180, 70),   // 秋葵黄·玉色
            Color.FromArgb(196, 180, 70),   // 秋葵黄·松花
            Color.FromArgb(196, 180, 70),   // 秋葵黄·藕荷
            Color.FromArgb(196, 180, 70),   // 秋葵黄·桃粉
            Color.FromArgb(196, 180, 70),   // 秋葵黄·奶油黄
            Color.FromArgb(196, 180, 70),   // 秋葵黄·香槟金
            Color.FromArgb(196, 180, 70),   // 秋葵黄·米灰
            Color.FromArgb(196, 180, 70),   // 秋葵黄·燕麦
            Color.FromArgb(214, 166, 72),   // 金桂·月白
            Color.FromArgb(214, 166, 72),   // 金桂·玉色
            Color.FromArgb(214, 166, 72),   // 金桂·松花
            Color.FromArgb(214, 166, 72),   // 金桂·藕荷
            Color.FromArgb(214, 166, 72),   // 金桂·桃粉
            Color.FromArgb(214, 166, 72),   // 金桂·奶油黄
            Color.FromArgb(214, 166, 72),   // 金桂·香槟金
            Color.FromArgb(214, 166, 72),   // 金桂·米灰
            Color.FromArgb(214, 166, 72),   // 金桂·燕麦
            Color.FromArgb(97, 76, 64),   // 鹅黄·月白
            Color.FromArgb(97, 76, 64),   // 鹅黄·玉色
            Color.FromArgb(97, 76, 64),   // 鹅黄·松花
            Color.FromArgb(97, 76, 64),   // 鹅黄·藕荷
            Color.FromArgb(97, 76, 64),   // 鹅黄·桃粉
            Color.FromArgb(97, 76, 64),   // 鹅黄·奶油黄
            Color.FromArgb(97, 76, 64),   // 鹅黄·香槟金
            Color.FromArgb(97, 76, 64),   // 鹅黄·米灰
            Color.FromArgb(97, 76, 64),   // 鹅黄·燕麦
            Color.FromArgb(128, 91, 69),   // 藤黄·月白
            Color.FromArgb(128, 91, 69),   // 藤黄·玉色
            Color.FromArgb(128, 91, 69),   // 藤黄·松花
            Color.FromArgb(128, 91, 69),   // 藤黄·藕荷
            Color.FromArgb(128, 91, 69),   // 藤黄·桃粉
            Color.FromArgb(128, 91, 69),   // 藤黄·奶油黄
            Color.FromArgb(128, 91, 69),   // 藤黄·香槟金
            Color.FromArgb(128, 91, 69),   // 藤黄·米灰
            Color.FromArgb(128, 91, 69),   // 藤黄·燕麦
            Color.FromArgb(168, 112, 71),   // 橙黄·月白
            Color.FromArgb(168, 112, 71),   // 橙黄·玉色
            Color.FromArgb(168, 112, 71),   // 橙黄·松花
            Color.FromArgb(168, 112, 71),   // 橙黄·藕荷
            Color.FromArgb(168, 112, 71),   // 橙黄·桃粉
            Color.FromArgb(168, 112, 71),   // 橙黄·奶油黄
            Color.FromArgb(168, 112, 71),   // 橙黄·香槟金
            Color.FromArgb(168, 112, 71),   // 橙黄·米灰
            Color.FromArgb(168, 112, 71),   // 橙黄·燕麦
            Color.FromArgb(189, 148, 113),   // 橘黄·月白
            Color.FromArgb(189, 148, 113),   // 橘黄·玉色
            Color.FromArgb(189, 148, 113),   // 橘黄·松花
            Color.FromArgb(189, 148, 113),   // 橘黄·藕荷
            Color.FromArgb(189, 148, 113),   // 橘黄·桃粉
            Color.FromArgb(189, 148, 113),   // 橘黄·奶油黄
            Color.FromArgb(189, 148, 113),   // 橘黄·香槟金
            Color.FromArgb(189, 148, 113),   // 橘黄·米灰
            Color.FromArgb(189, 148, 113),   // 橘黄·燕麦
            Color.FromArgb(112, 83, 54),   // 杏黄·月白
            Color.FromArgb(112, 83, 54),   // 杏黄·玉色
            Color.FromArgb(112, 83, 54),   // 杏黄·松花
            Color.FromArgb(112, 83, 54),   // 杏黄·藕荷
            Color.FromArgb(112, 83, 54),   // 杏黄·桃粉
            Color.FromArgb(112, 83, 54),   // 杏黄·奶油黄
            Color.FromArgb(112, 83, 54),   // 杏黄·香槟金
            Color.FromArgb(112, 83, 54),   // 杏黄·米灰
            Color.FromArgb(112, 83, 54),   // 杏黄·燕麦
            Color.FromArgb(148, 105, 56),   // 土黄·月白
            Color.FromArgb(148, 105, 56),   // 土黄·玉色
            Color.FromArgb(148, 105, 56),   // 土黄·松花
            Color.FromArgb(148, 105, 56),   // 土黄·藕荷
            Color.FromArgb(148, 105, 56),   // 土黄·桃粉
            Color.FromArgb(148, 105, 56),   // 土黄·奶油黄
            Color.FromArgb(148, 105, 56),   // 土黄·香槟金
            Color.FromArgb(148, 105, 56),   // 土黄·米灰
            Color.FromArgb(148, 105, 56),   // 土黄·燕麦
            Color.FromArgb(97, 82, 64),   // 沙金·月白
            Color.FromArgb(97, 82, 64),   // 沙金·玉色
            Color.FromArgb(97, 82, 64),   // 沙金·松花
            Color.FromArgb(97, 82, 64),   // 沙金·藕荷
            Color.FromArgb(97, 82, 64),   // 沙金·桃粉
            Color.FromArgb(97, 82, 64),   // 沙金·奶油黄
            Color.FromArgb(97, 82, 64),   // 沙金·香槟金
            Color.FromArgb(97, 82, 64),   // 沙金·米灰
            Color.FromArgb(97, 82, 64),   // 沙金·燕麦
            Color.FromArgb(128, 104, 69),   // 铜金·月白
            Color.FromArgb(128, 104, 69),   // 铜金·玉色
            Color.FromArgb(128, 104, 69),   // 铜金·松花
            Color.FromArgb(128, 104, 69),   // 铜金·藕荷
            Color.FromArgb(128, 104, 69),   // 铜金·桃粉
            Color.FromArgb(128, 104, 69),   // 铜金·奶油黄
            Color.FromArgb(128, 104, 69),   // 铜金·香槟金
            Color.FromArgb(128, 104, 69),   // 铜金·米灰
            Color.FromArgb(128, 104, 69),   // 铜金·燕麦
            Color.FromArgb(168, 132, 71),   // 蜜黄·月白
            Color.FromArgb(168, 132, 71),   // 蜜黄·玉色
            Color.FromArgb(168, 132, 71),   // 蜜黄·松花
            Color.FromArgb(168, 132, 71),   // 蜜黄·藕荷
            Color.FromArgb(168, 132, 71),   // 蜜黄·桃粉
            Color.FromArgb(168, 132, 71),   // 蜜黄·奶油黄
            Color.FromArgb(168, 132, 71),   // 蜜黄·香槟金
            Color.FromArgb(168, 132, 71),   // 蜜黄·米灰
            Color.FromArgb(168, 132, 71),   // 蜜黄·燕麦
            Color.FromArgb(189, 164, 113),   // 橘红·月白
            Color.FromArgb(189, 164, 113),   // 橘红·玉色
            Color.FromArgb(189, 164, 113),   // 橘红·松花
            Color.FromArgb(189, 164, 113),   // 橘红·藕荷
            Color.FromArgb(189, 164, 113),   // 橘红·桃粉
            Color.FromArgb(189, 164, 113),   // 橘红·奶油黄
            Color.FromArgb(189, 164, 113),   // 橘红·香槟金
            Color.FromArgb(189, 164, 113),   // 橘红·米灰
            Color.FromArgb(189, 164, 113),   // 橘红·燕麦
            Color.FromArgb(112, 95, 54),   // 落日橙·月白
            Color.FromArgb(112, 95, 54),   // 落日橙·玉色
            Color.FromArgb(112, 95, 54),   // 落日橙·松花
            Color.FromArgb(112, 95, 54),   // 落日橙·藕荷
            Color.FromArgb(112, 95, 54),   // 落日橙·桃粉
            Color.FromArgb(112, 95, 54),   // 落日橙·奶油黄
            Color.FromArgb(112, 95, 54),   // 落日橙·香槟金
            Color.FromArgb(112, 95, 54),   // 落日橙·米灰
            Color.FromArgb(112, 95, 54),   // 落日橙·燕麦
            Color.FromArgb(148, 123, 56),   // 蜜橙·月白
            Color.FromArgb(148, 123, 56),   // 蜜橙·玉色
            Color.FromArgb(148, 123, 56),   // 蜜橙·松花
            Color.FromArgb(148, 123, 56),   // 蜜橙·藕荷
            Color.FromArgb(148, 123, 56),   // 蜜橙·桃粉
            Color.FromArgb(148, 123, 56),   // 蜜橙·奶油黄
            Color.FromArgb(148, 123, 56),   // 蜜橙·香槟金
            Color.FromArgb(148, 123, 56),   // 蜜橙·米灰
            Color.FromArgb(148, 123, 56),   // 蜜橙·燕麦
            Color.FromArgb(97, 89, 64),   // 稻黄·月白
            Color.FromArgb(97, 89, 64),   // 稻黄·玉色
            Color.FromArgb(97, 89, 64),   // 稻黄·松花
            Color.FromArgb(97, 89, 64),   // 稻黄·藕荷
            Color.FromArgb(97, 89, 64),   // 稻黄·桃粉
            Color.FromArgb(97, 89, 64),   // 稻黄·奶油黄
            Color.FromArgb(97, 89, 64),   // 稻黄·香槟金
            Color.FromArgb(97, 89, 64),   // 稻黄·米灰
            Color.FromArgb(97, 89, 64),   // 稻黄·燕麦
            Color.FromArgb(128, 116, 69),   // 苇黄·月白
            Color.FromArgb(128, 116, 69),   // 苇黄·玉色
            Color.FromArgb(128, 116, 69),   // 苇黄·松花
            Color.FromArgb(128, 116, 69),   // 苇黄·藕荷
            Color.FromArgb(128, 116, 69),   // 苇黄·桃粉
            Color.FromArgb(128, 116, 69),   // 苇黄·奶油黄
            Color.FromArgb(128, 116, 69),   // 苇黄·香槟金
            Color.FromArgb(128, 116, 69),   // 苇黄·米灰
            Color.FromArgb(128, 116, 69),   // 苇黄·燕麦
            Color.FromArgb(168, 153, 71),   // 秋香·月白
            Color.FromArgb(168, 153, 71),   // 秋香·玉色
            Color.FromArgb(168, 153, 71),   // 秋香·松花
            Color.FromArgb(168, 153, 71),   // 秋香·藕荷
            Color.FromArgb(168, 153, 71),   // 秋香·桃粉
            Color.FromArgb(168, 153, 71),   // 秋香·奶油黄
            Color.FromArgb(168, 153, 71),   // 秋香·香槟金
            Color.FromArgb(168, 153, 71),   // 秋香·米灰
            Color.FromArgb(168, 153, 71),   // 秋香·燕麦
            Color.FromArgb(189, 179, 113),   // 金棕·月白
            Color.FromArgb(189, 179, 113),   // 金棕·玉色
            Color.FromArgb(189, 179, 113),   // 金棕·松花
            Color.FromArgb(189, 179, 113),   // 金棕·藕荷
            Color.FromArgb(189, 179, 113),   // 金棕·桃粉
            Color.FromArgb(189, 179, 113),   // 金棕·奶油黄
            Color.FromArgb(189, 179, 113),   // 金棕·香槟金
            Color.FromArgb(189, 179, 113),   // 金棕·米灰
            Color.FromArgb(189, 179, 113),   // 金棕·燕麦
            Color.FromArgb(112, 107, 54),   // 赭黄·月白
            Color.FromArgb(112, 107, 54),   // 赭黄·玉色
            Color.FromArgb(112, 107, 54),   // 赭黄·松花
            Color.FromArgb(112, 107, 54),   // 赭黄·藕荷
            Color.FromArgb(112, 107, 54),   // 赭黄·桃粉
            Color.FromArgb(112, 107, 54),   // 赭黄·奶油黄
            Color.FromArgb(112, 107, 54),   // 赭黄·香槟金
            Color.FromArgb(112, 107, 54),   // 赭黄·米灰
            Color.FromArgb(112, 107, 54),   // 赭黄·燕麦
            Color.FromArgb(148, 143, 56),   // 米黄·月白
            Color.FromArgb(148, 143, 56),   // 米黄·玉色
            Color.FromArgb(148, 143, 56),   // 米黄·松花
            Color.FromArgb(148, 143, 56),   // 米黄·藕荷
            Color.FromArgb(148, 143, 56),   // 米黄·桃粉
            Color.FromArgb(148, 143, 56),   // 米黄·奶油黄
            Color.FromArgb(148, 143, 56),   // 米黄·香槟金
            Color.FromArgb(148, 143, 56),   // 米黄·米灰
            Color.FromArgb(148, 143, 56),   // 米黄·燕麦
            Color.FromArgb(97, 96, 64),   // 象牙·月白
            Color.FromArgb(97, 96, 64),   // 象牙·玉色
            Color.FromArgb(97, 96, 64),   // 象牙·松花
            Color.FromArgb(97, 96, 64),   // 象牙·藕荷
            Color.FromArgb(97, 96, 64),   // 象牙·桃粉
            Color.FromArgb(97, 96, 64),   // 象牙·奶油黄
            Color.FromArgb(97, 96, 64),   // 象牙·香槟金
            Color.FromArgb(97, 96, 64),   // 象牙·米灰
            Color.FromArgb(97, 96, 64),   // 象牙·燕麦
            Color.FromArgb(126, 128, 69),   // 香槟·月白
            Color.FromArgb(126, 128, 69),   // 香槟·玉色
            Color.FromArgb(126, 128, 69),   // 香槟·松花
            Color.FromArgb(126, 128, 69),   // 香槟·藕荷
            Color.FromArgb(126, 128, 69),   // 香槟·桃粉
            Color.FromArgb(126, 128, 69),   // 香槟·奶油黄
            Color.FromArgb(126, 128, 69),   // 香槟·香槟金
            Color.FromArgb(126, 128, 69),   // 香槟·米灰
            Color.FromArgb(126, 128, 69),   // 香槟·燕麦
            Color.FromArgb(97, 76, 64),   // 蜜金·月白
            Color.FromArgb(97, 76, 64),   // 蜜金·玉色
            Color.FromArgb(97, 76, 64),   // 蜜金·松花
            Color.FromArgb(97, 76, 64),   // 蜜金·藕荷
            Color.FromArgb(97, 76, 64),   // 蜜金·桃粉
            Color.FromArgb(97, 76, 64),   // 蜜金·奶油黄
            Color.FromArgb(97, 76, 64),   // 蜜金·香槟金
            Color.FromArgb(97, 76, 64),   // 蜜金·米灰
            Color.FromArgb(97, 76, 64),   // 蜜金·燕麦
            Color.FromArgb(128, 93, 69),   // 稻金·月白
            Color.FromArgb(128, 93, 69),   // 稻金·玉色
            Color.FromArgb(128, 93, 69),   // 稻金·松花
            Color.FromArgb(128, 93, 69),   // 稻金·藕荷
            Color.FromArgb(128, 93, 69),   // 稻金·桃粉
            Color.FromArgb(128, 93, 69),   // 稻金·奶油黄
            Color.FromArgb(128, 93, 69),   // 稻金·香槟金
            Color.FromArgb(128, 93, 69),   // 稻金·米灰
            Color.FromArgb(128, 93, 69),   // 稻金·燕麦
            Color.FromArgb(168, 116, 71),   // 沙黄·月白
            Color.FromArgb(168, 116, 71),   // 沙黄·玉色
            Color.FromArgb(168, 116, 71),   // 沙黄·松花
            Color.FromArgb(168, 116, 71),   // 沙黄·藕荷
            Color.FromArgb(168, 116, 71),   // 沙黄·桃粉
            Color.FromArgb(168, 116, 71),   // 沙黄·奶油黄
            Color.FromArgb(168, 116, 71),   // 沙黄·香槟金
            Color.FromArgb(168, 116, 71),   // 沙黄·米灰
            Color.FromArgb(168, 116, 71),   // 沙黄·燕麦
            Color.FromArgb(189, 152, 113),   // 焦黄·月白
            Color.FromArgb(189, 152, 113),   // 焦黄·玉色
            Color.FromArgb(189, 152, 113),   // 焦黄·松花
            Color.FromArgb(189, 152, 113),   // 焦黄·藕荷
            Color.FromArgb(189, 152, 113),   // 焦黄·桃粉
            Color.FromArgb(189, 152, 113),   // 焦黄·奶油黄
            Color.FromArgb(189, 152, 113),   // 焦黄·香槟金
            Color.FromArgb(189, 152, 113),   // 焦黄·米灰
            Color.FromArgb(189, 152, 113),   // 焦黄·燕麦
            Color.FromArgb(112, 86, 54),   // 秋黄·月白
            Color.FromArgb(112, 86, 54),   // 秋黄·玉色
            Color.FromArgb(112, 86, 54),   // 秋黄·松花
            Color.FromArgb(112, 86, 54),   // 秋黄·藕荷
            Color.FromArgb(112, 86, 54),   // 秋黄·桃粉
            Color.FromArgb(112, 86, 54),   // 秋黄·奶油黄
            Color.FromArgb(112, 86, 54),   // 秋黄·香槟金
            Color.FromArgb(112, 86, 54),   // 秋黄·米灰
            Color.FromArgb(112, 86, 54),   // 秋黄·燕麦
            Color.FromArgb(148, 113, 56),   // 橙红·月白
            Color.FromArgb(148, 113, 56),   // 橙红·玉色
            Color.FromArgb(148, 113, 56),   // 橙红·松花
            Color.FromArgb(148, 113, 56),   // 橙红·藕荷
            Color.FromArgb(148, 113, 56),   // 橙红·桃粉
            Color.FromArgb(148, 113, 56),   // 橙红·奶油黄
            Color.FromArgb(148, 113, 56),   // 橙红·香槟金
            Color.FromArgb(148, 113, 56),   // 橙红·米灰
            Color.FromArgb(148, 113, 56),   // 橙红·燕麦
            Color.FromArgb(97, 85, 64),   // 橘橙·月白
            Color.FromArgb(97, 85, 64),   // 橘橙·玉色
            Color.FromArgb(97, 85, 64),   // 橘橙·松花
            Color.FromArgb(97, 85, 64),   // 橘橙·藕荷
            Color.FromArgb(97, 85, 64),   // 橘橙·桃粉
            Color.FromArgb(97, 85, 64),   // 橘橙·奶油黄
            Color.FromArgb(97, 85, 64),   // 橘橙·香槟金
            Color.FromArgb(97, 85, 64),   // 橘橙·米灰
            Color.FromArgb(97, 85, 64),   // 橘橙·燕麦
            Color.FromArgb(128, 110, 69),   // 金橘·月白
            Color.FromArgb(128, 110, 69),   // 金橘·玉色
            Color.FromArgb(128, 110, 69),   // 金橘·松花
            Color.FromArgb(128, 110, 69),   // 金橘·藕荷
            Color.FromArgb(128, 110, 69),   // 金橘·桃粉
            Color.FromArgb(128, 110, 69),   // 金橘·奶油黄
            Color.FromArgb(128, 110, 69),   // 金橘·香槟金
            Color.FromArgb(128, 110, 69),   // 金橘·米灰
            Color.FromArgb(128, 110, 69),   // 金橘·燕麦
            Color.FromArgb(168, 143, 71),   // 琥珀黄·月白
            Color.FromArgb(168, 143, 71),   // 琥珀黄·玉色
            Color.FromArgb(168, 143, 71),   // 琥珀黄·松花
            Color.FromArgb(168, 143, 71),   // 琥珀黄·藕荷
            Color.FromArgb(168, 143, 71),   // 琥珀黄·桃粉
            Color.FromArgb(168, 143, 71),   // 琥珀黄·奶油黄
            Color.FromArgb(168, 143, 71),   // 琥珀黄·香槟金
            Color.FromArgb(168, 143, 71),   // 琥珀黄·米灰
            Color.FromArgb(168, 143, 71),   // 琥珀黄·燕麦
            Color.FromArgb(189, 175, 113),   // 麦黄·月白
            Color.FromArgb(189, 175, 113),   // 麦黄·玉色
            Color.FromArgb(189, 175, 113),   // 麦黄·松花
            Color.FromArgb(189, 175, 113),   // 麦黄·藕荷
            Color.FromArgb(189, 175, 113),   // 麦黄·桃粉
            Color.FromArgb(189, 175, 113),   // 麦黄·奶油黄
            Color.FromArgb(189, 175, 113),   // 麦黄·香槟金
            Color.FromArgb(189, 175, 113),   // 麦黄·米灰
            Color.FromArgb(189, 175, 113),   // 麦黄·燕麦
            Color.FromArgb(112, 104, 54),   // 蜜柑·月白
            Color.FromArgb(112, 104, 54),   // 蜜柑·玉色
            Color.FromArgb(112, 104, 54),   // 蜜柑·松花
            Color.FromArgb(112, 104, 54),   // 蜜柑·藕荷
            Color.FromArgb(112, 104, 54),   // 蜜柑·桃粉
            Color.FromArgb(112, 104, 54),   // 蜜柑·奶油黄
            Color.FromArgb(112, 104, 54),   // 蜜柑·香槟金
            Color.FromArgb(112, 104, 54),   // 蜜柑·米灰
            Color.FromArgb(112, 104, 54),   // 蜜柑·燕麦
            Color.FromArgb(148, 140, 56),   // 落日金·月白
            Color.FromArgb(148, 140, 56),   // 落日金·玉色
            Color.FromArgb(148, 140, 56),   // 落日金·松花
            Color.FromArgb(148, 140, 56),   // 落日金·藕荷
            Color.FromArgb(148, 140, 56),   // 落日金·桃粉
            Color.FromArgb(148, 140, 56),   // 落日金·奶油黄
            Color.FromArgb(148, 140, 56),   // 落日金·香槟金
            Color.FromArgb(148, 140, 56),   // 落日金·米灰
            Color.FromArgb(148, 140, 56),   // 落日金·燕麦
            Color.FromArgb(97, 95, 64),   // 赭金·月白
            Color.FromArgb(97, 95, 64),   // 赭金·玉色
            Color.FromArgb(97, 95, 64),   // 赭金·松花
            Color.FromArgb(97, 95, 64),   // 赭金·藕荷
            Color.FromArgb(97, 95, 64),   // 赭金·桃粉
            Color.FromArgb(97, 95, 64),   // 赭金·奶油黄
            Color.FromArgb(97, 95, 64),   // 赭金·香槟金
            Color.FromArgb(97, 95, 64),   // 赭金·米灰
            Color.FromArgb(97, 95, 64),   // 赭金·燕麦
            Color.FromArgb(126, 128, 69),   // 铜黄·月白
            Color.FromArgb(126, 128, 69),   // 铜黄·玉色
            Color.FromArgb(126, 128, 69),   // 铜黄·松花
            Color.FromArgb(126, 128, 69),   // 铜黄·藕荷
            Color.FromArgb(126, 128, 69),   // 铜黄·桃粉
            Color.FromArgb(126, 128, 69),   // 铜黄·奶油黄
            Color.FromArgb(126, 128, 69),   // 铜黄·香槟金
            Color.FromArgb(126, 128, 69),   // 铜黄·米灰
            Color.FromArgb(126, 128, 69),   // 铜黄·燕麦
            Color.FromArgb(38, 38, 44),   // 玄色·月白
            Color.FromArgb(38, 38, 44),   // 玄色·玉色
            Color.FromArgb(38, 38, 44),   // 玄色·松花
            Color.FromArgb(38, 38, 44),   // 玄色·藕荷
            Color.FromArgb(38, 38, 44),   // 玄色·桃粉
            Color.FromArgb(38, 38, 44),   // 玄色·奶油黄
            Color.FromArgb(38, 38, 44),   // 玄色·香槟金
            Color.FromArgb(38, 38, 44),   // 玄色·米灰
            Color.FromArgb(38, 38, 44),   // 玄色·燕麦
            Color.FromArgb(110, 74, 50),   // 栗壳棕·月白
            Color.FromArgb(110, 74, 50),   // 栗壳棕·玉色
            Color.FromArgb(110, 74, 50),   // 栗壳棕·松花
            Color.FromArgb(110, 74, 50),   // 栗壳棕·藕荷
            Color.FromArgb(110, 74, 50),   // 栗壳棕·桃粉
            Color.FromArgb(110, 74, 50),   // 栗壳棕·奶油黄
            Color.FromArgb(110, 74, 50),   // 栗壳棕·香槟金
            Color.FromArgb(110, 74, 50),   // 栗壳棕·米灰
            Color.FromArgb(110, 74, 50),   // 栗壳棕·燕麦
            Color.FromArgb(92, 98, 106),   // 铁灰·月白
            Color.FromArgb(92, 98, 106),   // 铁灰·玉色
            Color.FromArgb(92, 98, 106),   // 铁灰·松花
            Color.FromArgb(92, 98, 106),   // 铁灰·藕荷
            Color.FromArgb(92, 98, 106),   // 铁灰·桃粉
            Color.FromArgb(92, 98, 106),   // 铁灰·奶油黄
            Color.FromArgb(92, 98, 106),   // 铁灰·香槟金
            Color.FromArgb(92, 98, 106),   // 铁灰·米灰
            Color.FromArgb(92, 98, 106),   // 铁灰·燕麦
            Color.FromArgb(40, 62, 94),   // 黛蓝·月白
            Color.FromArgb(40, 62, 94),   // 黛蓝·玉色
            Color.FromArgb(40, 62, 94),   // 黛蓝·松花
            Color.FromArgb(40, 62, 94),   // 黛蓝·藕荷
            Color.FromArgb(40, 62, 94),   // 黛蓝·桃粉
            Color.FromArgb(40, 62, 94),   // 黛蓝·奶油黄
            Color.FromArgb(40, 62, 94),   // 黛蓝·香槟金
            Color.FromArgb(40, 62, 94),   // 黛蓝·米灰
            Color.FromArgb(40, 62, 94),   // 黛蓝·燕麦
            Color.FromArgb(78, 84, 92),   // 石墨·月白
            Color.FromArgb(78, 84, 92),   // 石墨·玉色
            Color.FromArgb(78, 84, 92),   // 石墨·松花
            Color.FromArgb(78, 84, 92),   // 石墨·藕荷
            Color.FromArgb(78, 84, 92),   // 石墨·桃粉
            Color.FromArgb(78, 84, 92),   // 石墨·奶油黄
            Color.FromArgb(78, 84, 92),   // 石墨·香槟金
            Color.FromArgb(78, 84, 92),   // 石墨·米灰
            Color.FromArgb(78, 84, 92),   // 石墨·燕麦
            Color.FromArgb(128, 104, 82),   // 驼褐·月白
            Color.FromArgb(128, 104, 82),   // 驼褐·玉色
            Color.FromArgb(128, 104, 82),   // 驼褐·松花
            Color.FromArgb(128, 104, 82),   // 驼褐·藕荷
            Color.FromArgb(128, 104, 82),   // 驼褐·桃粉
            Color.FromArgb(128, 104, 82),   // 驼褐·奶油黄
            Color.FromArgb(128, 104, 82),   // 驼褐·香槟金
            Color.FromArgb(128, 104, 82),   // 驼褐·米灰
            Color.FromArgb(128, 104, 82),   // 驼褐·燕麦
            Color.FromArgb(44, 44, 48),   // 乌木·月白
            Color.FromArgb(44, 44, 48),   // 乌木·玉色
            Color.FromArgb(44, 44, 48),   // 乌木·松花
            Color.FromArgb(44, 44, 48),   // 乌木·藕荷
            Color.FromArgb(44, 44, 48),   // 乌木·桃粉
            Color.FromArgb(44, 44, 48),   // 乌木·奶油黄
            Color.FromArgb(44, 44, 48),   // 乌木·香槟金
            Color.FromArgb(44, 44, 48),   // 乌木·米灰
            Color.FromArgb(44, 44, 48),   // 乌木·燕麦
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·月白
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·玉色
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·松花
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·藕荷
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·桃粉
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·奶油黄
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·香槟金
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·米灰
            Color.FromArgb(184, 203, 224),   // 霜雪蓝灰·燕麦
            Color.FromArgb(196, 186, 170),   // 米灰·月白
            Color.FromArgb(196, 186, 170),   // 米灰·玉色
            Color.FromArgb(196, 186, 170),   // 米灰·松花
            Color.FromArgb(196, 186, 170),   // 米灰·藕荷
            Color.FromArgb(196, 186, 170),   // 米灰·桃粉
            Color.FromArgb(196, 186, 170),   // 米灰·奶油黄
            Color.FromArgb(196, 186, 170),   // 米灰·香槟金
            Color.FromArgb(196, 186, 170),   // 米灰·米灰
            Color.FromArgb(196, 186, 170),   // 米灰·燕麦
            Color.FromArgb(206, 190, 166),   // 燕麦·月白
            Color.FromArgb(206, 190, 166),   // 燕麦·玉色
            Color.FromArgb(206, 190, 166),   // 燕麦·松花
            Color.FromArgb(206, 190, 166),   // 燕麦·藕荷
            Color.FromArgb(206, 190, 166),   // 燕麦·桃粉
            Color.FromArgb(206, 190, 166),   // 燕麦·奶油黄
            Color.FromArgb(206, 190, 166),   // 燕麦·香槟金
            Color.FromArgb(206, 190, 166),   // 燕麦·米灰
            Color.FromArgb(206, 190, 166),   // 燕麦·燕麦
            Color.FromArgb(150, 82, 46),   // 赭石·月白
            Color.FromArgb(150, 82, 46),   // 赭石·玉色
            Color.FromArgb(150, 82, 46),   // 赭石·松花
            Color.FromArgb(150, 82, 46),   // 赭石·藕荷
            Color.FromArgb(150, 82, 46),   // 赭石·桃粉
            Color.FromArgb(150, 82, 46),   // 赭石·奶油黄
            Color.FromArgb(150, 82, 46),   // 赭石·香槟金
            Color.FromArgb(150, 82, 46),   // 赭石·米灰
            Color.FromArgb(150, 82, 46),   // 赭石·燕麦
            Color.FromArgb(201, 123, 74),   // 焦糖·月白
            Color.FromArgb(201, 123, 74),   // 焦糖·玉色
            Color.FromArgb(201, 123, 74),   // 焦糖·松花
            Color.FromArgb(201, 123, 74),   // 焦糖·藕荷
            Color.FromArgb(201, 123, 74),   // 焦糖·桃粉
            Color.FromArgb(201, 123, 74),   // 焦糖·奶油黄
            Color.FromArgb(201, 123, 74),   // 焦糖·香槟金
            Color.FromArgb(201, 123, 74),   // 焦糖·米灰
            Color.FromArgb(201, 123, 74),   // 焦糖·燕麦
            Color.FromArgb(186, 160, 132),   // 驼色·月白
            Color.FromArgb(186, 160, 132),   // 驼色·玉色
            Color.FromArgb(186, 160, 132),   // 驼色·松花
            Color.FromArgb(186, 160, 132),   // 驼色·藕荷
            Color.FromArgb(186, 160, 132),   // 驼色·桃粉
            Color.FromArgb(186, 160, 132),   // 驼色·奶油黄
            Color.FromArgb(186, 160, 132),   // 驼色·香槟金
            Color.FromArgb(186, 160, 132),   // 驼色·米灰
            Color.FromArgb(186, 160, 132),   // 驼色·燕麦
            Color.FromArgb(150, 150, 148),   // 岩石灰·月白
            Color.FromArgb(150, 150, 148),   // 岩石灰·玉色
            Color.FromArgb(150, 150, 148),   // 岩石灰·松花
            Color.FromArgb(150, 150, 148),   // 岩石灰·藕荷
            Color.FromArgb(150, 150, 148),   // 岩石灰·桃粉
            Color.FromArgb(150, 150, 148),   // 岩石灰·奶油黄
            Color.FromArgb(150, 150, 148),   // 岩石灰·香槟金
            Color.FromArgb(150, 150, 148),   // 岩石灰·米灰
            Color.FromArgb(150, 150, 148),   // 岩石灰·燕麦
            Color.FromArgb(124, 122, 48),   // 橄榄褐·月白
            Color.FromArgb(124, 122, 48),   // 橄榄褐·玉色
            Color.FromArgb(124, 122, 48),   // 橄榄褐·松花
            Color.FromArgb(124, 122, 48),   // 橄榄褐·藕荷
            Color.FromArgb(124, 122, 48),   // 橄榄褐·桃粉
            Color.FromArgb(124, 122, 48),   // 橄榄褐·奶油黄
            Color.FromArgb(124, 122, 48),   // 橄榄褐·香槟金
            Color.FromArgb(124, 122, 48),   // 橄榄褐·米灰
            Color.FromArgb(124, 122, 48),   // 橄榄褐·燕麦
            Color.FromArgb(182, 138, 120),   // 陶土·月白
            Color.FromArgb(182, 138, 120),   // 陶土·玉色
            Color.FromArgb(182, 138, 120),   // 陶土·松花
            Color.FromArgb(182, 138, 120),   // 陶土·藕荷
            Color.FromArgb(182, 138, 120),   // 陶土·桃粉
            Color.FromArgb(182, 138, 120),   // 陶土·奶油黄
            Color.FromArgb(182, 138, 120),   // 陶土·香槟金
            Color.FromArgb(182, 138, 120),   // 陶土·米灰
            Color.FromArgb(182, 138, 120),   // 陶土·燕麦
            Color.FromArgb(112, 110, 107),   // 烟灰·月白
            Color.FromArgb(112, 110, 107),   // 烟灰·玉色
            Color.FromArgb(112, 110, 107),   // 烟灰·松花
            Color.FromArgb(112, 110, 107),   // 烟灰·藕荷
            Color.FromArgb(112, 110, 107),   // 烟灰·桃粉
            Color.FromArgb(112, 110, 107),   // 烟灰·奶油黄
            Color.FromArgb(112, 110, 107),   // 烟灰·香槟金
            Color.FromArgb(112, 110, 107),   // 烟灰·米灰
            Color.FromArgb(112, 110, 107),   // 烟灰·燕麦
            Color.FromArgb(227, 226, 209),   // 银灰·月白
            Color.FromArgb(227, 226, 209),   // 银灰·玉色
            Color.FromArgb(227, 226, 209),   // 银灰·松花
            Color.FromArgb(227, 226, 209),   // 银灰·藕荷
            Color.FromArgb(227, 226, 209),   // 银灰·桃粉
            Color.FromArgb(227, 226, 209),   // 银灰·奶油黄
            Color.FromArgb(227, 226, 209),   // 银灰·香槟金
            Color.FromArgb(227, 226, 209),   // 银灰·米灰
            Color.FromArgb(227, 226, 209),   // 银灰·燕麦
            Color.FromArgb(145, 148, 132),   // 铅灰·月白
            Color.FromArgb(145, 148, 132),   // 铅灰·玉色
            Color.FromArgb(145, 148, 132),   // 铅灰·松花
            Color.FromArgb(145, 148, 132),   // 铅灰·藕荷
            Color.FromArgb(145, 148, 132),   // 铅灰·桃粉
            Color.FromArgb(145, 148, 132),   // 铅灰·奶油黄
            Color.FromArgb(145, 148, 132),   // 铅灰·香槟金
            Color.FromArgb(145, 148, 132),   // 铅灰·米灰
            Color.FromArgb(145, 148, 132),   // 铅灰·燕麦
            Color.FromArgb(77, 84, 72),   // 炭黑·月白
            Color.FromArgb(77, 84, 72),   // 炭黑·玉色
            Color.FromArgb(77, 84, 72),   // 炭黑·松花
            Color.FromArgb(77, 84, 72),   // 炭黑·藕荷
            Color.FromArgb(77, 84, 72),   // 炭黑·桃粉
            Color.FromArgb(77, 84, 72),   // 炭黑·奶油黄
            Color.FromArgb(77, 84, 72),   // 炭黑·香槟金
            Color.FromArgb(77, 84, 72),   // 炭黑·米灰
            Color.FromArgb(77, 84, 72),   // 炭黑·燕麦
            Color.FromArgb(59, 61, 58),   // 墨黑·月白
            Color.FromArgb(59, 61, 58),   // 墨黑·玉色
            Color.FromArgb(59, 61, 58),   // 墨黑·松花
            Color.FromArgb(59, 61, 58),   // 墨黑·藕荷
            Color.FromArgb(59, 61, 58),   // 墨黑·桃粉
            Color.FromArgb(59, 61, 58),   // 墨黑·奶油黄
            Color.FromArgb(59, 61, 58),   // 墨黑·香槟金
            Color.FromArgb(59, 61, 58),   // 墨黑·米灰
            Color.FromArgb(59, 61, 58),   // 墨黑·燕麦
            Color.FromArgb(63, 69, 65),   // 乌灰·月白
            Color.FromArgb(63, 69, 65),   // 乌灰·玉色
            Color.FromArgb(63, 69, 65),   // 乌灰·松花
            Color.FromArgb(63, 69, 65),   // 乌灰·藕荷
            Color.FromArgb(63, 69, 65),   // 乌灰·桃粉
            Color.FromArgb(63, 69, 65),   // 乌灰·奶油黄
            Color.FromArgb(63, 69, 65),   // 乌灰·香槟金
            Color.FromArgb(63, 69, 65),   // 乌灰·米灰
            Color.FromArgb(63, 69, 65),   // 乌灰·燕麦
            Color.FromArgb(132, 148, 141),   // 石灰·月白
            Color.FromArgb(132, 148, 141),   // 石灰·玉色
            Color.FromArgb(132, 148, 141),   // 石灰·松花
            Color.FromArgb(132, 148, 141),   // 石灰·藕荷
            Color.FromArgb(132, 148, 141),   // 石灰·桃粉
            Color.FromArgb(132, 148, 141),   // 石灰·奶油黄
            Color.FromArgb(132, 148, 141),   // 石灰·香槟金
            Color.FromArgb(132, 148, 141),   // 石灰·米灰
            Color.FromArgb(132, 148, 141),   // 石灰·燕麦
            Color.FromArgb(195, 227, 227),   // 灰白·月白
            Color.FromArgb(195, 227, 227),   // 灰白·玉色
            Color.FromArgb(195, 227, 227),   // 灰白·松花
            Color.FromArgb(195, 227, 227),   // 灰白·藕荷
            Color.FromArgb(195, 227, 227),   // 灰白·桃粉
            Color.FromArgb(195, 227, 227),   // 灰白·奶油黄
            Color.FromArgb(195, 227, 227),   // 灰白·香槟金
            Color.FromArgb(195, 227, 227),   // 灰白·米灰
            Color.FromArgb(195, 227, 227),   // 灰白·燕麦
            Color.FromArgb(223, 229, 235),   // 素灰·月白
            Color.FromArgb(223, 229, 235),   // 素灰·玉色
            Color.FromArgb(223, 229, 235),   // 素灰·松花
            Color.FromArgb(223, 229, 235),   // 素灰·藕荷
            Color.FromArgb(223, 229, 235),   // 素灰·桃粉
            Color.FromArgb(223, 229, 235),   // 素灰·奶油黄
            Color.FromArgb(223, 229, 235),   // 素灰·香槟金
            Color.FromArgb(223, 229, 235),   // 素灰·米灰
            Color.FromArgb(223, 229, 235),   // 素灰·燕麦
            Color.FromArgb(202, 205, 219),   // 银白·月白
            Color.FromArgb(202, 205, 219),   // 银白·玉色
            Color.FromArgb(202, 205, 219),   // 银白·松花
            Color.FromArgb(202, 205, 219),   // 银白·藕荷
            Color.FromArgb(202, 205, 219),   // 银白·桃粉
            Color.FromArgb(202, 205, 219),   // 银白·奶油黄
            Color.FromArgb(202, 205, 219),   // 银白·香槟金
            Color.FromArgb(202, 205, 219),   // 银白·米灰
            Color.FromArgb(202, 205, 219),   // 银白·燕麦
            Color.FromArgb(203, 202, 227),   // 白灰·月白
            Color.FromArgb(203, 202, 227),   // 白灰·玉色
            Color.FromArgb(203, 202, 227),   // 白灰·松花
            Color.FromArgb(203, 202, 227),   // 白灰·藕荷
            Color.FromArgb(203, 202, 227),   // 白灰·桃粉
            Color.FromArgb(203, 202, 227),   // 白灰·奶油黄
            Color.FromArgb(203, 202, 227),   // 白灰·香槟金
            Color.FromArgb(203, 202, 227),   // 白灰·米灰
            Color.FromArgb(203, 202, 227),   // 白灰·燕麦
            Color.FromArgb(77, 72, 84),   // 灰褐·月白
            Color.FromArgb(77, 72, 84),   // 灰褐·玉色
            Color.FromArgb(77, 72, 84),   // 灰褐·松花
            Color.FromArgb(77, 72, 84),   // 灰褐·藕荷
            Color.FromArgb(77, 72, 84),   // 灰褐·桃粉
            Color.FromArgb(77, 72, 84),   // 灰褐·奶油黄
            Color.FromArgb(77, 72, 84),   // 灰褐·香槟金
            Color.FromArgb(77, 72, 84),   // 灰褐·米灰
            Color.FromArgb(77, 72, 84),   // 灰褐·燕麦
            Color.FromArgb(61, 58, 61),   // 深褐·月白
            Color.FromArgb(61, 58, 61),   // 深褐·玉色
            Color.FromArgb(61, 58, 61),   // 深褐·松花
            Color.FromArgb(61, 58, 61),   // 深褐·藕荷
            Color.FromArgb(61, 58, 61),   // 深褐·桃粉
            Color.FromArgb(61, 58, 61),   // 深褐·奶油黄
            Color.FromArgb(61, 58, 61),   // 深褐·香槟金
            Color.FromArgb(61, 58, 61),   // 深褐·米灰
            Color.FromArgb(61, 58, 61),   // 深褐·燕麦
            Color.FromArgb(69, 63, 68),   // 檀褐·月白
            Color.FromArgb(69, 63, 68),   // 檀褐·玉色
            Color.FromArgb(69, 63, 68),   // 檀褐·松花
            Color.FromArgb(69, 63, 68),   // 檀褐·藕荷
            Color.FromArgb(69, 63, 68),   // 檀褐·桃粉
            Color.FromArgb(69, 63, 68),   // 檀褐·奶油黄
            Color.FromArgb(69, 63, 68),   // 檀褐·香槟金
            Color.FromArgb(69, 63, 68),   // 檀褐·米灰
            Color.FromArgb(69, 63, 68),   // 檀褐·燕麦
            Color.FromArgb(77, 68, 73),   // 茶褐·月白
            Color.FromArgb(77, 68, 73),   // 茶褐·玉色
            Color.FromArgb(77, 68, 73),   // 茶褐·松花
            Color.FromArgb(77, 68, 73),   // 茶褐·藕荷
            Color.FromArgb(77, 68, 73),   // 茶褐·桃粉
            Color.FromArgb(77, 68, 73),   // 茶褐·奶油黄
            Color.FromArgb(77, 68, 73),   // 茶褐·香槟金
            Color.FromArgb(77, 68, 73),   // 茶褐·米灰
            Color.FromArgb(77, 68, 73),   // 茶褐·燕麦
            Color.FromArgb(219, 214, 208),   // 石白·月白
            Color.FromArgb(219, 214, 208),   // 石白·玉色
            Color.FromArgb(219, 214, 208),   // 石白·松花
            Color.FromArgb(219, 214, 208),   // 石白·藕荷
            Color.FromArgb(219, 214, 208),   // 石白·桃粉
            Color.FromArgb(219, 214, 208),   // 石白·奶油黄
            Color.FromArgb(219, 214, 208),   // 石白·香槟金
            Color.FromArgb(219, 214, 208),   // 石白·米灰
            Color.FromArgb(219, 214, 208),   // 石白·燕麦
            Color.FromArgb(129, 130, 120),   // 灰蓝·月白
            Color.FromArgb(129, 130, 120),   // 灰蓝·玉色
            Color.FromArgb(129, 130, 120),   // 灰蓝·松花
            Color.FromArgb(129, 130, 120),   // 灰蓝·藕荷
            Color.FromArgb(129, 130, 120),   // 灰蓝·桃粉
            Color.FromArgb(129, 130, 120),   // 灰蓝·奶油黄
            Color.FromArgb(129, 130, 120),   // 灰蓝·香槟金
            Color.FromArgb(129, 130, 120),   // 灰蓝·米灰
            Color.FromArgb(129, 130, 120),   // 灰蓝·燕麦
            Color.FromArgb(138, 148, 132),   // 灰棕·月白
            Color.FromArgb(138, 148, 132),   // 灰棕·玉色
            Color.FromArgb(138, 148, 132),   // 灰棕·松花
            Color.FromArgb(138, 148, 132),   // 灰棕·藕荷
            Color.FromArgb(138, 148, 132),   // 灰棕·桃粉
            Color.FromArgb(138, 148, 132),   // 灰棕·奶油黄
            Color.FromArgb(138, 148, 132),   // 灰棕·香槟金
            Color.FromArgb(138, 148, 132),   // 灰棕·米灰
            Color.FromArgb(138, 148, 132),   // 灰棕·燕麦
            Color.FromArgb(72, 84, 73),   // 米褐·月白
            Color.FromArgb(72, 84, 73),   // 米褐·玉色
            Color.FromArgb(72, 84, 73),   // 米褐·松花
            Color.FromArgb(72, 84, 73),   // 米褐·藕荷
            Color.FromArgb(72, 84, 73),   // 米褐·桃粉
            Color.FromArgb(72, 84, 73),   // 米褐·奶油黄
            Color.FromArgb(72, 84, 73),   // 米褐·香槟金
            Color.FromArgb(72, 84, 73),   // 米褐·米灰
            Color.FromArgb(72, 84, 73),   // 米褐·燕麦
            Color.FromArgb(107, 112, 110),   // 灰紫·月白
            Color.FromArgb(107, 112, 110),   // 灰紫·玉色
            Color.FromArgb(107, 112, 110),   // 灰紫·松花
            Color.FromArgb(107, 112, 110),   // 灰紫·藕荷
            Color.FromArgb(107, 112, 110),   // 灰紫·桃粉
            Color.FromArgb(107, 112, 110),   // 灰紫·奶油黄
            Color.FromArgb(107, 112, 110),   // 灰紫·香槟金
            Color.FromArgb(107, 112, 110),   // 灰紫·米灰
            Color.FromArgb(107, 112, 110),   // 灰紫·燕麦
            Color.FromArgb(216, 226, 235),   // 素白·月白
            Color.FromArgb(216, 226, 235),   // 素白·玉色
            Color.FromArgb(216, 226, 235),   // 素白·松花
            Color.FromArgb(216, 226, 235),   // 素白·藕荷
            Color.FromArgb(216, 226, 235),   // 素白·桃粉
            Color.FromArgb(216, 226, 235),   // 素白·奶油黄
            Color.FromArgb(216, 226, 235),   // 素白·香槟金
            Color.FromArgb(216, 226, 235),   // 素白·米灰
            Color.FromArgb(216, 226, 235),   // 素白·燕麦
            Color.FromArgb(195, 204, 219),   // 浅灰·月白
            Color.FromArgb(195, 204, 219),   // 浅灰·玉色
            Color.FromArgb(195, 204, 219),   // 浅灰·松花
            Color.FromArgb(195, 204, 219),   // 浅灰·藕荷
            Color.FromArgb(195, 204, 219),   // 浅灰·桃粉
            Color.FromArgb(195, 204, 219),   // 浅灰·奶油黄
            Color.FromArgb(195, 204, 219),   // 浅灰·香槟金
            Color.FromArgb(195, 204, 219),   // 浅灰·米灰
            Color.FromArgb(195, 204, 219),   // 浅灰·燕麦
            Color.FromArgb(78, 72, 84),   // 深灰·月白
            Color.FromArgb(78, 72, 84),   // 深灰·玉色
            Color.FromArgb(78, 72, 84),   // 深灰·松花
            Color.FromArgb(78, 72, 84),   // 深灰·藕荷
            Color.FromArgb(78, 72, 84),   // 深灰·桃粉
            Color.FromArgb(78, 72, 84),   // 深灰·奶油黄
            Color.FromArgb(78, 72, 84),   // 深灰·香槟金
            Color.FromArgb(78, 72, 84),   // 深灰·米灰
            Color.FromArgb(78, 72, 84),   // 深灰·燕麦
            Color.FromArgb(233, 223, 235),   // 霜灰·月白
            Color.FromArgb(233, 223, 235),   // 霜灰·玉色
            Color.FromArgb(233, 223, 235),   // 霜灰·松花
            Color.FromArgb(233, 223, 235),   // 霜灰·藕荷
            Color.FromArgb(233, 223, 235),   // 霜灰·桃粉
            Color.FromArgb(233, 223, 235),   // 霜灰·奶油黄
            Color.FromArgb(233, 223, 235),   // 霜灰·香槟金
            Color.FromArgb(233, 223, 235),   // 霜灰·米灰
            Color.FromArgb(233, 223, 235),   // 霜灰·燕麦
            Color.FromArgb(130, 120, 127),   // 岩灰·月白
            Color.FromArgb(130, 120, 127),   // 岩灰·玉色
            Color.FromArgb(130, 120, 127),   // 岩灰·松花
            Color.FromArgb(130, 120, 127),   // 岩灰·藕荷
            Color.FromArgb(130, 120, 127),   // 岩灰·桃粉
            Color.FromArgb(130, 120, 127),   // 岩灰·奶油黄
            Color.FromArgb(130, 120, 127),   // 岩灰·香槟金
            Color.FromArgb(130, 120, 127),   // 岩灰·米灰
            Color.FromArgb(130, 120, 127),   // 岩灰·燕麦
            Color.FromArgb(0, 168, 178),   // 荧光青·月白
            Color.FromArgb(0, 168, 178),   // 荧光青·玉色
            Color.FromArgb(0, 168, 178),   // 荧光青·松花
            Color.FromArgb(0, 168, 178),   // 荧光青·藕荷
            Color.FromArgb(0, 168, 178),   // 荧光青·桃粉
            Color.FromArgb(0, 168, 178),   // 荧光青·奶油黄
            Color.FromArgb(0, 168, 178),   // 荧光青·香槟金
            Color.FromArgb(0, 168, 178),   // 荧光青·米灰
            Color.FromArgb(0, 168, 178),   // 荧光青·燕麦
            Color.FromArgb(128, 64, 220),   // 电光紫·月白
            Color.FromArgb(128, 64, 220),   // 电光紫·玉色
            Color.FromArgb(128, 64, 220),   // 电光紫·松花
            Color.FromArgb(128, 64, 220),   // 电光紫·藕荷
            Color.FromArgb(128, 64, 220),   // 电光紫·桃粉
            Color.FromArgb(128, 64, 220),   // 电光紫·奶油黄
            Color.FromArgb(128, 64, 220),   // 电光紫·香槟金
            Color.FromArgb(128, 64, 220),   // 电光紫·米灰
            Color.FromArgb(128, 64, 220),   // 电光紫·燕麦
            Color.FromArgb(0, 229, 255),   // 电光青·月白
            Color.FromArgb(0, 229, 255),   // 电光青·玉色
            Color.FromArgb(0, 229, 255),   // 电光青·松花
            Color.FromArgb(0, 229, 255),   // 电光青·藕荷
            Color.FromArgb(0, 229, 255),   // 电光青·桃粉
            Color.FromArgb(0, 229, 255),   // 电光青·奶油黄
            Color.FromArgb(0, 229, 255),   // 电光青·香槟金
            Color.FromArgb(0, 229, 255),   // 电光青·米灰
            Color.FromArgb(0, 229, 255),   // 电光青·燕麦
            Color.FromArgb(162, 235, 120),   // 荧光绿·月白
            Color.FromArgb(162, 235, 120),   // 荧光绿·玉色
            Color.FromArgb(162, 235, 120),   // 荧光绿·松花
            Color.FromArgb(162, 235, 120),   // 荧光绿·藕荷
            Color.FromArgb(162, 235, 120),   // 荧光绿·桃粉
            Color.FromArgb(162, 235, 120),   // 荧光绿·奶油黄
            Color.FromArgb(162, 235, 120),   // 荧光绿·香槟金
            Color.FromArgb(162, 235, 120),   // 荧光绿·米灰
            Color.FromArgb(162, 235, 120),   // 荧光绿·燕麦
            Color.FromArgb(255, 122, 6),   // 荧光橙·月白
            Color.FromArgb(255, 122, 6),   // 荧光橙·玉色
            Color.FromArgb(255, 122, 6),   // 荧光橙·松花
            Color.FromArgb(255, 122, 6),   // 荧光橙·藕荷
            Color.FromArgb(255, 122, 6),   // 荧光橙·桃粉
            Color.FromArgb(255, 122, 6),   // 荧光橙·奶油黄
            Color.FromArgb(255, 122, 6),   // 荧光橙·香槟金
            Color.FromArgb(255, 122, 6),   // 荧光橙·米灰
            Color.FromArgb(255, 122, 6),   // 荧光橙·燕麦
            Color.FromArgb(250, 16, 149),   // 洋红·月白
            Color.FromArgb(250, 16, 149),   // 洋红·玉色
            Color.FromArgb(250, 16, 149),   // 洋红·松花
            Color.FromArgb(250, 16, 149),   // 洋红·藕荷
            Color.FromArgb(250, 16, 149),   // 洋红·桃粉
            Color.FromArgb(250, 16, 149),   // 洋红·奶油黄
            Color.FromArgb(250, 16, 149),   // 洋红·香槟金
            Color.FromArgb(250, 16, 149),   // 洋红·米灰
            Color.FromArgb(250, 16, 149),   // 洋红·燕麦
            Color.FromArgb(219, 78, 26),   // 激光蓝·月白
            Color.FromArgb(219, 78, 26),   // 激光蓝·玉色
            Color.FromArgb(219, 78, 26),   // 激光蓝·松花
            Color.FromArgb(219, 78, 26),   // 激光蓝·藕荷
            Color.FromArgb(219, 78, 26),   // 激光蓝·桃粉
            Color.FromArgb(219, 78, 26),   // 激光蓝·奶油黄
            Color.FromArgb(219, 78, 26),   // 激光蓝·香槟金
            Color.FromArgb(219, 78, 26),   // 激光蓝·米灰
            Color.FromArgb(219, 78, 26),   // 激光蓝·燕麦
            Color.FromArgb(97, 230, 28),   // 荧光黄·月白
            Color.FromArgb(97, 230, 28),   // 荧光黄·玉色
            Color.FromArgb(97, 230, 28),   // 荧光黄·松花
            Color.FromArgb(97, 230, 28),   // 荧光黄·藕荷
            Color.FromArgb(97, 230, 28),   // 荧光黄·桃粉
            Color.FromArgb(97, 230, 28),   // 荧光黄·奶油黄
            Color.FromArgb(97, 230, 28),   // 荧光黄·香槟金
            Color.FromArgb(97, 230, 28),   // 荧光黄·米灰
            Color.FromArgb(97, 230, 28),   // 荧光黄·燕麦
            Color.FromArgb(29, 235, 240),   // 电光粉·月白
            Color.FromArgb(29, 235, 240),   // 电光粉·玉色
            Color.FromArgb(29, 235, 240),   // 电光粉·松花
            Color.FromArgb(29, 235, 240),   // 电光粉·藕荷
            Color.FromArgb(29, 235, 240),   // 电光粉·桃粉
            Color.FromArgb(29, 235, 240),   // 电光粉·奶油黄
            Color.FromArgb(29, 235, 240),   // 电光粉·香槟金
            Color.FromArgb(29, 235, 240),   // 电光粉·米灰
            Color.FromArgb(29, 235, 240),   // 电光粉·燕麦
            Color.FromArgb(33, 30, 250),   // 霓虹粉·月白
            Color.FromArgb(33, 30, 250),   // 霓虹粉·玉色
            Color.FromArgb(33, 30, 250),   // 霓虹粉·松花
            Color.FromArgb(33, 30, 250),   // 霓虹粉·藕荷
            Color.FromArgb(33, 30, 250),   // 霓虹粉·桃粉
            Color.FromArgb(33, 30, 250),   // 霓虹粉·奶油黄
            Color.FromArgb(33, 30, 250),   // 霓虹粉·香槟金
            Color.FromArgb(33, 30, 250),   // 霓虹粉·米灰
            Color.FromArgb(33, 30, 250),   // 霓虹粉·燕麦
            Color.FromArgb(219, 26, 116),   // 荧光紫·月白
            Color.FromArgb(219, 26, 116),   // 荧光紫·玉色
            Color.FromArgb(219, 26, 116),   // 荧光紫·松花
            Color.FromArgb(219, 26, 116),   // 荧光紫·藕荷
            Color.FromArgb(219, 26, 116),   // 荧光紫·桃粉
            Color.FromArgb(219, 26, 116),   // 荧光紫·奶油黄
            Color.FromArgb(219, 26, 116),   // 荧光紫·香槟金
            Color.FromArgb(219, 26, 116),   // 荧光紫·米灰
            Color.FromArgb(219, 26, 116),   // 荧光紫·燕麦
            Color.FromArgb(219, 94, 26),   // 电光绿·月白
            Color.FromArgb(219, 94, 26),   // 电光绿·玉色
            Color.FromArgb(219, 94, 26),   // 电光绿·松花
            Color.FromArgb(219, 94, 26),   // 电光绿·藕荷
            Color.FromArgb(219, 94, 26),   // 电光绿·桃粉
            Color.FromArgb(219, 94, 26),   // 电光绿·奶油黄
            Color.FromArgb(219, 94, 26),   // 电光绿·香槟金
            Color.FromArgb(219, 94, 26),   // 电光绿·米灰
            Color.FromArgb(219, 94, 26),   // 电光绿·燕麦
            Color.FromArgb(186, 28, 230),   // 霓虹黄·月白
            Color.FromArgb(186, 28, 230),   // 霓虹黄·玉色
            Color.FromArgb(186, 28, 230),   // 霓虹黄·松花
            Color.FromArgb(186, 28, 230),   // 霓虹黄·藕荷
            Color.FromArgb(186, 28, 230),   // 霓虹黄·桃粉
            Color.FromArgb(186, 28, 230),   // 霓虹黄·奶油黄
            Color.FromArgb(186, 28, 230),   // 霓虹黄·香槟金
            Color.FromArgb(186, 28, 230),   // 霓虹黄·米灰
            Color.FromArgb(186, 28, 230),   // 霓虹黄·燕麦
            Color.FromArgb(176, 58, 50),   // 朱砂·玄色
            Color.FromArgb(26, 122, 130),   // 孔雀青·杏橘
            Color.FromArgb(36, 148, 120),   // 翡翠·紫丁香
            Color.FromArgb(26, 74, 58),   // 松墨·奶油黄
            Color.FromArgb(150, 186, 204),   // 雨青·藕荷
            Color.FromArgb(166, 102, 74),   // 赭石·素月
            Color.FromArgb(206, 92, 110),   // 海棠红·霜白
            Color.FromArgb(34, 52, 86),   // 藏青·奶茶
            Color.FromArgb(96, 104, 52),   // 橄榄·芥末黄
            Color.FromArgb(48, 98, 128),   // 石青·琥珀
            Color.FromArgb(226, 186, 196),   // 藕粉·墨灰
            Color.FromArgb(108, 124, 72),   // 苔绿·杏黄
            Color.FromArgb(126, 54, 94),   // 葡萄紫·蜜桃
            Color.FromArgb(46, 42, 44),   // 乌木·象牙
            Color.FromArgb(30, 34, 42),   // 墨玉·霜白
            Color.FromArgb(24, 96, 112),   // 深青·秋香
            Color.FromArgb(146, 72, 104),   // 紫檀·素缟
            Color.FromArgb(54, 78, 110),   // 远山·苍葭
            Color.FromArgb(176, 96, 64),   // 陶朱·玄灰
            Color.FromArgb(46, 58, 72),   // 远青·骨白
            Color.FromArgb(108, 52, 72),   // 檀红·素月
            Color.FromArgb(36, 72, 64),   // 苍松·藕荷
            Color.FromArgb(148, 108, 52),   // 黄栌·墨玄
            Color.FromArgb(66, 84, 120),   // 青灰·米白
            Color.FromArgb(172, 62, 74),   // 赤霞·霜白
            Color.FromArgb(86, 116, 116),   // 青瓷·雪白
            Color.FromArgb(108, 140, 116),   // 竹月·霜白
            Color.FromArgb(74, 82, 96),   // 暮山·烟灰
            Color.FromArgb(96, 136, 150),   // 秋水·月白
            Color.FromArgb(150, 58, 44),   // 赤枫·玄青
            Color.FromArgb(104, 106, 100),   // 苍岩·米白
            Color.FromArgb(200, 140, 60),   // 琥珀·墨玉
            Color.FromArgb(196, 166, 178),   // 藕花·银灰
            Color.FromArgb(72, 102, 86),   // 松风·玉色
            Color.FromArgb(38, 36, 44),   // 玄墨·金砂
            Color.FromArgb(38, 62, 72),   // 黛青·素白
            Color.FromArgb(126, 158, 92),   // 柳绿·墨玄
            Color.FromArgb(196, 58, 72),   // 绯红·霜白
            Color.FromArgb(88, 96, 150),   // 青莲·骨白
            Color.FromArgb(238, 208, 110),   // 鹅黄·墨玄
            Color.FromArgb(140, 96, 150),   // 紫薇·霜白
            Color.FromArgb(46, 96, 140),   // 海蓝·玄色
            Color.FromArgb(190, 92, 58),   // 柿红·玄色
            Color.FromArgb(96, 110, 120),   // 紫竹·烟灰
            Color.FromArgb(34, 36, 44),   // 玄墨·银灰
        };

        /// <summary>古风双色主题从 Swatches 的哪一格开始。</summary>
        public const int PairStart = 89;

        /// <summary>古风主题的辅色，与 Swatches 里 PairStart 之后的 9 个主色一一对应。</summary>
        public static readonly Color[] PairSecond = new Color[]
        {
            Color.FromArgb(201, 224, 232),   // 青花瓷
            Color.FromArgb(255, 179, 199),   // 胭脂
            Color.FromArgb(132, 162, 158),   // 黛山
            Color.FromArgb(201, 224, 232),   // 竹月
            Color.FromArgb(222, 190, 140),   // 檀烟
            Color.FromArgb(188, 158, 196),   // 紫棠夜
            Color.FromArgb(191, 220, 196),   // 青瓷
            Color.FromArgb(196, 186, 170),   // 朱砂
            Color.FromArgb(47, 93, 80),   // 松花笺
            Color.FromArgb(14, 116, 144),   // 龙泉
            Color.FromArgb(240, 84, 152),   // 海棠
            Color.FromArgb(206, 190, 166),   // 沉香
            Color.FromArgb(184, 203, 224),   // 月下
            Color.FromArgb(188, 158, 196),   // 绛雪
            Color.FromArgb(150, 82, 46),   // 荼白
            Color.FromArgb(127, 224, 176),   // 碧山
            Color.FromArgb(249, 231, 166),   // 琥珀
            Color.FromArgb(201, 224, 232),   // 烟雨
            Color.FromArgb(232, 240, 244),   // 靛青·月白
            Color.FromArgb(222, 230, 214),   // 靛青·玉色
            Color.FromArgb(222, 214, 146),   // 靛青·松花
            Color.FromArgb(214, 190, 206),   // 靛青·藕荷
            Color.FromArgb(240, 196, 200),   // 靛青·桃粉
            Color.FromArgb(248, 232, 178),   // 靛青·奶油黄
            Color.FromArgb(226, 200, 150),   // 靛青·香槟金
            Color.FromArgb(214, 208, 200),   // 靛青·米灰
            Color.FromArgb(226, 214, 190),   // 靛青·燕麦
            Color.FromArgb(232, 240, 244),   // 深海蓝·月白
            Color.FromArgb(222, 230, 214),   // 深海蓝·玉色
            Color.FromArgb(222, 214, 146),   // 深海蓝·松花
            Color.FromArgb(214, 190, 206),   // 深海蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 深海蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 深海蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 深海蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 深海蓝·米灰
            Color.FromArgb(226, 214, 190),   // 深海蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 孔雀青·月白
            Color.FromArgb(222, 230, 214),   // 孔雀青·玉色
            Color.FromArgb(222, 214, 146),   // 孔雀青·松花
            Color.FromArgb(214, 190, 206),   // 孔雀青·藕荷
            Color.FromArgb(240, 196, 200),   // 孔雀青·桃粉
            Color.FromArgb(248, 232, 178),   // 孔雀青·奶油黄
            Color.FromArgb(226, 200, 150),   // 孔雀青·香槟金
            Color.FromArgb(214, 208, 200),   // 孔雀青·米灰
            Color.FromArgb(226, 214, 190),   // 孔雀青·燕麦
            Color.FromArgb(232, 240, 244),   // 藏青·月白
            Color.FromArgb(222, 230, 214),   // 藏青·玉色
            Color.FromArgb(222, 214, 146),   // 藏青·松花
            Color.FromArgb(214, 190, 206),   // 藏青·藕荷
            Color.FromArgb(240, 196, 200),   // 藏青·桃粉
            Color.FromArgb(248, 232, 178),   // 藏青·奶油黄
            Color.FromArgb(226, 200, 150),   // 藏青·香槟金
            Color.FromArgb(214, 208, 200),   // 藏青·米灰
            Color.FromArgb(226, 214, 190),   // 藏青·燕麦
            Color.FromArgb(232, 240, 244),   // 石青·月白
            Color.FromArgb(222, 230, 214),   // 石青·玉色
            Color.FromArgb(222, 214, 146),   // 石青·松花
            Color.FromArgb(214, 190, 206),   // 石青·藕荷
            Color.FromArgb(240, 196, 200),   // 石青·桃粉
            Color.FromArgb(248, 232, 178),   // 石青·奶油黄
            Color.FromArgb(226, 200, 150),   // 石青·香槟金
            Color.FromArgb(214, 208, 200),   // 石青·米灰
            Color.FromArgb(226, 214, 190),   // 石青·燕麦
            Color.FromArgb(232, 240, 244),   // 天青·月白
            Color.FromArgb(222, 230, 214),   // 天青·玉色
            Color.FromArgb(222, 214, 146),   // 天青·松花
            Color.FromArgb(214, 190, 206),   // 天青·藕荷
            Color.FromArgb(240, 196, 200),   // 天青·桃粉
            Color.FromArgb(248, 232, 178),   // 天青·奶油黄
            Color.FromArgb(226, 200, 150),   // 天青·香槟金
            Color.FromArgb(214, 208, 200),   // 天青·米灰
            Color.FromArgb(226, 214, 190),   // 天青·燕麦
            Color.FromArgb(232, 240, 244),   // 雾霾蓝·月白
            Color.FromArgb(222, 230, 214),   // 雾霾蓝·玉色
            Color.FromArgb(222, 214, 146),   // 雾霾蓝·松花
            Color.FromArgb(214, 190, 206),   // 雾霾蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 雾霾蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 雾霾蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 雾霾蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 雾霾蓝·米灰
            Color.FromArgb(226, 214, 190),   // 雾霾蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 深空蓝·月白
            Color.FromArgb(222, 230, 214),   // 深空蓝·玉色
            Color.FromArgb(222, 214, 146),   // 深空蓝·松花
            Color.FromArgb(214, 190, 206),   // 深空蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 深空蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 深空蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 深空蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 深空蓝·米灰
            Color.FromArgb(226, 214, 190),   // 深空蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 午夜蓝·月白
            Color.FromArgb(222, 230, 214),   // 午夜蓝·玉色
            Color.FromArgb(222, 214, 146),   // 午夜蓝·松花
            Color.FromArgb(214, 190, 206),   // 午夜蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 午夜蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 午夜蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 午夜蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 午夜蓝·米灰
            Color.FromArgb(226, 214, 190),   // 午夜蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 深海青·月白
            Color.FromArgb(222, 230, 214),   // 深海青·玉色
            Color.FromArgb(222, 214, 146),   // 深海青·松花
            Color.FromArgb(214, 190, 206),   // 深海青·藕荷
            Color.FromArgb(240, 196, 200),   // 深海青·桃粉
            Color.FromArgb(248, 232, 178),   // 深海青·奶油黄
            Color.FromArgb(226, 200, 150),   // 深海青·香槟金
            Color.FromArgb(214, 208, 200),   // 深海青·米灰
            Color.FromArgb(226, 214, 190),   // 深海青·燕麦
            Color.FromArgb(232, 240, 244),   // 青碧·月白
            Color.FromArgb(222, 230, 214),   // 青碧·玉色
            Color.FromArgb(222, 214, 146),   // 青碧·松花
            Color.FromArgb(214, 190, 206),   // 青碧·藕荷
            Color.FromArgb(240, 196, 200),   // 青碧·桃粉
            Color.FromArgb(248, 232, 178),   // 青碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 青碧·香槟金
            Color.FromArgb(214, 208, 200),   // 青碧·米灰
            Color.FromArgb(226, 214, 190),   // 青碧·燕麦
            Color.FromArgb(232, 240, 244),   // 碧蓝·月白
            Color.FromArgb(222, 230, 214),   // 碧蓝·玉色
            Color.FromArgb(222, 214, 146),   // 碧蓝·松花
            Color.FromArgb(214, 190, 206),   // 碧蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 碧蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 碧蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 碧蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 碧蓝·米灰
            Color.FromArgb(226, 214, 190),   // 碧蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 瓷青·月白
            Color.FromArgb(222, 230, 214),   // 瓷青·玉色
            Color.FromArgb(222, 214, 146),   // 瓷青·松花
            Color.FromArgb(214, 190, 206),   // 瓷青·藕荷
            Color.FromArgb(240, 196, 200),   // 瓷青·桃粉
            Color.FromArgb(248, 232, 178),   // 瓷青·奶油黄
            Color.FromArgb(226, 200, 150),   // 瓷青·香槟金
            Color.FromArgb(214, 208, 200),   // 瓷青·米灰
            Color.FromArgb(226, 214, 190),   // 瓷青·燕麦
            Color.FromArgb(232, 240, 244),   // 松石绿·月白
            Color.FromArgb(222, 230, 214),   // 松石绿·玉色
            Color.FromArgb(222, 214, 146),   // 松石绿·松花
            Color.FromArgb(214, 190, 206),   // 松石绿·藕荷
            Color.FromArgb(240, 196, 200),   // 松石绿·桃粉
            Color.FromArgb(248, 232, 178),   // 松石绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 松石绿·香槟金
            Color.FromArgb(214, 208, 200),   // 松石绿·米灰
            Color.FromArgb(226, 214, 190),   // 松石绿·燕麦
            Color.FromArgb(232, 240, 244),   // 群青·月白
            Color.FromArgb(222, 230, 214),   // 群青·玉色
            Color.FromArgb(222, 214, 146),   // 群青·松花
            Color.FromArgb(214, 190, 206),   // 群青·藕荷
            Color.FromArgb(240, 196, 200),   // 群青·桃粉
            Color.FromArgb(248, 232, 178),   // 群青·奶油黄
            Color.FromArgb(226, 200, 150),   // 群青·香槟金
            Color.FromArgb(214, 208, 200),   // 群青·米灰
            Color.FromArgb(226, 214, 190),   // 群青·燕麦
            Color.FromArgb(232, 240, 244),   // 普鲁士蓝·月白
            Color.FromArgb(222, 230, 214),   // 普鲁士蓝·玉色
            Color.FromArgb(222, 214, 146),   // 普鲁士蓝·松花
            Color.FromArgb(214, 190, 206),   // 普鲁士蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 普鲁士蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 普鲁士蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 普鲁士蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 普鲁士蓝·米灰
            Color.FromArgb(226, 214, 190),   // 普鲁士蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 青金·月白
            Color.FromArgb(222, 230, 214),   // 青金·玉色
            Color.FromArgb(222, 214, 146),   // 青金·松花
            Color.FromArgb(214, 190, 206),   // 青金·藕荷
            Color.FromArgb(240, 196, 200),   // 青金·桃粉
            Color.FromArgb(248, 232, 178),   // 青金·奶油黄
            Color.FromArgb(226, 200, 150),   // 青金·香槟金
            Color.FromArgb(214, 208, 200),   // 青金·米灰
            Color.FromArgb(226, 214, 190),   // 青金·燕麦
            Color.FromArgb(232, 240, 244),   // 湖蓝·月白
            Color.FromArgb(222, 230, 214),   // 湖蓝·玉色
            Color.FromArgb(222, 214, 146),   // 湖蓝·松花
            Color.FromArgb(214, 190, 206),   // 湖蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 湖蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 湖蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 湖蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 湖蓝·米灰
            Color.FromArgb(226, 214, 190),   // 湖蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 砚蓝·月白
            Color.FromArgb(222, 230, 214),   // 砚蓝·玉色
            Color.FromArgb(222, 214, 146),   // 砚蓝·松花
            Color.FromArgb(214, 190, 206),   // 砚蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 砚蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 砚蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 砚蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 砚蓝·米灰
            Color.FromArgb(226, 214, 190),   // 砚蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 霁青·月白
            Color.FromArgb(222, 230, 214),   // 霁青·玉色
            Color.FromArgb(222, 214, 146),   // 霁青·松花
            Color.FromArgb(214, 190, 206),   // 霁青·藕荷
            Color.FromArgb(240, 196, 200),   // 霁青·桃粉
            Color.FromArgb(248, 232, 178),   // 霁青·奶油黄
            Color.FromArgb(226, 200, 150),   // 霁青·香槟金
            Color.FromArgb(214, 208, 200),   // 霁青·米灰
            Color.FromArgb(226, 214, 190),   // 霁青·燕麦
            Color.FromArgb(232, 240, 244),   // 晴蓝·月白
            Color.FromArgb(222, 230, 214),   // 晴蓝·玉色
            Color.FromArgb(222, 214, 146),   // 晴蓝·松花
            Color.FromArgb(214, 190, 206),   // 晴蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 晴蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 晴蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 晴蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 晴蓝·米灰
            Color.FromArgb(226, 214, 190),   // 晴蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 沉蓝·月白
            Color.FromArgb(222, 230, 214),   // 沉蓝·玉色
            Color.FromArgb(222, 214, 146),   // 沉蓝·松花
            Color.FromArgb(214, 190, 206),   // 沉蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 沉蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 沉蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 沉蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 沉蓝·米灰
            Color.FromArgb(226, 214, 190),   // 沉蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 幽蓝·月白
            Color.FromArgb(222, 230, 214),   // 幽蓝·玉色
            Color.FromArgb(222, 214, 146),   // 幽蓝·松花
            Color.FromArgb(214, 190, 206),   // 幽蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 幽蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 幽蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 幽蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 幽蓝·米灰
            Color.FromArgb(226, 214, 190),   // 幽蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 冰青·月白
            Color.FromArgb(222, 230, 214),   // 冰青·玉色
            Color.FromArgb(222, 214, 146),   // 冰青·松花
            Color.FromArgb(214, 190, 206),   // 冰青·藕荷
            Color.FromArgb(240, 196, 200),   // 冰青·桃粉
            Color.FromArgb(248, 232, 178),   // 冰青·奶油黄
            Color.FromArgb(226, 200, 150),   // 冰青·香槟金
            Color.FromArgb(214, 208, 200),   // 冰青·米灰
            Color.FromArgb(226, 214, 190),   // 冰青·燕麦
            Color.FromArgb(232, 240, 244),   // 雪青·月白
            Color.FromArgb(222, 230, 214),   // 雪青·玉色
            Color.FromArgb(222, 214, 146),   // 雪青·松花
            Color.FromArgb(214, 190, 206),   // 雪青·藕荷
            Color.FromArgb(240, 196, 200),   // 雪青·桃粉
            Color.FromArgb(248, 232, 178),   // 雪青·奶油黄
            Color.FromArgb(226, 200, 150),   // 雪青·香槟金
            Color.FromArgb(214, 208, 200),   // 雪青·米灰
            Color.FromArgb(226, 214, 190),   // 雪青·燕麦
            Color.FromArgb(232, 240, 244),   // 苍青·月白
            Color.FromArgb(222, 230, 214),   // 苍青·玉色
            Color.FromArgb(222, 214, 146),   // 苍青·松花
            Color.FromArgb(214, 190, 206),   // 苍青·藕荷
            Color.FromArgb(240, 196, 200),   // 苍青·桃粉
            Color.FromArgb(248, 232, 178),   // 苍青·奶油黄
            Color.FromArgb(226, 200, 150),   // 苍青·香槟金
            Color.FromArgb(214, 208, 200),   // 苍青·米灰
            Color.FromArgb(226, 214, 190),   // 苍青·燕麦
            Color.FromArgb(232, 240, 244),   // 苍蓝·月白
            Color.FromArgb(222, 230, 214),   // 苍蓝·玉色
            Color.FromArgb(222, 214, 146),   // 苍蓝·松花
            Color.FromArgb(214, 190, 206),   // 苍蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 苍蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 苍蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 苍蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 苍蓝·米灰
            Color.FromArgb(226, 214, 190),   // 苍蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 黛青·月白
            Color.FromArgb(222, 230, 214),   // 黛青·玉色
            Color.FromArgb(222, 214, 146),   // 黛青·松花
            Color.FromArgb(214, 190, 206),   // 黛青·藕荷
            Color.FromArgb(240, 196, 200),   // 黛青·桃粉
            Color.FromArgb(248, 232, 178),   // 黛青·奶油黄
            Color.FromArgb(226, 200, 150),   // 黛青·香槟金
            Color.FromArgb(214, 208, 200),   // 黛青·米灰
            Color.FromArgb(226, 214, 190),   // 黛青·燕麦
            Color.FromArgb(232, 240, 244),   // 玄蓝·月白
            Color.FromArgb(222, 230, 214),   // 玄蓝·玉色
            Color.FromArgb(222, 214, 146),   // 玄蓝·松花
            Color.FromArgb(214, 190, 206),   // 玄蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 玄蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 玄蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 玄蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 玄蓝·米灰
            Color.FromArgb(226, 214, 190),   // 玄蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 雾青·月白
            Color.FromArgb(222, 230, 214),   // 雾青·玉色
            Color.FromArgb(222, 214, 146),   // 雾青·松花
            Color.FromArgb(214, 190, 206),   // 雾青·藕荷
            Color.FromArgb(240, 196, 200),   // 雾青·桃粉
            Color.FromArgb(248, 232, 178),   // 雾青·奶油黄
            Color.FromArgb(226, 200, 150),   // 雾青·香槟金
            Color.FromArgb(214, 208, 200),   // 雾青·米灰
            Color.FromArgb(226, 214, 190),   // 雾青·燕麦
            Color.FromArgb(232, 240, 244),   // 玄青·月白
            Color.FromArgb(222, 230, 214),   // 玄青·玉色
            Color.FromArgb(222, 214, 146),   // 玄青·松花
            Color.FromArgb(214, 190, 206),   // 玄青·藕荷
            Color.FromArgb(240, 196, 200),   // 玄青·桃粉
            Color.FromArgb(248, 232, 178),   // 玄青·奶油黄
            Color.FromArgb(226, 200, 150),   // 玄青·香槟金
            Color.FromArgb(214, 208, 200),   // 玄青·米灰
            Color.FromArgb(226, 214, 190),   // 玄青·燕麦
            Color.FromArgb(232, 240, 244),   // 澄蓝·月白
            Color.FromArgb(222, 230, 214),   // 澄蓝·玉色
            Color.FromArgb(222, 214, 146),   // 澄蓝·松花
            Color.FromArgb(214, 190, 206),   // 澄蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 澄蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 澄蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 澄蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 澄蓝·米灰
            Color.FromArgb(226, 214, 190),   // 澄蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 松蓝·月白
            Color.FromArgb(222, 230, 214),   // 松蓝·玉色
            Color.FromArgb(222, 214, 146),   // 松蓝·松花
            Color.FromArgb(214, 190, 206),   // 松蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 松蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 松蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 松蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 松蓝·米灰
            Color.FromArgb(226, 214, 190),   // 松蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 冷青·月白
            Color.FromArgb(222, 230, 214),   // 冷青·玉色
            Color.FromArgb(222, 214, 146),   // 冷青·松花
            Color.FromArgb(214, 190, 206),   // 冷青·藕荷
            Color.FromArgb(240, 196, 200),   // 冷青·桃粉
            Color.FromArgb(248, 232, 178),   // 冷青·奶油黄
            Color.FromArgb(226, 200, 150),   // 冷青·香槟金
            Color.FromArgb(214, 208, 200),   // 冷青·米灰
            Color.FromArgb(226, 214, 190),   // 冷青·燕麦
            Color.FromArgb(232, 240, 244),   // 海青·月白
            Color.FromArgb(222, 230, 214),   // 海青·玉色
            Color.FromArgb(222, 214, 146),   // 海青·松花
            Color.FromArgb(214, 190, 206),   // 海青·藕荷
            Color.FromArgb(240, 196, 200),   // 海青·桃粉
            Color.FromArgb(248, 232, 178),   // 海青·奶油黄
            Color.FromArgb(226, 200, 150),   // 海青·香槟金
            Color.FromArgb(214, 208, 200),   // 海青·米灰
            Color.FromArgb(226, 214, 190),   // 海青·燕麦
            Color.FromArgb(232, 240, 244),   // 幽青·月白
            Color.FromArgb(222, 230, 214),   // 幽青·玉色
            Color.FromArgb(222, 214, 146),   // 幽青·松花
            Color.FromArgb(214, 190, 206),   // 幽青·藕荷
            Color.FromArgb(240, 196, 200),   // 幽青·桃粉
            Color.FromArgb(248, 232, 178),   // 幽青·奶油黄
            Color.FromArgb(226, 200, 150),   // 幽青·香槟金
            Color.FromArgb(214, 208, 200),   // 幽青·米灰
            Color.FromArgb(226, 214, 190),   // 幽青·燕麦
            Color.FromArgb(232, 240, 244),   // 静蓝·月白
            Color.FromArgb(222, 230, 214),   // 静蓝·玉色
            Color.FromArgb(222, 214, 146),   // 静蓝·松花
            Color.FromArgb(214, 190, 206),   // 静蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 静蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 静蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 静蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 静蓝·米灰
            Color.FromArgb(226, 214, 190),   // 静蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 墨青·月白
            Color.FromArgb(222, 230, 214),   // 墨青·玉色
            Color.FromArgb(222, 214, 146),   // 墨青·松花
            Color.FromArgb(214, 190, 206),   // 墨青·藕荷
            Color.FromArgb(240, 196, 200),   // 墨青·桃粉
            Color.FromArgb(248, 232, 178),   // 墨青·奶油黄
            Color.FromArgb(226, 200, 150),   // 墨青·香槟金
            Color.FromArgb(214, 208, 200),   // 墨青·米灰
            Color.FromArgb(226, 214, 190),   // 墨青·燕麦
            Color.FromArgb(232, 240, 244),   // 秋蓝·月白
            Color.FromArgb(222, 230, 214),   // 秋蓝·玉色
            Color.FromArgb(222, 214, 146),   // 秋蓝·松花
            Color.FromArgb(214, 190, 206),   // 秋蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 秋蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 秋蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 秋蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 秋蓝·米灰
            Color.FromArgb(226, 214, 190),   // 秋蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 云青·月白
            Color.FromArgb(222, 230, 214),   // 云青·玉色
            Color.FromArgb(222, 214, 146),   // 云青·松花
            Color.FromArgb(214, 190, 206),   // 云青·藕荷
            Color.FromArgb(240, 196, 200),   // 云青·桃粉
            Color.FromArgb(248, 232, 178),   // 云青·奶油黄
            Color.FromArgb(226, 200, 150),   // 云青·香槟金
            Color.FromArgb(214, 208, 200),   // 云青·米灰
            Color.FromArgb(226, 214, 190),   // 云青·燕麦
            Color.FromArgb(232, 240, 244),   // 莲青·月白
            Color.FromArgb(222, 230, 214),   // 莲青·玉色
            Color.FromArgb(222, 214, 146),   // 莲青·松花
            Color.FromArgb(214, 190, 206),   // 莲青·藕荷
            Color.FromArgb(240, 196, 200),   // 莲青·桃粉
            Color.FromArgb(248, 232, 178),   // 莲青·奶油黄
            Color.FromArgb(226, 200, 150),   // 莲青·香槟金
            Color.FromArgb(214, 208, 200),   // 莲青·米灰
            Color.FromArgb(226, 214, 190),   // 莲青·燕麦
            Color.FromArgb(232, 240, 244),   // 汀蓝·月白
            Color.FromArgb(222, 230, 214),   // 汀蓝·玉色
            Color.FromArgb(222, 214, 146),   // 汀蓝·松花
            Color.FromArgb(214, 190, 206),   // 汀蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 汀蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 汀蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 汀蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 汀蓝·米灰
            Color.FromArgb(226, 214, 190),   // 汀蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 浅青·月白
            Color.FromArgb(222, 230, 214),   // 浅青·玉色
            Color.FromArgb(222, 214, 146),   // 浅青·松花
            Color.FromArgb(214, 190, 206),   // 浅青·藕荷
            Color.FromArgb(240, 196, 200),   // 浅青·桃粉
            Color.FromArgb(248, 232, 178),   // 浅青·奶油黄
            Color.FromArgb(226, 200, 150),   // 浅青·香槟金
            Color.FromArgb(214, 208, 200),   // 浅青·米灰
            Color.FromArgb(226, 214, 190),   // 浅青·燕麦
            Color.FromArgb(232, 240, 244),   // 深靛·月白
            Color.FromArgb(222, 230, 214),   // 深靛·玉色
            Color.FromArgb(222, 214, 146),   // 深靛·松花
            Color.FromArgb(214, 190, 206),   // 深靛·藕荷
            Color.FromArgb(240, 196, 200),   // 深靛·桃粉
            Color.FromArgb(248, 232, 178),   // 深靛·奶油黄
            Color.FromArgb(226, 200, 150),   // 深靛·香槟金
            Color.FromArgb(214, 208, 200),   // 深靛·米灰
            Color.FromArgb(226, 214, 190),   // 深靛·燕麦
            Color.FromArgb(232, 240, 244),   // 绀青·月白
            Color.FromArgb(222, 230, 214),   // 绀青·玉色
            Color.FromArgb(222, 214, 146),   // 绀青·松花
            Color.FromArgb(214, 190, 206),   // 绀青·藕荷
            Color.FromArgb(240, 196, 200),   // 绀青·桃粉
            Color.FromArgb(248, 232, 178),   // 绀青·奶油黄
            Color.FromArgb(226, 200, 150),   // 绀青·香槟金
            Color.FromArgb(214, 208, 200),   // 绀青·米灰
            Color.FromArgb(226, 214, 190),   // 绀青·燕麦
            Color.FromArgb(232, 240, 244),   // 石蓝·月白
            Color.FromArgb(222, 230, 214),   // 石蓝·玉色
            Color.FromArgb(222, 214, 146),   // 石蓝·松花
            Color.FromArgb(214, 190, 206),   // 石蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 石蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 石蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 石蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 石蓝·米灰
            Color.FromArgb(226, 214, 190),   // 石蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 蓝碧·月白
            Color.FromArgb(222, 230, 214),   // 蓝碧·玉色
            Color.FromArgb(222, 214, 146),   // 蓝碧·松花
            Color.FromArgb(214, 190, 206),   // 蓝碧·藕荷
            Color.FromArgb(240, 196, 200),   // 蓝碧·桃粉
            Color.FromArgb(248, 232, 178),   // 蓝碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 蓝碧·香槟金
            Color.FromArgb(214, 208, 200),   // 蓝碧·米灰
            Color.FromArgb(226, 214, 190),   // 蓝碧·燕麦
            Color.FromArgb(232, 240, 244),   // 潭青·月白
            Color.FromArgb(222, 230, 214),   // 潭青·玉色
            Color.FromArgb(222, 214, 146),   // 潭青·松花
            Color.FromArgb(214, 190, 206),   // 潭青·藕荷
            Color.FromArgb(240, 196, 200),   // 潭青·桃粉
            Color.FromArgb(248, 232, 178),   // 潭青·奶油黄
            Color.FromArgb(226, 200, 150),   // 潭青·香槟金
            Color.FromArgb(214, 208, 200),   // 潭青·米灰
            Color.FromArgb(226, 214, 190),   // 潭青·燕麦
            Color.FromArgb(232, 240, 244),   // 涧青·月白
            Color.FromArgb(222, 230, 214),   // 涧青·玉色
            Color.FromArgb(222, 214, 146),   // 涧青·松花
            Color.FromArgb(214, 190, 206),   // 涧青·藕荷
            Color.FromArgb(240, 196, 200),   // 涧青·桃粉
            Color.FromArgb(248, 232, 178),   // 涧青·奶油黄
            Color.FromArgb(226, 200, 150),   // 涧青·香槟金
            Color.FromArgb(214, 208, 200),   // 涧青·米灰
            Color.FromArgb(226, 214, 190),   // 涧青·燕麦
            Color.FromArgb(232, 240, 244),   // 汀青·月白
            Color.FromArgb(222, 230, 214),   // 汀青·玉色
            Color.FromArgb(222, 214, 146),   // 汀青·松花
            Color.FromArgb(214, 190, 206),   // 汀青·藕荷
            Color.FromArgb(240, 196, 200),   // 汀青·桃粉
            Color.FromArgb(248, 232, 178),   // 汀青·奶油黄
            Color.FromArgb(226, 200, 150),   // 汀青·香槟金
            Color.FromArgb(214, 208, 200),   // 汀青·米灰
            Color.FromArgb(226, 214, 190),   // 汀青·燕麦
            Color.FromArgb(232, 240, 244),   // 寒青·月白
            Color.FromArgb(222, 230, 214),   // 寒青·玉色
            Color.FromArgb(222, 214, 146),   // 寒青·松花
            Color.FromArgb(214, 190, 206),   // 寒青·藕荷
            Color.FromArgb(240, 196, 200),   // 寒青·桃粉
            Color.FromArgb(248, 232, 178),   // 寒青·奶油黄
            Color.FromArgb(226, 200, 150),   // 寒青·香槟金
            Color.FromArgb(214, 208, 200),   // 寒青·米灰
            Color.FromArgb(226, 214, 190),   // 寒青·燕麦
            Color.FromArgb(232, 240, 244),   // 蓝烟·月白
            Color.FromArgb(222, 230, 214),   // 蓝烟·玉色
            Color.FromArgb(222, 214, 146),   // 蓝烟·松花
            Color.FromArgb(214, 190, 206),   // 蓝烟·藕荷
            Color.FromArgb(240, 196, 200),   // 蓝烟·桃粉
            Color.FromArgb(248, 232, 178),   // 蓝烟·奶油黄
            Color.FromArgb(226, 200, 150),   // 蓝烟·香槟金
            Color.FromArgb(214, 208, 200),   // 蓝烟·米灰
            Color.FromArgb(226, 214, 190),   // 蓝烟·燕麦
            Color.FromArgb(232, 240, 244),   // 烟青·月白
            Color.FromArgb(222, 230, 214),   // 烟青·玉色
            Color.FromArgb(222, 214, 146),   // 烟青·松花
            Color.FromArgb(214, 190, 206),   // 烟青·藕荷
            Color.FromArgb(240, 196, 200),   // 烟青·桃粉
            Color.FromArgb(248, 232, 178),   // 烟青·奶油黄
            Color.FromArgb(226, 200, 150),   // 烟青·香槟金
            Color.FromArgb(214, 208, 200),   // 烟青·米灰
            Color.FromArgb(226, 214, 190),   // 烟青·燕麦
            Color.FromArgb(232, 240, 244),   // 玉青·月白
            Color.FromArgb(222, 230, 214),   // 玉青·玉色
            Color.FromArgb(222, 214, 146),   // 玉青·松花
            Color.FromArgb(214, 190, 206),   // 玉青·藕荷
            Color.FromArgb(240, 196, 200),   // 玉青·桃粉
            Color.FromArgb(248, 232, 178),   // 玉青·奶油黄
            Color.FromArgb(226, 200, 150),   // 玉青·香槟金
            Color.FromArgb(214, 208, 200),   // 玉青·米灰
            Color.FromArgb(226, 214, 190),   // 玉青·燕麦
            Color.FromArgb(232, 240, 244),   // 露青·月白
            Color.FromArgb(222, 230, 214),   // 露青·玉色
            Color.FromArgb(222, 214, 146),   // 露青·松花
            Color.FromArgb(214, 190, 206),   // 露青·藕荷
            Color.FromArgb(240, 196, 200),   // 露青·桃粉
            Color.FromArgb(248, 232, 178),   // 露青·奶油黄
            Color.FromArgb(226, 200, 150),   // 露青·香槟金
            Color.FromArgb(214, 208, 200),   // 露青·米灰
            Color.FromArgb(226, 214, 190),   // 露青·燕麦
            Color.FromArgb(232, 240, 244),   // 望青·月白
            Color.FromArgb(222, 230, 214),   // 望青·玉色
            Color.FromArgb(222, 214, 146),   // 望青·松花
            Color.FromArgb(214, 190, 206),   // 望青·藕荷
            Color.FromArgb(240, 196, 200),   // 望青·桃粉
            Color.FromArgb(248, 232, 178),   // 望青·奶油黄
            Color.FromArgb(226, 200, 150),   // 望青·香槟金
            Color.FromArgb(214, 208, 200),   // 望青·米灰
            Color.FromArgb(226, 214, 190),   // 望青·燕麦
            Color.FromArgb(232, 240, 244),   // 澜青·月白
            Color.FromArgb(222, 230, 214),   // 澜青·玉色
            Color.FromArgb(222, 214, 146),   // 澜青·松花
            Color.FromArgb(214, 190, 206),   // 澜青·藕荷
            Color.FromArgb(240, 196, 200),   // 澜青·桃粉
            Color.FromArgb(248, 232, 178),   // 澜青·奶油黄
            Color.FromArgb(226, 200, 150),   // 澜青·香槟金
            Color.FromArgb(214, 208, 200),   // 澜青·米灰
            Color.FromArgb(226, 214, 190),   // 澜青·燕麦
            Color.FromArgb(232, 240, 244),   // 汐蓝·月白
            Color.FromArgb(222, 230, 214),   // 汐蓝·玉色
            Color.FromArgb(222, 214, 146),   // 汐蓝·松花
            Color.FromArgb(214, 190, 206),   // 汐蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 汐蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 汐蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 汐蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 汐蓝·米灰
            Color.FromArgb(226, 214, 190),   // 汐蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 潮青·月白
            Color.FromArgb(222, 230, 214),   // 潮青·玉色
            Color.FromArgb(222, 214, 146),   // 潮青·松花
            Color.FromArgb(214, 190, 206),   // 潮青·藕荷
            Color.FromArgb(240, 196, 200),   // 潮青·桃粉
            Color.FromArgb(248, 232, 178),   // 潮青·奶油黄
            Color.FromArgb(226, 200, 150),   // 潮青·香槟金
            Color.FromArgb(214, 208, 200),   // 潮青·米灰
            Color.FromArgb(226, 214, 190),   // 潮青·燕麦
            Color.FromArgb(232, 240, 244),   // 霜青·月白
            Color.FromArgb(222, 230, 214),   // 霜青·玉色
            Color.FromArgb(222, 214, 146),   // 霜青·松花
            Color.FromArgb(214, 190, 206),   // 霜青·藕荷
            Color.FromArgb(240, 196, 200),   // 霜青·桃粉
            Color.FromArgb(248, 232, 178),   // 霜青·奶油黄
            Color.FromArgb(226, 200, 150),   // 霜青·香槟金
            Color.FromArgb(214, 208, 200),   // 霜青·米灰
            Color.FromArgb(226, 214, 190),   // 霜青·燕麦
            Color.FromArgb(232, 240, 244),   // 水青·月白
            Color.FromArgb(222, 230, 214),   // 水青·玉色
            Color.FromArgb(222, 214, 146),   // 水青·松花
            Color.FromArgb(214, 190, 206),   // 水青·藕荷
            Color.FromArgb(240, 196, 200),   // 水青·桃粉
            Color.FromArgb(248, 232, 178),   // 水青·奶油黄
            Color.FromArgb(226, 200, 150),   // 水青·香槟金
            Color.FromArgb(214, 208, 200),   // 水青·米灰
            Color.FromArgb(226, 214, 190),   // 水青·燕麦
            Color.FromArgb(232, 240, 244),   // 澄青·月白
            Color.FromArgb(222, 230, 214),   // 澄青·玉色
            Color.FromArgb(222, 214, 146),   // 澄青·松花
            Color.FromArgb(214, 190, 206),   // 澄青·藕荷
            Color.FromArgb(240, 196, 200),   // 澄青·桃粉
            Color.FromArgb(248, 232, 178),   // 澄青·奶油黄
            Color.FromArgb(226, 200, 150),   // 澄青·香槟金
            Color.FromArgb(214, 208, 200),   // 澄青·米灰
            Color.FromArgb(226, 214, 190),   // 澄青·燕麦
            Color.FromArgb(232, 240, 244),   // 天蓝·月白
            Color.FromArgb(222, 230, 214),   // 天蓝·玉色
            Color.FromArgb(222, 214, 146),   // 天蓝·松花
            Color.FromArgb(214, 190, 206),   // 天蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 天蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 天蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 天蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 天蓝·米灰
            Color.FromArgb(226, 214, 190),   // 天蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 湖青·月白
            Color.FromArgb(222, 230, 214),   // 湖青·玉色
            Color.FromArgb(222, 214, 146),   // 湖青·松花
            Color.FromArgb(214, 190, 206),   // 湖青·藕荷
            Color.FromArgb(240, 196, 200),   // 湖青·桃粉
            Color.FromArgb(248, 232, 178),   // 湖青·奶油黄
            Color.FromArgb(226, 200, 150),   // 湖青·香槟金
            Color.FromArgb(214, 208, 200),   // 湖青·米灰
            Color.FromArgb(226, 214, 190),   // 湖青·燕麦
            Color.FromArgb(232, 240, 244),   // 石黛·月白
            Color.FromArgb(222, 230, 214),   // 石黛·玉色
            Color.FromArgb(222, 214, 146),   // 石黛·松花
            Color.FromArgb(214, 190, 206),   // 石黛·藕荷
            Color.FromArgb(240, 196, 200),   // 石黛·桃粉
            Color.FromArgb(248, 232, 178),   // 石黛·奶油黄
            Color.FromArgb(226, 200, 150),   // 石黛·香槟金
            Color.FromArgb(214, 208, 200),   // 石黛·米灰
            Color.FromArgb(226, 214, 190),   // 石黛·燕麦
            Color.FromArgb(232, 240, 244),   // 青墨·月白
            Color.FromArgb(222, 230, 214),   // 青墨·玉色
            Color.FromArgb(222, 214, 146),   // 青墨·松花
            Color.FromArgb(214, 190, 206),   // 青墨·藕荷
            Color.FromArgb(240, 196, 200),   // 青墨·桃粉
            Color.FromArgb(248, 232, 178),   // 青墨·奶油黄
            Color.FromArgb(226, 200, 150),   // 青墨·香槟金
            Color.FromArgb(214, 208, 200),   // 青墨·米灰
            Color.FromArgb(226, 214, 190),   // 青墨·燕麦
            Color.FromArgb(232, 240, 244),   // 深苍·月白
            Color.FromArgb(222, 230, 214),   // 深苍·玉色
            Color.FromArgb(222, 214, 146),   // 深苍·松花
            Color.FromArgb(214, 190, 206),   // 深苍·藕荷
            Color.FromArgb(240, 196, 200),   // 深苍·桃粉
            Color.FromArgb(248, 232, 178),   // 深苍·奶油黄
            Color.FromArgb(226, 200, 150),   // 深苍·香槟金
            Color.FromArgb(214, 208, 200),   // 深苍·米灰
            Color.FromArgb(226, 214, 190),   // 深苍·燕麦
            Color.FromArgb(232, 240, 244),   // 苍黛·月白
            Color.FromArgb(222, 230, 214),   // 苍黛·玉色
            Color.FromArgb(222, 214, 146),   // 苍黛·松花
            Color.FromArgb(214, 190, 206),   // 苍黛·藕荷
            Color.FromArgb(240, 196, 200),   // 苍黛·桃粉
            Color.FromArgb(248, 232, 178),   // 苍黛·奶油黄
            Color.FromArgb(226, 200, 150),   // 苍黛·香槟金
            Color.FromArgb(214, 208, 200),   // 苍黛·米灰
            Color.FromArgb(226, 214, 190),   // 苍黛·燕麦
            Color.FromArgb(232, 240, 244),   // 烟蓝·月白
            Color.FromArgb(222, 230, 214),   // 烟蓝·玉色
            Color.FromArgb(222, 214, 146),   // 烟蓝·松花
            Color.FromArgb(214, 190, 206),   // 烟蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 烟蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 烟蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 烟蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 烟蓝·米灰
            Color.FromArgb(226, 214, 190),   // 烟蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 蓝灰·月白
            Color.FromArgb(222, 230, 214),   // 蓝灰·玉色
            Color.FromArgb(222, 214, 146),   // 蓝灰·松花
            Color.FromArgb(214, 190, 206),   // 蓝灰·藕荷
            Color.FromArgb(240, 196, 200),   // 蓝灰·桃粉
            Color.FromArgb(248, 232, 178),   // 蓝灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 蓝灰·香槟金
            Color.FromArgb(214, 208, 200),   // 蓝灰·米灰
            Color.FromArgb(226, 214, 190),   // 蓝灰·燕麦
            Color.FromArgb(232, 240, 244),   // 静青·月白
            Color.FromArgb(222, 230, 214),   // 静青·玉色
            Color.FromArgb(222, 214, 146),   // 静青·松花
            Color.FromArgb(214, 190, 206),   // 静青·藕荷
            Color.FromArgb(240, 196, 200),   // 静青·桃粉
            Color.FromArgb(248, 232, 178),   // 静青·奶油黄
            Color.FromArgb(226, 200, 150),   // 静青·香槟金
            Color.FromArgb(214, 208, 200),   // 静青·米灰
            Color.FromArgb(226, 214, 190),   // 静青·燕麦
            Color.FromArgb(232, 240, 244),   // 幽黛·月白
            Color.FromArgb(222, 230, 214),   // 幽黛·玉色
            Color.FromArgb(222, 214, 146),   // 幽黛·松花
            Color.FromArgb(214, 190, 206),   // 幽黛·藕荷
            Color.FromArgb(240, 196, 200),   // 幽黛·桃粉
            Color.FromArgb(248, 232, 178),   // 幽黛·奶油黄
            Color.FromArgb(226, 200, 150),   // 幽黛·香槟金
            Color.FromArgb(214, 208, 200),   // 幽黛·米灰
            Color.FromArgb(226, 214, 190),   // 幽黛·燕麦
            Color.FromArgb(232, 240, 244),   // 海蓝·月白
            Color.FromArgb(222, 230, 214),   // 海蓝·玉色
            Color.FromArgb(222, 214, 146),   // 海蓝·松花
            Color.FromArgb(214, 190, 206),   // 海蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 海蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 海蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 海蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 海蓝·米灰
            Color.FromArgb(226, 214, 190),   // 海蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 涛青·月白
            Color.FromArgb(222, 230, 214),   // 涛青·玉色
            Color.FromArgb(222, 214, 146),   // 涛青·松花
            Color.FromArgb(214, 190, 206),   // 涛青·藕荷
            Color.FromArgb(240, 196, 200),   // 涛青·桃粉
            Color.FromArgb(248, 232, 178),   // 涛青·奶油黄
            Color.FromArgb(226, 200, 150),   // 涛青·香槟金
            Color.FromArgb(214, 208, 200),   // 涛青·米灰
            Color.FromArgb(226, 214, 190),   // 涛青·燕麦
            Color.FromArgb(232, 240, 244),   // 沉青·月白
            Color.FromArgb(222, 230, 214),   // 沉青·玉色
            Color.FromArgb(222, 214, 146),   // 沉青·松花
            Color.FromArgb(214, 190, 206),   // 沉青·藕荷
            Color.FromArgb(240, 196, 200),   // 沉青·桃粉
            Color.FromArgb(248, 232, 178),   // 沉青·奶油黄
            Color.FromArgb(226, 200, 150),   // 沉青·香槟金
            Color.FromArgb(214, 208, 200),   // 沉青·米灰
            Color.FromArgb(226, 214, 190),   // 沉青·燕麦
            Color.FromArgb(232, 240, 244),   // 素青·月白
            Color.FromArgb(222, 230, 214),   // 素青·玉色
            Color.FromArgb(222, 214, 146),   // 素青·松花
            Color.FromArgb(214, 190, 206),   // 素青·藕荷
            Color.FromArgb(240, 196, 200),   // 素青·桃粉
            Color.FromArgb(248, 232, 178),   // 素青·奶油黄
            Color.FromArgb(226, 200, 150),   // 素青·香槟金
            Color.FromArgb(214, 208, 200),   // 素青·米灰
            Color.FromArgb(226, 214, 190),   // 素青·燕麦
            Color.FromArgb(232, 240, 244),   // 寒蓝·月白
            Color.FromArgb(222, 230, 214),   // 寒蓝·玉色
            Color.FromArgb(222, 214, 146),   // 寒蓝·松花
            Color.FromArgb(214, 190, 206),   // 寒蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 寒蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 寒蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 寒蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 寒蓝·米灰
            Color.FromArgb(226, 214, 190),   // 寒蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 沁蓝·月白
            Color.FromArgb(222, 230, 214),   // 沁蓝·玉色
            Color.FromArgb(222, 214, 146),   // 沁蓝·松花
            Color.FromArgb(214, 190, 206),   // 沁蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 沁蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 沁蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 沁蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 沁蓝·米灰
            Color.FromArgb(226, 214, 190),   // 沁蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 霁蓝·月白
            Color.FromArgb(222, 230, 214),   // 霁蓝·玉色
            Color.FromArgb(222, 214, 146),   // 霁蓝·松花
            Color.FromArgb(214, 190, 206),   // 霁蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 霁蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 霁蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 霁蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 霁蓝·米灰
            Color.FromArgb(226, 214, 190),   // 霁蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 天碧·月白
            Color.FromArgb(222, 230, 214),   // 天碧·玉色
            Color.FromArgb(222, 214, 146),   // 天碧·松花
            Color.FromArgb(214, 190, 206),   // 天碧·藕荷
            Color.FromArgb(240, 196, 200),   // 天碧·桃粉
            Color.FromArgb(248, 232, 178),   // 天碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 天碧·香槟金
            Color.FromArgb(214, 208, 200),   // 天碧·米灰
            Color.FromArgb(226, 214, 190),   // 天碧·燕麦
            Color.FromArgb(232, 240, 244),   // 碧青·月白
            Color.FromArgb(222, 230, 214),   // 碧青·玉色
            Color.FromArgb(222, 214, 146),   // 碧青·松花
            Color.FromArgb(214, 190, 206),   // 碧青·藕荷
            Color.FromArgb(240, 196, 200),   // 碧青·桃粉
            Color.FromArgb(248, 232, 178),   // 碧青·奶油黄
            Color.FromArgb(226, 200, 150),   // 碧青·香槟金
            Color.FromArgb(214, 208, 200),   // 碧青·米灰
            Color.FromArgb(226, 214, 190),   // 碧青·燕麦
            Color.FromArgb(232, 240, 244),   // 砚青·月白
            Color.FromArgb(222, 230, 214),   // 砚青·玉色
            Color.FromArgb(222, 214, 146),   // 砚青·松花
            Color.FromArgb(214, 190, 206),   // 砚青·藕荷
            Color.FromArgb(240, 196, 200),   // 砚青·桃粉
            Color.FromArgb(248, 232, 178),   // 砚青·奶油黄
            Color.FromArgb(226, 200, 150),   // 砚青·香槟金
            Color.FromArgb(214, 208, 200),   // 砚青·米灰
            Color.FromArgb(226, 214, 190),   // 砚青·燕麦
            Color.FromArgb(232, 240, 244),   // 冷蓝·月白
            Color.FromArgb(222, 230, 214),   // 冷蓝·玉色
            Color.FromArgb(222, 214, 146),   // 冷蓝·松花
            Color.FromArgb(214, 190, 206),   // 冷蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 冷蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 冷蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 冷蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 冷蓝·米灰
            Color.FromArgb(226, 214, 190),   // 冷蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 秋青·月白
            Color.FromArgb(222, 230, 214),   // 秋青·玉色
            Color.FromArgb(222, 214, 146),   // 秋青·松花
            Color.FromArgb(214, 190, 206),   // 秋青·藕荷
            Color.FromArgb(240, 196, 200),   // 秋青·桃粉
            Color.FromArgb(248, 232, 178),   // 秋青·奶油黄
            Color.FromArgb(226, 200, 150),   // 秋青·香槟金
            Color.FromArgb(214, 208, 200),   // 秋青·米灰
            Color.FromArgb(226, 214, 190),   // 秋青·燕麦
            Color.FromArgb(232, 240, 244),   // 云蓝·月白
            Color.FromArgb(222, 230, 214),   // 云蓝·玉色
            Color.FromArgb(222, 214, 146),   // 云蓝·松花
            Color.FromArgb(214, 190, 206),   // 云蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 云蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 云蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 云蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 云蓝·米灰
            Color.FromArgb(226, 214, 190),   // 云蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 露蓝·月白
            Color.FromArgb(222, 230, 214),   // 露蓝·玉色
            Color.FromArgb(222, 214, 146),   // 露蓝·松花
            Color.FromArgb(214, 190, 206),   // 露蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 露蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 露蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 露蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 露蓝·米灰
            Color.FromArgb(226, 214, 190),   // 露蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 松针墨绿·月白
            Color.FromArgb(222, 230, 214),   // 松针墨绿·玉色
            Color.FromArgb(222, 214, 146),   // 松针墨绿·松花
            Color.FromArgb(214, 190, 206),   // 松针墨绿·藕荷
            Color.FromArgb(240, 196, 200),   // 松针墨绿·桃粉
            Color.FromArgb(248, 232, 178),   // 松针墨绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 松针墨绿·香槟金
            Color.FromArgb(214, 208, 200),   // 松针墨绿·米灰
            Color.FromArgb(226, 214, 190),   // 松针墨绿·燕麦
            Color.FromArgb(232, 240, 244),   // 森林绿·月白
            Color.FromArgb(222, 230, 214),   // 森林绿·玉色
            Color.FromArgb(222, 214, 146),   // 森林绿·松花
            Color.FromArgb(214, 190, 206),   // 森林绿·藕荷
            Color.FromArgb(240, 196, 200),   // 森林绿·桃粉
            Color.FromArgb(248, 232, 178),   // 森林绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 森林绿·香槟金
            Color.FromArgb(214, 208, 200),   // 森林绿·米灰
            Color.FromArgb(226, 214, 190),   // 森林绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苔绿·月白
            Color.FromArgb(222, 230, 214),   // 苔绿·玉色
            Color.FromArgb(222, 214, 146),   // 苔绿·松花
            Color.FromArgb(214, 190, 206),   // 苔绿·藕荷
            Color.FromArgb(240, 196, 200),   // 苔绿·桃粉
            Color.FromArgb(248, 232, 178),   // 苔绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 苔绿·香槟金
            Color.FromArgb(214, 208, 200),   // 苔绿·米灰
            Color.FromArgb(226, 214, 190),   // 苔绿·燕麦
            Color.FromArgb(232, 240, 244),   // 墨绿·月白
            Color.FromArgb(222, 230, 214),   // 墨绿·玉色
            Color.FromArgb(222, 214, 146),   // 墨绿·松花
            Color.FromArgb(214, 190, 206),   // 墨绿·藕荷
            Color.FromArgb(240, 196, 200),   // 墨绿·桃粉
            Color.FromArgb(248, 232, 178),   // 墨绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 墨绿·香槟金
            Color.FromArgb(214, 208, 200),   // 墨绿·米灰
            Color.FromArgb(226, 214, 190),   // 墨绿·燕麦
            Color.FromArgb(232, 240, 244),   // 竹青·月白
            Color.FromArgb(222, 230, 214),   // 竹青·玉色
            Color.FromArgb(222, 214, 146),   // 竹青·松花
            Color.FromArgb(214, 190, 206),   // 竹青·藕荷
            Color.FromArgb(240, 196, 200),   // 竹青·桃粉
            Color.FromArgb(248, 232, 178),   // 竹青·奶油黄
            Color.FromArgb(226, 200, 150),   // 竹青·香槟金
            Color.FromArgb(214, 208, 200),   // 竹青·米灰
            Color.FromArgb(226, 214, 190),   // 竹青·燕麦
            Color.FromArgb(232, 240, 244),   // 橄榄绿·月白
            Color.FromArgb(222, 230, 214),   // 橄榄绿·玉色
            Color.FromArgb(222, 214, 146),   // 橄榄绿·松花
            Color.FromArgb(214, 190, 206),   // 橄榄绿·藕荷
            Color.FromArgb(240, 196, 200),   // 橄榄绿·桃粉
            Color.FromArgb(248, 232, 178),   // 橄榄绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 橄榄绿·香槟金
            Color.FromArgb(214, 208, 200),   // 橄榄绿·米灰
            Color.FromArgb(226, 214, 190),   // 橄榄绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苔藓绿·月白
            Color.FromArgb(222, 230, 214),   // 苔藓绿·玉色
            Color.FromArgb(222, 214, 146),   // 苔藓绿·松花
            Color.FromArgb(214, 190, 206),   // 苔藓绿·藕荷
            Color.FromArgb(240, 196, 200),   // 苔藓绿·桃粉
            Color.FromArgb(248, 232, 178),   // 苔藓绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 苔藓绿·香槟金
            Color.FromArgb(214, 208, 200),   // 苔藓绿·米灰
            Color.FromArgb(226, 214, 190),   // 苔藓绿·燕麦
            Color.FromArgb(232, 240, 244),   // 翡翠·月白
            Color.FromArgb(222, 230, 214),   // 翡翠·玉色
            Color.FromArgb(222, 214, 146),   // 翡翠·松花
            Color.FromArgb(214, 190, 206),   // 翡翠·藕荷
            Color.FromArgb(240, 196, 200),   // 翡翠·桃粉
            Color.FromArgb(248, 232, 178),   // 翡翠·奶油黄
            Color.FromArgb(226, 200, 150),   // 翡翠·香槟金
            Color.FromArgb(214, 208, 200),   // 翡翠·米灰
            Color.FromArgb(226, 214, 190),   // 翡翠·燕麦
            Color.FromArgb(232, 240, 244),   // 草绿·月白
            Color.FromArgb(222, 230, 214),   // 草绿·玉色
            Color.FromArgb(222, 214, 146),   // 草绿·松花
            Color.FromArgb(214, 190, 206),   // 草绿·藕荷
            Color.FromArgb(240, 196, 200),   // 草绿·桃粉
            Color.FromArgb(248, 232, 178),   // 草绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 草绿·香槟金
            Color.FromArgb(214, 208, 200),   // 草绿·米灰
            Color.FromArgb(226, 214, 190),   // 草绿·燕麦
            Color.FromArgb(232, 240, 244),   // 鼠尾草·月白
            Color.FromArgb(222, 230, 214),   // 鼠尾草·玉色
            Color.FromArgb(222, 214, 146),   // 鼠尾草·松花
            Color.FromArgb(214, 190, 206),   // 鼠尾草·藕荷
            Color.FromArgb(240, 196, 200),   // 鼠尾草·桃粉
            Color.FromArgb(248, 232, 178),   // 鼠尾草·奶油黄
            Color.FromArgb(226, 200, 150),   // 鼠尾草·香槟金
            Color.FromArgb(214, 208, 200),   // 鼠尾草·米灰
            Color.FromArgb(226, 214, 190),   // 鼠尾草·燕麦
            Color.FromArgb(232, 240, 244),   // 薄荷绿·月白
            Color.FromArgb(222, 230, 214),   // 薄荷绿·玉色
            Color.FromArgb(222, 214, 146),   // 薄荷绿·松花
            Color.FromArgb(214, 190, 206),   // 薄荷绿·藕荷
            Color.FromArgb(240, 196, 200),   // 薄荷绿·桃粉
            Color.FromArgb(248, 232, 178),   // 薄荷绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 薄荷绿·香槟金
            Color.FromArgb(214, 208, 200),   // 薄荷绿·米灰
            Color.FromArgb(226, 214, 190),   // 薄荷绿·燕麦
            Color.FromArgb(232, 240, 244),   // 黄绿·月白
            Color.FromArgb(222, 230, 214),   // 黄绿·玉色
            Color.FromArgb(222, 214, 146),   // 黄绿·松花
            Color.FromArgb(214, 190, 206),   // 黄绿·藕荷
            Color.FromArgb(240, 196, 200),   // 黄绿·桃粉
            Color.FromArgb(248, 232, 178),   // 黄绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 黄绿·香槟金
            Color.FromArgb(214, 208, 200),   // 黄绿·米灰
            Color.FromArgb(226, 214, 190),   // 黄绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苍绿·月白
            Color.FromArgb(222, 230, 214),   // 苍绿·玉色
            Color.FromArgb(222, 214, 146),   // 苍绿·松花
            Color.FromArgb(214, 190, 206),   // 苍绿·藕荷
            Color.FromArgb(240, 196, 200),   // 苍绿·桃粉
            Color.FromArgb(248, 232, 178),   // 苍绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 苍绿·香槟金
            Color.FromArgb(214, 208, 200),   // 苍绿·米灰
            Color.FromArgb(226, 214, 190),   // 苍绿·燕麦
            Color.FromArgb(232, 240, 244),   // 青苔·月白
            Color.FromArgb(222, 230, 214),   // 青苔·玉色
            Color.FromArgb(222, 214, 146),   // 青苔·松花
            Color.FromArgb(214, 190, 206),   // 青苔·藕荷
            Color.FromArgb(240, 196, 200),   // 青苔·桃粉
            Color.FromArgb(248, 232, 178),   // 青苔·奶油黄
            Color.FromArgb(226, 200, 150),   // 青苔·香槟金
            Color.FromArgb(214, 208, 200),   // 青苔·米灰
            Color.FromArgb(226, 214, 190),   // 青苔·燕麦
            Color.FromArgb(232, 240, 244),   // 深松·月白
            Color.FromArgb(222, 230, 214),   // 深松·玉色
            Color.FromArgb(222, 214, 146),   // 深松·松花
            Color.FromArgb(214, 190, 206),   // 深松·藕荷
            Color.FromArgb(240, 196, 200),   // 深松·桃粉
            Color.FromArgb(248, 232, 178),   // 深松·奶油黄
            Color.FromArgb(226, 200, 150),   // 深松·香槟金
            Color.FromArgb(214, 208, 200),   // 深松·米灰
            Color.FromArgb(226, 214, 190),   // 深松·燕麦
            Color.FromArgb(232, 240, 244),   // 孔雀绿·月白
            Color.FromArgb(222, 230, 214),   // 孔雀绿·玉色
            Color.FromArgb(222, 214, 146),   // 孔雀绿·松花
            Color.FromArgb(214, 190, 206),   // 孔雀绿·藕荷
            Color.FromArgb(240, 196, 200),   // 孔雀绿·桃粉
            Color.FromArgb(248, 232, 178),   // 孔雀绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 孔雀绿·香槟金
            Color.FromArgb(214, 208, 200),   // 孔雀绿·米灰
            Color.FromArgb(226, 214, 190),   // 孔雀绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苔痕·月白
            Color.FromArgb(222, 230, 214),   // 苔痕·玉色
            Color.FromArgb(222, 214, 146),   // 苔痕·松花
            Color.FromArgb(214, 190, 206),   // 苔痕·藕荷
            Color.FromArgb(240, 196, 200),   // 苔痕·桃粉
            Color.FromArgb(248, 232, 178),   // 苔痕·奶油黄
            Color.FromArgb(226, 200, 150),   // 苔痕·香槟金
            Color.FromArgb(214, 208, 200),   // 苔痕·米灰
            Color.FromArgb(226, 214, 190),   // 苔痕·燕麦
            Color.FromArgb(232, 240, 244),   // 松绿·月白
            Color.FromArgb(222, 230, 214),   // 松绿·玉色
            Color.FromArgb(222, 214, 146),   // 松绿·松花
            Color.FromArgb(214, 190, 206),   // 松绿·藕荷
            Color.FromArgb(240, 196, 200),   // 松绿·桃粉
            Color.FromArgb(248, 232, 178),   // 松绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 松绿·香槟金
            Color.FromArgb(214, 208, 200),   // 松绿·米灰
            Color.FromArgb(226, 214, 190),   // 松绿·燕麦
            Color.FromArgb(232, 240, 244),   // 杉绿·月白
            Color.FromArgb(222, 230, 214),   // 杉绿·玉色
            Color.FromArgb(222, 214, 146),   // 杉绿·松花
            Color.FromArgb(214, 190, 206),   // 杉绿·藕荷
            Color.FromArgb(240, 196, 200),   // 杉绿·桃粉
            Color.FromArgb(248, 232, 178),   // 杉绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 杉绿·香槟金
            Color.FromArgb(214, 208, 200),   // 杉绿·米灰
            Color.FromArgb(226, 214, 190),   // 杉绿·燕麦
            Color.FromArgb(232, 240, 244),   // 柳绿·月白
            Color.FromArgb(222, 230, 214),   // 柳绿·玉色
            Color.FromArgb(222, 214, 146),   // 柳绿·松花
            Color.FromArgb(214, 190, 206),   // 柳绿·藕荷
            Color.FromArgb(240, 196, 200),   // 柳绿·桃粉
            Color.FromArgb(248, 232, 178),   // 柳绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 柳绿·香槟金
            Color.FromArgb(214, 208, 200),   // 柳绿·米灰
            Color.FromArgb(226, 214, 190),   // 柳绿·燕麦
            Color.FromArgb(232, 240, 244),   // 豆绿·月白
            Color.FromArgb(222, 230, 214),   // 豆绿·玉色
            Color.FromArgb(222, 214, 146),   // 豆绿·松花
            Color.FromArgb(214, 190, 206),   // 豆绿·藕荷
            Color.FromArgb(240, 196, 200),   // 豆绿·桃粉
            Color.FromArgb(248, 232, 178),   // 豆绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 豆绿·香槟金
            Color.FromArgb(214, 208, 200),   // 豆绿·米灰
            Color.FromArgb(226, 214, 190),   // 豆绿·燕麦
            Color.FromArgb(232, 240, 244),   // 茶绿·月白
            Color.FromArgb(222, 230, 214),   // 茶绿·玉色
            Color.FromArgb(222, 214, 146),   // 茶绿·松花
            Color.FromArgb(214, 190, 206),   // 茶绿·藕荷
            Color.FromArgb(240, 196, 200),   // 茶绿·桃粉
            Color.FromArgb(248, 232, 178),   // 茶绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 茶绿·香槟金
            Color.FromArgb(214, 208, 200),   // 茶绿·米灰
            Color.FromArgb(226, 214, 190),   // 茶绿·燕麦
            Color.FromArgb(232, 240, 244),   // 葱绿·月白
            Color.FromArgb(222, 230, 214),   // 葱绿·玉色
            Color.FromArgb(222, 214, 146),   // 葱绿·松花
            Color.FromArgb(214, 190, 206),   // 葱绿·藕荷
            Color.FromArgb(240, 196, 200),   // 葱绿·桃粉
            Color.FromArgb(248, 232, 178),   // 葱绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 葱绿·香槟金
            Color.FromArgb(214, 208, 200),   // 葱绿·米灰
            Color.FromArgb(226, 214, 190),   // 葱绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苔青·月白
            Color.FromArgb(222, 230, 214),   // 苔青·玉色
            Color.FromArgb(222, 214, 146),   // 苔青·松花
            Color.FromArgb(214, 190, 206),   // 苔青·藕荷
            Color.FromArgb(240, 196, 200),   // 苔青·桃粉
            Color.FromArgb(248, 232, 178),   // 苔青·奶油黄
            Color.FromArgb(226, 200, 150),   // 苔青·香槟金
            Color.FromArgb(214, 208, 200),   // 苔青·米灰
            Color.FromArgb(226, 214, 190),   // 苔青·燕麦
            Color.FromArgb(232, 240, 244),   // 碧绿·月白
            Color.FromArgb(222, 230, 214),   // 碧绿·玉色
            Color.FromArgb(222, 214, 146),   // 碧绿·松花
            Color.FromArgb(214, 190, 206),   // 碧绿·藕荷
            Color.FromArgb(240, 196, 200),   // 碧绿·桃粉
            Color.FromArgb(248, 232, 178),   // 碧绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 碧绿·香槟金
            Color.FromArgb(214, 208, 200),   // 碧绿·米灰
            Color.FromArgb(226, 214, 190),   // 碧绿·燕麦
            Color.FromArgb(232, 240, 244),   // 浅绿·月白
            Color.FromArgb(222, 230, 214),   // 浅绿·玉色
            Color.FromArgb(222, 214, 146),   // 浅绿·松花
            Color.FromArgb(214, 190, 206),   // 浅绿·藕荷
            Color.FromArgb(240, 196, 200),   // 浅绿·桃粉
            Color.FromArgb(248, 232, 178),   // 浅绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 浅绿·香槟金
            Color.FromArgb(214, 208, 200),   // 浅绿·米灰
            Color.FromArgb(226, 214, 190),   // 浅绿·燕麦
            Color.FromArgb(232, 240, 244),   // 嫩绿·月白
            Color.FromArgb(222, 230, 214),   // 嫩绿·玉色
            Color.FromArgb(222, 214, 146),   // 嫩绿·松花
            Color.FromArgb(214, 190, 206),   // 嫩绿·藕荷
            Color.FromArgb(240, 196, 200),   // 嫩绿·桃粉
            Color.FromArgb(248, 232, 178),   // 嫩绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 嫩绿·香槟金
            Color.FromArgb(214, 208, 200),   // 嫩绿·米灰
            Color.FromArgb(226, 214, 190),   // 嫩绿·燕麦
            Color.FromArgb(232, 240, 244),   // 新绿·月白
            Color.FromArgb(222, 230, 214),   // 新绿·玉色
            Color.FromArgb(222, 214, 146),   // 新绿·松花
            Color.FromArgb(214, 190, 206),   // 新绿·藕荷
            Color.FromArgb(240, 196, 200),   // 新绿·桃粉
            Color.FromArgb(248, 232, 178),   // 新绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 新绿·香槟金
            Color.FromArgb(214, 208, 200),   // 新绿·米灰
            Color.FromArgb(226, 214, 190),   // 新绿·燕麦
            Color.FromArgb(232, 240, 244),   // 春绿·月白
            Color.FromArgb(222, 230, 214),   // 春绿·玉色
            Color.FromArgb(222, 214, 146),   // 春绿·松花
            Color.FromArgb(214, 190, 206),   // 春绿·藕荷
            Color.FromArgb(240, 196, 200),   // 春绿·桃粉
            Color.FromArgb(248, 232, 178),   // 春绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 春绿·香槟金
            Color.FromArgb(214, 208, 200),   // 春绿·米灰
            Color.FromArgb(226, 214, 190),   // 春绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苍翠·月白
            Color.FromArgb(222, 230, 214),   // 苍翠·玉色
            Color.FromArgb(222, 214, 146),   // 苍翠·松花
            Color.FromArgb(214, 190, 206),   // 苍翠·藕荷
            Color.FromArgb(240, 196, 200),   // 苍翠·桃粉
            Color.FromArgb(248, 232, 178),   // 苍翠·奶油黄
            Color.FromArgb(226, 200, 150),   // 苍翠·香槟金
            Color.FromArgb(214, 208, 200),   // 苍翠·米灰
            Color.FromArgb(226, 214, 190),   // 苍翠·燕麦
            Color.FromArgb(232, 240, 244),   // 翠青·月白
            Color.FromArgb(222, 230, 214),   // 翠青·玉色
            Color.FromArgb(222, 214, 146),   // 翠青·松花
            Color.FromArgb(214, 190, 206),   // 翠青·藕荷
            Color.FromArgb(240, 196, 200),   // 翠青·桃粉
            Color.FromArgb(248, 232, 178),   // 翠青·奶油黄
            Color.FromArgb(226, 200, 150),   // 翠青·香槟金
            Color.FromArgb(214, 208, 200),   // 翠青·米灰
            Color.FromArgb(226, 214, 190),   // 翠青·燕麦
            Color.FromArgb(232, 240, 244),   // 玉绿·月白
            Color.FromArgb(222, 230, 214),   // 玉绿·玉色
            Color.FromArgb(222, 214, 146),   // 玉绿·松花
            Color.FromArgb(214, 190, 206),   // 玉绿·藕荷
            Color.FromArgb(240, 196, 200),   // 玉绿·桃粉
            Color.FromArgb(248, 232, 178),   // 玉绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 玉绿·香槟金
            Color.FromArgb(214, 208, 200),   // 玉绿·米灰
            Color.FromArgb(226, 214, 190),   // 玉绿·燕麦
            Color.FromArgb(232, 240, 244),   // 墨翠·月白
            Color.FromArgb(222, 230, 214),   // 墨翠·玉色
            Color.FromArgb(222, 214, 146),   // 墨翠·松花
            Color.FromArgb(214, 190, 206),   // 墨翠·藕荷
            Color.FromArgb(240, 196, 200),   // 墨翠·桃粉
            Color.FromArgb(248, 232, 178),   // 墨翠·奶油黄
            Color.FromArgb(226, 200, 150),   // 墨翠·香槟金
            Color.FromArgb(214, 208, 200),   // 墨翠·米灰
            Color.FromArgb(226, 214, 190),   // 墨翠·燕麦
            Color.FromArgb(232, 240, 244),   // 石松·月白
            Color.FromArgb(222, 230, 214),   // 石松·玉色
            Color.FromArgb(222, 214, 146),   // 石松·松花
            Color.FromArgb(214, 190, 206),   // 石松·藕荷
            Color.FromArgb(240, 196, 200),   // 石松·桃粉
            Color.FromArgb(248, 232, 178),   // 石松·奶油黄
            Color.FromArgb(226, 200, 150),   // 石松·香槟金
            Color.FromArgb(214, 208, 200),   // 石松·米灰
            Color.FromArgb(226, 214, 190),   // 石松·燕麦
            Color.FromArgb(232, 240, 244),   // 竹绿·月白
            Color.FromArgb(222, 230, 214),   // 竹绿·玉色
            Color.FromArgb(222, 214, 146),   // 竹绿·松花
            Color.FromArgb(214, 190, 206),   // 竹绿·藕荷
            Color.FromArgb(240, 196, 200),   // 竹绿·桃粉
            Color.FromArgb(248, 232, 178),   // 竹绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 竹绿·香槟金
            Color.FromArgb(214, 208, 200),   // 竹绿·米灰
            Color.FromArgb(226, 214, 190),   // 竹绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苇绿·月白
            Color.FromArgb(222, 230, 214),   // 苇绿·玉色
            Color.FromArgb(222, 214, 146),   // 苇绿·松花
            Color.FromArgb(214, 190, 206),   // 苇绿·藕荷
            Color.FromArgb(240, 196, 200),   // 苇绿·桃粉
            Color.FromArgb(248, 232, 178),   // 苇绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 苇绿·香槟金
            Color.FromArgb(214, 208, 200),   // 苇绿·米灰
            Color.FromArgb(226, 214, 190),   // 苇绿·燕麦
            Color.FromArgb(232, 240, 244),   // 水绿·月白
            Color.FromArgb(222, 230, 214),   // 水绿·玉色
            Color.FromArgb(222, 214, 146),   // 水绿·松花
            Color.FromArgb(214, 190, 206),   // 水绿·藕荷
            Color.FromArgb(240, 196, 200),   // 水绿·桃粉
            Color.FromArgb(248, 232, 178),   // 水绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 水绿·香槟金
            Color.FromArgb(214, 208, 200),   // 水绿·米灰
            Color.FromArgb(226, 214, 190),   // 水绿·燕麦
            Color.FromArgb(232, 240, 244),   // 石绿·月白
            Color.FromArgb(222, 230, 214),   // 石绿·玉色
            Color.FromArgb(222, 214, 146),   // 石绿·松花
            Color.FromArgb(214, 190, 206),   // 石绿·藕荷
            Color.FromArgb(240, 196, 200),   // 石绿·桃粉
            Color.FromArgb(248, 232, 178),   // 石绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 石绿·香槟金
            Color.FromArgb(214, 208, 200),   // 石绿·米灰
            Color.FromArgb(226, 214, 190),   // 石绿·燕麦
            Color.FromArgb(232, 240, 244),   // 橄榄青·月白
            Color.FromArgb(222, 230, 214),   // 橄榄青·玉色
            Color.FromArgb(222, 214, 146),   // 橄榄青·松花
            Color.FromArgb(214, 190, 206),   // 橄榄青·藕荷
            Color.FromArgb(240, 196, 200),   // 橄榄青·桃粉
            Color.FromArgb(248, 232, 178),   // 橄榄青·奶油黄
            Color.FromArgb(226, 200, 150),   // 橄榄青·香槟金
            Color.FromArgb(214, 208, 200),   // 橄榄青·米灰
            Color.FromArgb(226, 214, 190),   // 橄榄青·燕麦
            Color.FromArgb(232, 240, 244),   // 苹果绿·月白
            Color.FromArgb(222, 230, 214),   // 苹果绿·玉色
            Color.FromArgb(222, 214, 146),   // 苹果绿·松花
            Color.FromArgb(214, 190, 206),   // 苹果绿·藕荷
            Color.FromArgb(240, 196, 200),   // 苹果绿·桃粉
            Color.FromArgb(248, 232, 178),   // 苹果绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 苹果绿·香槟金
            Color.FromArgb(214, 208, 200),   // 苹果绿·米灰
            Color.FromArgb(226, 214, 190),   // 苹果绿·燕麦
            Color.FromArgb(232, 240, 244),   // 抹茶·月白
            Color.FromArgb(222, 230, 214),   // 抹茶·玉色
            Color.FromArgb(222, 214, 146),   // 抹茶·松花
            Color.FromArgb(214, 190, 206),   // 抹茶·藕荷
            Color.FromArgb(240, 196, 200),   // 抹茶·桃粉
            Color.FromArgb(248, 232, 178),   // 抹茶·奶油黄
            Color.FromArgb(226, 200, 150),   // 抹茶·香槟金
            Color.FromArgb(214, 208, 200),   // 抹茶·米灰
            Color.FromArgb(226, 214, 190),   // 抹茶·燕麦
            Color.FromArgb(232, 240, 244),   // 芦绿·月白
            Color.FromArgb(222, 230, 214),   // 芦绿·玉色
            Color.FromArgb(222, 214, 146),   // 芦绿·松花
            Color.FromArgb(214, 190, 206),   // 芦绿·藕荷
            Color.FromArgb(240, 196, 200),   // 芦绿·桃粉
            Color.FromArgb(248, 232, 178),   // 芦绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 芦绿·香槟金
            Color.FromArgb(214, 208, 200),   // 芦绿·米灰
            Color.FromArgb(226, 214, 190),   // 芦绿·燕麦
            Color.FromArgb(232, 240, 244),   // 桉绿·月白
            Color.FromArgb(222, 230, 214),   // 桉绿·玉色
            Color.FromArgb(222, 214, 146),   // 桉绿·松花
            Color.FromArgb(214, 190, 206),   // 桉绿·藕荷
            Color.FromArgb(240, 196, 200),   // 桉绿·桃粉
            Color.FromArgb(248, 232, 178),   // 桉绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 桉绿·香槟金
            Color.FromArgb(214, 208, 200),   // 桉绿·米灰
            Color.FromArgb(226, 214, 190),   // 桉绿·燕麦
            Color.FromArgb(232, 240, 244),   // 松烟·月白
            Color.FromArgb(222, 230, 214),   // 松烟·玉色
            Color.FromArgb(222, 214, 146),   // 松烟·松花
            Color.FromArgb(214, 190, 206),   // 松烟·藕荷
            Color.FromArgb(240, 196, 200),   // 松烟·桃粉
            Color.FromArgb(248, 232, 178),   // 松烟·奶油黄
            Color.FromArgb(226, 200, 150),   // 松烟·香槟金
            Color.FromArgb(214, 208, 200),   // 松烟·米灰
            Color.FromArgb(226, 214, 190),   // 松烟·燕麦
            Color.FromArgb(232, 240, 244),   // 苇青·月白
            Color.FromArgb(222, 230, 214),   // 苇青·玉色
            Color.FromArgb(222, 214, 146),   // 苇青·松花
            Color.FromArgb(214, 190, 206),   // 苇青·藕荷
            Color.FromArgb(240, 196, 200),   // 苇青·桃粉
            Color.FromArgb(248, 232, 178),   // 苇青·奶油黄
            Color.FromArgb(226, 200, 150),   // 苇青·香槟金
            Color.FromArgb(214, 208, 200),   // 苇青·米灰
            Color.FromArgb(226, 214, 190),   // 苇青·燕麦
            Color.FromArgb(232, 240, 244),   // 蕨绿·月白
            Color.FromArgb(222, 230, 214),   // 蕨绿·玉色
            Color.FromArgb(222, 214, 146),   // 蕨绿·松花
            Color.FromArgb(214, 190, 206),   // 蕨绿·藕荷
            Color.FromArgb(240, 196, 200),   // 蕨绿·桃粉
            Color.FromArgb(248, 232, 178),   // 蕨绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 蕨绿·香槟金
            Color.FromArgb(214, 208, 200),   // 蕨绿·米灰
            Color.FromArgb(226, 214, 190),   // 蕨绿·燕麦
            Color.FromArgb(232, 240, 244),   // 苔灰·月白
            Color.FromArgb(222, 230, 214),   // 苔灰·玉色
            Color.FromArgb(222, 214, 146),   // 苔灰·松花
            Color.FromArgb(214, 190, 206),   // 苔灰·藕荷
            Color.FromArgb(240, 196, 200),   // 苔灰·桃粉
            Color.FromArgb(248, 232, 178),   // 苔灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 苔灰·香槟金
            Color.FromArgb(214, 208, 200),   // 苔灰·米灰
            Color.FromArgb(226, 214, 190),   // 苔灰·燕麦
            Color.FromArgb(232, 240, 244),   // 松青·月白
            Color.FromArgb(222, 230, 214),   // 松青·玉色
            Color.FromArgb(222, 214, 146),   // 松青·松花
            Color.FromArgb(214, 190, 206),   // 松青·藕荷
            Color.FromArgb(240, 196, 200),   // 松青·桃粉
            Color.FromArgb(248, 232, 178),   // 松青·奶油黄
            Color.FromArgb(226, 200, 150),   // 松青·香槟金
            Color.FromArgb(214, 208, 200),   // 松青·米灰
            Color.FromArgb(226, 214, 190),   // 松青·燕麦
            Color.FromArgb(232, 240, 244),   // 杉青·月白
            Color.FromArgb(222, 230, 214),   // 杉青·玉色
            Color.FromArgb(222, 214, 146),   // 杉青·松花
            Color.FromArgb(214, 190, 206),   // 杉青·藕荷
            Color.FromArgb(240, 196, 200),   // 杉青·桃粉
            Color.FromArgb(248, 232, 178),   // 杉青·奶油黄
            Color.FromArgb(226, 200, 150),   // 杉青·香槟金
            Color.FromArgb(214, 208, 200),   // 杉青·米灰
            Color.FromArgb(226, 214, 190),   // 杉青·燕麦
            Color.FromArgb(232, 240, 244),   // 柳青·月白
            Color.FromArgb(222, 230, 214),   // 柳青·玉色
            Color.FromArgb(222, 214, 146),   // 柳青·松花
            Color.FromArgb(214, 190, 206),   // 柳青·藕荷
            Color.FromArgb(240, 196, 200),   // 柳青·桃粉
            Color.FromArgb(248, 232, 178),   // 柳青·奶油黄
            Color.FromArgb(226, 200, 150),   // 柳青·香槟金
            Color.FromArgb(214, 208, 200),   // 柳青·米灰
            Color.FromArgb(226, 214, 190),   // 柳青·燕麦
            Color.FromArgb(232, 240, 244),   // 豆青·月白
            Color.FromArgb(222, 230, 214),   // 豆青·玉色
            Color.FromArgb(222, 214, 146),   // 豆青·松花
            Color.FromArgb(214, 190, 206),   // 豆青·藕荷
            Color.FromArgb(240, 196, 200),   // 豆青·桃粉
            Color.FromArgb(248, 232, 178),   // 豆青·奶油黄
            Color.FromArgb(226, 200, 150),   // 豆青·香槟金
            Color.FromArgb(214, 208, 200),   // 豆青·米灰
            Color.FromArgb(226, 214, 190),   // 豆青·燕麦
            Color.FromArgb(232, 240, 244),   // 茶青·月白
            Color.FromArgb(222, 230, 214),   // 茶青·玉色
            Color.FromArgb(222, 214, 146),   // 茶青·松花
            Color.FromArgb(214, 190, 206),   // 茶青·藕荷
            Color.FromArgb(240, 196, 200),   // 茶青·桃粉
            Color.FromArgb(248, 232, 178),   // 茶青·奶油黄
            Color.FromArgb(226, 200, 150),   // 茶青·香槟金
            Color.FromArgb(214, 208, 200),   // 茶青·米灰
            Color.FromArgb(226, 214, 190),   // 茶青·燕麦
            Color.FromArgb(232, 240, 244),   // 葱青·月白
            Color.FromArgb(222, 230, 214),   // 葱青·玉色
            Color.FromArgb(222, 214, 146),   // 葱青·松花
            Color.FromArgb(214, 190, 206),   // 葱青·藕荷
            Color.FromArgb(240, 196, 200),   // 葱青·桃粉
            Color.FromArgb(248, 232, 178),   // 葱青·奶油黄
            Color.FromArgb(226, 200, 150),   // 葱青·香槟金
            Color.FromArgb(214, 208, 200),   // 葱青·米灰
            Color.FromArgb(226, 214, 190),   // 葱青·燕麦
            Color.FromArgb(232, 240, 244),   // 竹翠·月白
            Color.FromArgb(222, 230, 214),   // 竹翠·玉色
            Color.FromArgb(222, 214, 146),   // 竹翠·松花
            Color.FromArgb(214, 190, 206),   // 竹翠·藕荷
            Color.FromArgb(240, 196, 200),   // 竹翠·桃粉
            Color.FromArgb(248, 232, 178),   // 竹翠·奶油黄
            Color.FromArgb(226, 200, 150),   // 竹翠·香槟金
            Color.FromArgb(214, 208, 200),   // 竹翠·米灰
            Color.FromArgb(226, 214, 190),   // 竹翠·燕麦
            Color.FromArgb(232, 240, 244),   // 翠绿·月白
            Color.FromArgb(222, 230, 214),   // 翠绿·玉色
            Color.FromArgb(222, 214, 146),   // 翠绿·松花
            Color.FromArgb(214, 190, 206),   // 翠绿·藕荷
            Color.FromArgb(240, 196, 200),   // 翠绿·桃粉
            Color.FromArgb(248, 232, 178),   // 翠绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 翠绿·香槟金
            Color.FromArgb(214, 208, 200),   // 翠绿·米灰
            Color.FromArgb(226, 214, 190),   // 翠绿·燕麦
            Color.FromArgb(232, 240, 244),   // 浅翠·月白
            Color.FromArgb(222, 230, 214),   // 浅翠·玉色
            Color.FromArgb(222, 214, 146),   // 浅翠·松花
            Color.FromArgb(214, 190, 206),   // 浅翠·藕荷
            Color.FromArgb(240, 196, 200),   // 浅翠·桃粉
            Color.FromArgb(248, 232, 178),   // 浅翠·奶油黄
            Color.FromArgb(226, 200, 150),   // 浅翠·香槟金
            Color.FromArgb(214, 208, 200),   // 浅翠·米灰
            Color.FromArgb(226, 214, 190),   // 浅翠·燕麦
            Color.FromArgb(232, 240, 244),   // 春碧·月白
            Color.FromArgb(222, 230, 214),   // 春碧·玉色
            Color.FromArgb(222, 214, 146),   // 春碧·松花
            Color.FromArgb(214, 190, 206),   // 春碧·藕荷
            Color.FromArgb(240, 196, 200),   // 春碧·桃粉
            Color.FromArgb(248, 232, 178),   // 春碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 春碧·香槟金
            Color.FromArgb(214, 208, 200),   // 春碧·米灰
            Color.FromArgb(226, 214, 190),   // 春碧·燕麦
            Color.FromArgb(232, 240, 244),   // 新碧·月白
            Color.FromArgb(222, 230, 214),   // 新碧·玉色
            Color.FromArgb(222, 214, 146),   // 新碧·松花
            Color.FromArgb(214, 190, 206),   // 新碧·藕荷
            Color.FromArgb(240, 196, 200),   // 新碧·桃粉
            Color.FromArgb(248, 232, 178),   // 新碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 新碧·香槟金
            Color.FromArgb(214, 208, 200),   // 新碧·米灰
            Color.FromArgb(226, 214, 190),   // 新碧·燕麦
            Color.FromArgb(232, 240, 244),   // 芦青·月白
            Color.FromArgb(222, 230, 214),   // 芦青·玉色
            Color.FromArgb(222, 214, 146),   // 芦青·松花
            Color.FromArgb(214, 190, 206),   // 芦青·藕荷
            Color.FromArgb(240, 196, 200),   // 芦青·桃粉
            Color.FromArgb(248, 232, 178),   // 芦青·奶油黄
            Color.FromArgb(226, 200, 150),   // 芦青·香槟金
            Color.FromArgb(214, 208, 200),   // 芦青·米灰
            Color.FromArgb(226, 214, 190),   // 芦青·燕麦
            Color.FromArgb(232, 240, 244),   // 苇翠·月白
            Color.FromArgb(222, 230, 214),   // 苇翠·玉色
            Color.FromArgb(222, 214, 146),   // 苇翠·松花
            Color.FromArgb(214, 190, 206),   // 苇翠·藕荷
            Color.FromArgb(240, 196, 200),   // 苇翠·桃粉
            Color.FromArgb(248, 232, 178),   // 苇翠·奶油黄
            Color.FromArgb(226, 200, 150),   // 苇翠·香槟金
            Color.FromArgb(214, 208, 200),   // 苇翠·米灰
            Color.FromArgb(226, 214, 190),   // 苇翠·燕麦
            Color.FromArgb(232, 240, 244),   // 蕨青·月白
            Color.FromArgb(222, 230, 214),   // 蕨青·玉色
            Color.FromArgb(222, 214, 146),   // 蕨青·松花
            Color.FromArgb(214, 190, 206),   // 蕨青·藕荷
            Color.FromArgb(240, 196, 200),   // 蕨青·桃粉
            Color.FromArgb(248, 232, 178),   // 蕨青·奶油黄
            Color.FromArgb(226, 200, 150),   // 蕨青·香槟金
            Color.FromArgb(214, 208, 200),   // 蕨青·米灰
            Color.FromArgb(226, 214, 190),   // 蕨青·燕麦
            Color.FromArgb(232, 240, 244),   // 桉青·月白
            Color.FromArgb(222, 230, 214),   // 桉青·玉色
            Color.FromArgb(222, 214, 146),   // 桉青·松花
            Color.FromArgb(214, 190, 206),   // 桉青·藕荷
            Color.FromArgb(240, 196, 200),   // 桉青·桃粉
            Color.FromArgb(248, 232, 178),   // 桉青·奶油黄
            Color.FromArgb(226, 200, 150),   // 桉青·香槟金
            Color.FromArgb(214, 208, 200),   // 桉青·米灰
            Color.FromArgb(226, 214, 190),   // 桉青·燕麦
            Color.FromArgb(232, 240, 244),   // 苹果青·月白
            Color.FromArgb(222, 230, 214),   // 苹果青·玉色
            Color.FromArgb(222, 214, 146),   // 苹果青·松花
            Color.FromArgb(214, 190, 206),   // 苹果青·藕荷
            Color.FromArgb(240, 196, 200),   // 苹果青·桃粉
            Color.FromArgb(248, 232, 178),   // 苹果青·奶油黄
            Color.FromArgb(226, 200, 150),   // 苹果青·香槟金
            Color.FromArgb(214, 208, 200),   // 苹果青·米灰
            Color.FromArgb(226, 214, 190),   // 苹果青·燕麦
            Color.FromArgb(232, 240, 244),   // 抹茶绿·月白
            Color.FromArgb(222, 230, 214),   // 抹茶绿·玉色
            Color.FromArgb(222, 214, 146),   // 抹茶绿·松花
            Color.FromArgb(214, 190, 206),   // 抹茶绿·藕荷
            Color.FromArgb(240, 196, 200),   // 抹茶绿·桃粉
            Color.FromArgb(248, 232, 178),   // 抹茶绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 抹茶绿·香槟金
            Color.FromArgb(214, 208, 200),   // 抹茶绿·米灰
            Color.FromArgb(226, 214, 190),   // 抹茶绿·燕麦
            Color.FromArgb(232, 240, 244),   // 草青·月白
            Color.FromArgb(222, 230, 214),   // 草青·玉色
            Color.FromArgb(222, 214, 146),   // 草青·松花
            Color.FromArgb(214, 190, 206),   // 草青·藕荷
            Color.FromArgb(240, 196, 200),   // 草青·桃粉
            Color.FromArgb(248, 232, 178),   // 草青·奶油黄
            Color.FromArgb(226, 200, 150),   // 草青·香槟金
            Color.FromArgb(214, 208, 200),   // 草青·米灰
            Color.FromArgb(226, 214, 190),   // 草青·燕麦
            Color.FromArgb(232, 240, 244),   // 嫩青·月白
            Color.FromArgb(222, 230, 214),   // 嫩青·玉色
            Color.FromArgb(222, 214, 146),   // 嫩青·松花
            Color.FromArgb(214, 190, 206),   // 嫩青·藕荷
            Color.FromArgb(240, 196, 200),   // 嫩青·桃粉
            Color.FromArgb(248, 232, 178),   // 嫩青·奶油黄
            Color.FromArgb(226, 200, 150),   // 嫩青·香槟金
            Color.FromArgb(214, 208, 200),   // 嫩青·米灰
            Color.FromArgb(226, 214, 190),   // 嫩青·燕麦
            Color.FromArgb(232, 240, 244),   // 苔碧·月白
            Color.FromArgb(222, 230, 214),   // 苔碧·玉色
            Color.FromArgb(222, 214, 146),   // 苔碧·松花
            Color.FromArgb(214, 190, 206),   // 苔碧·藕荷
            Color.FromArgb(240, 196, 200),   // 苔碧·桃粉
            Color.FromArgb(248, 232, 178),   // 苔碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 苔碧·香槟金
            Color.FromArgb(214, 208, 200),   // 苔碧·米灰
            Color.FromArgb(226, 214, 190),   // 苔碧·燕麦
            Color.FromArgb(232, 240, 244),   // 苍碧·月白
            Color.FromArgb(222, 230, 214),   // 苍碧·玉色
            Color.FromArgb(222, 214, 146),   // 苍碧·松花
            Color.FromArgb(214, 190, 206),   // 苍碧·藕荷
            Color.FromArgb(240, 196, 200),   // 苍碧·桃粉
            Color.FromArgb(248, 232, 178),   // 苍碧·奶油黄
            Color.FromArgb(226, 200, 150),   // 苍碧·香槟金
            Color.FromArgb(214, 208, 200),   // 苍碧·米灰
            Color.FromArgb(226, 214, 190),   // 苍碧·燕麦
            Color.FromArgb(232, 240, 244),   // 酒红·月白
            Color.FromArgb(222, 230, 214),   // 酒红·玉色
            Color.FromArgb(222, 214, 146),   // 酒红·松花
            Color.FromArgb(214, 190, 206),   // 酒红·藕荷
            Color.FromArgb(240, 196, 200),   // 酒红·桃粉
            Color.FromArgb(248, 232, 178),   // 酒红·奶油黄
            Color.FromArgb(226, 200, 150),   // 酒红·香槟金
            Color.FromArgb(214, 208, 200),   // 酒红·米灰
            Color.FromArgb(226, 214, 190),   // 酒红·燕麦
            Color.FromArgb(232, 240, 244),   // 胭脂红·月白
            Color.FromArgb(222, 230, 214),   // 胭脂红·玉色
            Color.FromArgb(222, 214, 146),   // 胭脂红·松花
            Color.FromArgb(214, 190, 206),   // 胭脂红·藕荷
            Color.FromArgb(240, 196, 200),   // 胭脂红·桃粉
            Color.FromArgb(248, 232, 178),   // 胭脂红·奶油黄
            Color.FromArgb(226, 200, 150),   // 胭脂红·香槟金
            Color.FromArgb(214, 208, 200),   // 胭脂红·米灰
            Color.FromArgb(226, 214, 190),   // 胭脂红·燕麦
            Color.FromArgb(232, 240, 244),   // 朱砂·月白
            Color.FromArgb(222, 230, 214),   // 朱砂·玉色
            Color.FromArgb(222, 214, 146),   // 朱砂·松花
            Color.FromArgb(214, 190, 206),   // 朱砂·藕荷
            Color.FromArgb(240, 196, 200),   // 朱砂·桃粉
            Color.FromArgb(248, 232, 178),   // 朱砂·奶油黄
            Color.FromArgb(226, 200, 150),   // 朱砂·香槟金
            Color.FromArgb(214, 208, 200),   // 朱砂·米灰
            Color.FromArgb(226, 214, 190),   // 朱砂·燕麦
            Color.FromArgb(232, 240, 244),   // 海棠红·月白
            Color.FromArgb(222, 230, 214),   // 海棠红·玉色
            Color.FromArgb(222, 214, 146),   // 海棠红·松花
            Color.FromArgb(214, 190, 206),   // 海棠红·藕荷
            Color.FromArgb(240, 196, 200),   // 海棠红·桃粉
            Color.FromArgb(248, 232, 178),   // 海棠红·奶油黄
            Color.FromArgb(226, 200, 150),   // 海棠红·香槟金
            Color.FromArgb(214, 208, 200),   // 海棠红·米灰
            Color.FromArgb(226, 214, 190),   // 海棠红·燕麦
            Color.FromArgb(232, 240, 244),   // 珊瑚粉·月白
            Color.FromArgb(222, 230, 214),   // 珊瑚粉·玉色
            Color.FromArgb(222, 214, 146),   // 珊瑚粉·松花
            Color.FromArgb(214, 190, 206),   // 珊瑚粉·藕荷
            Color.FromArgb(240, 196, 200),   // 珊瑚粉·桃粉
            Color.FromArgb(248, 232, 178),   // 珊瑚粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 珊瑚粉·香槟金
            Color.FromArgb(214, 208, 200),   // 珊瑚粉·米灰
            Color.FromArgb(226, 214, 190),   // 珊瑚粉·燕麦
            Color.FromArgb(232, 240, 244),   // 枫叶红·月白
            Color.FromArgb(222, 230, 214),   // 枫叶红·玉色
            Color.FromArgb(222, 214, 146),   // 枫叶红·松花
            Color.FromArgb(214, 190, 206),   // 枫叶红·藕荷
            Color.FromArgb(240, 196, 200),   // 枫叶红·桃粉
            Color.FromArgb(248, 232, 178),   // 枫叶红·奶油黄
            Color.FromArgb(226, 200, 150),   // 枫叶红·香槟金
            Color.FromArgb(214, 208, 200),   // 枫叶红·米灰
            Color.FromArgb(226, 214, 190),   // 枫叶红·燕麦
            Color.FromArgb(232, 240, 244),   // 砖红·月白
            Color.FromArgb(222, 230, 214),   // 砖红·玉色
            Color.FromArgb(222, 214, 146),   // 砖红·松花
            Color.FromArgb(214, 190, 206),   // 砖红·藕荷
            Color.FromArgb(240, 196, 200),   // 砖红·桃粉
            Color.FromArgb(248, 232, 178),   // 砖红·奶油黄
            Color.FromArgb(226, 200, 150),   // 砖红·香槟金
            Color.FromArgb(214, 208, 200),   // 砖红·米灰
            Color.FromArgb(226, 214, 190),   // 砖红·燕麦
            Color.FromArgb(232, 240, 244),   // 珊瑚红·月白
            Color.FromArgb(222, 230, 214),   // 珊瑚红·玉色
            Color.FromArgb(222, 214, 146),   // 珊瑚红·松花
            Color.FromArgb(214, 190, 206),   // 珊瑚红·藕荷
            Color.FromArgb(240, 196, 200),   // 珊瑚红·桃粉
            Color.FromArgb(248, 232, 178),   // 珊瑚红·奶油黄
            Color.FromArgb(226, 200, 150),   // 珊瑚红·香槟金
            Color.FromArgb(214, 208, 200),   // 珊瑚红·米灰
            Color.FromArgb(226, 214, 190),   // 珊瑚红·燕麦
            Color.FromArgb(232, 240, 244),   // 玫红·月白
            Color.FromArgb(222, 230, 214),   // 玫红·玉色
            Color.FromArgb(222, 214, 146),   // 玫红·松花
            Color.FromArgb(214, 190, 206),   // 玫红·藕荷
            Color.FromArgb(240, 196, 200),   // 玫红·桃粉
            Color.FromArgb(248, 232, 178),   // 玫红·奶油黄
            Color.FromArgb(226, 200, 150),   // 玫红·香槟金
            Color.FromArgb(214, 208, 200),   // 玫红·米灰
            Color.FromArgb(226, 214, 190),   // 玫红·燕麦
            Color.FromArgb(232, 240, 244),   // 玫瑰粉·月白
            Color.FromArgb(222, 230, 214),   // 玫瑰粉·玉色
            Color.FromArgb(222, 214, 146),   // 玫瑰粉·松花
            Color.FromArgb(214, 190, 206),   // 玫瑰粉·藕荷
            Color.FromArgb(240, 196, 200),   // 玫瑰粉·桃粉
            Color.FromArgb(248, 232, 178),   // 玫瑰粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 玫瑰粉·香槟金
            Color.FromArgb(214, 208, 200),   // 玫瑰粉·米灰
            Color.FromArgb(226, 214, 190),   // 玫瑰粉·燕麦
            Color.FromArgb(232, 240, 244),   // 猩红·月白
            Color.FromArgb(222, 230, 214),   // 猩红·玉色
            Color.FromArgb(222, 214, 146),   // 猩红·松花
            Color.FromArgb(214, 190, 206),   // 猩红·藕荷
            Color.FromArgb(240, 196, 200),   // 猩红·桃粉
            Color.FromArgb(248, 232, 178),   // 猩红·奶油黄
            Color.FromArgb(226, 200, 150),   // 猩红·香槟金
            Color.FromArgb(214, 208, 200),   // 猩红·米灰
            Color.FromArgb(226, 214, 190),   // 猩红·燕麦
            Color.FromArgb(232, 240, 244),   // 石榴红·月白
            Color.FromArgb(222, 230, 214),   // 石榴红·玉色
            Color.FromArgb(222, 214, 146),   // 石榴红·松花
            Color.FromArgb(214, 190, 206),   // 石榴红·藕荷
            Color.FromArgb(240, 196, 200),   // 石榴红·桃粉
            Color.FromArgb(248, 232, 178),   // 石榴红·奶油黄
            Color.FromArgb(226, 200, 150),   // 石榴红·香槟金
            Color.FromArgb(214, 208, 200),   // 石榴红·米灰
            Color.FromArgb(226, 214, 190),   // 石榴红·燕麦
            Color.FromArgb(232, 240, 244),   // 豆沙·月白
            Color.FromArgb(222, 230, 214),   // 豆沙·玉色
            Color.FromArgb(222, 214, 146),   // 豆沙·松花
            Color.FromArgb(214, 190, 206),   // 豆沙·藕荷
            Color.FromArgb(240, 196, 200),   // 豆沙·桃粉
            Color.FromArgb(248, 232, 178),   // 豆沙·奶油黄
            Color.FromArgb(226, 200, 150),   // 豆沙·香槟金
            Color.FromArgb(214, 208, 200),   // 豆沙·米灰
            Color.FromArgb(226, 214, 190),   // 豆沙·燕麦
            Color.FromArgb(232, 240, 244),   // 赤陶·月白
            Color.FromArgb(222, 230, 214),   // 赤陶·玉色
            Color.FromArgb(222, 214, 146),   // 赤陶·松花
            Color.FromArgb(214, 190, 206),   // 赤陶·藕荷
            Color.FromArgb(240, 196, 200),   // 赤陶·桃粉
            Color.FromArgb(248, 232, 178),   // 赤陶·奶油黄
            Color.FromArgb(226, 200, 150),   // 赤陶·香槟金
            Color.FromArgb(214, 208, 200),   // 赤陶·米灰
            Color.FromArgb(226, 214, 190),   // 赤陶·燕麦
            Color.FromArgb(232, 240, 244),   // 藕粉·月白
            Color.FromArgb(222, 230, 214),   // 藕粉·玉色
            Color.FromArgb(222, 214, 146),   // 藕粉·松花
            Color.FromArgb(214, 190, 206),   // 藕粉·藕荷
            Color.FromArgb(240, 196, 200),   // 藕粉·桃粉
            Color.FromArgb(248, 232, 178),   // 藕粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 藕粉·香槟金
            Color.FromArgb(214, 208, 200),   // 藕粉·米灰
            Color.FromArgb(226, 214, 190),   // 藕粉·燕麦
            Color.FromArgb(232, 240, 244),   // 樱粉·月白
            Color.FromArgb(222, 230, 214),   // 樱粉·玉色
            Color.FromArgb(222, 214, 146),   // 樱粉·松花
            Color.FromArgb(214, 190, 206),   // 樱粉·藕荷
            Color.FromArgb(240, 196, 200),   // 樱粉·桃粉
            Color.FromArgb(248, 232, 178),   // 樱粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 樱粉·香槟金
            Color.FromArgb(214, 208, 200),   // 樱粉·米灰
            Color.FromArgb(226, 214, 190),   // 樱粉·燕麦
            Color.FromArgb(232, 240, 244),   // 绯红·月白
            Color.FromArgb(222, 230, 214),   // 绯红·玉色
            Color.FromArgb(222, 214, 146),   // 绯红·松花
            Color.FromArgb(214, 190, 206),   // 绯红·藕荷
            Color.FromArgb(240, 196, 200),   // 绯红·桃粉
            Color.FromArgb(248, 232, 178),   // 绯红·奶油黄
            Color.FromArgb(226, 200, 150),   // 绯红·香槟金
            Color.FromArgb(214, 208, 200),   // 绯红·米灰
            Color.FromArgb(226, 214, 190),   // 绯红·燕麦
            Color.FromArgb(232, 240, 244),   // 桃红·月白
            Color.FromArgb(222, 230, 214),   // 桃红·玉色
            Color.FromArgb(222, 214, 146),   // 桃红·松花
            Color.FromArgb(214, 190, 206),   // 桃红·藕荷
            Color.FromArgb(240, 196, 200),   // 桃红·桃粉
            Color.FromArgb(248, 232, 178),   // 桃红·奶油黄
            Color.FromArgb(226, 200, 150),   // 桃红·香槟金
            Color.FromArgb(214, 208, 200),   // 桃红·米灰
            Color.FromArgb(226, 214, 190),   // 桃红·燕麦
            Color.FromArgb(232, 240, 244),   // 枣红·月白
            Color.FromArgb(222, 230, 214),   // 枣红·玉色
            Color.FromArgb(222, 214, 146),   // 枣红·松花
            Color.FromArgb(214, 190, 206),   // 枣红·藕荷
            Color.FromArgb(240, 196, 200),   // 枣红·桃粉
            Color.FromArgb(248, 232, 178),   // 枣红·奶油黄
            Color.FromArgb(226, 200, 150),   // 枣红·香槟金
            Color.FromArgb(214, 208, 200),   // 枣红·米灰
            Color.FromArgb(226, 214, 190),   // 枣红·燕麦
            Color.FromArgb(232, 240, 244),   // 铁锈红·月白
            Color.FromArgb(222, 230, 214),   // 铁锈红·玉色
            Color.FromArgb(222, 214, 146),   // 铁锈红·松花
            Color.FromArgb(214, 190, 206),   // 铁锈红·藕荷
            Color.FromArgb(240, 196, 200),   // 铁锈红·桃粉
            Color.FromArgb(248, 232, 178),   // 铁锈红·奶油黄
            Color.FromArgb(226, 200, 150),   // 铁锈红·香槟金
            Color.FromArgb(214, 208, 200),   // 铁锈红·米灰
            Color.FromArgb(226, 214, 190),   // 铁锈红·燕麦
            Color.FromArgb(232, 240, 244),   // 珊瑚·月白
            Color.FromArgb(222, 230, 214),   // 珊瑚·玉色
            Color.FromArgb(222, 214, 146),   // 珊瑚·松花
            Color.FromArgb(214, 190, 206),   // 珊瑚·藕荷
            Color.FromArgb(240, 196, 200),   // 珊瑚·桃粉
            Color.FromArgb(248, 232, 178),   // 珊瑚·奶油黄
            Color.FromArgb(226, 200, 150),   // 珊瑚·香槟金
            Color.FromArgb(214, 208, 200),   // 珊瑚·米灰
            Color.FromArgb(226, 214, 190),   // 珊瑚·燕麦
            Color.FromArgb(232, 240, 244),   // 玫瑰红·月白
            Color.FromArgb(222, 230, 214),   // 玫瑰红·玉色
            Color.FromArgb(222, 214, 146),   // 玫瑰红·松花
            Color.FromArgb(214, 190, 206),   // 玫瑰红·藕荷
            Color.FromArgb(240, 196, 200),   // 玫瑰红·桃粉
            Color.FromArgb(248, 232, 178),   // 玫瑰红·奶油黄
            Color.FromArgb(226, 200, 150),   // 玫瑰红·香槟金
            Color.FromArgb(214, 208, 200),   // 玫瑰红·米灰
            Color.FromArgb(226, 214, 190),   // 玫瑰红·燕麦
            Color.FromArgb(232, 240, 244),   // 苋红·月白
            Color.FromArgb(222, 230, 214),   // 苋红·玉色
            Color.FromArgb(222, 214, 146),   // 苋红·松花
            Color.FromArgb(214, 190, 206),   // 苋红·藕荷
            Color.FromArgb(240, 196, 200),   // 苋红·桃粉
            Color.FromArgb(248, 232, 178),   // 苋红·奶油黄
            Color.FromArgb(226, 200, 150),   // 苋红·香槟金
            Color.FromArgb(214, 208, 200),   // 苋红·米灰
            Color.FromArgb(226, 214, 190),   // 苋红·燕麦
            Color.FromArgb(232, 240, 244),   // 祭红·月白
            Color.FromArgb(222, 230, 214),   // 祭红·玉色
            Color.FromArgb(222, 214, 146),   // 祭红·松花
            Color.FromArgb(214, 190, 206),   // 祭红·藕荷
            Color.FromArgb(240, 196, 200),   // 祭红·桃粉
            Color.FromArgb(248, 232, 178),   // 祭红·奶油黄
            Color.FromArgb(226, 200, 150),   // 祭红·香槟金
            Color.FromArgb(214, 208, 200),   // 祭红·米灰
            Color.FromArgb(226, 214, 190),   // 祭红·燕麦
            Color.FromArgb(232, 240, 244),   // 妃色·月白
            Color.FromArgb(222, 230, 214),   // 妃色·玉色
            Color.FromArgb(222, 214, 146),   // 妃色·松花
            Color.FromArgb(214, 190, 206),   // 妃色·藕荷
            Color.FromArgb(240, 196, 200),   // 妃色·桃粉
            Color.FromArgb(248, 232, 178),   // 妃色·奶油黄
            Color.FromArgb(226, 200, 150),   // 妃色·香槟金
            Color.FromArgb(214, 208, 200),   // 妃色·米灰
            Color.FromArgb(226, 214, 190),   // 妃色·燕麦
            Color.FromArgb(232, 240, 244),   // 檀红·月白
            Color.FromArgb(222, 230, 214),   // 檀红·玉色
            Color.FromArgb(222, 214, 146),   // 檀红·松花
            Color.FromArgb(214, 190, 206),   // 檀红·藕荷
            Color.FromArgb(240, 196, 200),   // 檀红·桃粉
            Color.FromArgb(248, 232, 178),   // 檀红·奶油黄
            Color.FromArgb(226, 200, 150),   // 檀红·香槟金
            Color.FromArgb(214, 208, 200),   // 檀红·米灰
            Color.FromArgb(226, 214, 190),   // 檀红·燕麦
            Color.FromArgb(232, 240, 244),   // 茜红·月白
            Color.FromArgb(222, 230, 214),   // 茜红·玉色
            Color.FromArgb(222, 214, 146),   // 茜红·松花
            Color.FromArgb(214, 190, 206),   // 茜红·藕荷
            Color.FromArgb(240, 196, 200),   // 茜红·桃粉
            Color.FromArgb(248, 232, 178),   // 茜红·奶油黄
            Color.FromArgb(226, 200, 150),   // 茜红·香槟金
            Color.FromArgb(214, 208, 200),   // 茜红·米灰
            Color.FromArgb(226, 214, 190),   // 茜红·燕麦
            Color.FromArgb(232, 240, 244),   // 绛红·月白
            Color.FromArgb(222, 230, 214),   // 绛红·玉色
            Color.FromArgb(222, 214, 146),   // 绛红·松花
            Color.FromArgb(214, 190, 206),   // 绛红·藕荷
            Color.FromArgb(240, 196, 200),   // 绛红·桃粉
            Color.FromArgb(248, 232, 178),   // 绛红·奶油黄
            Color.FromArgb(226, 200, 150),   // 绛红·香槟金
            Color.FromArgb(214, 208, 200),   // 绛红·米灰
            Color.FromArgb(226, 214, 190),   // 绛红·燕麦
            Color.FromArgb(232, 240, 244),   // 蔷薇·月白
            Color.FromArgb(222, 230, 214),   // 蔷薇·玉色
            Color.FromArgb(222, 214, 146),   // 蔷薇·松花
            Color.FromArgb(214, 190, 206),   // 蔷薇·藕荷
            Color.FromArgb(240, 196, 200),   // 蔷薇·桃粉
            Color.FromArgb(248, 232, 178),   // 蔷薇·奶油黄
            Color.FromArgb(226, 200, 150),   // 蔷薇·香槟金
            Color.FromArgb(214, 208, 200),   // 蔷薇·米灰
            Color.FromArgb(226, 214, 190),   // 蔷薇·燕麦
            Color.FromArgb(232, 240, 244),   // 丹红·月白
            Color.FromArgb(222, 230, 214),   // 丹红·玉色
            Color.FromArgb(222, 214, 146),   // 丹红·松花
            Color.FromArgb(214, 190, 206),   // 丹红·藕荷
            Color.FromArgb(240, 196, 200),   // 丹红·桃粉
            Color.FromArgb(248, 232, 178),   // 丹红·奶油黄
            Color.FromArgb(226, 200, 150),   // 丹红·香槟金
            Color.FromArgb(214, 208, 200),   // 丹红·米灰
            Color.FromArgb(226, 214, 190),   // 丹红·燕麦
            Color.FromArgb(232, 240, 244),   // 赤丹·月白
            Color.FromArgb(222, 230, 214),   // 赤丹·玉色
            Color.FromArgb(222, 214, 146),   // 赤丹·松花
            Color.FromArgb(214, 190, 206),   // 赤丹·藕荷
            Color.FromArgb(240, 196, 200),   // 赤丹·桃粉
            Color.FromArgb(248, 232, 178),   // 赤丹·奶油黄
            Color.FromArgb(226, 200, 150),   // 赤丹·香槟金
            Color.FromArgb(214, 208, 200),   // 赤丹·米灰
            Color.FromArgb(226, 214, 190),   // 赤丹·燕麦
            Color.FromArgb(232, 240, 244),   // 火红·月白
            Color.FromArgb(222, 230, 214),   // 火红·玉色
            Color.FromArgb(222, 214, 146),   // 火红·松花
            Color.FromArgb(214, 190, 206),   // 火红·藕荷
            Color.FromArgb(240, 196, 200),   // 火红·桃粉
            Color.FromArgb(248, 232, 178),   // 火红·奶油黄
            Color.FromArgb(226, 200, 150),   // 火红·香槟金
            Color.FromArgb(214, 208, 200),   // 火红·米灰
            Color.FromArgb(226, 214, 190),   // 火红·燕麦
            Color.FromArgb(232, 240, 244),   // 胭脂粉·月白
            Color.FromArgb(222, 230, 214),   // 胭脂粉·玉色
            Color.FromArgb(222, 214, 146),   // 胭脂粉·松花
            Color.FromArgb(214, 190, 206),   // 胭脂粉·藕荷
            Color.FromArgb(240, 196, 200),   // 胭脂粉·桃粉
            Color.FromArgb(248, 232, 178),   // 胭脂粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 胭脂粉·香槟金
            Color.FromArgb(214, 208, 200),   // 胭脂粉·米灰
            Color.FromArgb(226, 214, 190),   // 胭脂粉·燕麦
            Color.FromArgb(232, 240, 244),   // 樱花·月白
            Color.FromArgb(222, 230, 214),   // 樱花·玉色
            Color.FromArgb(222, 214, 146),   // 樱花·松花
            Color.FromArgb(214, 190, 206),   // 樱花·藕荷
            Color.FromArgb(240, 196, 200),   // 樱花·桃粉
            Color.FromArgb(248, 232, 178),   // 樱花·奶油黄
            Color.FromArgb(226, 200, 150),   // 樱花·香槟金
            Color.FromArgb(214, 208, 200),   // 樱花·米灰
            Color.FromArgb(226, 214, 190),   // 樱花·燕麦
            Color.FromArgb(232, 240, 244),   // 红梅·月白
            Color.FromArgb(222, 230, 214),   // 红梅·玉色
            Color.FromArgb(222, 214, 146),   // 红梅·松花
            Color.FromArgb(214, 190, 206),   // 红梅·藕荷
            Color.FromArgb(240, 196, 200),   // 红梅·桃粉
            Color.FromArgb(248, 232, 178),   // 红梅·奶油黄
            Color.FromArgb(226, 200, 150),   // 红梅·香槟金
            Color.FromArgb(214, 208, 200),   // 红梅·米灰
            Color.FromArgb(226, 214, 190),   // 红梅·燕麦
            Color.FromArgb(232, 240, 244),   // 朱樱·月白
            Color.FromArgb(222, 230, 214),   // 朱樱·玉色
            Color.FromArgb(222, 214, 146),   // 朱樱·松花
            Color.FromArgb(214, 190, 206),   // 朱樱·藕荷
            Color.FromArgb(240, 196, 200),   // 朱樱·桃粉
            Color.FromArgb(248, 232, 178),   // 朱樱·奶油黄
            Color.FromArgb(226, 200, 150),   // 朱樱·香槟金
            Color.FromArgb(214, 208, 200),   // 朱樱·米灰
            Color.FromArgb(226, 214, 190),   // 朱樱·燕麦
            Color.FromArgb(232, 240, 244),   // 薄红·月白
            Color.FromArgb(222, 230, 214),   // 薄红·玉色
            Color.FromArgb(222, 214, 146),   // 薄红·松花
            Color.FromArgb(214, 190, 206),   // 薄红·藕荷
            Color.FromArgb(240, 196, 200),   // 薄红·桃粉
            Color.FromArgb(248, 232, 178),   // 薄红·奶油黄
            Color.FromArgb(226, 200, 150),   // 薄红·香槟金
            Color.FromArgb(214, 208, 200),   // 薄红·米灰
            Color.FromArgb(226, 214, 190),   // 薄红·燕麦
            Color.FromArgb(232, 240, 244),   // 酡红·月白
            Color.FromArgb(222, 230, 214),   // 酡红·玉色
            Color.FromArgb(222, 214, 146),   // 酡红·松花
            Color.FromArgb(214, 190, 206),   // 酡红·藕荷
            Color.FromArgb(240, 196, 200),   // 酡红·桃粉
            Color.FromArgb(248, 232, 178),   // 酡红·奶油黄
            Color.FromArgb(226, 200, 150),   // 酡红·香槟金
            Color.FromArgb(214, 208, 200),   // 酡红·米灰
            Color.FromArgb(226, 214, 190),   // 酡红·燕麦
            Color.FromArgb(232, 240, 244),   // 嫣红·月白
            Color.FromArgb(222, 230, 214),   // 嫣红·玉色
            Color.FromArgb(222, 214, 146),   // 嫣红·松花
            Color.FromArgb(214, 190, 206),   // 嫣红·藕荷
            Color.FromArgb(240, 196, 200),   // 嫣红·桃粉
            Color.FromArgb(248, 232, 178),   // 嫣红·奶油黄
            Color.FromArgb(226, 200, 150),   // 嫣红·香槟金
            Color.FromArgb(214, 208, 200),   // 嫣红·米灰
            Color.FromArgb(226, 214, 190),   // 嫣红·燕麦
            Color.FromArgb(232, 240, 244),   // 红莲·月白
            Color.FromArgb(222, 230, 214),   // 红莲·玉色
            Color.FromArgb(222, 214, 146),   // 红莲·松花
            Color.FromArgb(214, 190, 206),   // 红莲·藕荷
            Color.FromArgb(240, 196, 200),   // 红莲·桃粉
            Color.FromArgb(248, 232, 178),   // 红莲·奶油黄
            Color.FromArgb(226, 200, 150),   // 红莲·香槟金
            Color.FromArgb(214, 208, 200),   // 红莲·米灰
            Color.FromArgb(226, 214, 190),   // 红莲·燕麦
            Color.FromArgb(232, 240, 244),   // 缇色·月白
            Color.FromArgb(222, 230, 214),   // 缇色·玉色
            Color.FromArgb(222, 214, 146),   // 缇色·松花
            Color.FromArgb(214, 190, 206),   // 缇色·藕荷
            Color.FromArgb(240, 196, 200),   // 缇色·桃粉
            Color.FromArgb(248, 232, 178),   // 缇色·奶油黄
            Color.FromArgb(226, 200, 150),   // 缇色·香槟金
            Color.FromArgb(214, 208, 200),   // 缇色·米灰
            Color.FromArgb(226, 214, 190),   // 缇色·燕麦
            Color.FromArgb(232, 240, 244),   // 杏粉·月白
            Color.FromArgb(222, 230, 214),   // 杏粉·玉色
            Color.FromArgb(222, 214, 146),   // 杏粉·松花
            Color.FromArgb(214, 190, 206),   // 杏粉·藕荷
            Color.FromArgb(240, 196, 200),   // 杏粉·桃粉
            Color.FromArgb(248, 232, 178),   // 杏粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 杏粉·香槟金
            Color.FromArgb(214, 208, 200),   // 杏粉·米灰
            Color.FromArgb(226, 214, 190),   // 杏粉·燕麦
            Color.FromArgb(232, 240, 244),   // 樱红·月白
            Color.FromArgb(222, 230, 214),   // 樱红·玉色
            Color.FromArgb(222, 214, 146),   // 樱红·松花
            Color.FromArgb(214, 190, 206),   // 樱红·藕荷
            Color.FromArgb(240, 196, 200),   // 樱红·桃粉
            Color.FromArgb(248, 232, 178),   // 樱红·奶油黄
            Color.FromArgb(226, 200, 150),   // 樱红·香槟金
            Color.FromArgb(214, 208, 200),   // 樱红·米灰
            Color.FromArgb(226, 214, 190),   // 樱红·燕麦
            Color.FromArgb(232, 240, 244),   // 玫粉·月白
            Color.FromArgb(222, 230, 214),   // 玫粉·玉色
            Color.FromArgb(222, 214, 146),   // 玫粉·松花
            Color.FromArgb(214, 190, 206),   // 玫粉·藕荷
            Color.FromArgb(240, 196, 200),   // 玫粉·桃粉
            Color.FromArgb(248, 232, 178),   // 玫粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 玫粉·香槟金
            Color.FromArgb(214, 208, 200),   // 玫粉·米灰
            Color.FromArgb(226, 214, 190),   // 玫粉·燕麦
            Color.FromArgb(232, 240, 244),   // 珊瑚橘·月白
            Color.FromArgb(222, 230, 214),   // 珊瑚橘·玉色
            Color.FromArgb(222, 214, 146),   // 珊瑚橘·松花
            Color.FromArgb(214, 190, 206),   // 珊瑚橘·藕荷
            Color.FromArgb(240, 196, 200),   // 珊瑚橘·桃粉
            Color.FromArgb(248, 232, 178),   // 珊瑚橘·奶油黄
            Color.FromArgb(226, 200, 150),   // 珊瑚橘·香槟金
            Color.FromArgb(214, 208, 200),   // 珊瑚橘·米灰
            Color.FromArgb(226, 214, 190),   // 珊瑚橘·燕麦
            Color.FromArgb(232, 240, 244),   // 柿红·月白
            Color.FromArgb(222, 230, 214),   // 柿红·玉色
            Color.FromArgb(222, 214, 146),   // 柿红·松花
            Color.FromArgb(214, 190, 206),   // 柿红·藕荷
            Color.FromArgb(240, 196, 200),   // 柿红·桃粉
            Color.FromArgb(248, 232, 178),   // 柿红·奶油黄
            Color.FromArgb(226, 200, 150),   // 柿红·香槟金
            Color.FromArgb(214, 208, 200),   // 柿红·米灰
            Color.FromArgb(226, 214, 190),   // 柿红·燕麦
            Color.FromArgb(232, 240, 244),   // 枣泥·月白
            Color.FromArgb(222, 230, 214),   // 枣泥·玉色
            Color.FromArgb(222, 214, 146),   // 枣泥·松花
            Color.FromArgb(214, 190, 206),   // 枣泥·藕荷
            Color.FromArgb(240, 196, 200),   // 枣泥·桃粉
            Color.FromArgb(248, 232, 178),   // 枣泥·奶油黄
            Color.FromArgb(226, 200, 150),   // 枣泥·香槟金
            Color.FromArgb(214, 208, 200),   // 枣泥·米灰
            Color.FromArgb(226, 214, 190),   // 枣泥·燕麦
            Color.FromArgb(232, 240, 244),   // 酒玫·月白
            Color.FromArgb(222, 230, 214),   // 酒玫·玉色
            Color.FromArgb(222, 214, 146),   // 酒玫·松花
            Color.FromArgb(214, 190, 206),   // 酒玫·藕荷
            Color.FromArgb(240, 196, 200),   // 酒玫·桃粉
            Color.FromArgb(248, 232, 178),   // 酒玫·奶油黄
            Color.FromArgb(226, 200, 150),   // 酒玫·香槟金
            Color.FromArgb(214, 208, 200),   // 酒玫·米灰
            Color.FromArgb(226, 214, 190),   // 酒玫·燕麦
            Color.FromArgb(232, 240, 244),   // 胭脂赤·月白
            Color.FromArgb(222, 230, 214),   // 胭脂赤·玉色
            Color.FromArgb(222, 214, 146),   // 胭脂赤·松花
            Color.FromArgb(214, 190, 206),   // 胭脂赤·藕荷
            Color.FromArgb(240, 196, 200),   // 胭脂赤·桃粉
            Color.FromArgb(248, 232, 178),   // 胭脂赤·奶油黄
            Color.FromArgb(226, 200, 150),   // 胭脂赤·香槟金
            Color.FromArgb(214, 208, 200),   // 胭脂赤·米灰
            Color.FromArgb(226, 214, 190),   // 胭脂赤·燕麦
            Color.FromArgb(232, 240, 244),   // 海棠粉·月白
            Color.FromArgb(222, 230, 214),   // 海棠粉·玉色
            Color.FromArgb(222, 214, 146),   // 海棠粉·松花
            Color.FromArgb(214, 190, 206),   // 海棠粉·藕荷
            Color.FromArgb(240, 196, 200),   // 海棠粉·桃粉
            Color.FromArgb(248, 232, 178),   // 海棠粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 海棠粉·香槟金
            Color.FromArgb(214, 208, 200),   // 海棠粉·米灰
            Color.FromArgb(226, 214, 190),   // 海棠粉·燕麦
            Color.FromArgb(232, 240, 244),   // 桃夭·月白
            Color.FromArgb(222, 230, 214),   // 桃夭·玉色
            Color.FromArgb(222, 214, 146),   // 桃夭·松花
            Color.FromArgb(214, 190, 206),   // 桃夭·藕荷
            Color.FromArgb(240, 196, 200),   // 桃夭·桃粉
            Color.FromArgb(248, 232, 178),   // 桃夭·奶油黄
            Color.FromArgb(226, 200, 150),   // 桃夭·香槟金
            Color.FromArgb(214, 208, 200),   // 桃夭·米灰
            Color.FromArgb(226, 214, 190),   // 桃夭·燕麦
            Color.FromArgb(232, 240, 244),   // 榴红·月白
            Color.FromArgb(222, 230, 214),   // 榴红·玉色
            Color.FromArgb(222, 214, 146),   // 榴红·松花
            Color.FromArgb(214, 190, 206),   // 榴红·藕荷
            Color.FromArgb(240, 196, 200),   // 榴红·桃粉
            Color.FromArgb(248, 232, 178),   // 榴红·奶油黄
            Color.FromArgb(226, 200, 150),   // 榴红·香槟金
            Color.FromArgb(214, 208, 200),   // 榴红·米灰
            Color.FromArgb(226, 214, 190),   // 榴红·燕麦
            Color.FromArgb(232, 240, 244),   // 赤樱·月白
            Color.FromArgb(222, 230, 214),   // 赤樱·玉色
            Color.FromArgb(222, 214, 146),   // 赤樱·松花
            Color.FromArgb(214, 190, 206),   // 赤樱·藕荷
            Color.FromArgb(240, 196, 200),   // 赤樱·桃粉
            Color.FromArgb(248, 232, 178),   // 赤樱·奶油黄
            Color.FromArgb(226, 200, 150),   // 赤樱·香槟金
            Color.FromArgb(214, 208, 200),   // 赤樱·米灰
            Color.FromArgb(226, 214, 190),   // 赤樱·燕麦
            Color.FromArgb(232, 240, 244),   // 茜粉·月白
            Color.FromArgb(222, 230, 214),   // 茜粉·玉色
            Color.FromArgb(222, 214, 146),   // 茜粉·松花
            Color.FromArgb(214, 190, 206),   // 茜粉·藕荷
            Color.FromArgb(240, 196, 200),   // 茜粉·桃粉
            Color.FromArgb(248, 232, 178),   // 茜粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 茜粉·香槟金
            Color.FromArgb(214, 208, 200),   // 茜粉·米灰
            Color.FromArgb(226, 214, 190),   // 茜粉·燕麦
            Color.FromArgb(232, 240, 244),   // 绯桃·月白
            Color.FromArgb(222, 230, 214),   // 绯桃·玉色
            Color.FromArgb(222, 214, 146),   // 绯桃·松花
            Color.FromArgb(214, 190, 206),   // 绯桃·藕荷
            Color.FromArgb(240, 196, 200),   // 绯桃·桃粉
            Color.FromArgb(248, 232, 178),   // 绯桃·奶油黄
            Color.FromArgb(226, 200, 150),   // 绯桃·香槟金
            Color.FromArgb(214, 208, 200),   // 绯桃·米灰
            Color.FromArgb(226, 214, 190),   // 绯桃·燕麦
            Color.FromArgb(232, 240, 244),   // 红檀·月白
            Color.FromArgb(222, 230, 214),   // 红檀·玉色
            Color.FromArgb(222, 214, 146),   // 红檀·松花
            Color.FromArgb(214, 190, 206),   // 红檀·藕荷
            Color.FromArgb(240, 196, 200),   // 红檀·桃粉
            Color.FromArgb(248, 232, 178),   // 红檀·奶油黄
            Color.FromArgb(226, 200, 150),   // 红檀·香槟金
            Color.FromArgb(214, 208, 200),   // 红檀·米灰
            Color.FromArgb(226, 214, 190),   // 红檀·燕麦
            Color.FromArgb(232, 240, 244),   // 绛桃·月白
            Color.FromArgb(222, 230, 214),   // 绛桃·玉色
            Color.FromArgb(222, 214, 146),   // 绛桃·松花
            Color.FromArgb(214, 190, 206),   // 绛桃·藕荷
            Color.FromArgb(240, 196, 200),   // 绛桃·桃粉
            Color.FromArgb(248, 232, 178),   // 绛桃·奶油黄
            Color.FromArgb(226, 200, 150),   // 绛桃·香槟金
            Color.FromArgb(214, 208, 200),   // 绛桃·米灰
            Color.FromArgb(226, 214, 190),   // 绛桃·燕麦
            Color.FromArgb(232, 240, 244),   // 朱槿·月白
            Color.FromArgb(222, 230, 214),   // 朱槿·玉色
            Color.FromArgb(222, 214, 146),   // 朱槿·松花
            Color.FromArgb(214, 190, 206),   // 朱槿·藕荷
            Color.FromArgb(240, 196, 200),   // 朱槿·桃粉
            Color.FromArgb(248, 232, 178),   // 朱槿·奶油黄
            Color.FromArgb(226, 200, 150),   // 朱槿·香槟金
            Color.FromArgb(214, 208, 200),   // 朱槿·米灰
            Color.FromArgb(226, 214, 190),   // 朱槿·燕麦
            Color.FromArgb(232, 240, 244),   // 藕红·月白
            Color.FromArgb(222, 230, 214),   // 藕红·玉色
            Color.FromArgb(222, 214, 146),   // 藕红·松花
            Color.FromArgb(214, 190, 206),   // 藕红·藕荷
            Color.FromArgb(240, 196, 200),   // 藕红·桃粉
            Color.FromArgb(248, 232, 178),   // 藕红·奶油黄
            Color.FromArgb(226, 200, 150),   // 藕红·香槟金
            Color.FromArgb(214, 208, 200),   // 藕红·米灰
            Color.FromArgb(226, 214, 190),   // 藕红·燕麦
            Color.FromArgb(232, 240, 244),   // 紫棠·月白
            Color.FromArgb(222, 230, 214),   // 紫棠·玉色
            Color.FromArgb(222, 214, 146),   // 紫棠·松花
            Color.FromArgb(214, 190, 206),   // 紫棠·藕荷
            Color.FromArgb(240, 196, 200),   // 紫棠·桃粉
            Color.FromArgb(248, 232, 178),   // 紫棠·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫棠·香槟金
            Color.FromArgb(214, 208, 200),   // 紫棠·米灰
            Color.FromArgb(226, 214, 190),   // 紫棠·燕麦
            Color.FromArgb(232, 240, 244),   // 绛紫·月白
            Color.FromArgb(222, 230, 214),   // 绛紫·玉色
            Color.FromArgb(222, 214, 146),   // 绛紫·松花
            Color.FromArgb(214, 190, 206),   // 绛紫·藕荷
            Color.FromArgb(240, 196, 200),   // 绛紫·桃粉
            Color.FromArgb(248, 232, 178),   // 绛紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 绛紫·香槟金
            Color.FromArgb(214, 208, 200),   // 绛紫·米灰
            Color.FromArgb(226, 214, 190),   // 绛紫·燕麦
            Color.FromArgb(232, 240, 244),   // 暗紫·月白
            Color.FromArgb(222, 230, 214),   // 暗紫·玉色
            Color.FromArgb(222, 214, 146),   // 暗紫·松花
            Color.FromArgb(214, 190, 206),   // 暗紫·藕荷
            Color.FromArgb(240, 196, 200),   // 暗紫·桃粉
            Color.FromArgb(248, 232, 178),   // 暗紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 暗紫·香槟金
            Color.FromArgb(214, 208, 200),   // 暗紫·米灰
            Color.FromArgb(226, 214, 190),   // 暗紫·燕麦
            Color.FromArgb(232, 240, 244),   // 藕紫·月白
            Color.FromArgb(222, 230, 214),   // 藕紫·玉色
            Color.FromArgb(222, 214, 146),   // 藕紫·松花
            Color.FromArgb(214, 190, 206),   // 藕紫·藕荷
            Color.FromArgb(240, 196, 200),   // 藕紫·桃粉
            Color.FromArgb(248, 232, 178),   // 藕紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 藕紫·香槟金
            Color.FromArgb(214, 208, 200),   // 藕紫·米灰
            Color.FromArgb(226, 214, 190),   // 藕紫·燕麦
            Color.FromArgb(232, 240, 244),   // 葡萄紫·月白
            Color.FromArgb(222, 230, 214),   // 葡萄紫·玉色
            Color.FromArgb(222, 214, 146),   // 葡萄紫·松花
            Color.FromArgb(214, 190, 206),   // 葡萄紫·藕荷
            Color.FromArgb(240, 196, 200),   // 葡萄紫·桃粉
            Color.FromArgb(248, 232, 178),   // 葡萄紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 葡萄紫·香槟金
            Color.FromArgb(214, 208, 200),   // 葡萄紫·米灰
            Color.FromArgb(226, 214, 190),   // 葡萄紫·燕麦
            Color.FromArgb(232, 240, 244),   // 梅子紫·月白
            Color.FromArgb(222, 230, 214),   // 梅子紫·玉色
            Color.FromArgb(222, 214, 146),   // 梅子紫·松花
            Color.FromArgb(214, 190, 206),   // 梅子紫·藕荷
            Color.FromArgb(240, 196, 200),   // 梅子紫·桃粉
            Color.FromArgb(248, 232, 178),   // 梅子紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 梅子紫·香槟金
            Color.FromArgb(214, 208, 200),   // 梅子紫·米灰
            Color.FromArgb(226, 214, 190),   // 梅子紫·燕麦
            Color.FromArgb(232, 240, 244),   // 暮紫·月白
            Color.FromArgb(222, 230, 214),   // 暮紫·玉色
            Color.FromArgb(222, 214, 146),   // 暮紫·松花
            Color.FromArgb(214, 190, 206),   // 暮紫·藕荷
            Color.FromArgb(240, 196, 200),   // 暮紫·桃粉
            Color.FromArgb(248, 232, 178),   // 暮紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 暮紫·香槟金
            Color.FromArgb(214, 208, 200),   // 暮紫·米灰
            Color.FromArgb(226, 214, 190),   // 暮紫·燕麦
            Color.FromArgb(232, 240, 244),   // 品紫·月白
            Color.FromArgb(222, 230, 214),   // 品紫·玉色
            Color.FromArgb(222, 214, 146),   // 品紫·松花
            Color.FromArgb(214, 190, 206),   // 品紫·藕荷
            Color.FromArgb(240, 196, 200),   // 品紫·桃粉
            Color.FromArgb(248, 232, 178),   // 品紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 品紫·香槟金
            Color.FromArgb(214, 208, 200),   // 品紫·米灰
            Color.FromArgb(226, 214, 190),   // 品紫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫罗兰·月白
            Color.FromArgb(222, 230, 214),   // 紫罗兰·玉色
            Color.FromArgb(222, 214, 146),   // 紫罗兰·松花
            Color.FromArgb(214, 190, 206),   // 紫罗兰·藕荷
            Color.FromArgb(240, 196, 200),   // 紫罗兰·桃粉
            Color.FromArgb(248, 232, 178),   // 紫罗兰·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫罗兰·香槟金
            Color.FromArgb(214, 208, 200),   // 紫罗兰·米灰
            Color.FromArgb(226, 214, 190),   // 紫罗兰·燕麦
            Color.FromArgb(232, 240, 244),   // 兰紫·月白
            Color.FromArgb(222, 230, 214),   // 兰紫·玉色
            Color.FromArgb(222, 214, 146),   // 兰紫·松花
            Color.FromArgb(214, 190, 206),   // 兰紫·藕荷
            Color.FromArgb(240, 196, 200),   // 兰紫·桃粉
            Color.FromArgb(248, 232, 178),   // 兰紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 兰紫·香槟金
            Color.FromArgb(214, 208, 200),   // 兰紫·米灰
            Color.FromArgb(226, 214, 190),   // 兰紫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫丁香·月白
            Color.FromArgb(222, 230, 214),   // 紫丁香·玉色
            Color.FromArgb(222, 214, 146),   // 紫丁香·松花
            Color.FromArgb(214, 190, 206),   // 紫丁香·藕荷
            Color.FromArgb(240, 196, 200),   // 紫丁香·桃粉
            Color.FromArgb(248, 232, 178),   // 紫丁香·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫丁香·香槟金
            Color.FromArgb(214, 208, 200),   // 紫丁香·米灰
            Color.FromArgb(226, 214, 190),   // 紫丁香·燕麦
            Color.FromArgb(232, 240, 244),   // 烟紫·月白
            Color.FromArgb(222, 230, 214),   // 烟紫·玉色
            Color.FromArgb(222, 214, 146),   // 烟紫·松花
            Color.FromArgb(214, 190, 206),   // 烟紫·藕荷
            Color.FromArgb(240, 196, 200),   // 烟紫·桃粉
            Color.FromArgb(248, 232, 178),   // 烟紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 烟紫·香槟金
            Color.FromArgb(214, 208, 200),   // 烟紫·米灰
            Color.FromArgb(226, 214, 190),   // 烟紫·燕麦
            Color.FromArgb(232, 240, 244),   // 墨紫·月白
            Color.FromArgb(222, 230, 214),   // 墨紫·玉色
            Color.FromArgb(222, 214, 146),   // 墨紫·松花
            Color.FromArgb(214, 190, 206),   // 墨紫·藕荷
            Color.FromArgb(240, 196, 200),   // 墨紫·桃粉
            Color.FromArgb(248, 232, 178),   // 墨紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 墨紫·香槟金
            Color.FromArgb(214, 208, 200),   // 墨紫·米灰
            Color.FromArgb(226, 214, 190),   // 墨紫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫檀·月白
            Color.FromArgb(222, 230, 214),   // 紫檀·玉色
            Color.FromArgb(222, 214, 146),   // 紫檀·松花
            Color.FromArgb(214, 190, 206),   // 紫檀·藕荷
            Color.FromArgb(240, 196, 200),   // 紫檀·桃粉
            Color.FromArgb(248, 232, 178),   // 紫檀·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫檀·香槟金
            Color.FromArgb(214, 208, 200),   // 紫檀·米灰
            Color.FromArgb(226, 214, 190),   // 紫檀·燕麦
            Color.FromArgb(232, 240, 244),   // 紫晶·月白
            Color.FromArgb(222, 230, 214),   // 紫晶·玉色
            Color.FromArgb(222, 214, 146),   // 紫晶·松花
            Color.FromArgb(214, 190, 206),   // 紫晶·藕荷
            Color.FromArgb(240, 196, 200),   // 紫晶·桃粉
            Color.FromArgb(248, 232, 178),   // 紫晶·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫晶·香槟金
            Color.FromArgb(214, 208, 200),   // 紫晶·米灰
            Color.FromArgb(226, 214, 190),   // 紫晶·燕麦
            Color.FromArgb(232, 240, 244),   // 绛珠·月白
            Color.FromArgb(222, 230, 214),   // 绛珠·玉色
            Color.FromArgb(222, 214, 146),   // 绛珠·松花
            Color.FromArgb(214, 190, 206),   // 绛珠·藕荷
            Color.FromArgb(240, 196, 200),   // 绛珠·桃粉
            Color.FromArgb(248, 232, 178),   // 绛珠·奶油黄
            Color.FromArgb(226, 200, 150),   // 绛珠·香槟金
            Color.FromArgb(214, 208, 200),   // 绛珠·米灰
            Color.FromArgb(226, 214, 190),   // 绛珠·燕麦
            Color.FromArgb(232, 240, 244),   // 青莲·月白
            Color.FromArgb(222, 230, 214),   // 青莲·玉色
            Color.FromArgb(222, 214, 146),   // 青莲·松花
            Color.FromArgb(214, 190, 206),   // 青莲·藕荷
            Color.FromArgb(240, 196, 200),   // 青莲·桃粉
            Color.FromArgb(248, 232, 178),   // 青莲·奶油黄
            Color.FromArgb(226, 200, 150),   // 青莲·香槟金
            Color.FromArgb(214, 208, 200),   // 青莲·米灰
            Color.FromArgb(226, 214, 190),   // 青莲·燕麦
            Color.FromArgb(232, 240, 244),   // 雪紫·月白
            Color.FromArgb(222, 230, 214),   // 雪紫·玉色
            Color.FromArgb(222, 214, 146),   // 雪紫·松花
            Color.FromArgb(214, 190, 206),   // 雪紫·藕荷
            Color.FromArgb(240, 196, 200),   // 雪紫·桃粉
            Color.FromArgb(248, 232, 178),   // 雪紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 雪紫·香槟金
            Color.FromArgb(214, 208, 200),   // 雪紫·米灰
            Color.FromArgb(226, 214, 190),   // 雪紫·燕麦
            Color.FromArgb(232, 240, 244),   // 丁香紫·月白
            Color.FromArgb(222, 230, 214),   // 丁香紫·玉色
            Color.FromArgb(222, 214, 146),   // 丁香紫·松花
            Color.FromArgb(214, 190, 206),   // 丁香紫·藕荷
            Color.FromArgb(240, 196, 200),   // 丁香紫·桃粉
            Color.FromArgb(248, 232, 178),   // 丁香紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 丁香紫·香槟金
            Color.FromArgb(214, 208, 200),   // 丁香紫·米灰
            Color.FromArgb(226, 214, 190),   // 丁香紫·燕麦
            Color.FromArgb(232, 240, 244),   // 淡紫·月白
            Color.FromArgb(222, 230, 214),   // 淡紫·玉色
            Color.FromArgb(222, 214, 146),   // 淡紫·松花
            Color.FromArgb(214, 190, 206),   // 淡紫·藕荷
            Color.FromArgb(240, 196, 200),   // 淡紫·桃粉
            Color.FromArgb(248, 232, 178),   // 淡紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 淡紫·香槟金
            Color.FromArgb(214, 208, 200),   // 淡紫·米灰
            Color.FromArgb(226, 214, 190),   // 淡紫·燕麦
            Color.FromArgb(232, 240, 244),   // 浅紫·月白
            Color.FromArgb(222, 230, 214),   // 浅紫·玉色
            Color.FromArgb(222, 214, 146),   // 浅紫·松花
            Color.FromArgb(214, 190, 206),   // 浅紫·藕荷
            Color.FromArgb(240, 196, 200),   // 浅紫·桃粉
            Color.FromArgb(248, 232, 178),   // 浅紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 浅紫·香槟金
            Color.FromArgb(214, 208, 200),   // 浅紫·米灰
            Color.FromArgb(226, 214, 190),   // 浅紫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫藤·月白
            Color.FromArgb(222, 230, 214),   // 紫藤·玉色
            Color.FromArgb(222, 214, 146),   // 紫藤·松花
            Color.FromArgb(214, 190, 206),   // 紫藤·藕荷
            Color.FromArgb(240, 196, 200),   // 紫藤·桃粉
            Color.FromArgb(248, 232, 178),   // 紫藤·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫藤·香槟金
            Color.FromArgb(214, 208, 200),   // 紫藤·米灰
            Color.FromArgb(226, 214, 190),   // 紫藤·燕麦
            Color.FromArgb(232, 240, 244),   // 藤紫·月白
            Color.FromArgb(222, 230, 214),   // 藤紫·玉色
            Color.FromArgb(222, 214, 146),   // 藤紫·松花
            Color.FromArgb(214, 190, 206),   // 藤紫·藕荷
            Color.FromArgb(240, 196, 200),   // 藤紫·桃粉
            Color.FromArgb(248, 232, 178),   // 藤紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 藤紫·香槟金
            Color.FromArgb(214, 208, 200),   // 藤紫·米灰
            Color.FromArgb(226, 214, 190),   // 藤紫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫云·月白
            Color.FromArgb(222, 230, 214),   // 紫云·玉色
            Color.FromArgb(222, 214, 146),   // 紫云·松花
            Color.FromArgb(214, 190, 206),   // 紫云·藕荷
            Color.FromArgb(240, 196, 200),   // 紫云·桃粉
            Color.FromArgb(248, 232, 178),   // 紫云·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫云·香槟金
            Color.FromArgb(214, 208, 200),   // 紫云·米灰
            Color.FromArgb(226, 214, 190),   // 紫云·燕麦
            Color.FromArgb(232, 240, 244),   // 紫烟·月白
            Color.FromArgb(222, 230, 214),   // 紫烟·玉色
            Color.FromArgb(222, 214, 146),   // 紫烟·松花
            Color.FromArgb(214, 190, 206),   // 紫烟·藕荷
            Color.FromArgb(240, 196, 200),   // 紫烟·桃粉
            Color.FromArgb(248, 232, 178),   // 紫烟·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫烟·香槟金
            Color.FromArgb(214, 208, 200),   // 紫烟·米灰
            Color.FromArgb(226, 214, 190),   // 紫烟·燕麦
            Color.FromArgb(232, 240, 244),   // 紫陌·月白
            Color.FromArgb(222, 230, 214),   // 紫陌·玉色
            Color.FromArgb(222, 214, 146),   // 紫陌·松花
            Color.FromArgb(214, 190, 206),   // 紫陌·藕荷
            Color.FromArgb(240, 196, 200),   // 紫陌·桃粉
            Color.FromArgb(248, 232, 178),   // 紫陌·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫陌·香槟金
            Color.FromArgb(214, 208, 200),   // 紫陌·米灰
            Color.FromArgb(226, 214, 190),   // 紫陌·燕麦
            Color.FromArgb(232, 240, 244),   // 紫苑·月白
            Color.FromArgb(222, 230, 214),   // 紫苑·玉色
            Color.FromArgb(222, 214, 146),   // 紫苑·松花
            Color.FromArgb(214, 190, 206),   // 紫苑·藕荷
            Color.FromArgb(240, 196, 200),   // 紫苑·桃粉
            Color.FromArgb(248, 232, 178),   // 紫苑·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫苑·香槟金
            Color.FromArgb(214, 208, 200),   // 紫苑·米灰
            Color.FromArgb(226, 214, 190),   // 紫苑·燕麦
            Color.FromArgb(232, 240, 244),   // 紫贝·月白
            Color.FromArgb(222, 230, 214),   // 紫贝·玉色
            Color.FromArgb(222, 214, 146),   // 紫贝·松花
            Color.FromArgb(214, 190, 206),   // 紫贝·藕荷
            Color.FromArgb(240, 196, 200),   // 紫贝·桃粉
            Color.FromArgb(248, 232, 178),   // 紫贝·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫贝·香槟金
            Color.FromArgb(214, 208, 200),   // 紫贝·米灰
            Color.FromArgb(226, 214, 190),   // 紫贝·燕麦
            Color.FromArgb(232, 240, 244),   // 紫堇·月白
            Color.FromArgb(222, 230, 214),   // 紫堇·玉色
            Color.FromArgb(222, 214, 146),   // 紫堇·松花
            Color.FromArgb(214, 190, 206),   // 紫堇·藕荷
            Color.FromArgb(240, 196, 200),   // 紫堇·桃粉
            Color.FromArgb(248, 232, 178),   // 紫堇·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫堇·香槟金
            Color.FromArgb(214, 208, 200),   // 紫堇·米灰
            Color.FromArgb(226, 214, 190),   // 紫堇·燕麦
            Color.FromArgb(232, 240, 244),   // 檀紫·月白
            Color.FromArgb(222, 230, 214),   // 檀紫·玉色
            Color.FromArgb(222, 214, 146),   // 檀紫·松花
            Color.FromArgb(214, 190, 206),   // 檀紫·藕荷
            Color.FromArgb(240, 196, 200),   // 檀紫·桃粉
            Color.FromArgb(248, 232, 178),   // 檀紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 檀紫·香槟金
            Color.FromArgb(214, 208, 200),   // 檀紫·米灰
            Color.FromArgb(226, 214, 190),   // 檀紫·燕麦
            Color.FromArgb(232, 240, 244),   // 蓝紫·月白
            Color.FromArgb(222, 230, 214),   // 蓝紫·玉色
            Color.FromArgb(222, 214, 146),   // 蓝紫·松花
            Color.FromArgb(214, 190, 206),   // 蓝紫·藕荷
            Color.FromArgb(240, 196, 200),   // 蓝紫·桃粉
            Color.FromArgb(248, 232, 178),   // 蓝紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 蓝紫·香槟金
            Color.FromArgb(214, 208, 200),   // 蓝紫·米灰
            Color.FromArgb(226, 214, 190),   // 蓝紫·燕麦
            Color.FromArgb(232, 240, 244),   // 霞紫·月白
            Color.FromArgb(222, 230, 214),   // 霞紫·玉色
            Color.FromArgb(222, 214, 146),   // 霞紫·松花
            Color.FromArgb(214, 190, 206),   // 霞紫·藕荷
            Color.FromArgb(240, 196, 200),   // 霞紫·桃粉
            Color.FromArgb(248, 232, 178),   // 霞紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 霞紫·香槟金
            Color.FromArgb(214, 208, 200),   // 霞紫·米灰
            Color.FromArgb(226, 214, 190),   // 霞紫·燕麦
            Color.FromArgb(232, 240, 244),   // 葡萄·月白
            Color.FromArgb(222, 230, 214),   // 葡萄·玉色
            Color.FromArgb(222, 214, 146),   // 葡萄·松花
            Color.FromArgb(214, 190, 206),   // 葡萄·藕荷
            Color.FromArgb(240, 196, 200),   // 葡萄·桃粉
            Color.FromArgb(248, 232, 178),   // 葡萄·奶油黄
            Color.FromArgb(226, 200, 150),   // 葡萄·香槟金
            Color.FromArgb(214, 208, 200),   // 葡萄·米灰
            Color.FromArgb(226, 214, 190),   // 葡萄·燕麦
            Color.FromArgb(232, 240, 244),   // 梅紫·月白
            Color.FromArgb(222, 230, 214),   // 梅紫·玉色
            Color.FromArgb(222, 214, 146),   // 梅紫·松花
            Color.FromArgb(214, 190, 206),   // 梅紫·藕荷
            Color.FromArgb(240, 196, 200),   // 梅紫·桃粉
            Color.FromArgb(248, 232, 178),   // 梅紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 梅紫·香槟金
            Color.FromArgb(214, 208, 200),   // 梅紫·米灰
            Color.FromArgb(226, 214, 190),   // 梅紫·燕麦
            Color.FromArgb(232, 240, 244),   // 乌紫·月白
            Color.FromArgb(222, 230, 214),   // 乌紫·玉色
            Color.FromArgb(222, 214, 146),   // 乌紫·松花
            Color.FromArgb(214, 190, 206),   // 乌紫·藕荷
            Color.FromArgb(240, 196, 200),   // 乌紫·桃粉
            Color.FromArgb(248, 232, 178),   // 乌紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 乌紫·香槟金
            Color.FromArgb(214, 208, 200),   // 乌紫·米灰
            Color.FromArgb(226, 214, 190),   // 乌紫·燕麦
            Color.FromArgb(232, 240, 244),   // 夜紫·月白
            Color.FromArgb(222, 230, 214),   // 夜紫·玉色
            Color.FromArgb(222, 214, 146),   // 夜紫·松花
            Color.FromArgb(214, 190, 206),   // 夜紫·藕荷
            Color.FromArgb(240, 196, 200),   // 夜紫·桃粉
            Color.FromArgb(248, 232, 178),   // 夜紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 夜紫·香槟金
            Color.FromArgb(214, 208, 200),   // 夜紫·米灰
            Color.FromArgb(226, 214, 190),   // 夜紫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫萝·月白
            Color.FromArgb(222, 230, 214),   // 紫萝·玉色
            Color.FromArgb(222, 214, 146),   // 紫萝·松花
            Color.FromArgb(214, 190, 206),   // 紫萝·藕荷
            Color.FromArgb(240, 196, 200),   // 紫萝·桃粉
            Color.FromArgb(248, 232, 178),   // 紫萝·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫萝·香槟金
            Color.FromArgb(214, 208, 200),   // 紫萝·米灰
            Color.FromArgb(226, 214, 190),   // 紫萝·燕麦
            Color.FromArgb(232, 240, 244),   // 紫珠·月白
            Color.FromArgb(222, 230, 214),   // 紫珠·玉色
            Color.FromArgb(222, 214, 146),   // 紫珠·松花
            Color.FromArgb(214, 190, 206),   // 紫珠·藕荷
            Color.FromArgb(240, 196, 200),   // 紫珠·桃粉
            Color.FromArgb(248, 232, 178),   // 紫珠·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫珠·香槟金
            Color.FromArgb(214, 208, 200),   // 紫珠·米灰
            Color.FromArgb(226, 214, 190),   // 紫珠·燕麦
            Color.FromArgb(232, 240, 244),   // 紫萍·月白
            Color.FromArgb(222, 230, 214),   // 紫萍·玉色
            Color.FromArgb(222, 214, 146),   // 紫萍·松花
            Color.FromArgb(214, 190, 206),   // 紫萍·藕荷
            Color.FromArgb(240, 196, 200),   // 紫萍·桃粉
            Color.FromArgb(248, 232, 178),   // 紫萍·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫萍·香槟金
            Color.FromArgb(214, 208, 200),   // 紫萍·米灰
            Color.FromArgb(226, 214, 190),   // 紫萍·燕麦
            Color.FromArgb(232, 240, 244),   // 紫茸·月白
            Color.FromArgb(222, 230, 214),   // 紫茸·玉色
            Color.FromArgb(222, 214, 146),   // 紫茸·松花
            Color.FromArgb(214, 190, 206),   // 紫茸·藕荷
            Color.FromArgb(240, 196, 200),   // 紫茸·桃粉
            Color.FromArgb(248, 232, 178),   // 紫茸·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫茸·香槟金
            Color.FromArgb(214, 208, 200),   // 紫茸·米灰
            Color.FromArgb(226, 214, 190),   // 紫茸·燕麦
            Color.FromArgb(232, 240, 244),   // 紫茉莉·月白
            Color.FromArgb(222, 230, 214),   // 紫茉莉·玉色
            Color.FromArgb(222, 214, 146),   // 紫茉莉·松花
            Color.FromArgb(214, 190, 206),   // 紫茉莉·藕荷
            Color.FromArgb(240, 196, 200),   // 紫茉莉·桃粉
            Color.FromArgb(248, 232, 178),   // 紫茉莉·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫茉莉·香槟金
            Color.FromArgb(214, 208, 200),   // 紫茉莉·米灰
            Color.FromArgb(226, 214, 190),   // 紫茉莉·燕麦
            Color.FromArgb(232, 240, 244),   // 紫薇·月白
            Color.FromArgb(222, 230, 214),   // 紫薇·玉色
            Color.FromArgb(222, 214, 146),   // 紫薇·松花
            Color.FromArgb(214, 190, 206),   // 紫薇·藕荷
            Color.FromArgb(240, 196, 200),   // 紫薇·桃粉
            Color.FromArgb(248, 232, 178),   // 紫薇·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫薇·香槟金
            Color.FromArgb(214, 208, 200),   // 紫薇·米灰
            Color.FromArgb(226, 214, 190),   // 紫薇·燕麦
            Color.FromArgb(232, 240, 244),   // 紫葵·月白
            Color.FromArgb(222, 230, 214),   // 紫葵·玉色
            Color.FromArgb(222, 214, 146),   // 紫葵·松花
            Color.FromArgb(214, 190, 206),   // 紫葵·藕荷
            Color.FromArgb(240, 196, 200),   // 紫葵·桃粉
            Color.FromArgb(248, 232, 178),   // 紫葵·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫葵·香槟金
            Color.FromArgb(214, 208, 200),   // 紫葵·米灰
            Color.FromArgb(226, 214, 190),   // 紫葵·燕麦
            Color.FromArgb(232, 240, 244),   // 紫荷·月白
            Color.FromArgb(222, 230, 214),   // 紫荷·玉色
            Color.FromArgb(222, 214, 146),   // 紫荷·松花
            Color.FromArgb(214, 190, 206),   // 紫荷·藕荷
            Color.FromArgb(240, 196, 200),   // 紫荷·桃粉
            Color.FromArgb(248, 232, 178),   // 紫荷·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫荷·香槟金
            Color.FromArgb(214, 208, 200),   // 紫荷·米灰
            Color.FromArgb(226, 214, 190),   // 紫荷·燕麦
            Color.FromArgb(232, 240, 244),   // 紫鹃·月白
            Color.FromArgb(222, 230, 214),   // 紫鹃·玉色
            Color.FromArgb(222, 214, 146),   // 紫鹃·松花
            Color.FromArgb(214, 190, 206),   // 紫鹃·藕荷
            Color.FromArgb(240, 196, 200),   // 紫鹃·桃粉
            Color.FromArgb(248, 232, 178),   // 紫鹃·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫鹃·香槟金
            Color.FromArgb(214, 208, 200),   // 紫鹃·米灰
            Color.FromArgb(226, 214, 190),   // 紫鹃·燕麦
            Color.FromArgb(232, 240, 244),   // 紫竹·月白
            Color.FromArgb(222, 230, 214),   // 紫竹·玉色
            Color.FromArgb(222, 214, 146),   // 紫竹·松花
            Color.FromArgb(214, 190, 206),   // 紫竹·藕荷
            Color.FromArgb(240, 196, 200),   // 紫竹·桃粉
            Color.FromArgb(248, 232, 178),   // 紫竹·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫竹·香槟金
            Color.FromArgb(214, 208, 200),   // 紫竹·米灰
            Color.FromArgb(226, 214, 190),   // 紫竹·燕麦
            Color.FromArgb(232, 240, 244),   // 紫芸·月白
            Color.FromArgb(222, 230, 214),   // 紫芸·玉色
            Color.FromArgb(222, 214, 146),   // 紫芸·松花
            Color.FromArgb(214, 190, 206),   // 紫芸·藕荷
            Color.FromArgb(240, 196, 200),   // 紫芸·桃粉
            Color.FromArgb(248, 232, 178),   // 紫芸·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫芸·香槟金
            Color.FromArgb(214, 208, 200),   // 紫芸·米灰
            Color.FromArgb(226, 214, 190),   // 紫芸·燕麦
            Color.FromArgb(232, 240, 244),   // 紫芝·月白
            Color.FromArgb(222, 230, 214),   // 紫芝·玉色
            Color.FromArgb(222, 214, 146),   // 紫芝·松花
            Color.FromArgb(214, 190, 206),   // 紫芝·藕荷
            Color.FromArgb(240, 196, 200),   // 紫芝·桃粉
            Color.FromArgb(248, 232, 178),   // 紫芝·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫芝·香槟金
            Color.FromArgb(214, 208, 200),   // 紫芝·米灰
            Color.FromArgb(226, 214, 190),   // 紫芝·燕麦
            Color.FromArgb(232, 240, 244),   // 紫菱·月白
            Color.FromArgb(222, 230, 214),   // 紫菱·玉色
            Color.FromArgb(222, 214, 146),   // 紫菱·松花
            Color.FromArgb(214, 190, 206),   // 紫菱·藕荷
            Color.FromArgb(240, 196, 200),   // 紫菱·桃粉
            Color.FromArgb(248, 232, 178),   // 紫菱·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫菱·香槟金
            Color.FromArgb(214, 208, 200),   // 紫菱·米灰
            Color.FromArgb(226, 214, 190),   // 紫菱·燕麦
            Color.FromArgb(232, 240, 244),   // 紫兰·月白
            Color.FromArgb(222, 230, 214),   // 紫兰·玉色
            Color.FromArgb(222, 214, 146),   // 紫兰·松花
            Color.FromArgb(214, 190, 206),   // 紫兰·藕荷
            Color.FromArgb(240, 196, 200),   // 紫兰·桃粉
            Color.FromArgb(248, 232, 178),   // 紫兰·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫兰·香槟金
            Color.FromArgb(214, 208, 200),   // 紫兰·米灰
            Color.FromArgb(226, 214, 190),   // 紫兰·燕麦
            Color.FromArgb(232, 240, 244),   // 紫梅·月白
            Color.FromArgb(222, 230, 214),   // 紫梅·玉色
            Color.FromArgb(222, 214, 146),   // 紫梅·松花
            Color.FromArgb(214, 190, 206),   // 紫梅·藕荷
            Color.FromArgb(240, 196, 200),   // 紫梅·桃粉
            Color.FromArgb(248, 232, 178),   // 紫梅·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫梅·香槟金
            Color.FromArgb(214, 208, 200),   // 紫梅·米灰
            Color.FromArgb(226, 214, 190),   // 紫梅·燕麦
            Color.FromArgb(232, 240, 244),   // 紫霜·月白
            Color.FromArgb(222, 230, 214),   // 紫霜·玉色
            Color.FromArgb(222, 214, 146),   // 紫霜·松花
            Color.FromArgb(214, 190, 206),   // 紫霜·藕荷
            Color.FromArgb(240, 196, 200),   // 紫霜·桃粉
            Color.FromArgb(248, 232, 178),   // 紫霜·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫霜·香槟金
            Color.FromArgb(214, 208, 200),   // 紫霜·米灰
            Color.FromArgb(226, 214, 190),   // 紫霜·燕麦
            Color.FromArgb(232, 240, 244),   // 紫绡·月白
            Color.FromArgb(222, 230, 214),   // 紫绡·玉色
            Color.FromArgb(222, 214, 146),   // 紫绡·松花
            Color.FromArgb(214, 190, 206),   // 紫绡·藕荷
            Color.FromArgb(240, 196, 200),   // 紫绡·桃粉
            Color.FromArgb(248, 232, 178),   // 紫绡·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫绡·香槟金
            Color.FromArgb(214, 208, 200),   // 紫绡·米灰
            Color.FromArgb(226, 214, 190),   // 紫绡·燕麦
            Color.FromArgb(232, 240, 244),   // 紫绫·月白
            Color.FromArgb(222, 230, 214),   // 紫绫·玉色
            Color.FromArgb(222, 214, 146),   // 紫绫·松花
            Color.FromArgb(214, 190, 206),   // 紫绫·藕荷
            Color.FromArgb(240, 196, 200),   // 紫绫·桃粉
            Color.FromArgb(248, 232, 178),   // 紫绫·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫绫·香槟金
            Color.FromArgb(214, 208, 200),   // 紫绫·米灰
            Color.FromArgb(226, 214, 190),   // 紫绫·燕麦
            Color.FromArgb(232, 240, 244),   // 紫罗·月白
            Color.FromArgb(222, 230, 214),   // 紫罗·玉色
            Color.FromArgb(222, 214, 146),   // 紫罗·松花
            Color.FromArgb(214, 190, 206),   // 紫罗·藕荷
            Color.FromArgb(240, 196, 200),   // 紫罗·桃粉
            Color.FromArgb(248, 232, 178),   // 紫罗·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫罗·香槟金
            Color.FromArgb(214, 208, 200),   // 紫罗·米灰
            Color.FromArgb(226, 214, 190),   // 紫罗·燕麦
            Color.FromArgb(232, 240, 244),   // 藤萝·月白
            Color.FromArgb(222, 230, 214),   // 藤萝·玉色
            Color.FromArgb(222, 214, 146),   // 藤萝·松花
            Color.FromArgb(214, 190, 206),   // 藤萝·藕荷
            Color.FromArgb(240, 196, 200),   // 藤萝·桃粉
            Color.FromArgb(248, 232, 178),   // 藤萝·奶油黄
            Color.FromArgb(226, 200, 150),   // 藤萝·香槟金
            Color.FromArgb(214, 208, 200),   // 藤萝·米灰
            Color.FromArgb(226, 214, 190),   // 藤萝·燕麦
            Color.FromArgb(232, 240, 244),   // 紫乌·月白
            Color.FromArgb(222, 230, 214),   // 紫乌·玉色
            Color.FromArgb(222, 214, 146),   // 紫乌·松花
            Color.FromArgb(214, 190, 206),   // 紫乌·藕荷
            Color.FromArgb(240, 196, 200),   // 紫乌·桃粉
            Color.FromArgb(248, 232, 178),   // 紫乌·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫乌·香槟金
            Color.FromArgb(214, 208, 200),   // 紫乌·米灰
            Color.FromArgb(226, 214, 190),   // 紫乌·燕麦
            Color.FromArgb(232, 240, 244),   // 紫黛·月白
            Color.FromArgb(222, 230, 214),   // 紫黛·玉色
            Color.FromArgb(222, 214, 146),   // 紫黛·松花
            Color.FromArgb(214, 190, 206),   // 紫黛·藕荷
            Color.FromArgb(240, 196, 200),   // 紫黛·桃粉
            Color.FromArgb(248, 232, 178),   // 紫黛·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫黛·香槟金
            Color.FromArgb(214, 208, 200),   // 紫黛·米灰
            Color.FromArgb(226, 214, 190),   // 紫黛·燕麦
            Color.FromArgb(232, 240, 244),   // 紫雾·月白
            Color.FromArgb(222, 230, 214),   // 紫雾·玉色
            Color.FromArgb(222, 214, 146),   // 紫雾·松花
            Color.FromArgb(214, 190, 206),   // 紫雾·藕荷
            Color.FromArgb(240, 196, 200),   // 紫雾·桃粉
            Color.FromArgb(248, 232, 178),   // 紫雾·奶油黄
            Color.FromArgb(226, 200, 150),   // 紫雾·香槟金
            Color.FromArgb(214, 208, 200),   // 紫雾·米灰
            Color.FromArgb(226, 214, 190),   // 紫雾·燕麦
            Color.FromArgb(232, 240, 244),   // 琥珀·月白
            Color.FromArgb(222, 230, 214),   // 琥珀·玉色
            Color.FromArgb(222, 214, 146),   // 琥珀·松花
            Color.FromArgb(214, 190, 206),   // 琥珀·藕荷
            Color.FromArgb(240, 196, 200),   // 琥珀·桃粉
            Color.FromArgb(248, 232, 178),   // 琥珀·奶油黄
            Color.FromArgb(226, 200, 150),   // 琥珀·香槟金
            Color.FromArgb(214, 208, 200),   // 琥珀·米灰
            Color.FromArgb(226, 214, 190),   // 琥珀·燕麦
            Color.FromArgb(232, 240, 244),   // 姜黄·月白
            Color.FromArgb(222, 230, 214),   // 姜黄·玉色
            Color.FromArgb(222, 214, 146),   // 姜黄·松花
            Color.FromArgb(214, 190, 206),   // 姜黄·藕荷
            Color.FromArgb(240, 196, 200),   // 姜黄·桃粉
            Color.FromArgb(248, 232, 178),   // 姜黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 姜黄·香槟金
            Color.FromArgb(214, 208, 200),   // 姜黄·米灰
            Color.FromArgb(226, 214, 190),   // 姜黄·燕麦
            Color.FromArgb(232, 240, 244),   // 焦糖金·月白
            Color.FromArgb(222, 230, 214),   // 焦糖金·玉色
            Color.FromArgb(222, 214, 146),   // 焦糖金·松花
            Color.FromArgb(214, 190, 206),   // 焦糖金·藕荷
            Color.FromArgb(240, 196, 200),   // 焦糖金·桃粉
            Color.FromArgb(248, 232, 178),   // 焦糖金·奶油黄
            Color.FromArgb(226, 200, 150),   // 焦糖金·香槟金
            Color.FromArgb(214, 208, 200),   // 焦糖金·米灰
            Color.FromArgb(226, 214, 190),   // 焦糖金·燕麦
            Color.FromArgb(232, 240, 244),   // 南瓜橙·月白
            Color.FromArgb(222, 230, 214),   // 南瓜橙·玉色
            Color.FromArgb(222, 214, 146),   // 南瓜橙·松花
            Color.FromArgb(214, 190, 206),   // 南瓜橙·藕荷
            Color.FromArgb(240, 196, 200),   // 南瓜橙·桃粉
            Color.FromArgb(248, 232, 178),   // 南瓜橙·奶油黄
            Color.FromArgb(226, 200, 150),   // 南瓜橙·香槟金
            Color.FromArgb(214, 208, 200),   // 南瓜橙·米灰
            Color.FromArgb(226, 214, 190),   // 南瓜橙·燕麦
            Color.FromArgb(232, 240, 244),   // 琥珀橙·月白
            Color.FromArgb(222, 230, 214),   // 琥珀橙·玉色
            Color.FromArgb(222, 214, 146),   // 琥珀橙·松花
            Color.FromArgb(214, 190, 206),   // 琥珀橙·藕荷
            Color.FromArgb(240, 196, 200),   // 琥珀橙·桃粉
            Color.FromArgb(248, 232, 178),   // 琥珀橙·奶油黄
            Color.FromArgb(226, 200, 150),   // 琥珀橙·香槟金
            Color.FromArgb(214, 208, 200),   // 琥珀橙·米灰
            Color.FromArgb(226, 214, 190),   // 琥珀橙·燕麦
            Color.FromArgb(232, 240, 244),   // 杏橘·月白
            Color.FromArgb(222, 230, 214),   // 杏橘·玉色
            Color.FromArgb(222, 214, 146),   // 杏橘·松花
            Color.FromArgb(214, 190, 206),   // 杏橘·藕荷
            Color.FromArgb(240, 196, 200),   // 杏橘·桃粉
            Color.FromArgb(248, 232, 178),   // 杏橘·奶油黄
            Color.FromArgb(226, 200, 150),   // 杏橘·香槟金
            Color.FromArgb(214, 208, 200),   // 杏橘·米灰
            Color.FromArgb(226, 214, 190),   // 杏橘·燕麦
            Color.FromArgb(232, 240, 244),   // 银杏金·月白
            Color.FromArgb(222, 230, 214),   // 银杏金·玉色
            Color.FromArgb(222, 214, 146),   // 银杏金·松花
            Color.FromArgb(214, 190, 206),   // 银杏金·藕荷
            Color.FromArgb(240, 196, 200),   // 银杏金·桃粉
            Color.FromArgb(248, 232, 178),   // 银杏金·奶油黄
            Color.FromArgb(226, 200, 150),   // 银杏金·香槟金
            Color.FromArgb(214, 208, 200),   // 银杏金·米灰
            Color.FromArgb(226, 214, 190),   // 银杏金·燕麦
            Color.FromArgb(232, 240, 244),   // 柠檬黄·月白
            Color.FromArgb(222, 230, 214),   // 柠檬黄·玉色
            Color.FromArgb(222, 214, 146),   // 柠檬黄·松花
            Color.FromArgb(214, 190, 206),   // 柠檬黄·藕荷
            Color.FromArgb(240, 196, 200),   // 柠檬黄·桃粉
            Color.FromArgb(248, 232, 178),   // 柠檬黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 柠檬黄·香槟金
            Color.FromArgb(214, 208, 200),   // 柠檬黄·米灰
            Color.FromArgb(226, 214, 190),   // 柠檬黄·燕麦
            Color.FromArgb(232, 240, 244),   // 麦穗·月白
            Color.FromArgb(222, 230, 214),   // 麦穗·玉色
            Color.FromArgb(222, 214, 146),   // 麦穗·松花
            Color.FromArgb(214, 190, 206),   // 麦穗·藕荷
            Color.FromArgb(240, 196, 200),   // 麦穗·桃粉
            Color.FromArgb(248, 232, 178),   // 麦穗·奶油黄
            Color.FromArgb(226, 200, 150),   // 麦穗·香槟金
            Color.FromArgb(214, 208, 200),   // 麦穗·米灰
            Color.FromArgb(226, 214, 190),   // 麦穗·燕麦
            Color.FromArgb(232, 240, 244),   // 蜜橘·月白
            Color.FromArgb(222, 230, 214),   // 蜜橘·玉色
            Color.FromArgb(222, 214, 146),   // 蜜橘·松花
            Color.FromArgb(214, 190, 206),   // 蜜橘·藕荷
            Color.FromArgb(240, 196, 200),   // 蜜橘·桃粉
            Color.FromArgb(248, 232, 178),   // 蜜橘·奶油黄
            Color.FromArgb(226, 200, 150),   // 蜜橘·香槟金
            Color.FromArgb(214, 208, 200),   // 蜜橘·米灰
            Color.FromArgb(226, 214, 190),   // 蜜橘·燕麦
            Color.FromArgb(232, 240, 244),   // 秋葵黄·月白
            Color.FromArgb(222, 230, 214),   // 秋葵黄·玉色
            Color.FromArgb(222, 214, 146),   // 秋葵黄·松花
            Color.FromArgb(214, 190, 206),   // 秋葵黄·藕荷
            Color.FromArgb(240, 196, 200),   // 秋葵黄·桃粉
            Color.FromArgb(248, 232, 178),   // 秋葵黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 秋葵黄·香槟金
            Color.FromArgb(214, 208, 200),   // 秋葵黄·米灰
            Color.FromArgb(226, 214, 190),   // 秋葵黄·燕麦
            Color.FromArgb(232, 240, 244),   // 金桂·月白
            Color.FromArgb(222, 230, 214),   // 金桂·玉色
            Color.FromArgb(222, 214, 146),   // 金桂·松花
            Color.FromArgb(214, 190, 206),   // 金桂·藕荷
            Color.FromArgb(240, 196, 200),   // 金桂·桃粉
            Color.FromArgb(248, 232, 178),   // 金桂·奶油黄
            Color.FromArgb(226, 200, 150),   // 金桂·香槟金
            Color.FromArgb(214, 208, 200),   // 金桂·米灰
            Color.FromArgb(226, 214, 190),   // 金桂·燕麦
            Color.FromArgb(232, 240, 244),   // 鹅黄·月白
            Color.FromArgb(222, 230, 214),   // 鹅黄·玉色
            Color.FromArgb(222, 214, 146),   // 鹅黄·松花
            Color.FromArgb(214, 190, 206),   // 鹅黄·藕荷
            Color.FromArgb(240, 196, 200),   // 鹅黄·桃粉
            Color.FromArgb(248, 232, 178),   // 鹅黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 鹅黄·香槟金
            Color.FromArgb(214, 208, 200),   // 鹅黄·米灰
            Color.FromArgb(226, 214, 190),   // 鹅黄·燕麦
            Color.FromArgb(232, 240, 244),   // 藤黄·月白
            Color.FromArgb(222, 230, 214),   // 藤黄·玉色
            Color.FromArgb(222, 214, 146),   // 藤黄·松花
            Color.FromArgb(214, 190, 206),   // 藤黄·藕荷
            Color.FromArgb(240, 196, 200),   // 藤黄·桃粉
            Color.FromArgb(248, 232, 178),   // 藤黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 藤黄·香槟金
            Color.FromArgb(214, 208, 200),   // 藤黄·米灰
            Color.FromArgb(226, 214, 190),   // 藤黄·燕麦
            Color.FromArgb(232, 240, 244),   // 橙黄·月白
            Color.FromArgb(222, 230, 214),   // 橙黄·玉色
            Color.FromArgb(222, 214, 146),   // 橙黄·松花
            Color.FromArgb(214, 190, 206),   // 橙黄·藕荷
            Color.FromArgb(240, 196, 200),   // 橙黄·桃粉
            Color.FromArgb(248, 232, 178),   // 橙黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 橙黄·香槟金
            Color.FromArgb(214, 208, 200),   // 橙黄·米灰
            Color.FromArgb(226, 214, 190),   // 橙黄·燕麦
            Color.FromArgb(232, 240, 244),   // 橘黄·月白
            Color.FromArgb(222, 230, 214),   // 橘黄·玉色
            Color.FromArgb(222, 214, 146),   // 橘黄·松花
            Color.FromArgb(214, 190, 206),   // 橘黄·藕荷
            Color.FromArgb(240, 196, 200),   // 橘黄·桃粉
            Color.FromArgb(248, 232, 178),   // 橘黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 橘黄·香槟金
            Color.FromArgb(214, 208, 200),   // 橘黄·米灰
            Color.FromArgb(226, 214, 190),   // 橘黄·燕麦
            Color.FromArgb(232, 240, 244),   // 杏黄·月白
            Color.FromArgb(222, 230, 214),   // 杏黄·玉色
            Color.FromArgb(222, 214, 146),   // 杏黄·松花
            Color.FromArgb(214, 190, 206),   // 杏黄·藕荷
            Color.FromArgb(240, 196, 200),   // 杏黄·桃粉
            Color.FromArgb(248, 232, 178),   // 杏黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 杏黄·香槟金
            Color.FromArgb(214, 208, 200),   // 杏黄·米灰
            Color.FromArgb(226, 214, 190),   // 杏黄·燕麦
            Color.FromArgb(232, 240, 244),   // 土黄·月白
            Color.FromArgb(222, 230, 214),   // 土黄·玉色
            Color.FromArgb(222, 214, 146),   // 土黄·松花
            Color.FromArgb(214, 190, 206),   // 土黄·藕荷
            Color.FromArgb(240, 196, 200),   // 土黄·桃粉
            Color.FromArgb(248, 232, 178),   // 土黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 土黄·香槟金
            Color.FromArgb(214, 208, 200),   // 土黄·米灰
            Color.FromArgb(226, 214, 190),   // 土黄·燕麦
            Color.FromArgb(232, 240, 244),   // 沙金·月白
            Color.FromArgb(222, 230, 214),   // 沙金·玉色
            Color.FromArgb(222, 214, 146),   // 沙金·松花
            Color.FromArgb(214, 190, 206),   // 沙金·藕荷
            Color.FromArgb(240, 196, 200),   // 沙金·桃粉
            Color.FromArgb(248, 232, 178),   // 沙金·奶油黄
            Color.FromArgb(226, 200, 150),   // 沙金·香槟金
            Color.FromArgb(214, 208, 200),   // 沙金·米灰
            Color.FromArgb(226, 214, 190),   // 沙金·燕麦
            Color.FromArgb(232, 240, 244),   // 铜金·月白
            Color.FromArgb(222, 230, 214),   // 铜金·玉色
            Color.FromArgb(222, 214, 146),   // 铜金·松花
            Color.FromArgb(214, 190, 206),   // 铜金·藕荷
            Color.FromArgb(240, 196, 200),   // 铜金·桃粉
            Color.FromArgb(248, 232, 178),   // 铜金·奶油黄
            Color.FromArgb(226, 200, 150),   // 铜金·香槟金
            Color.FromArgb(214, 208, 200),   // 铜金·米灰
            Color.FromArgb(226, 214, 190),   // 铜金·燕麦
            Color.FromArgb(232, 240, 244),   // 蜜黄·月白
            Color.FromArgb(222, 230, 214),   // 蜜黄·玉色
            Color.FromArgb(222, 214, 146),   // 蜜黄·松花
            Color.FromArgb(214, 190, 206),   // 蜜黄·藕荷
            Color.FromArgb(240, 196, 200),   // 蜜黄·桃粉
            Color.FromArgb(248, 232, 178),   // 蜜黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 蜜黄·香槟金
            Color.FromArgb(214, 208, 200),   // 蜜黄·米灰
            Color.FromArgb(226, 214, 190),   // 蜜黄·燕麦
            Color.FromArgb(232, 240, 244),   // 橘红·月白
            Color.FromArgb(222, 230, 214),   // 橘红·玉色
            Color.FromArgb(222, 214, 146),   // 橘红·松花
            Color.FromArgb(214, 190, 206),   // 橘红·藕荷
            Color.FromArgb(240, 196, 200),   // 橘红·桃粉
            Color.FromArgb(248, 232, 178),   // 橘红·奶油黄
            Color.FromArgb(226, 200, 150),   // 橘红·香槟金
            Color.FromArgb(214, 208, 200),   // 橘红·米灰
            Color.FromArgb(226, 214, 190),   // 橘红·燕麦
            Color.FromArgb(232, 240, 244),   // 落日橙·月白
            Color.FromArgb(222, 230, 214),   // 落日橙·玉色
            Color.FromArgb(222, 214, 146),   // 落日橙·松花
            Color.FromArgb(214, 190, 206),   // 落日橙·藕荷
            Color.FromArgb(240, 196, 200),   // 落日橙·桃粉
            Color.FromArgb(248, 232, 178),   // 落日橙·奶油黄
            Color.FromArgb(226, 200, 150),   // 落日橙·香槟金
            Color.FromArgb(214, 208, 200),   // 落日橙·米灰
            Color.FromArgb(226, 214, 190),   // 落日橙·燕麦
            Color.FromArgb(232, 240, 244),   // 蜜橙·月白
            Color.FromArgb(222, 230, 214),   // 蜜橙·玉色
            Color.FromArgb(222, 214, 146),   // 蜜橙·松花
            Color.FromArgb(214, 190, 206),   // 蜜橙·藕荷
            Color.FromArgb(240, 196, 200),   // 蜜橙·桃粉
            Color.FromArgb(248, 232, 178),   // 蜜橙·奶油黄
            Color.FromArgb(226, 200, 150),   // 蜜橙·香槟金
            Color.FromArgb(214, 208, 200),   // 蜜橙·米灰
            Color.FromArgb(226, 214, 190),   // 蜜橙·燕麦
            Color.FromArgb(232, 240, 244),   // 稻黄·月白
            Color.FromArgb(222, 230, 214),   // 稻黄·玉色
            Color.FromArgb(222, 214, 146),   // 稻黄·松花
            Color.FromArgb(214, 190, 206),   // 稻黄·藕荷
            Color.FromArgb(240, 196, 200),   // 稻黄·桃粉
            Color.FromArgb(248, 232, 178),   // 稻黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 稻黄·香槟金
            Color.FromArgb(214, 208, 200),   // 稻黄·米灰
            Color.FromArgb(226, 214, 190),   // 稻黄·燕麦
            Color.FromArgb(232, 240, 244),   // 苇黄·月白
            Color.FromArgb(222, 230, 214),   // 苇黄·玉色
            Color.FromArgb(222, 214, 146),   // 苇黄·松花
            Color.FromArgb(214, 190, 206),   // 苇黄·藕荷
            Color.FromArgb(240, 196, 200),   // 苇黄·桃粉
            Color.FromArgb(248, 232, 178),   // 苇黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 苇黄·香槟金
            Color.FromArgb(214, 208, 200),   // 苇黄·米灰
            Color.FromArgb(226, 214, 190),   // 苇黄·燕麦
            Color.FromArgb(232, 240, 244),   // 秋香·月白
            Color.FromArgb(222, 230, 214),   // 秋香·玉色
            Color.FromArgb(222, 214, 146),   // 秋香·松花
            Color.FromArgb(214, 190, 206),   // 秋香·藕荷
            Color.FromArgb(240, 196, 200),   // 秋香·桃粉
            Color.FromArgb(248, 232, 178),   // 秋香·奶油黄
            Color.FromArgb(226, 200, 150),   // 秋香·香槟金
            Color.FromArgb(214, 208, 200),   // 秋香·米灰
            Color.FromArgb(226, 214, 190),   // 秋香·燕麦
            Color.FromArgb(232, 240, 244),   // 金棕·月白
            Color.FromArgb(222, 230, 214),   // 金棕·玉色
            Color.FromArgb(222, 214, 146),   // 金棕·松花
            Color.FromArgb(214, 190, 206),   // 金棕·藕荷
            Color.FromArgb(240, 196, 200),   // 金棕·桃粉
            Color.FromArgb(248, 232, 178),   // 金棕·奶油黄
            Color.FromArgb(226, 200, 150),   // 金棕·香槟金
            Color.FromArgb(214, 208, 200),   // 金棕·米灰
            Color.FromArgb(226, 214, 190),   // 金棕·燕麦
            Color.FromArgb(232, 240, 244),   // 赭黄·月白
            Color.FromArgb(222, 230, 214),   // 赭黄·玉色
            Color.FromArgb(222, 214, 146),   // 赭黄·松花
            Color.FromArgb(214, 190, 206),   // 赭黄·藕荷
            Color.FromArgb(240, 196, 200),   // 赭黄·桃粉
            Color.FromArgb(248, 232, 178),   // 赭黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 赭黄·香槟金
            Color.FromArgb(214, 208, 200),   // 赭黄·米灰
            Color.FromArgb(226, 214, 190),   // 赭黄·燕麦
            Color.FromArgb(232, 240, 244),   // 米黄·月白
            Color.FromArgb(222, 230, 214),   // 米黄·玉色
            Color.FromArgb(222, 214, 146),   // 米黄·松花
            Color.FromArgb(214, 190, 206),   // 米黄·藕荷
            Color.FromArgb(240, 196, 200),   // 米黄·桃粉
            Color.FromArgb(248, 232, 178),   // 米黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 米黄·香槟金
            Color.FromArgb(214, 208, 200),   // 米黄·米灰
            Color.FromArgb(226, 214, 190),   // 米黄·燕麦
            Color.FromArgb(232, 240, 244),   // 象牙·月白
            Color.FromArgb(222, 230, 214),   // 象牙·玉色
            Color.FromArgb(222, 214, 146),   // 象牙·松花
            Color.FromArgb(214, 190, 206),   // 象牙·藕荷
            Color.FromArgb(240, 196, 200),   // 象牙·桃粉
            Color.FromArgb(248, 232, 178),   // 象牙·奶油黄
            Color.FromArgb(226, 200, 150),   // 象牙·香槟金
            Color.FromArgb(214, 208, 200),   // 象牙·米灰
            Color.FromArgb(226, 214, 190),   // 象牙·燕麦
            Color.FromArgb(232, 240, 244),   // 香槟·月白
            Color.FromArgb(222, 230, 214),   // 香槟·玉色
            Color.FromArgb(222, 214, 146),   // 香槟·松花
            Color.FromArgb(214, 190, 206),   // 香槟·藕荷
            Color.FromArgb(240, 196, 200),   // 香槟·桃粉
            Color.FromArgb(248, 232, 178),   // 香槟·奶油黄
            Color.FromArgb(226, 200, 150),   // 香槟·香槟金
            Color.FromArgb(214, 208, 200),   // 香槟·米灰
            Color.FromArgb(226, 214, 190),   // 香槟·燕麦
            Color.FromArgb(232, 240, 244),   // 蜜金·月白
            Color.FromArgb(222, 230, 214),   // 蜜金·玉色
            Color.FromArgb(222, 214, 146),   // 蜜金·松花
            Color.FromArgb(214, 190, 206),   // 蜜金·藕荷
            Color.FromArgb(240, 196, 200),   // 蜜金·桃粉
            Color.FromArgb(248, 232, 178),   // 蜜金·奶油黄
            Color.FromArgb(226, 200, 150),   // 蜜金·香槟金
            Color.FromArgb(214, 208, 200),   // 蜜金·米灰
            Color.FromArgb(226, 214, 190),   // 蜜金·燕麦
            Color.FromArgb(232, 240, 244),   // 稻金·月白
            Color.FromArgb(222, 230, 214),   // 稻金·玉色
            Color.FromArgb(222, 214, 146),   // 稻金·松花
            Color.FromArgb(214, 190, 206),   // 稻金·藕荷
            Color.FromArgb(240, 196, 200),   // 稻金·桃粉
            Color.FromArgb(248, 232, 178),   // 稻金·奶油黄
            Color.FromArgb(226, 200, 150),   // 稻金·香槟金
            Color.FromArgb(214, 208, 200),   // 稻金·米灰
            Color.FromArgb(226, 214, 190),   // 稻金·燕麦
            Color.FromArgb(232, 240, 244),   // 沙黄·月白
            Color.FromArgb(222, 230, 214),   // 沙黄·玉色
            Color.FromArgb(222, 214, 146),   // 沙黄·松花
            Color.FromArgb(214, 190, 206),   // 沙黄·藕荷
            Color.FromArgb(240, 196, 200),   // 沙黄·桃粉
            Color.FromArgb(248, 232, 178),   // 沙黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 沙黄·香槟金
            Color.FromArgb(214, 208, 200),   // 沙黄·米灰
            Color.FromArgb(226, 214, 190),   // 沙黄·燕麦
            Color.FromArgb(232, 240, 244),   // 焦黄·月白
            Color.FromArgb(222, 230, 214),   // 焦黄·玉色
            Color.FromArgb(222, 214, 146),   // 焦黄·松花
            Color.FromArgb(214, 190, 206),   // 焦黄·藕荷
            Color.FromArgb(240, 196, 200),   // 焦黄·桃粉
            Color.FromArgb(248, 232, 178),   // 焦黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 焦黄·香槟金
            Color.FromArgb(214, 208, 200),   // 焦黄·米灰
            Color.FromArgb(226, 214, 190),   // 焦黄·燕麦
            Color.FromArgb(232, 240, 244),   // 秋黄·月白
            Color.FromArgb(222, 230, 214),   // 秋黄·玉色
            Color.FromArgb(222, 214, 146),   // 秋黄·松花
            Color.FromArgb(214, 190, 206),   // 秋黄·藕荷
            Color.FromArgb(240, 196, 200),   // 秋黄·桃粉
            Color.FromArgb(248, 232, 178),   // 秋黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 秋黄·香槟金
            Color.FromArgb(214, 208, 200),   // 秋黄·米灰
            Color.FromArgb(226, 214, 190),   // 秋黄·燕麦
            Color.FromArgb(232, 240, 244),   // 橙红·月白
            Color.FromArgb(222, 230, 214),   // 橙红·玉色
            Color.FromArgb(222, 214, 146),   // 橙红·松花
            Color.FromArgb(214, 190, 206),   // 橙红·藕荷
            Color.FromArgb(240, 196, 200),   // 橙红·桃粉
            Color.FromArgb(248, 232, 178),   // 橙红·奶油黄
            Color.FromArgb(226, 200, 150),   // 橙红·香槟金
            Color.FromArgb(214, 208, 200),   // 橙红·米灰
            Color.FromArgb(226, 214, 190),   // 橙红·燕麦
            Color.FromArgb(232, 240, 244),   // 橘橙·月白
            Color.FromArgb(222, 230, 214),   // 橘橙·玉色
            Color.FromArgb(222, 214, 146),   // 橘橙·松花
            Color.FromArgb(214, 190, 206),   // 橘橙·藕荷
            Color.FromArgb(240, 196, 200),   // 橘橙·桃粉
            Color.FromArgb(248, 232, 178),   // 橘橙·奶油黄
            Color.FromArgb(226, 200, 150),   // 橘橙·香槟金
            Color.FromArgb(214, 208, 200),   // 橘橙·米灰
            Color.FromArgb(226, 214, 190),   // 橘橙·燕麦
            Color.FromArgb(232, 240, 244),   // 金橘·月白
            Color.FromArgb(222, 230, 214),   // 金橘·玉色
            Color.FromArgb(222, 214, 146),   // 金橘·松花
            Color.FromArgb(214, 190, 206),   // 金橘·藕荷
            Color.FromArgb(240, 196, 200),   // 金橘·桃粉
            Color.FromArgb(248, 232, 178),   // 金橘·奶油黄
            Color.FromArgb(226, 200, 150),   // 金橘·香槟金
            Color.FromArgb(214, 208, 200),   // 金橘·米灰
            Color.FromArgb(226, 214, 190),   // 金橘·燕麦
            Color.FromArgb(232, 240, 244),   // 琥珀黄·月白
            Color.FromArgb(222, 230, 214),   // 琥珀黄·玉色
            Color.FromArgb(222, 214, 146),   // 琥珀黄·松花
            Color.FromArgb(214, 190, 206),   // 琥珀黄·藕荷
            Color.FromArgb(240, 196, 200),   // 琥珀黄·桃粉
            Color.FromArgb(248, 232, 178),   // 琥珀黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 琥珀黄·香槟金
            Color.FromArgb(214, 208, 200),   // 琥珀黄·米灰
            Color.FromArgb(226, 214, 190),   // 琥珀黄·燕麦
            Color.FromArgb(232, 240, 244),   // 麦黄·月白
            Color.FromArgb(222, 230, 214),   // 麦黄·玉色
            Color.FromArgb(222, 214, 146),   // 麦黄·松花
            Color.FromArgb(214, 190, 206),   // 麦黄·藕荷
            Color.FromArgb(240, 196, 200),   // 麦黄·桃粉
            Color.FromArgb(248, 232, 178),   // 麦黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 麦黄·香槟金
            Color.FromArgb(214, 208, 200),   // 麦黄·米灰
            Color.FromArgb(226, 214, 190),   // 麦黄·燕麦
            Color.FromArgb(232, 240, 244),   // 蜜柑·月白
            Color.FromArgb(222, 230, 214),   // 蜜柑·玉色
            Color.FromArgb(222, 214, 146),   // 蜜柑·松花
            Color.FromArgb(214, 190, 206),   // 蜜柑·藕荷
            Color.FromArgb(240, 196, 200),   // 蜜柑·桃粉
            Color.FromArgb(248, 232, 178),   // 蜜柑·奶油黄
            Color.FromArgb(226, 200, 150),   // 蜜柑·香槟金
            Color.FromArgb(214, 208, 200),   // 蜜柑·米灰
            Color.FromArgb(226, 214, 190),   // 蜜柑·燕麦
            Color.FromArgb(232, 240, 244),   // 落日金·月白
            Color.FromArgb(222, 230, 214),   // 落日金·玉色
            Color.FromArgb(222, 214, 146),   // 落日金·松花
            Color.FromArgb(214, 190, 206),   // 落日金·藕荷
            Color.FromArgb(240, 196, 200),   // 落日金·桃粉
            Color.FromArgb(248, 232, 178),   // 落日金·奶油黄
            Color.FromArgb(226, 200, 150),   // 落日金·香槟金
            Color.FromArgb(214, 208, 200),   // 落日金·米灰
            Color.FromArgb(226, 214, 190),   // 落日金·燕麦
            Color.FromArgb(232, 240, 244),   // 赭金·月白
            Color.FromArgb(222, 230, 214),   // 赭金·玉色
            Color.FromArgb(222, 214, 146),   // 赭金·松花
            Color.FromArgb(214, 190, 206),   // 赭金·藕荷
            Color.FromArgb(240, 196, 200),   // 赭金·桃粉
            Color.FromArgb(248, 232, 178),   // 赭金·奶油黄
            Color.FromArgb(226, 200, 150),   // 赭金·香槟金
            Color.FromArgb(214, 208, 200),   // 赭金·米灰
            Color.FromArgb(226, 214, 190),   // 赭金·燕麦
            Color.FromArgb(232, 240, 244),   // 铜黄·月白
            Color.FromArgb(222, 230, 214),   // 铜黄·玉色
            Color.FromArgb(222, 214, 146),   // 铜黄·松花
            Color.FromArgb(214, 190, 206),   // 铜黄·藕荷
            Color.FromArgb(240, 196, 200),   // 铜黄·桃粉
            Color.FromArgb(248, 232, 178),   // 铜黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 铜黄·香槟金
            Color.FromArgb(214, 208, 200),   // 铜黄·米灰
            Color.FromArgb(226, 214, 190),   // 铜黄·燕麦
            Color.FromArgb(232, 240, 244),   // 玄色·月白
            Color.FromArgb(222, 230, 214),   // 玄色·玉色
            Color.FromArgb(222, 214, 146),   // 玄色·松花
            Color.FromArgb(214, 190, 206),   // 玄色·藕荷
            Color.FromArgb(240, 196, 200),   // 玄色·桃粉
            Color.FromArgb(248, 232, 178),   // 玄色·奶油黄
            Color.FromArgb(226, 200, 150),   // 玄色·香槟金
            Color.FromArgb(214, 208, 200),   // 玄色·米灰
            Color.FromArgb(226, 214, 190),   // 玄色·燕麦
            Color.FromArgb(232, 240, 244),   // 栗壳棕·月白
            Color.FromArgb(222, 230, 214),   // 栗壳棕·玉色
            Color.FromArgb(222, 214, 146),   // 栗壳棕·松花
            Color.FromArgb(214, 190, 206),   // 栗壳棕·藕荷
            Color.FromArgb(240, 196, 200),   // 栗壳棕·桃粉
            Color.FromArgb(248, 232, 178),   // 栗壳棕·奶油黄
            Color.FromArgb(226, 200, 150),   // 栗壳棕·香槟金
            Color.FromArgb(214, 208, 200),   // 栗壳棕·米灰
            Color.FromArgb(226, 214, 190),   // 栗壳棕·燕麦
            Color.FromArgb(232, 240, 244),   // 铁灰·月白
            Color.FromArgb(222, 230, 214),   // 铁灰·玉色
            Color.FromArgb(222, 214, 146),   // 铁灰·松花
            Color.FromArgb(214, 190, 206),   // 铁灰·藕荷
            Color.FromArgb(240, 196, 200),   // 铁灰·桃粉
            Color.FromArgb(248, 232, 178),   // 铁灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 铁灰·香槟金
            Color.FromArgb(214, 208, 200),   // 铁灰·米灰
            Color.FromArgb(226, 214, 190),   // 铁灰·燕麦
            Color.FromArgb(232, 240, 244),   // 黛蓝·月白
            Color.FromArgb(222, 230, 214),   // 黛蓝·玉色
            Color.FromArgb(222, 214, 146),   // 黛蓝·松花
            Color.FromArgb(214, 190, 206),   // 黛蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 黛蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 黛蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 黛蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 黛蓝·米灰
            Color.FromArgb(226, 214, 190),   // 黛蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 石墨·月白
            Color.FromArgb(222, 230, 214),   // 石墨·玉色
            Color.FromArgb(222, 214, 146),   // 石墨·松花
            Color.FromArgb(214, 190, 206),   // 石墨·藕荷
            Color.FromArgb(240, 196, 200),   // 石墨·桃粉
            Color.FromArgb(248, 232, 178),   // 石墨·奶油黄
            Color.FromArgb(226, 200, 150),   // 石墨·香槟金
            Color.FromArgb(214, 208, 200),   // 石墨·米灰
            Color.FromArgb(226, 214, 190),   // 石墨·燕麦
            Color.FromArgb(232, 240, 244),   // 驼褐·月白
            Color.FromArgb(222, 230, 214),   // 驼褐·玉色
            Color.FromArgb(222, 214, 146),   // 驼褐·松花
            Color.FromArgb(214, 190, 206),   // 驼褐·藕荷
            Color.FromArgb(240, 196, 200),   // 驼褐·桃粉
            Color.FromArgb(248, 232, 178),   // 驼褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 驼褐·香槟金
            Color.FromArgb(214, 208, 200),   // 驼褐·米灰
            Color.FromArgb(226, 214, 190),   // 驼褐·燕麦
            Color.FromArgb(232, 240, 244),   // 乌木·月白
            Color.FromArgb(222, 230, 214),   // 乌木·玉色
            Color.FromArgb(222, 214, 146),   // 乌木·松花
            Color.FromArgb(214, 190, 206),   // 乌木·藕荷
            Color.FromArgb(240, 196, 200),   // 乌木·桃粉
            Color.FromArgb(248, 232, 178),   // 乌木·奶油黄
            Color.FromArgb(226, 200, 150),   // 乌木·香槟金
            Color.FromArgb(214, 208, 200),   // 乌木·米灰
            Color.FromArgb(226, 214, 190),   // 乌木·燕麦
            Color.FromArgb(232, 240, 244),   // 霜雪蓝灰·月白
            Color.FromArgb(222, 230, 214),   // 霜雪蓝灰·玉色
            Color.FromArgb(222, 214, 146),   // 霜雪蓝灰·松花
            Color.FromArgb(214, 190, 206),   // 霜雪蓝灰·藕荷
            Color.FromArgb(240, 196, 200),   // 霜雪蓝灰·桃粉
            Color.FromArgb(248, 232, 178),   // 霜雪蓝灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 霜雪蓝灰·香槟金
            Color.FromArgb(214, 208, 200),   // 霜雪蓝灰·米灰
            Color.FromArgb(226, 214, 190),   // 霜雪蓝灰·燕麦
            Color.FromArgb(232, 240, 244),   // 米灰·月白
            Color.FromArgb(222, 230, 214),   // 米灰·玉色
            Color.FromArgb(222, 214, 146),   // 米灰·松花
            Color.FromArgb(214, 190, 206),   // 米灰·藕荷
            Color.FromArgb(240, 196, 200),   // 米灰·桃粉
            Color.FromArgb(248, 232, 178),   // 米灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 米灰·香槟金
            Color.FromArgb(214, 208, 200),   // 米灰·米灰
            Color.FromArgb(226, 214, 190),   // 米灰·燕麦
            Color.FromArgb(232, 240, 244),   // 燕麦·月白
            Color.FromArgb(222, 230, 214),   // 燕麦·玉色
            Color.FromArgb(222, 214, 146),   // 燕麦·松花
            Color.FromArgb(214, 190, 206),   // 燕麦·藕荷
            Color.FromArgb(240, 196, 200),   // 燕麦·桃粉
            Color.FromArgb(248, 232, 178),   // 燕麦·奶油黄
            Color.FromArgb(226, 200, 150),   // 燕麦·香槟金
            Color.FromArgb(214, 208, 200),   // 燕麦·米灰
            Color.FromArgb(226, 214, 190),   // 燕麦·燕麦
            Color.FromArgb(232, 240, 244),   // 赭石·月白
            Color.FromArgb(222, 230, 214),   // 赭石·玉色
            Color.FromArgb(222, 214, 146),   // 赭石·松花
            Color.FromArgb(214, 190, 206),   // 赭石·藕荷
            Color.FromArgb(240, 196, 200),   // 赭石·桃粉
            Color.FromArgb(248, 232, 178),   // 赭石·奶油黄
            Color.FromArgb(226, 200, 150),   // 赭石·香槟金
            Color.FromArgb(214, 208, 200),   // 赭石·米灰
            Color.FromArgb(226, 214, 190),   // 赭石·燕麦
            Color.FromArgb(232, 240, 244),   // 焦糖·月白
            Color.FromArgb(222, 230, 214),   // 焦糖·玉色
            Color.FromArgb(222, 214, 146),   // 焦糖·松花
            Color.FromArgb(214, 190, 206),   // 焦糖·藕荷
            Color.FromArgb(240, 196, 200),   // 焦糖·桃粉
            Color.FromArgb(248, 232, 178),   // 焦糖·奶油黄
            Color.FromArgb(226, 200, 150),   // 焦糖·香槟金
            Color.FromArgb(214, 208, 200),   // 焦糖·米灰
            Color.FromArgb(226, 214, 190),   // 焦糖·燕麦
            Color.FromArgb(232, 240, 244),   // 驼色·月白
            Color.FromArgb(222, 230, 214),   // 驼色·玉色
            Color.FromArgb(222, 214, 146),   // 驼色·松花
            Color.FromArgb(214, 190, 206),   // 驼色·藕荷
            Color.FromArgb(240, 196, 200),   // 驼色·桃粉
            Color.FromArgb(248, 232, 178),   // 驼色·奶油黄
            Color.FromArgb(226, 200, 150),   // 驼色·香槟金
            Color.FromArgb(214, 208, 200),   // 驼色·米灰
            Color.FromArgb(226, 214, 190),   // 驼色·燕麦
            Color.FromArgb(232, 240, 244),   // 岩石灰·月白
            Color.FromArgb(222, 230, 214),   // 岩石灰·玉色
            Color.FromArgb(222, 214, 146),   // 岩石灰·松花
            Color.FromArgb(214, 190, 206),   // 岩石灰·藕荷
            Color.FromArgb(240, 196, 200),   // 岩石灰·桃粉
            Color.FromArgb(248, 232, 178),   // 岩石灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 岩石灰·香槟金
            Color.FromArgb(214, 208, 200),   // 岩石灰·米灰
            Color.FromArgb(226, 214, 190),   // 岩石灰·燕麦
            Color.FromArgb(232, 240, 244),   // 橄榄褐·月白
            Color.FromArgb(222, 230, 214),   // 橄榄褐·玉色
            Color.FromArgb(222, 214, 146),   // 橄榄褐·松花
            Color.FromArgb(214, 190, 206),   // 橄榄褐·藕荷
            Color.FromArgb(240, 196, 200),   // 橄榄褐·桃粉
            Color.FromArgb(248, 232, 178),   // 橄榄褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 橄榄褐·香槟金
            Color.FromArgb(214, 208, 200),   // 橄榄褐·米灰
            Color.FromArgb(226, 214, 190),   // 橄榄褐·燕麦
            Color.FromArgb(232, 240, 244),   // 陶土·月白
            Color.FromArgb(222, 230, 214),   // 陶土·玉色
            Color.FromArgb(222, 214, 146),   // 陶土·松花
            Color.FromArgb(214, 190, 206),   // 陶土·藕荷
            Color.FromArgb(240, 196, 200),   // 陶土·桃粉
            Color.FromArgb(248, 232, 178),   // 陶土·奶油黄
            Color.FromArgb(226, 200, 150),   // 陶土·香槟金
            Color.FromArgb(214, 208, 200),   // 陶土·米灰
            Color.FromArgb(226, 214, 190),   // 陶土·燕麦
            Color.FromArgb(232, 240, 244),   // 烟灰·月白
            Color.FromArgb(222, 230, 214),   // 烟灰·玉色
            Color.FromArgb(222, 214, 146),   // 烟灰·松花
            Color.FromArgb(214, 190, 206),   // 烟灰·藕荷
            Color.FromArgb(240, 196, 200),   // 烟灰·桃粉
            Color.FromArgb(248, 232, 178),   // 烟灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 烟灰·香槟金
            Color.FromArgb(214, 208, 200),   // 烟灰·米灰
            Color.FromArgb(226, 214, 190),   // 烟灰·燕麦
            Color.FromArgb(232, 240, 244),   // 银灰·月白
            Color.FromArgb(222, 230, 214),   // 银灰·玉色
            Color.FromArgb(222, 214, 146),   // 银灰·松花
            Color.FromArgb(214, 190, 206),   // 银灰·藕荷
            Color.FromArgb(240, 196, 200),   // 银灰·桃粉
            Color.FromArgb(248, 232, 178),   // 银灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 银灰·香槟金
            Color.FromArgb(214, 208, 200),   // 银灰·米灰
            Color.FromArgb(226, 214, 190),   // 银灰·燕麦
            Color.FromArgb(232, 240, 244),   // 铅灰·月白
            Color.FromArgb(222, 230, 214),   // 铅灰·玉色
            Color.FromArgb(222, 214, 146),   // 铅灰·松花
            Color.FromArgb(214, 190, 206),   // 铅灰·藕荷
            Color.FromArgb(240, 196, 200),   // 铅灰·桃粉
            Color.FromArgb(248, 232, 178),   // 铅灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 铅灰·香槟金
            Color.FromArgb(214, 208, 200),   // 铅灰·米灰
            Color.FromArgb(226, 214, 190),   // 铅灰·燕麦
            Color.FromArgb(232, 240, 244),   // 炭黑·月白
            Color.FromArgb(222, 230, 214),   // 炭黑·玉色
            Color.FromArgb(222, 214, 146),   // 炭黑·松花
            Color.FromArgb(214, 190, 206),   // 炭黑·藕荷
            Color.FromArgb(240, 196, 200),   // 炭黑·桃粉
            Color.FromArgb(248, 232, 178),   // 炭黑·奶油黄
            Color.FromArgb(226, 200, 150),   // 炭黑·香槟金
            Color.FromArgb(214, 208, 200),   // 炭黑·米灰
            Color.FromArgb(226, 214, 190),   // 炭黑·燕麦
            Color.FromArgb(232, 240, 244),   // 墨黑·月白
            Color.FromArgb(222, 230, 214),   // 墨黑·玉色
            Color.FromArgb(222, 214, 146),   // 墨黑·松花
            Color.FromArgb(214, 190, 206),   // 墨黑·藕荷
            Color.FromArgb(240, 196, 200),   // 墨黑·桃粉
            Color.FromArgb(248, 232, 178),   // 墨黑·奶油黄
            Color.FromArgb(226, 200, 150),   // 墨黑·香槟金
            Color.FromArgb(214, 208, 200),   // 墨黑·米灰
            Color.FromArgb(226, 214, 190),   // 墨黑·燕麦
            Color.FromArgb(232, 240, 244),   // 乌灰·月白
            Color.FromArgb(222, 230, 214),   // 乌灰·玉色
            Color.FromArgb(222, 214, 146),   // 乌灰·松花
            Color.FromArgb(214, 190, 206),   // 乌灰·藕荷
            Color.FromArgb(240, 196, 200),   // 乌灰·桃粉
            Color.FromArgb(248, 232, 178),   // 乌灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 乌灰·香槟金
            Color.FromArgb(214, 208, 200),   // 乌灰·米灰
            Color.FromArgb(226, 214, 190),   // 乌灰·燕麦
            Color.FromArgb(232, 240, 244),   // 石灰·月白
            Color.FromArgb(222, 230, 214),   // 石灰·玉色
            Color.FromArgb(222, 214, 146),   // 石灰·松花
            Color.FromArgb(214, 190, 206),   // 石灰·藕荷
            Color.FromArgb(240, 196, 200),   // 石灰·桃粉
            Color.FromArgb(248, 232, 178),   // 石灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 石灰·香槟金
            Color.FromArgb(214, 208, 200),   // 石灰·米灰
            Color.FromArgb(226, 214, 190),   // 石灰·燕麦
            Color.FromArgb(232, 240, 244),   // 灰白·月白
            Color.FromArgb(222, 230, 214),   // 灰白·玉色
            Color.FromArgb(222, 214, 146),   // 灰白·松花
            Color.FromArgb(214, 190, 206),   // 灰白·藕荷
            Color.FromArgb(240, 196, 200),   // 灰白·桃粉
            Color.FromArgb(248, 232, 178),   // 灰白·奶油黄
            Color.FromArgb(226, 200, 150),   // 灰白·香槟金
            Color.FromArgb(214, 208, 200),   // 灰白·米灰
            Color.FromArgb(226, 214, 190),   // 灰白·燕麦
            Color.FromArgb(232, 240, 244),   // 素灰·月白
            Color.FromArgb(222, 230, 214),   // 素灰·玉色
            Color.FromArgb(222, 214, 146),   // 素灰·松花
            Color.FromArgb(214, 190, 206),   // 素灰·藕荷
            Color.FromArgb(240, 196, 200),   // 素灰·桃粉
            Color.FromArgb(248, 232, 178),   // 素灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 素灰·香槟金
            Color.FromArgb(214, 208, 200),   // 素灰·米灰
            Color.FromArgb(226, 214, 190),   // 素灰·燕麦
            Color.FromArgb(232, 240, 244),   // 银白·月白
            Color.FromArgb(222, 230, 214),   // 银白·玉色
            Color.FromArgb(222, 214, 146),   // 银白·松花
            Color.FromArgb(214, 190, 206),   // 银白·藕荷
            Color.FromArgb(240, 196, 200),   // 银白·桃粉
            Color.FromArgb(248, 232, 178),   // 银白·奶油黄
            Color.FromArgb(226, 200, 150),   // 银白·香槟金
            Color.FromArgb(214, 208, 200),   // 银白·米灰
            Color.FromArgb(226, 214, 190),   // 银白·燕麦
            Color.FromArgb(232, 240, 244),   // 白灰·月白
            Color.FromArgb(222, 230, 214),   // 白灰·玉色
            Color.FromArgb(222, 214, 146),   // 白灰·松花
            Color.FromArgb(214, 190, 206),   // 白灰·藕荷
            Color.FromArgb(240, 196, 200),   // 白灰·桃粉
            Color.FromArgb(248, 232, 178),   // 白灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 白灰·香槟金
            Color.FromArgb(214, 208, 200),   // 白灰·米灰
            Color.FromArgb(226, 214, 190),   // 白灰·燕麦
            Color.FromArgb(232, 240, 244),   // 灰褐·月白
            Color.FromArgb(222, 230, 214),   // 灰褐·玉色
            Color.FromArgb(222, 214, 146),   // 灰褐·松花
            Color.FromArgb(214, 190, 206),   // 灰褐·藕荷
            Color.FromArgb(240, 196, 200),   // 灰褐·桃粉
            Color.FromArgb(248, 232, 178),   // 灰褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 灰褐·香槟金
            Color.FromArgb(214, 208, 200),   // 灰褐·米灰
            Color.FromArgb(226, 214, 190),   // 灰褐·燕麦
            Color.FromArgb(232, 240, 244),   // 深褐·月白
            Color.FromArgb(222, 230, 214),   // 深褐·玉色
            Color.FromArgb(222, 214, 146),   // 深褐·松花
            Color.FromArgb(214, 190, 206),   // 深褐·藕荷
            Color.FromArgb(240, 196, 200),   // 深褐·桃粉
            Color.FromArgb(248, 232, 178),   // 深褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 深褐·香槟金
            Color.FromArgb(214, 208, 200),   // 深褐·米灰
            Color.FromArgb(226, 214, 190),   // 深褐·燕麦
            Color.FromArgb(232, 240, 244),   // 檀褐·月白
            Color.FromArgb(222, 230, 214),   // 檀褐·玉色
            Color.FromArgb(222, 214, 146),   // 檀褐·松花
            Color.FromArgb(214, 190, 206),   // 檀褐·藕荷
            Color.FromArgb(240, 196, 200),   // 檀褐·桃粉
            Color.FromArgb(248, 232, 178),   // 檀褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 檀褐·香槟金
            Color.FromArgb(214, 208, 200),   // 檀褐·米灰
            Color.FromArgb(226, 214, 190),   // 檀褐·燕麦
            Color.FromArgb(232, 240, 244),   // 茶褐·月白
            Color.FromArgb(222, 230, 214),   // 茶褐·玉色
            Color.FromArgb(222, 214, 146),   // 茶褐·松花
            Color.FromArgb(214, 190, 206),   // 茶褐·藕荷
            Color.FromArgb(240, 196, 200),   // 茶褐·桃粉
            Color.FromArgb(248, 232, 178),   // 茶褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 茶褐·香槟金
            Color.FromArgb(214, 208, 200),   // 茶褐·米灰
            Color.FromArgb(226, 214, 190),   // 茶褐·燕麦
            Color.FromArgb(232, 240, 244),   // 石白·月白
            Color.FromArgb(222, 230, 214),   // 石白·玉色
            Color.FromArgb(222, 214, 146),   // 石白·松花
            Color.FromArgb(214, 190, 206),   // 石白·藕荷
            Color.FromArgb(240, 196, 200),   // 石白·桃粉
            Color.FromArgb(248, 232, 178),   // 石白·奶油黄
            Color.FromArgb(226, 200, 150),   // 石白·香槟金
            Color.FromArgb(214, 208, 200),   // 石白·米灰
            Color.FromArgb(226, 214, 190),   // 石白·燕麦
            Color.FromArgb(232, 240, 244),   // 灰蓝·月白
            Color.FromArgb(222, 230, 214),   // 灰蓝·玉色
            Color.FromArgb(222, 214, 146),   // 灰蓝·松花
            Color.FromArgb(214, 190, 206),   // 灰蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 灰蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 灰蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 灰蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 灰蓝·米灰
            Color.FromArgb(226, 214, 190),   // 灰蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 灰棕·月白
            Color.FromArgb(222, 230, 214),   // 灰棕·玉色
            Color.FromArgb(222, 214, 146),   // 灰棕·松花
            Color.FromArgb(214, 190, 206),   // 灰棕·藕荷
            Color.FromArgb(240, 196, 200),   // 灰棕·桃粉
            Color.FromArgb(248, 232, 178),   // 灰棕·奶油黄
            Color.FromArgb(226, 200, 150),   // 灰棕·香槟金
            Color.FromArgb(214, 208, 200),   // 灰棕·米灰
            Color.FromArgb(226, 214, 190),   // 灰棕·燕麦
            Color.FromArgb(232, 240, 244),   // 米褐·月白
            Color.FromArgb(222, 230, 214),   // 米褐·玉色
            Color.FromArgb(222, 214, 146),   // 米褐·松花
            Color.FromArgb(214, 190, 206),   // 米褐·藕荷
            Color.FromArgb(240, 196, 200),   // 米褐·桃粉
            Color.FromArgb(248, 232, 178),   // 米褐·奶油黄
            Color.FromArgb(226, 200, 150),   // 米褐·香槟金
            Color.FromArgb(214, 208, 200),   // 米褐·米灰
            Color.FromArgb(226, 214, 190),   // 米褐·燕麦
            Color.FromArgb(232, 240, 244),   // 灰紫·月白
            Color.FromArgb(222, 230, 214),   // 灰紫·玉色
            Color.FromArgb(222, 214, 146),   // 灰紫·松花
            Color.FromArgb(214, 190, 206),   // 灰紫·藕荷
            Color.FromArgb(240, 196, 200),   // 灰紫·桃粉
            Color.FromArgb(248, 232, 178),   // 灰紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 灰紫·香槟金
            Color.FromArgb(214, 208, 200),   // 灰紫·米灰
            Color.FromArgb(226, 214, 190),   // 灰紫·燕麦
            Color.FromArgb(232, 240, 244),   // 素白·月白
            Color.FromArgb(222, 230, 214),   // 素白·玉色
            Color.FromArgb(222, 214, 146),   // 素白·松花
            Color.FromArgb(214, 190, 206),   // 素白·藕荷
            Color.FromArgb(240, 196, 200),   // 素白·桃粉
            Color.FromArgb(248, 232, 178),   // 素白·奶油黄
            Color.FromArgb(226, 200, 150),   // 素白·香槟金
            Color.FromArgb(214, 208, 200),   // 素白·米灰
            Color.FromArgb(226, 214, 190),   // 素白·燕麦
            Color.FromArgb(232, 240, 244),   // 浅灰·月白
            Color.FromArgb(222, 230, 214),   // 浅灰·玉色
            Color.FromArgb(222, 214, 146),   // 浅灰·松花
            Color.FromArgb(214, 190, 206),   // 浅灰·藕荷
            Color.FromArgb(240, 196, 200),   // 浅灰·桃粉
            Color.FromArgb(248, 232, 178),   // 浅灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 浅灰·香槟金
            Color.FromArgb(214, 208, 200),   // 浅灰·米灰
            Color.FromArgb(226, 214, 190),   // 浅灰·燕麦
            Color.FromArgb(232, 240, 244),   // 深灰·月白
            Color.FromArgb(222, 230, 214),   // 深灰·玉色
            Color.FromArgb(222, 214, 146),   // 深灰·松花
            Color.FromArgb(214, 190, 206),   // 深灰·藕荷
            Color.FromArgb(240, 196, 200),   // 深灰·桃粉
            Color.FromArgb(248, 232, 178),   // 深灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 深灰·香槟金
            Color.FromArgb(214, 208, 200),   // 深灰·米灰
            Color.FromArgb(226, 214, 190),   // 深灰·燕麦
            Color.FromArgb(232, 240, 244),   // 霜灰·月白
            Color.FromArgb(222, 230, 214),   // 霜灰·玉色
            Color.FromArgb(222, 214, 146),   // 霜灰·松花
            Color.FromArgb(214, 190, 206),   // 霜灰·藕荷
            Color.FromArgb(240, 196, 200),   // 霜灰·桃粉
            Color.FromArgb(248, 232, 178),   // 霜灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 霜灰·香槟金
            Color.FromArgb(214, 208, 200),   // 霜灰·米灰
            Color.FromArgb(226, 214, 190),   // 霜灰·燕麦
            Color.FromArgb(232, 240, 244),   // 岩灰·月白
            Color.FromArgb(222, 230, 214),   // 岩灰·玉色
            Color.FromArgb(222, 214, 146),   // 岩灰·松花
            Color.FromArgb(214, 190, 206),   // 岩灰·藕荷
            Color.FromArgb(240, 196, 200),   // 岩灰·桃粉
            Color.FromArgb(248, 232, 178),   // 岩灰·奶油黄
            Color.FromArgb(226, 200, 150),   // 岩灰·香槟金
            Color.FromArgb(214, 208, 200),   // 岩灰·米灰
            Color.FromArgb(226, 214, 190),   // 岩灰·燕麦
            Color.FromArgb(232, 240, 244),   // 荧光青·月白
            Color.FromArgb(222, 230, 214),   // 荧光青·玉色
            Color.FromArgb(222, 214, 146),   // 荧光青·松花
            Color.FromArgb(214, 190, 206),   // 荧光青·藕荷
            Color.FromArgb(240, 196, 200),   // 荧光青·桃粉
            Color.FromArgb(248, 232, 178),   // 荧光青·奶油黄
            Color.FromArgb(226, 200, 150),   // 荧光青·香槟金
            Color.FromArgb(214, 208, 200),   // 荧光青·米灰
            Color.FromArgb(226, 214, 190),   // 荧光青·燕麦
            Color.FromArgb(232, 240, 244),   // 电光紫·月白
            Color.FromArgb(222, 230, 214),   // 电光紫·玉色
            Color.FromArgb(222, 214, 146),   // 电光紫·松花
            Color.FromArgb(214, 190, 206),   // 电光紫·藕荷
            Color.FromArgb(240, 196, 200),   // 电光紫·桃粉
            Color.FromArgb(248, 232, 178),   // 电光紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 电光紫·香槟金
            Color.FromArgb(214, 208, 200),   // 电光紫·米灰
            Color.FromArgb(226, 214, 190),   // 电光紫·燕麦
            Color.FromArgb(232, 240, 244),   // 电光青·月白
            Color.FromArgb(222, 230, 214),   // 电光青·玉色
            Color.FromArgb(222, 214, 146),   // 电光青·松花
            Color.FromArgb(214, 190, 206),   // 电光青·藕荷
            Color.FromArgb(240, 196, 200),   // 电光青·桃粉
            Color.FromArgb(248, 232, 178),   // 电光青·奶油黄
            Color.FromArgb(226, 200, 150),   // 电光青·香槟金
            Color.FromArgb(214, 208, 200),   // 电光青·米灰
            Color.FromArgb(226, 214, 190),   // 电光青·燕麦
            Color.FromArgb(232, 240, 244),   // 荧光绿·月白
            Color.FromArgb(222, 230, 214),   // 荧光绿·玉色
            Color.FromArgb(222, 214, 146),   // 荧光绿·松花
            Color.FromArgb(214, 190, 206),   // 荧光绿·藕荷
            Color.FromArgb(240, 196, 200),   // 荧光绿·桃粉
            Color.FromArgb(248, 232, 178),   // 荧光绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 荧光绿·香槟金
            Color.FromArgb(214, 208, 200),   // 荧光绿·米灰
            Color.FromArgb(226, 214, 190),   // 荧光绿·燕麦
            Color.FromArgb(232, 240, 244),   // 荧光橙·月白
            Color.FromArgb(222, 230, 214),   // 荧光橙·玉色
            Color.FromArgb(222, 214, 146),   // 荧光橙·松花
            Color.FromArgb(214, 190, 206),   // 荧光橙·藕荷
            Color.FromArgb(240, 196, 200),   // 荧光橙·桃粉
            Color.FromArgb(248, 232, 178),   // 荧光橙·奶油黄
            Color.FromArgb(226, 200, 150),   // 荧光橙·香槟金
            Color.FromArgb(214, 208, 200),   // 荧光橙·米灰
            Color.FromArgb(226, 214, 190),   // 荧光橙·燕麦
            Color.FromArgb(232, 240, 244),   // 洋红·月白
            Color.FromArgb(222, 230, 214),   // 洋红·玉色
            Color.FromArgb(222, 214, 146),   // 洋红·松花
            Color.FromArgb(214, 190, 206),   // 洋红·藕荷
            Color.FromArgb(240, 196, 200),   // 洋红·桃粉
            Color.FromArgb(248, 232, 178),   // 洋红·奶油黄
            Color.FromArgb(226, 200, 150),   // 洋红·香槟金
            Color.FromArgb(214, 208, 200),   // 洋红·米灰
            Color.FromArgb(226, 214, 190),   // 洋红·燕麦
            Color.FromArgb(232, 240, 244),   // 激光蓝·月白
            Color.FromArgb(222, 230, 214),   // 激光蓝·玉色
            Color.FromArgb(222, 214, 146),   // 激光蓝·松花
            Color.FromArgb(214, 190, 206),   // 激光蓝·藕荷
            Color.FromArgb(240, 196, 200),   // 激光蓝·桃粉
            Color.FromArgb(248, 232, 178),   // 激光蓝·奶油黄
            Color.FromArgb(226, 200, 150),   // 激光蓝·香槟金
            Color.FromArgb(214, 208, 200),   // 激光蓝·米灰
            Color.FromArgb(226, 214, 190),   // 激光蓝·燕麦
            Color.FromArgb(232, 240, 244),   // 荧光黄·月白
            Color.FromArgb(222, 230, 214),   // 荧光黄·玉色
            Color.FromArgb(222, 214, 146),   // 荧光黄·松花
            Color.FromArgb(214, 190, 206),   // 荧光黄·藕荷
            Color.FromArgb(240, 196, 200),   // 荧光黄·桃粉
            Color.FromArgb(248, 232, 178),   // 荧光黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 荧光黄·香槟金
            Color.FromArgb(214, 208, 200),   // 荧光黄·米灰
            Color.FromArgb(226, 214, 190),   // 荧光黄·燕麦
            Color.FromArgb(232, 240, 244),   // 电光粉·月白
            Color.FromArgb(222, 230, 214),   // 电光粉·玉色
            Color.FromArgb(222, 214, 146),   // 电光粉·松花
            Color.FromArgb(214, 190, 206),   // 电光粉·藕荷
            Color.FromArgb(240, 196, 200),   // 电光粉·桃粉
            Color.FromArgb(248, 232, 178),   // 电光粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 电光粉·香槟金
            Color.FromArgb(214, 208, 200),   // 电光粉·米灰
            Color.FromArgb(226, 214, 190),   // 电光粉·燕麦
            Color.FromArgb(232, 240, 244),   // 霓虹粉·月白
            Color.FromArgb(222, 230, 214),   // 霓虹粉·玉色
            Color.FromArgb(222, 214, 146),   // 霓虹粉·松花
            Color.FromArgb(214, 190, 206),   // 霓虹粉·藕荷
            Color.FromArgb(240, 196, 200),   // 霓虹粉·桃粉
            Color.FromArgb(248, 232, 178),   // 霓虹粉·奶油黄
            Color.FromArgb(226, 200, 150),   // 霓虹粉·香槟金
            Color.FromArgb(214, 208, 200),   // 霓虹粉·米灰
            Color.FromArgb(226, 214, 190),   // 霓虹粉·燕麦
            Color.FromArgb(232, 240, 244),   // 荧光紫·月白
            Color.FromArgb(222, 230, 214),   // 荧光紫·玉色
            Color.FromArgb(222, 214, 146),   // 荧光紫·松花
            Color.FromArgb(214, 190, 206),   // 荧光紫·藕荷
            Color.FromArgb(240, 196, 200),   // 荧光紫·桃粉
            Color.FromArgb(248, 232, 178),   // 荧光紫·奶油黄
            Color.FromArgb(226, 200, 150),   // 荧光紫·香槟金
            Color.FromArgb(214, 208, 200),   // 荧光紫·米灰
            Color.FromArgb(226, 214, 190),   // 荧光紫·燕麦
            Color.FromArgb(232, 240, 244),   // 电光绿·月白
            Color.FromArgb(222, 230, 214),   // 电光绿·玉色
            Color.FromArgb(222, 214, 146),   // 电光绿·松花
            Color.FromArgb(214, 190, 206),   // 电光绿·藕荷
            Color.FromArgb(240, 196, 200),   // 电光绿·桃粉
            Color.FromArgb(248, 232, 178),   // 电光绿·奶油黄
            Color.FromArgb(226, 200, 150),   // 电光绿·香槟金
            Color.FromArgb(214, 208, 200),   // 电光绿·米灰
            Color.FromArgb(226, 214, 190),   // 电光绿·燕麦
            Color.FromArgb(232, 240, 244),   // 霓虹黄·月白
            Color.FromArgb(222, 230, 214),   // 霓虹黄·玉色
            Color.FromArgb(222, 214, 146),   // 霓虹黄·松花
            Color.FromArgb(214, 190, 206),   // 霓虹黄·藕荷
            Color.FromArgb(240, 196, 200),   // 霓虹黄·桃粉
            Color.FromArgb(248, 232, 178),   // 霓虹黄·奶油黄
            Color.FromArgb(226, 200, 150),   // 霓虹黄·香槟金
            Color.FromArgb(214, 208, 200),   // 霓虹黄·米灰
            Color.FromArgb(226, 214, 190),   // 霓虹黄·燕麦
            Color.FromArgb(38, 38, 44),   // 朱砂·玄色
            Color.FromArgb(238, 168, 96),   // 孔雀青·杏橘
            Color.FromArgb(176, 150, 200),   // 翡翠·紫丁香
            Color.FromArgb(248, 232, 178),   // 松墨·奶油黄
            Color.FromArgb(214, 190, 206),   // 雨青·藕荷
            Color.FromArgb(232, 240, 244),   // 赭石·素月
            Color.FromArgb(238, 242, 246),   // 海棠红·霜白
            Color.FromArgb(196, 166, 140),   // 藏青·奶茶
            Color.FromArgb(206, 178, 74),   // 橄榄·芥末黄
            Color.FromArgb(204, 146, 58),   // 石青·琥珀
            Color.FromArgb(62, 66, 74),   // 藕粉·墨灰
            Color.FromArgb(240, 190, 96),   // 苔绿·杏黄
            Color.FromArgb(246, 178, 150),   // 葡萄紫·蜜桃
            Color.FromArgb(238, 230, 210),   // 乌木·象牙
            Color.FromArgb(226, 232, 240),   // 墨玉·霜白
            Color.FromArgb(240, 206, 140),   // 深青·秋香
            Color.FromArgb(236, 220, 196),   // 紫檀·素缟
            Color.FromArgb(206, 214, 190),   // 远山·苍葭
            Color.FromArgb(48, 52, 60),   // 陶朱·玄灰
            Color.FromArgb(236, 230, 214),   // 远青·骨白
            Color.FromArgb(226, 214, 190),   // 檀红·素月
            Color.FromArgb(214, 190, 206),   // 苍松·藕荷
            Color.FromArgb(44, 46, 54),   // 黄栌·墨玄
            Color.FromArgb(240, 232, 200),   // 青灰·米白
            Color.FromArgb(238, 242, 246),   // 赤霞·霜白
            Color.FromArgb(244, 246, 246),   // 青瓷·雪白
            Color.FromArgb(238, 242, 246),   // 竹月·霜白
            Color.FromArgb(166, 166, 160),   // 暮山·烟灰
            Color.FromArgb(232, 240, 244),   // 秋水·月白
            Color.FromArgb(36, 50, 58),   // 赤枫·玄青
            Color.FromArgb(238, 232, 216),   // 苍岩·米白
            Color.FromArgb(46, 64, 58),   // 琥珀·墨玉
            Color.FromArgb(186, 190, 192),   // 藕花·银灰
            Color.FromArgb(222, 230, 214),   // 松风·玉色
            Color.FromArgb(196, 168, 110),   // 玄墨·金砂
            Color.FromArgb(242, 244, 240),   // 黛青·素白
            Color.FromArgb(30, 32, 40),   // 柳绿·墨玄
            Color.FromArgb(238, 242, 246),   // 绯红·霜白
            Color.FromArgb(240, 236, 226),   // 青莲·骨白
            Color.FromArgb(30, 32, 40),   // 鹅黄·墨玄
            Color.FromArgb(238, 242, 246),   // 紫薇·霜白
            Color.FromArgb(26, 28, 34),   // 海蓝·玄色
            Color.FromArgb(26, 28, 34),   // 柿红·玄色
            Color.FromArgb(166, 166, 160),   // 紫竹·烟灰
            Color.FromArgb(186, 190, 192),   // 玄墨·银灰
        };

        /// <summary>单色主题数量（0 … SinglesCount-1）。</summary>
        public const int SinglesCount = 89;
        /// <summary>手工挑的古风双色套数：古风 9 + 雅集 9。</summary>
        public const int CuratedPairs = 18;
        /// <summary>「主色 × 辅色」色系搭配：372 个主色 × 9 个辅色 = 3348 套，从 SinglesCount+CuratedPairs 开始。</summary>
        public static readonly string[] FamilyNames = { "靛青", "深海蓝", "孔雀青", "藏青", "石青", "天青", "雾霾蓝", "深空蓝", "午夜蓝", "深海青", "青碧", "碧蓝", "瓷青", "松石绿", "群青", "普鲁士蓝", "青金", "湖蓝", "砚蓝", "霁青", "晴蓝", "沉蓝", "幽蓝", "冰青", "雪青", "苍青", "苍蓝", "黛青", "玄蓝", "雾青", "玄青", "澄蓝", "松蓝", "冷青", "海青", "幽青", "静蓝", "墨青", "秋蓝", "云青", "莲青", "汀蓝", "浅青", "深靛", "绀青", "石蓝", "蓝碧", "潭青", "涧青", "汀青", "寒青", "蓝烟", "烟青", "玉青", "露青", "望青", "澜青", "汐蓝", "潮青", "霜青", "水青", "澄青", "天蓝", "湖青", "石黛", "青墨", "深苍", "苍黛", "烟蓝", "蓝灰", "静青", "幽黛", "海蓝", "涛青", "沉青", "素青", "寒蓝", "沁蓝", "霁蓝", "天碧", "碧青", "砚青", "冷蓝", "秋青", "云蓝", "露蓝", "松针墨绿", "森林绿", "苔绿", "墨绿", "竹青", "橄榄绿", "苔藓绿", "翡翠", "草绿", "鼠尾草", "薄荷绿", "黄绿", "苍绿", "青苔", "深松", "孔雀绿", "苔痕", "松绿", "杉绿", "柳绿", "豆绿", "茶绿", "葱绿", "苔青", "碧绿", "浅绿", "嫩绿", "新绿", "春绿", "苍翠", "翠青", "玉绿", "墨翠", "石松", "竹绿", "苇绿", "水绿", "石绿", "橄榄青", "苹果绿", "抹茶", "芦绿", "桉绿", "松烟", "苇青", "蕨绿", "苔灰", "松青", "杉青", "柳青", "豆青", "茶青", "葱青", "竹翠", "翠绿", "浅翠", "春碧", "新碧", "芦青", "苇翠", "蕨青", "桉青", "苹果青", "抹茶绿", "草青", "嫩青", "苔碧", "苍碧", "酒红", "胭脂红", "朱砂", "海棠红", "珊瑚粉", "枫叶红", "砖红", "珊瑚红", "玫红", "玫瑰粉", "猩红", "石榴红", "豆沙", "赤陶", "藕粉", "樱粉", "绯红", "桃红", "枣红", "铁锈红", "珊瑚", "玫瑰红", "苋红", "祭红", "妃色", "檀红", "茜红", "绛红", "蔷薇", "丹红", "赤丹", "火红", "胭脂粉", "樱花", "红梅", "朱樱", "薄红", "酡红", "嫣红", "红莲", "缇色", "杏粉", "樱红", "玫粉", "珊瑚橘", "柿红", "枣泥", "酒玫", "胭脂赤", "海棠粉", "桃夭", "榴红", "赤樱", "茜粉", "绯桃", "红檀", "绛桃", "朱槿", "藕红", "紫棠", "绛紫", "暗紫", "藕紫", "葡萄紫", "梅子紫", "暮紫", "品紫", "紫罗兰", "兰紫", "紫丁香", "烟紫", "墨紫", "紫檀", "紫晶", "绛珠", "青莲", "雪紫", "丁香紫", "淡紫", "浅紫", "紫藤", "藤紫", "紫云", "紫烟", "紫陌", "紫苑", "紫贝", "紫堇", "檀紫", "蓝紫", "霞紫", "葡萄", "梅紫", "乌紫", "夜紫", "紫萝", "紫珠", "紫萍", "紫茸", "紫茉莉", "紫薇", "紫葵", "紫荷", "紫鹃", "紫竹", "紫芸", "紫芝", "紫菱", "紫兰", "紫梅", "紫霜", "紫绡", "紫绫", "紫罗", "藤萝", "紫乌", "紫黛", "紫雾", "琥珀", "姜黄", "焦糖金", "南瓜橙", "琥珀橙", "杏橘", "银杏金", "柠檬黄", "麦穗", "蜜橘", "秋葵黄", "金桂", "鹅黄", "藤黄", "橙黄", "橘黄", "杏黄", "土黄", "沙金", "铜金", "蜜黄", "橘红", "落日橙", "蜜橙", "稻黄", "苇黄", "秋香", "金棕", "赭黄", "米黄", "象牙", "香槟", "蜜金", "稻金", "沙黄", "焦黄", "秋黄", "橙红", "橘橙", "金橘", "琥珀黄", "麦黄", "蜜柑", "落日金", "赭金", "铜黄", "玄色", "栗壳棕", "铁灰", "黛蓝", "石墨", "驼褐", "乌木", "霜雪蓝灰", "米灰", "燕麦", "赭石", "焦糖", "驼色", "岩石灰", "橄榄褐", "陶土", "烟灰", "银灰", "铅灰", "炭黑", "墨黑", "乌灰", "石灰", "灰白", "素灰", "银白", "白灰", "灰褐", "深褐", "檀褐", "茶褐", "石白", "灰蓝", "灰棕", "米褐", "灰紫", "素白", "浅灰", "深灰", "霜灰", "岩灰", "荧光青", "电光紫", "电光青", "荧光绿", "荧光橙", "洋红", "激光蓝", "荧光黄", "电光粉", "霓虹粉", "荧光紫", "电光绿", "霓虹黄" };
        public const int FamilySize = 9;
        public static int FamilyStart { get { return SinglesCount + CuratedPairs; } }
        /// <summary>最后一段「混搭」在 Swatches 里的起点与套数。</summary>
        public static int MixStart { get { return FamilyStart + FamilyNames.Length * FamilySize; } }
        public const int MixCount = 45;
        /// <summary>色系分组：把 372 个主色按色相切成 7 组，主题专区左栏只列这 7 行。</summary>
        public static readonly string[] BucketNames = { "蓝青", "绿", "红粉", "紫", "黄橙", "中性", "霓虹" };
        public static readonly int[] BucketStart = { 0, 86, 154, 213, 272, 318, 359 };
        public static readonly int[] BucketCount = { 86, 68, 59, 59, 46, 41, 13 };
        /// <summary>取某一格搭配的第二色；单色格返回 Empty。</summary>
        public static Color SecondOf(int slot)
        {
            int k = slot - PairStart;
            if (k < 0 || k >= PairSecond.Length) return Color.Empty;
            return PairSecond[k];
        }

        // 与 Swatches 一一对应的中文色名
        public static readonly string[] SwatchNames = new string[] {
            "深空蓝",
            "藏青",
            "靛蓝",
            "电光蓝",
            "亮蓝",
            "冰蓝",
            "夏日晴空",
            "深海蓝",
            "午夜蓝",
            "深海青",
            "孔雀青",
            "天青",
            "青碧",
            "松石绿",
            "碧蓝",
            "湖水薄荷",
            "瓷青",
            "灰青",
            "松针墨绿",
            "森林绿",
            "苔藓绿",
            "翡翠",
            "草绿",
            "竹青",
            "鼠尾草",
            "薄荷绿",
            "黄绿",
            "南瓜橙",
            "琥珀橙",
            "杏橘",
            "银杏金",
            "金黄",
            "柠檬黄",
            "香槟金",
            "麦穗金褐",
            "奶油黄",
            "酒红",
            "枫叶红",
            "砖红",
            "珊瑚红",
            "玫红",
            "玫瑰粉",
            "珊瑚粉",
            "玫瑰金",
            "桃粉",
            "暗紫",
            "葡萄紫",
            "暮紫",
            "品紫",
            "紫罗兰",
            "兰紫",
            "梅子紫",
            "紫丁香",
            "藕荷",
            "栗壳棕",
            "赭石",
            "焦糖",
            "驼色",
            "橄榄褐",
            "石墨灰",
            "铁灰",
            "霜雪蓝灰",
            "米灰",
            "电光青",
            "荧光绿",
            "金橙",
            "荧光橙",
            "朱红",
            "猩红",
            "洋红",
            "品红",
            "霓虹紫",
            "黛蓝",
            "雾霾蓝",
            "烟紫",
            "藕粉",
            "陶土",
            "燕麦",
            "灰绿",
            "岩石灰",
            "月白",
            "玉色",
            "松花",
            "空青",
            "靛青",
            "玄色",
            "紫棠",
            "绛紫",
            "檀色",
            "青花瓷",
            "胭脂",
            "黛山",
            "竹月",
            "檀烟",
            "紫棠夜",
            "青瓷",
            "朱砂",
            "松花笺",
            "龙泉",
            "海棠",
            "沉香",
            "月下",
            "绛雪",
            "荼白",
            "碧山",
            "琥珀",
            "烟雨",
            "靛青·月白",
            "靛青·玉色",
            "靛青·松花",
            "靛青·藕荷",
            "靛青·桃粉",
            "靛青·奶油黄",
            "靛青·香槟金",
            "靛青·米灰",
            "靛青·燕麦",
            "深海蓝·月白",
            "深海蓝·玉色",
            "深海蓝·松花",
            "深海蓝·藕荷",
            "深海蓝·桃粉",
            "深海蓝·奶油黄",
            "深海蓝·香槟金",
            "深海蓝·米灰",
            "深海蓝·燕麦",
            "孔雀青·月白",
            "孔雀青·玉色",
            "孔雀青·松花",
            "孔雀青·藕荷",
            "孔雀青·桃粉",
            "孔雀青·奶油黄",
            "孔雀青·香槟金",
            "孔雀青·米灰",
            "孔雀青·燕麦",
            "藏青·月白",
            "藏青·玉色",
            "藏青·松花",
            "藏青·藕荷",
            "藏青·桃粉",
            "藏青·奶油黄",
            "藏青·香槟金",
            "藏青·米灰",
            "藏青·燕麦",
            "石青·月白",
            "石青·玉色",
            "石青·松花",
            "石青·藕荷",
            "石青·桃粉",
            "石青·奶油黄",
            "石青·香槟金",
            "石青·米灰",
            "石青·燕麦",
            "天青·月白",
            "天青·玉色",
            "天青·松花",
            "天青·藕荷",
            "天青·桃粉",
            "天青·奶油黄",
            "天青·香槟金",
            "天青·米灰",
            "天青·燕麦",
            "雾霾蓝·月白",
            "雾霾蓝·玉色",
            "雾霾蓝·松花",
            "雾霾蓝·藕荷",
            "雾霾蓝·桃粉",
            "雾霾蓝·奶油黄",
            "雾霾蓝·香槟金",
            "雾霾蓝·米灰",
            "雾霾蓝·燕麦",
            "深空蓝·月白",
            "深空蓝·玉色",
            "深空蓝·松花",
            "深空蓝·藕荷",
            "深空蓝·桃粉",
            "深空蓝·奶油黄",
            "深空蓝·香槟金",
            "深空蓝·米灰",
            "深空蓝·燕麦",
            "午夜蓝·月白",
            "午夜蓝·玉色",
            "午夜蓝·松花",
            "午夜蓝·藕荷",
            "午夜蓝·桃粉",
            "午夜蓝·奶油黄",
            "午夜蓝·香槟金",
            "午夜蓝·米灰",
            "午夜蓝·燕麦",
            "深海青·月白",
            "深海青·玉色",
            "深海青·松花",
            "深海青·藕荷",
            "深海青·桃粉",
            "深海青·奶油黄",
            "深海青·香槟金",
            "深海青·米灰",
            "深海青·燕麦",
            "青碧·月白",
            "青碧·玉色",
            "青碧·松花",
            "青碧·藕荷",
            "青碧·桃粉",
            "青碧·奶油黄",
            "青碧·香槟金",
            "青碧·米灰",
            "青碧·燕麦",
            "碧蓝·月白",
            "碧蓝·玉色",
            "碧蓝·松花",
            "碧蓝·藕荷",
            "碧蓝·桃粉",
            "碧蓝·奶油黄",
            "碧蓝·香槟金",
            "碧蓝·米灰",
            "碧蓝·燕麦",
            "瓷青·月白",
            "瓷青·玉色",
            "瓷青·松花",
            "瓷青·藕荷",
            "瓷青·桃粉",
            "瓷青·奶油黄",
            "瓷青·香槟金",
            "瓷青·米灰",
            "瓷青·燕麦",
            "松石绿·月白",
            "松石绿·玉色",
            "松石绿·松花",
            "松石绿·藕荷",
            "松石绿·桃粉",
            "松石绿·奶油黄",
            "松石绿·香槟金",
            "松石绿·米灰",
            "松石绿·燕麦",
            "群青·月白",
            "群青·玉色",
            "群青·松花",
            "群青·藕荷",
            "群青·桃粉",
            "群青·奶油黄",
            "群青·香槟金",
            "群青·米灰",
            "群青·燕麦",
            "普鲁士蓝·月白",
            "普鲁士蓝·玉色",
            "普鲁士蓝·松花",
            "普鲁士蓝·藕荷",
            "普鲁士蓝·桃粉",
            "普鲁士蓝·奶油黄",
            "普鲁士蓝·香槟金",
            "普鲁士蓝·米灰",
            "普鲁士蓝·燕麦",
            "青金·月白",
            "青金·玉色",
            "青金·松花",
            "青金·藕荷",
            "青金·桃粉",
            "青金·奶油黄",
            "青金·香槟金",
            "青金·米灰",
            "青金·燕麦",
            "湖蓝·月白",
            "湖蓝·玉色",
            "湖蓝·松花",
            "湖蓝·藕荷",
            "湖蓝·桃粉",
            "湖蓝·奶油黄",
            "湖蓝·香槟金",
            "湖蓝·米灰",
            "湖蓝·燕麦",
            "砚蓝·月白",
            "砚蓝·玉色",
            "砚蓝·松花",
            "砚蓝·藕荷",
            "砚蓝·桃粉",
            "砚蓝·奶油黄",
            "砚蓝·香槟金",
            "砚蓝·米灰",
            "砚蓝·燕麦",
            "霁青·月白",
            "霁青·玉色",
            "霁青·松花",
            "霁青·藕荷",
            "霁青·桃粉",
            "霁青·奶油黄",
            "霁青·香槟金",
            "霁青·米灰",
            "霁青·燕麦",
            "晴蓝·月白",
            "晴蓝·玉色",
            "晴蓝·松花",
            "晴蓝·藕荷",
            "晴蓝·桃粉",
            "晴蓝·奶油黄",
            "晴蓝·香槟金",
            "晴蓝·米灰",
            "晴蓝·燕麦",
            "沉蓝·月白",
            "沉蓝·玉色",
            "沉蓝·松花",
            "沉蓝·藕荷",
            "沉蓝·桃粉",
            "沉蓝·奶油黄",
            "沉蓝·香槟金",
            "沉蓝·米灰",
            "沉蓝·燕麦",
            "幽蓝·月白",
            "幽蓝·玉色",
            "幽蓝·松花",
            "幽蓝·藕荷",
            "幽蓝·桃粉",
            "幽蓝·奶油黄",
            "幽蓝·香槟金",
            "幽蓝·米灰",
            "幽蓝·燕麦",
            "冰青·月白",
            "冰青·玉色",
            "冰青·松花",
            "冰青·藕荷",
            "冰青·桃粉",
            "冰青·奶油黄",
            "冰青·香槟金",
            "冰青·米灰",
            "冰青·燕麦",
            "雪青·月白",
            "雪青·玉色",
            "雪青·松花",
            "雪青·藕荷",
            "雪青·桃粉",
            "雪青·奶油黄",
            "雪青·香槟金",
            "雪青·米灰",
            "雪青·燕麦",
            "苍青·月白",
            "苍青·玉色",
            "苍青·松花",
            "苍青·藕荷",
            "苍青·桃粉",
            "苍青·奶油黄",
            "苍青·香槟金",
            "苍青·米灰",
            "苍青·燕麦",
            "苍蓝·月白",
            "苍蓝·玉色",
            "苍蓝·松花",
            "苍蓝·藕荷",
            "苍蓝·桃粉",
            "苍蓝·奶油黄",
            "苍蓝·香槟金",
            "苍蓝·米灰",
            "苍蓝·燕麦",
            "黛青·月白",
            "黛青·玉色",
            "黛青·松花",
            "黛青·藕荷",
            "黛青·桃粉",
            "黛青·奶油黄",
            "黛青·香槟金",
            "黛青·米灰",
            "黛青·燕麦",
            "玄蓝·月白",
            "玄蓝·玉色",
            "玄蓝·松花",
            "玄蓝·藕荷",
            "玄蓝·桃粉",
            "玄蓝·奶油黄",
            "玄蓝·香槟金",
            "玄蓝·米灰",
            "玄蓝·燕麦",
            "雾青·月白",
            "雾青·玉色",
            "雾青·松花",
            "雾青·藕荷",
            "雾青·桃粉",
            "雾青·奶油黄",
            "雾青·香槟金",
            "雾青·米灰",
            "雾青·燕麦",
            "玄青·月白",
            "玄青·玉色",
            "玄青·松花",
            "玄青·藕荷",
            "玄青·桃粉",
            "玄青·奶油黄",
            "玄青·香槟金",
            "玄青·米灰",
            "玄青·燕麦",
            "澄蓝·月白",
            "澄蓝·玉色",
            "澄蓝·松花",
            "澄蓝·藕荷",
            "澄蓝·桃粉",
            "澄蓝·奶油黄",
            "澄蓝·香槟金",
            "澄蓝·米灰",
            "澄蓝·燕麦",
            "松蓝·月白",
            "松蓝·玉色",
            "松蓝·松花",
            "松蓝·藕荷",
            "松蓝·桃粉",
            "松蓝·奶油黄",
            "松蓝·香槟金",
            "松蓝·米灰",
            "松蓝·燕麦",
            "冷青·月白",
            "冷青·玉色",
            "冷青·松花",
            "冷青·藕荷",
            "冷青·桃粉",
            "冷青·奶油黄",
            "冷青·香槟金",
            "冷青·米灰",
            "冷青·燕麦",
            "海青·月白",
            "海青·玉色",
            "海青·松花",
            "海青·藕荷",
            "海青·桃粉",
            "海青·奶油黄",
            "海青·香槟金",
            "海青·米灰",
            "海青·燕麦",
            "幽青·月白",
            "幽青·玉色",
            "幽青·松花",
            "幽青·藕荷",
            "幽青·桃粉",
            "幽青·奶油黄",
            "幽青·香槟金",
            "幽青·米灰",
            "幽青·燕麦",
            "静蓝·月白",
            "静蓝·玉色",
            "静蓝·松花",
            "静蓝·藕荷",
            "静蓝·桃粉",
            "静蓝·奶油黄",
            "静蓝·香槟金",
            "静蓝·米灰",
            "静蓝·燕麦",
            "墨青·月白",
            "墨青·玉色",
            "墨青·松花",
            "墨青·藕荷",
            "墨青·桃粉",
            "墨青·奶油黄",
            "墨青·香槟金",
            "墨青·米灰",
            "墨青·燕麦",
            "秋蓝·月白",
            "秋蓝·玉色",
            "秋蓝·松花",
            "秋蓝·藕荷",
            "秋蓝·桃粉",
            "秋蓝·奶油黄",
            "秋蓝·香槟金",
            "秋蓝·米灰",
            "秋蓝·燕麦",
            "云青·月白",
            "云青·玉色",
            "云青·松花",
            "云青·藕荷",
            "云青·桃粉",
            "云青·奶油黄",
            "云青·香槟金",
            "云青·米灰",
            "云青·燕麦",
            "莲青·月白",
            "莲青·玉色",
            "莲青·松花",
            "莲青·藕荷",
            "莲青·桃粉",
            "莲青·奶油黄",
            "莲青·香槟金",
            "莲青·米灰",
            "莲青·燕麦",
            "汀蓝·月白",
            "汀蓝·玉色",
            "汀蓝·松花",
            "汀蓝·藕荷",
            "汀蓝·桃粉",
            "汀蓝·奶油黄",
            "汀蓝·香槟金",
            "汀蓝·米灰",
            "汀蓝·燕麦",
            "浅青·月白",
            "浅青·玉色",
            "浅青·松花",
            "浅青·藕荷",
            "浅青·桃粉",
            "浅青·奶油黄",
            "浅青·香槟金",
            "浅青·米灰",
            "浅青·燕麦",
            "深靛·月白",
            "深靛·玉色",
            "深靛·松花",
            "深靛·藕荷",
            "深靛·桃粉",
            "深靛·奶油黄",
            "深靛·香槟金",
            "深靛·米灰",
            "深靛·燕麦",
            "绀青·月白",
            "绀青·玉色",
            "绀青·松花",
            "绀青·藕荷",
            "绀青·桃粉",
            "绀青·奶油黄",
            "绀青·香槟金",
            "绀青·米灰",
            "绀青·燕麦",
            "石蓝·月白",
            "石蓝·玉色",
            "石蓝·松花",
            "石蓝·藕荷",
            "石蓝·桃粉",
            "石蓝·奶油黄",
            "石蓝·香槟金",
            "石蓝·米灰",
            "石蓝·燕麦",
            "蓝碧·月白",
            "蓝碧·玉色",
            "蓝碧·松花",
            "蓝碧·藕荷",
            "蓝碧·桃粉",
            "蓝碧·奶油黄",
            "蓝碧·香槟金",
            "蓝碧·米灰",
            "蓝碧·燕麦",
            "潭青·月白",
            "潭青·玉色",
            "潭青·松花",
            "潭青·藕荷",
            "潭青·桃粉",
            "潭青·奶油黄",
            "潭青·香槟金",
            "潭青·米灰",
            "潭青·燕麦",
            "涧青·月白",
            "涧青·玉色",
            "涧青·松花",
            "涧青·藕荷",
            "涧青·桃粉",
            "涧青·奶油黄",
            "涧青·香槟金",
            "涧青·米灰",
            "涧青·燕麦",
            "汀青·月白",
            "汀青·玉色",
            "汀青·松花",
            "汀青·藕荷",
            "汀青·桃粉",
            "汀青·奶油黄",
            "汀青·香槟金",
            "汀青·米灰",
            "汀青·燕麦",
            "寒青·月白",
            "寒青·玉色",
            "寒青·松花",
            "寒青·藕荷",
            "寒青·桃粉",
            "寒青·奶油黄",
            "寒青·香槟金",
            "寒青·米灰",
            "寒青·燕麦",
            "蓝烟·月白",
            "蓝烟·玉色",
            "蓝烟·松花",
            "蓝烟·藕荷",
            "蓝烟·桃粉",
            "蓝烟·奶油黄",
            "蓝烟·香槟金",
            "蓝烟·米灰",
            "蓝烟·燕麦",
            "烟青·月白",
            "烟青·玉色",
            "烟青·松花",
            "烟青·藕荷",
            "烟青·桃粉",
            "烟青·奶油黄",
            "烟青·香槟金",
            "烟青·米灰",
            "烟青·燕麦",
            "玉青·月白",
            "玉青·玉色",
            "玉青·松花",
            "玉青·藕荷",
            "玉青·桃粉",
            "玉青·奶油黄",
            "玉青·香槟金",
            "玉青·米灰",
            "玉青·燕麦",
            "露青·月白",
            "露青·玉色",
            "露青·松花",
            "露青·藕荷",
            "露青·桃粉",
            "露青·奶油黄",
            "露青·香槟金",
            "露青·米灰",
            "露青·燕麦",
            "望青·月白",
            "望青·玉色",
            "望青·松花",
            "望青·藕荷",
            "望青·桃粉",
            "望青·奶油黄",
            "望青·香槟金",
            "望青·米灰",
            "望青·燕麦",
            "澜青·月白",
            "澜青·玉色",
            "澜青·松花",
            "澜青·藕荷",
            "澜青·桃粉",
            "澜青·奶油黄",
            "澜青·香槟金",
            "澜青·米灰",
            "澜青·燕麦",
            "汐蓝·月白",
            "汐蓝·玉色",
            "汐蓝·松花",
            "汐蓝·藕荷",
            "汐蓝·桃粉",
            "汐蓝·奶油黄",
            "汐蓝·香槟金",
            "汐蓝·米灰",
            "汐蓝·燕麦",
            "潮青·月白",
            "潮青·玉色",
            "潮青·松花",
            "潮青·藕荷",
            "潮青·桃粉",
            "潮青·奶油黄",
            "潮青·香槟金",
            "潮青·米灰",
            "潮青·燕麦",
            "霜青·月白",
            "霜青·玉色",
            "霜青·松花",
            "霜青·藕荷",
            "霜青·桃粉",
            "霜青·奶油黄",
            "霜青·香槟金",
            "霜青·米灰",
            "霜青·燕麦",
            "水青·月白",
            "水青·玉色",
            "水青·松花",
            "水青·藕荷",
            "水青·桃粉",
            "水青·奶油黄",
            "水青·香槟金",
            "水青·米灰",
            "水青·燕麦",
            "澄青·月白",
            "澄青·玉色",
            "澄青·松花",
            "澄青·藕荷",
            "澄青·桃粉",
            "澄青·奶油黄",
            "澄青·香槟金",
            "澄青·米灰",
            "澄青·燕麦",
            "天蓝·月白",
            "天蓝·玉色",
            "天蓝·松花",
            "天蓝·藕荷",
            "天蓝·桃粉",
            "天蓝·奶油黄",
            "天蓝·香槟金",
            "天蓝·米灰",
            "天蓝·燕麦",
            "湖青·月白",
            "湖青·玉色",
            "湖青·松花",
            "湖青·藕荷",
            "湖青·桃粉",
            "湖青·奶油黄",
            "湖青·香槟金",
            "湖青·米灰",
            "湖青·燕麦",
            "石黛·月白",
            "石黛·玉色",
            "石黛·松花",
            "石黛·藕荷",
            "石黛·桃粉",
            "石黛·奶油黄",
            "石黛·香槟金",
            "石黛·米灰",
            "石黛·燕麦",
            "青墨·月白",
            "青墨·玉色",
            "青墨·松花",
            "青墨·藕荷",
            "青墨·桃粉",
            "青墨·奶油黄",
            "青墨·香槟金",
            "青墨·米灰",
            "青墨·燕麦",
            "深苍·月白",
            "深苍·玉色",
            "深苍·松花",
            "深苍·藕荷",
            "深苍·桃粉",
            "深苍·奶油黄",
            "深苍·香槟金",
            "深苍·米灰",
            "深苍·燕麦",
            "苍黛·月白",
            "苍黛·玉色",
            "苍黛·松花",
            "苍黛·藕荷",
            "苍黛·桃粉",
            "苍黛·奶油黄",
            "苍黛·香槟金",
            "苍黛·米灰",
            "苍黛·燕麦",
            "烟蓝·月白",
            "烟蓝·玉色",
            "烟蓝·松花",
            "烟蓝·藕荷",
            "烟蓝·桃粉",
            "烟蓝·奶油黄",
            "烟蓝·香槟金",
            "烟蓝·米灰",
            "烟蓝·燕麦",
            "蓝灰·月白",
            "蓝灰·玉色",
            "蓝灰·松花",
            "蓝灰·藕荷",
            "蓝灰·桃粉",
            "蓝灰·奶油黄",
            "蓝灰·香槟金",
            "蓝灰·米灰",
            "蓝灰·燕麦",
            "静青·月白",
            "静青·玉色",
            "静青·松花",
            "静青·藕荷",
            "静青·桃粉",
            "静青·奶油黄",
            "静青·香槟金",
            "静青·米灰",
            "静青·燕麦",
            "幽黛·月白",
            "幽黛·玉色",
            "幽黛·松花",
            "幽黛·藕荷",
            "幽黛·桃粉",
            "幽黛·奶油黄",
            "幽黛·香槟金",
            "幽黛·米灰",
            "幽黛·燕麦",
            "海蓝·月白",
            "海蓝·玉色",
            "海蓝·松花",
            "海蓝·藕荷",
            "海蓝·桃粉",
            "海蓝·奶油黄",
            "海蓝·香槟金",
            "海蓝·米灰",
            "海蓝·燕麦",
            "涛青·月白",
            "涛青·玉色",
            "涛青·松花",
            "涛青·藕荷",
            "涛青·桃粉",
            "涛青·奶油黄",
            "涛青·香槟金",
            "涛青·米灰",
            "涛青·燕麦",
            "沉青·月白",
            "沉青·玉色",
            "沉青·松花",
            "沉青·藕荷",
            "沉青·桃粉",
            "沉青·奶油黄",
            "沉青·香槟金",
            "沉青·米灰",
            "沉青·燕麦",
            "素青·月白",
            "素青·玉色",
            "素青·松花",
            "素青·藕荷",
            "素青·桃粉",
            "素青·奶油黄",
            "素青·香槟金",
            "素青·米灰",
            "素青·燕麦",
            "寒蓝·月白",
            "寒蓝·玉色",
            "寒蓝·松花",
            "寒蓝·藕荷",
            "寒蓝·桃粉",
            "寒蓝·奶油黄",
            "寒蓝·香槟金",
            "寒蓝·米灰",
            "寒蓝·燕麦",
            "沁蓝·月白",
            "沁蓝·玉色",
            "沁蓝·松花",
            "沁蓝·藕荷",
            "沁蓝·桃粉",
            "沁蓝·奶油黄",
            "沁蓝·香槟金",
            "沁蓝·米灰",
            "沁蓝·燕麦",
            "霁蓝·月白",
            "霁蓝·玉色",
            "霁蓝·松花",
            "霁蓝·藕荷",
            "霁蓝·桃粉",
            "霁蓝·奶油黄",
            "霁蓝·香槟金",
            "霁蓝·米灰",
            "霁蓝·燕麦",
            "天碧·月白",
            "天碧·玉色",
            "天碧·松花",
            "天碧·藕荷",
            "天碧·桃粉",
            "天碧·奶油黄",
            "天碧·香槟金",
            "天碧·米灰",
            "天碧·燕麦",
            "碧青·月白",
            "碧青·玉色",
            "碧青·松花",
            "碧青·藕荷",
            "碧青·桃粉",
            "碧青·奶油黄",
            "碧青·香槟金",
            "碧青·米灰",
            "碧青·燕麦",
            "砚青·月白",
            "砚青·玉色",
            "砚青·松花",
            "砚青·藕荷",
            "砚青·桃粉",
            "砚青·奶油黄",
            "砚青·香槟金",
            "砚青·米灰",
            "砚青·燕麦",
            "冷蓝·月白",
            "冷蓝·玉色",
            "冷蓝·松花",
            "冷蓝·藕荷",
            "冷蓝·桃粉",
            "冷蓝·奶油黄",
            "冷蓝·香槟金",
            "冷蓝·米灰",
            "冷蓝·燕麦",
            "秋青·月白",
            "秋青·玉色",
            "秋青·松花",
            "秋青·藕荷",
            "秋青·桃粉",
            "秋青·奶油黄",
            "秋青·香槟金",
            "秋青·米灰",
            "秋青·燕麦",
            "云蓝·月白",
            "云蓝·玉色",
            "云蓝·松花",
            "云蓝·藕荷",
            "云蓝·桃粉",
            "云蓝·奶油黄",
            "云蓝·香槟金",
            "云蓝·米灰",
            "云蓝·燕麦",
            "露蓝·月白",
            "露蓝·玉色",
            "露蓝·松花",
            "露蓝·藕荷",
            "露蓝·桃粉",
            "露蓝·奶油黄",
            "露蓝·香槟金",
            "露蓝·米灰",
            "露蓝·燕麦",
            "松针墨绿·月白",
            "松针墨绿·玉色",
            "松针墨绿·松花",
            "松针墨绿·藕荷",
            "松针墨绿·桃粉",
            "松针墨绿·奶油黄",
            "松针墨绿·香槟金",
            "松针墨绿·米灰",
            "松针墨绿·燕麦",
            "森林绿·月白",
            "森林绿·玉色",
            "森林绿·松花",
            "森林绿·藕荷",
            "森林绿·桃粉",
            "森林绿·奶油黄",
            "森林绿·香槟金",
            "森林绿·米灰",
            "森林绿·燕麦",
            "苔绿·月白",
            "苔绿·玉色",
            "苔绿·松花",
            "苔绿·藕荷",
            "苔绿·桃粉",
            "苔绿·奶油黄",
            "苔绿·香槟金",
            "苔绿·米灰",
            "苔绿·燕麦",
            "墨绿·月白",
            "墨绿·玉色",
            "墨绿·松花",
            "墨绿·藕荷",
            "墨绿·桃粉",
            "墨绿·奶油黄",
            "墨绿·香槟金",
            "墨绿·米灰",
            "墨绿·燕麦",
            "竹青·月白",
            "竹青·玉色",
            "竹青·松花",
            "竹青·藕荷",
            "竹青·桃粉",
            "竹青·奶油黄",
            "竹青·香槟金",
            "竹青·米灰",
            "竹青·燕麦",
            "橄榄绿·月白",
            "橄榄绿·玉色",
            "橄榄绿·松花",
            "橄榄绿·藕荷",
            "橄榄绿·桃粉",
            "橄榄绿·奶油黄",
            "橄榄绿·香槟金",
            "橄榄绿·米灰",
            "橄榄绿·燕麦",
            "苔藓绿·月白",
            "苔藓绿·玉色",
            "苔藓绿·松花",
            "苔藓绿·藕荷",
            "苔藓绿·桃粉",
            "苔藓绿·奶油黄",
            "苔藓绿·香槟金",
            "苔藓绿·米灰",
            "苔藓绿·燕麦",
            "翡翠·月白",
            "翡翠·玉色",
            "翡翠·松花",
            "翡翠·藕荷",
            "翡翠·桃粉",
            "翡翠·奶油黄",
            "翡翠·香槟金",
            "翡翠·米灰",
            "翡翠·燕麦",
            "草绿·月白",
            "草绿·玉色",
            "草绿·松花",
            "草绿·藕荷",
            "草绿·桃粉",
            "草绿·奶油黄",
            "草绿·香槟金",
            "草绿·米灰",
            "草绿·燕麦",
            "鼠尾草·月白",
            "鼠尾草·玉色",
            "鼠尾草·松花",
            "鼠尾草·藕荷",
            "鼠尾草·桃粉",
            "鼠尾草·奶油黄",
            "鼠尾草·香槟金",
            "鼠尾草·米灰",
            "鼠尾草·燕麦",
            "薄荷绿·月白",
            "薄荷绿·玉色",
            "薄荷绿·松花",
            "薄荷绿·藕荷",
            "薄荷绿·桃粉",
            "薄荷绿·奶油黄",
            "薄荷绿·香槟金",
            "薄荷绿·米灰",
            "薄荷绿·燕麦",
            "黄绿·月白",
            "黄绿·玉色",
            "黄绿·松花",
            "黄绿·藕荷",
            "黄绿·桃粉",
            "黄绿·奶油黄",
            "黄绿·香槟金",
            "黄绿·米灰",
            "黄绿·燕麦",
            "苍绿·月白",
            "苍绿·玉色",
            "苍绿·松花",
            "苍绿·藕荷",
            "苍绿·桃粉",
            "苍绿·奶油黄",
            "苍绿·香槟金",
            "苍绿·米灰",
            "苍绿·燕麦",
            "青苔·月白",
            "青苔·玉色",
            "青苔·松花",
            "青苔·藕荷",
            "青苔·桃粉",
            "青苔·奶油黄",
            "青苔·香槟金",
            "青苔·米灰",
            "青苔·燕麦",
            "深松·月白",
            "深松·玉色",
            "深松·松花",
            "深松·藕荷",
            "深松·桃粉",
            "深松·奶油黄",
            "深松·香槟金",
            "深松·米灰",
            "深松·燕麦",
            "孔雀绿·月白",
            "孔雀绿·玉色",
            "孔雀绿·松花",
            "孔雀绿·藕荷",
            "孔雀绿·桃粉",
            "孔雀绿·奶油黄",
            "孔雀绿·香槟金",
            "孔雀绿·米灰",
            "孔雀绿·燕麦",
            "苔痕·月白",
            "苔痕·玉色",
            "苔痕·松花",
            "苔痕·藕荷",
            "苔痕·桃粉",
            "苔痕·奶油黄",
            "苔痕·香槟金",
            "苔痕·米灰",
            "苔痕·燕麦",
            "松绿·月白",
            "松绿·玉色",
            "松绿·松花",
            "松绿·藕荷",
            "松绿·桃粉",
            "松绿·奶油黄",
            "松绿·香槟金",
            "松绿·米灰",
            "松绿·燕麦",
            "杉绿·月白",
            "杉绿·玉色",
            "杉绿·松花",
            "杉绿·藕荷",
            "杉绿·桃粉",
            "杉绿·奶油黄",
            "杉绿·香槟金",
            "杉绿·米灰",
            "杉绿·燕麦",
            "柳绿·月白",
            "柳绿·玉色",
            "柳绿·松花",
            "柳绿·藕荷",
            "柳绿·桃粉",
            "柳绿·奶油黄",
            "柳绿·香槟金",
            "柳绿·米灰",
            "柳绿·燕麦",
            "豆绿·月白",
            "豆绿·玉色",
            "豆绿·松花",
            "豆绿·藕荷",
            "豆绿·桃粉",
            "豆绿·奶油黄",
            "豆绿·香槟金",
            "豆绿·米灰",
            "豆绿·燕麦",
            "茶绿·月白",
            "茶绿·玉色",
            "茶绿·松花",
            "茶绿·藕荷",
            "茶绿·桃粉",
            "茶绿·奶油黄",
            "茶绿·香槟金",
            "茶绿·米灰",
            "茶绿·燕麦",
            "葱绿·月白",
            "葱绿·玉色",
            "葱绿·松花",
            "葱绿·藕荷",
            "葱绿·桃粉",
            "葱绿·奶油黄",
            "葱绿·香槟金",
            "葱绿·米灰",
            "葱绿·燕麦",
            "苔青·月白",
            "苔青·玉色",
            "苔青·松花",
            "苔青·藕荷",
            "苔青·桃粉",
            "苔青·奶油黄",
            "苔青·香槟金",
            "苔青·米灰",
            "苔青·燕麦",
            "碧绿·月白",
            "碧绿·玉色",
            "碧绿·松花",
            "碧绿·藕荷",
            "碧绿·桃粉",
            "碧绿·奶油黄",
            "碧绿·香槟金",
            "碧绿·米灰",
            "碧绿·燕麦",
            "浅绿·月白",
            "浅绿·玉色",
            "浅绿·松花",
            "浅绿·藕荷",
            "浅绿·桃粉",
            "浅绿·奶油黄",
            "浅绿·香槟金",
            "浅绿·米灰",
            "浅绿·燕麦",
            "嫩绿·月白",
            "嫩绿·玉色",
            "嫩绿·松花",
            "嫩绿·藕荷",
            "嫩绿·桃粉",
            "嫩绿·奶油黄",
            "嫩绿·香槟金",
            "嫩绿·米灰",
            "嫩绿·燕麦",
            "新绿·月白",
            "新绿·玉色",
            "新绿·松花",
            "新绿·藕荷",
            "新绿·桃粉",
            "新绿·奶油黄",
            "新绿·香槟金",
            "新绿·米灰",
            "新绿·燕麦",
            "春绿·月白",
            "春绿·玉色",
            "春绿·松花",
            "春绿·藕荷",
            "春绿·桃粉",
            "春绿·奶油黄",
            "春绿·香槟金",
            "春绿·米灰",
            "春绿·燕麦",
            "苍翠·月白",
            "苍翠·玉色",
            "苍翠·松花",
            "苍翠·藕荷",
            "苍翠·桃粉",
            "苍翠·奶油黄",
            "苍翠·香槟金",
            "苍翠·米灰",
            "苍翠·燕麦",
            "翠青·月白",
            "翠青·玉色",
            "翠青·松花",
            "翠青·藕荷",
            "翠青·桃粉",
            "翠青·奶油黄",
            "翠青·香槟金",
            "翠青·米灰",
            "翠青·燕麦",
            "玉绿·月白",
            "玉绿·玉色",
            "玉绿·松花",
            "玉绿·藕荷",
            "玉绿·桃粉",
            "玉绿·奶油黄",
            "玉绿·香槟金",
            "玉绿·米灰",
            "玉绿·燕麦",
            "墨翠·月白",
            "墨翠·玉色",
            "墨翠·松花",
            "墨翠·藕荷",
            "墨翠·桃粉",
            "墨翠·奶油黄",
            "墨翠·香槟金",
            "墨翠·米灰",
            "墨翠·燕麦",
            "石松·月白",
            "石松·玉色",
            "石松·松花",
            "石松·藕荷",
            "石松·桃粉",
            "石松·奶油黄",
            "石松·香槟金",
            "石松·米灰",
            "石松·燕麦",
            "竹绿·月白",
            "竹绿·玉色",
            "竹绿·松花",
            "竹绿·藕荷",
            "竹绿·桃粉",
            "竹绿·奶油黄",
            "竹绿·香槟金",
            "竹绿·米灰",
            "竹绿·燕麦",
            "苇绿·月白",
            "苇绿·玉色",
            "苇绿·松花",
            "苇绿·藕荷",
            "苇绿·桃粉",
            "苇绿·奶油黄",
            "苇绿·香槟金",
            "苇绿·米灰",
            "苇绿·燕麦",
            "水绿·月白",
            "水绿·玉色",
            "水绿·松花",
            "水绿·藕荷",
            "水绿·桃粉",
            "水绿·奶油黄",
            "水绿·香槟金",
            "水绿·米灰",
            "水绿·燕麦",
            "石绿·月白",
            "石绿·玉色",
            "石绿·松花",
            "石绿·藕荷",
            "石绿·桃粉",
            "石绿·奶油黄",
            "石绿·香槟金",
            "石绿·米灰",
            "石绿·燕麦",
            "橄榄青·月白",
            "橄榄青·玉色",
            "橄榄青·松花",
            "橄榄青·藕荷",
            "橄榄青·桃粉",
            "橄榄青·奶油黄",
            "橄榄青·香槟金",
            "橄榄青·米灰",
            "橄榄青·燕麦",
            "苹果绿·月白",
            "苹果绿·玉色",
            "苹果绿·松花",
            "苹果绿·藕荷",
            "苹果绿·桃粉",
            "苹果绿·奶油黄",
            "苹果绿·香槟金",
            "苹果绿·米灰",
            "苹果绿·燕麦",
            "抹茶·月白",
            "抹茶·玉色",
            "抹茶·松花",
            "抹茶·藕荷",
            "抹茶·桃粉",
            "抹茶·奶油黄",
            "抹茶·香槟金",
            "抹茶·米灰",
            "抹茶·燕麦",
            "芦绿·月白",
            "芦绿·玉色",
            "芦绿·松花",
            "芦绿·藕荷",
            "芦绿·桃粉",
            "芦绿·奶油黄",
            "芦绿·香槟金",
            "芦绿·米灰",
            "芦绿·燕麦",
            "桉绿·月白",
            "桉绿·玉色",
            "桉绿·松花",
            "桉绿·藕荷",
            "桉绿·桃粉",
            "桉绿·奶油黄",
            "桉绿·香槟金",
            "桉绿·米灰",
            "桉绿·燕麦",
            "松烟·月白",
            "松烟·玉色",
            "松烟·松花",
            "松烟·藕荷",
            "松烟·桃粉",
            "松烟·奶油黄",
            "松烟·香槟金",
            "松烟·米灰",
            "松烟·燕麦",
            "苇青·月白",
            "苇青·玉色",
            "苇青·松花",
            "苇青·藕荷",
            "苇青·桃粉",
            "苇青·奶油黄",
            "苇青·香槟金",
            "苇青·米灰",
            "苇青·燕麦",
            "蕨绿·月白",
            "蕨绿·玉色",
            "蕨绿·松花",
            "蕨绿·藕荷",
            "蕨绿·桃粉",
            "蕨绿·奶油黄",
            "蕨绿·香槟金",
            "蕨绿·米灰",
            "蕨绿·燕麦",
            "苔灰·月白",
            "苔灰·玉色",
            "苔灰·松花",
            "苔灰·藕荷",
            "苔灰·桃粉",
            "苔灰·奶油黄",
            "苔灰·香槟金",
            "苔灰·米灰",
            "苔灰·燕麦",
            "松青·月白",
            "松青·玉色",
            "松青·松花",
            "松青·藕荷",
            "松青·桃粉",
            "松青·奶油黄",
            "松青·香槟金",
            "松青·米灰",
            "松青·燕麦",
            "杉青·月白",
            "杉青·玉色",
            "杉青·松花",
            "杉青·藕荷",
            "杉青·桃粉",
            "杉青·奶油黄",
            "杉青·香槟金",
            "杉青·米灰",
            "杉青·燕麦",
            "柳青·月白",
            "柳青·玉色",
            "柳青·松花",
            "柳青·藕荷",
            "柳青·桃粉",
            "柳青·奶油黄",
            "柳青·香槟金",
            "柳青·米灰",
            "柳青·燕麦",
            "豆青·月白",
            "豆青·玉色",
            "豆青·松花",
            "豆青·藕荷",
            "豆青·桃粉",
            "豆青·奶油黄",
            "豆青·香槟金",
            "豆青·米灰",
            "豆青·燕麦",
            "茶青·月白",
            "茶青·玉色",
            "茶青·松花",
            "茶青·藕荷",
            "茶青·桃粉",
            "茶青·奶油黄",
            "茶青·香槟金",
            "茶青·米灰",
            "茶青·燕麦",
            "葱青·月白",
            "葱青·玉色",
            "葱青·松花",
            "葱青·藕荷",
            "葱青·桃粉",
            "葱青·奶油黄",
            "葱青·香槟金",
            "葱青·米灰",
            "葱青·燕麦",
            "竹翠·月白",
            "竹翠·玉色",
            "竹翠·松花",
            "竹翠·藕荷",
            "竹翠·桃粉",
            "竹翠·奶油黄",
            "竹翠·香槟金",
            "竹翠·米灰",
            "竹翠·燕麦",
            "翠绿·月白",
            "翠绿·玉色",
            "翠绿·松花",
            "翠绿·藕荷",
            "翠绿·桃粉",
            "翠绿·奶油黄",
            "翠绿·香槟金",
            "翠绿·米灰",
            "翠绿·燕麦",
            "浅翠·月白",
            "浅翠·玉色",
            "浅翠·松花",
            "浅翠·藕荷",
            "浅翠·桃粉",
            "浅翠·奶油黄",
            "浅翠·香槟金",
            "浅翠·米灰",
            "浅翠·燕麦",
            "春碧·月白",
            "春碧·玉色",
            "春碧·松花",
            "春碧·藕荷",
            "春碧·桃粉",
            "春碧·奶油黄",
            "春碧·香槟金",
            "春碧·米灰",
            "春碧·燕麦",
            "新碧·月白",
            "新碧·玉色",
            "新碧·松花",
            "新碧·藕荷",
            "新碧·桃粉",
            "新碧·奶油黄",
            "新碧·香槟金",
            "新碧·米灰",
            "新碧·燕麦",
            "芦青·月白",
            "芦青·玉色",
            "芦青·松花",
            "芦青·藕荷",
            "芦青·桃粉",
            "芦青·奶油黄",
            "芦青·香槟金",
            "芦青·米灰",
            "芦青·燕麦",
            "苇翠·月白",
            "苇翠·玉色",
            "苇翠·松花",
            "苇翠·藕荷",
            "苇翠·桃粉",
            "苇翠·奶油黄",
            "苇翠·香槟金",
            "苇翠·米灰",
            "苇翠·燕麦",
            "蕨青·月白",
            "蕨青·玉色",
            "蕨青·松花",
            "蕨青·藕荷",
            "蕨青·桃粉",
            "蕨青·奶油黄",
            "蕨青·香槟金",
            "蕨青·米灰",
            "蕨青·燕麦",
            "桉青·月白",
            "桉青·玉色",
            "桉青·松花",
            "桉青·藕荷",
            "桉青·桃粉",
            "桉青·奶油黄",
            "桉青·香槟金",
            "桉青·米灰",
            "桉青·燕麦",
            "苹果青·月白",
            "苹果青·玉色",
            "苹果青·松花",
            "苹果青·藕荷",
            "苹果青·桃粉",
            "苹果青·奶油黄",
            "苹果青·香槟金",
            "苹果青·米灰",
            "苹果青·燕麦",
            "抹茶绿·月白",
            "抹茶绿·玉色",
            "抹茶绿·松花",
            "抹茶绿·藕荷",
            "抹茶绿·桃粉",
            "抹茶绿·奶油黄",
            "抹茶绿·香槟金",
            "抹茶绿·米灰",
            "抹茶绿·燕麦",
            "草青·月白",
            "草青·玉色",
            "草青·松花",
            "草青·藕荷",
            "草青·桃粉",
            "草青·奶油黄",
            "草青·香槟金",
            "草青·米灰",
            "草青·燕麦",
            "嫩青·月白",
            "嫩青·玉色",
            "嫩青·松花",
            "嫩青·藕荷",
            "嫩青·桃粉",
            "嫩青·奶油黄",
            "嫩青·香槟金",
            "嫩青·米灰",
            "嫩青·燕麦",
            "苔碧·月白",
            "苔碧·玉色",
            "苔碧·松花",
            "苔碧·藕荷",
            "苔碧·桃粉",
            "苔碧·奶油黄",
            "苔碧·香槟金",
            "苔碧·米灰",
            "苔碧·燕麦",
            "苍碧·月白",
            "苍碧·玉色",
            "苍碧·松花",
            "苍碧·藕荷",
            "苍碧·桃粉",
            "苍碧·奶油黄",
            "苍碧·香槟金",
            "苍碧·米灰",
            "苍碧·燕麦",
            "酒红·月白",
            "酒红·玉色",
            "酒红·松花",
            "酒红·藕荷",
            "酒红·桃粉",
            "酒红·奶油黄",
            "酒红·香槟金",
            "酒红·米灰",
            "酒红·燕麦",
            "胭脂红·月白",
            "胭脂红·玉色",
            "胭脂红·松花",
            "胭脂红·藕荷",
            "胭脂红·桃粉",
            "胭脂红·奶油黄",
            "胭脂红·香槟金",
            "胭脂红·米灰",
            "胭脂红·燕麦",
            "朱砂·月白",
            "朱砂·玉色",
            "朱砂·松花",
            "朱砂·藕荷",
            "朱砂·桃粉",
            "朱砂·奶油黄",
            "朱砂·香槟金",
            "朱砂·米灰",
            "朱砂·燕麦",
            "海棠红·月白",
            "海棠红·玉色",
            "海棠红·松花",
            "海棠红·藕荷",
            "海棠红·桃粉",
            "海棠红·奶油黄",
            "海棠红·香槟金",
            "海棠红·米灰",
            "海棠红·燕麦",
            "珊瑚粉·月白",
            "珊瑚粉·玉色",
            "珊瑚粉·松花",
            "珊瑚粉·藕荷",
            "珊瑚粉·桃粉",
            "珊瑚粉·奶油黄",
            "珊瑚粉·香槟金",
            "珊瑚粉·米灰",
            "珊瑚粉·燕麦",
            "枫叶红·月白",
            "枫叶红·玉色",
            "枫叶红·松花",
            "枫叶红·藕荷",
            "枫叶红·桃粉",
            "枫叶红·奶油黄",
            "枫叶红·香槟金",
            "枫叶红·米灰",
            "枫叶红·燕麦",
            "砖红·月白",
            "砖红·玉色",
            "砖红·松花",
            "砖红·藕荷",
            "砖红·桃粉",
            "砖红·奶油黄",
            "砖红·香槟金",
            "砖红·米灰",
            "砖红·燕麦",
            "珊瑚红·月白",
            "珊瑚红·玉色",
            "珊瑚红·松花",
            "珊瑚红·藕荷",
            "珊瑚红·桃粉",
            "珊瑚红·奶油黄",
            "珊瑚红·香槟金",
            "珊瑚红·米灰",
            "珊瑚红·燕麦",
            "玫红·月白",
            "玫红·玉色",
            "玫红·松花",
            "玫红·藕荷",
            "玫红·桃粉",
            "玫红·奶油黄",
            "玫红·香槟金",
            "玫红·米灰",
            "玫红·燕麦",
            "玫瑰粉·月白",
            "玫瑰粉·玉色",
            "玫瑰粉·松花",
            "玫瑰粉·藕荷",
            "玫瑰粉·桃粉",
            "玫瑰粉·奶油黄",
            "玫瑰粉·香槟金",
            "玫瑰粉·米灰",
            "玫瑰粉·燕麦",
            "猩红·月白",
            "猩红·玉色",
            "猩红·松花",
            "猩红·藕荷",
            "猩红·桃粉",
            "猩红·奶油黄",
            "猩红·香槟金",
            "猩红·米灰",
            "猩红·燕麦",
            "石榴红·月白",
            "石榴红·玉色",
            "石榴红·松花",
            "石榴红·藕荷",
            "石榴红·桃粉",
            "石榴红·奶油黄",
            "石榴红·香槟金",
            "石榴红·米灰",
            "石榴红·燕麦",
            "豆沙·月白",
            "豆沙·玉色",
            "豆沙·松花",
            "豆沙·藕荷",
            "豆沙·桃粉",
            "豆沙·奶油黄",
            "豆沙·香槟金",
            "豆沙·米灰",
            "豆沙·燕麦",
            "赤陶·月白",
            "赤陶·玉色",
            "赤陶·松花",
            "赤陶·藕荷",
            "赤陶·桃粉",
            "赤陶·奶油黄",
            "赤陶·香槟金",
            "赤陶·米灰",
            "赤陶·燕麦",
            "藕粉·月白",
            "藕粉·玉色",
            "藕粉·松花",
            "藕粉·藕荷",
            "藕粉·桃粉",
            "藕粉·奶油黄",
            "藕粉·香槟金",
            "藕粉·米灰",
            "藕粉·燕麦",
            "樱粉·月白",
            "樱粉·玉色",
            "樱粉·松花",
            "樱粉·藕荷",
            "樱粉·桃粉",
            "樱粉·奶油黄",
            "樱粉·香槟金",
            "樱粉·米灰",
            "樱粉·燕麦",
            "绯红·月白",
            "绯红·玉色",
            "绯红·松花",
            "绯红·藕荷",
            "绯红·桃粉",
            "绯红·奶油黄",
            "绯红·香槟金",
            "绯红·米灰",
            "绯红·燕麦",
            "桃红·月白",
            "桃红·玉色",
            "桃红·松花",
            "桃红·藕荷",
            "桃红·桃粉",
            "桃红·奶油黄",
            "桃红·香槟金",
            "桃红·米灰",
            "桃红·燕麦",
            "枣红·月白",
            "枣红·玉色",
            "枣红·松花",
            "枣红·藕荷",
            "枣红·桃粉",
            "枣红·奶油黄",
            "枣红·香槟金",
            "枣红·米灰",
            "枣红·燕麦",
            "铁锈红·月白",
            "铁锈红·玉色",
            "铁锈红·松花",
            "铁锈红·藕荷",
            "铁锈红·桃粉",
            "铁锈红·奶油黄",
            "铁锈红·香槟金",
            "铁锈红·米灰",
            "铁锈红·燕麦",
            "珊瑚·月白",
            "珊瑚·玉色",
            "珊瑚·松花",
            "珊瑚·藕荷",
            "珊瑚·桃粉",
            "珊瑚·奶油黄",
            "珊瑚·香槟金",
            "珊瑚·米灰",
            "珊瑚·燕麦",
            "玫瑰红·月白",
            "玫瑰红·玉色",
            "玫瑰红·松花",
            "玫瑰红·藕荷",
            "玫瑰红·桃粉",
            "玫瑰红·奶油黄",
            "玫瑰红·香槟金",
            "玫瑰红·米灰",
            "玫瑰红·燕麦",
            "苋红·月白",
            "苋红·玉色",
            "苋红·松花",
            "苋红·藕荷",
            "苋红·桃粉",
            "苋红·奶油黄",
            "苋红·香槟金",
            "苋红·米灰",
            "苋红·燕麦",
            "祭红·月白",
            "祭红·玉色",
            "祭红·松花",
            "祭红·藕荷",
            "祭红·桃粉",
            "祭红·奶油黄",
            "祭红·香槟金",
            "祭红·米灰",
            "祭红·燕麦",
            "妃色·月白",
            "妃色·玉色",
            "妃色·松花",
            "妃色·藕荷",
            "妃色·桃粉",
            "妃色·奶油黄",
            "妃色·香槟金",
            "妃色·米灰",
            "妃色·燕麦",
            "檀红·月白",
            "檀红·玉色",
            "檀红·松花",
            "檀红·藕荷",
            "檀红·桃粉",
            "檀红·奶油黄",
            "檀红·香槟金",
            "檀红·米灰",
            "檀红·燕麦",
            "茜红·月白",
            "茜红·玉色",
            "茜红·松花",
            "茜红·藕荷",
            "茜红·桃粉",
            "茜红·奶油黄",
            "茜红·香槟金",
            "茜红·米灰",
            "茜红·燕麦",
            "绛红·月白",
            "绛红·玉色",
            "绛红·松花",
            "绛红·藕荷",
            "绛红·桃粉",
            "绛红·奶油黄",
            "绛红·香槟金",
            "绛红·米灰",
            "绛红·燕麦",
            "蔷薇·月白",
            "蔷薇·玉色",
            "蔷薇·松花",
            "蔷薇·藕荷",
            "蔷薇·桃粉",
            "蔷薇·奶油黄",
            "蔷薇·香槟金",
            "蔷薇·米灰",
            "蔷薇·燕麦",
            "丹红·月白",
            "丹红·玉色",
            "丹红·松花",
            "丹红·藕荷",
            "丹红·桃粉",
            "丹红·奶油黄",
            "丹红·香槟金",
            "丹红·米灰",
            "丹红·燕麦",
            "赤丹·月白",
            "赤丹·玉色",
            "赤丹·松花",
            "赤丹·藕荷",
            "赤丹·桃粉",
            "赤丹·奶油黄",
            "赤丹·香槟金",
            "赤丹·米灰",
            "赤丹·燕麦",
            "火红·月白",
            "火红·玉色",
            "火红·松花",
            "火红·藕荷",
            "火红·桃粉",
            "火红·奶油黄",
            "火红·香槟金",
            "火红·米灰",
            "火红·燕麦",
            "胭脂粉·月白",
            "胭脂粉·玉色",
            "胭脂粉·松花",
            "胭脂粉·藕荷",
            "胭脂粉·桃粉",
            "胭脂粉·奶油黄",
            "胭脂粉·香槟金",
            "胭脂粉·米灰",
            "胭脂粉·燕麦",
            "樱花·月白",
            "樱花·玉色",
            "樱花·松花",
            "樱花·藕荷",
            "樱花·桃粉",
            "樱花·奶油黄",
            "樱花·香槟金",
            "樱花·米灰",
            "樱花·燕麦",
            "红梅·月白",
            "红梅·玉色",
            "红梅·松花",
            "红梅·藕荷",
            "红梅·桃粉",
            "红梅·奶油黄",
            "红梅·香槟金",
            "红梅·米灰",
            "红梅·燕麦",
            "朱樱·月白",
            "朱樱·玉色",
            "朱樱·松花",
            "朱樱·藕荷",
            "朱樱·桃粉",
            "朱樱·奶油黄",
            "朱樱·香槟金",
            "朱樱·米灰",
            "朱樱·燕麦",
            "薄红·月白",
            "薄红·玉色",
            "薄红·松花",
            "薄红·藕荷",
            "薄红·桃粉",
            "薄红·奶油黄",
            "薄红·香槟金",
            "薄红·米灰",
            "薄红·燕麦",
            "酡红·月白",
            "酡红·玉色",
            "酡红·松花",
            "酡红·藕荷",
            "酡红·桃粉",
            "酡红·奶油黄",
            "酡红·香槟金",
            "酡红·米灰",
            "酡红·燕麦",
            "嫣红·月白",
            "嫣红·玉色",
            "嫣红·松花",
            "嫣红·藕荷",
            "嫣红·桃粉",
            "嫣红·奶油黄",
            "嫣红·香槟金",
            "嫣红·米灰",
            "嫣红·燕麦",
            "红莲·月白",
            "红莲·玉色",
            "红莲·松花",
            "红莲·藕荷",
            "红莲·桃粉",
            "红莲·奶油黄",
            "红莲·香槟金",
            "红莲·米灰",
            "红莲·燕麦",
            "缇色·月白",
            "缇色·玉色",
            "缇色·松花",
            "缇色·藕荷",
            "缇色·桃粉",
            "缇色·奶油黄",
            "缇色·香槟金",
            "缇色·米灰",
            "缇色·燕麦",
            "杏粉·月白",
            "杏粉·玉色",
            "杏粉·松花",
            "杏粉·藕荷",
            "杏粉·桃粉",
            "杏粉·奶油黄",
            "杏粉·香槟金",
            "杏粉·米灰",
            "杏粉·燕麦",
            "樱红·月白",
            "樱红·玉色",
            "樱红·松花",
            "樱红·藕荷",
            "樱红·桃粉",
            "樱红·奶油黄",
            "樱红·香槟金",
            "樱红·米灰",
            "樱红·燕麦",
            "玫粉·月白",
            "玫粉·玉色",
            "玫粉·松花",
            "玫粉·藕荷",
            "玫粉·桃粉",
            "玫粉·奶油黄",
            "玫粉·香槟金",
            "玫粉·米灰",
            "玫粉·燕麦",
            "珊瑚橘·月白",
            "珊瑚橘·玉色",
            "珊瑚橘·松花",
            "珊瑚橘·藕荷",
            "珊瑚橘·桃粉",
            "珊瑚橘·奶油黄",
            "珊瑚橘·香槟金",
            "珊瑚橘·米灰",
            "珊瑚橘·燕麦",
            "柿红·月白",
            "柿红·玉色",
            "柿红·松花",
            "柿红·藕荷",
            "柿红·桃粉",
            "柿红·奶油黄",
            "柿红·香槟金",
            "柿红·米灰",
            "柿红·燕麦",
            "枣泥·月白",
            "枣泥·玉色",
            "枣泥·松花",
            "枣泥·藕荷",
            "枣泥·桃粉",
            "枣泥·奶油黄",
            "枣泥·香槟金",
            "枣泥·米灰",
            "枣泥·燕麦",
            "酒玫·月白",
            "酒玫·玉色",
            "酒玫·松花",
            "酒玫·藕荷",
            "酒玫·桃粉",
            "酒玫·奶油黄",
            "酒玫·香槟金",
            "酒玫·米灰",
            "酒玫·燕麦",
            "胭脂赤·月白",
            "胭脂赤·玉色",
            "胭脂赤·松花",
            "胭脂赤·藕荷",
            "胭脂赤·桃粉",
            "胭脂赤·奶油黄",
            "胭脂赤·香槟金",
            "胭脂赤·米灰",
            "胭脂赤·燕麦",
            "海棠粉·月白",
            "海棠粉·玉色",
            "海棠粉·松花",
            "海棠粉·藕荷",
            "海棠粉·桃粉",
            "海棠粉·奶油黄",
            "海棠粉·香槟金",
            "海棠粉·米灰",
            "海棠粉·燕麦",
            "桃夭·月白",
            "桃夭·玉色",
            "桃夭·松花",
            "桃夭·藕荷",
            "桃夭·桃粉",
            "桃夭·奶油黄",
            "桃夭·香槟金",
            "桃夭·米灰",
            "桃夭·燕麦",
            "榴红·月白",
            "榴红·玉色",
            "榴红·松花",
            "榴红·藕荷",
            "榴红·桃粉",
            "榴红·奶油黄",
            "榴红·香槟金",
            "榴红·米灰",
            "榴红·燕麦",
            "赤樱·月白",
            "赤樱·玉色",
            "赤樱·松花",
            "赤樱·藕荷",
            "赤樱·桃粉",
            "赤樱·奶油黄",
            "赤樱·香槟金",
            "赤樱·米灰",
            "赤樱·燕麦",
            "茜粉·月白",
            "茜粉·玉色",
            "茜粉·松花",
            "茜粉·藕荷",
            "茜粉·桃粉",
            "茜粉·奶油黄",
            "茜粉·香槟金",
            "茜粉·米灰",
            "茜粉·燕麦",
            "绯桃·月白",
            "绯桃·玉色",
            "绯桃·松花",
            "绯桃·藕荷",
            "绯桃·桃粉",
            "绯桃·奶油黄",
            "绯桃·香槟金",
            "绯桃·米灰",
            "绯桃·燕麦",
            "红檀·月白",
            "红檀·玉色",
            "红檀·松花",
            "红檀·藕荷",
            "红檀·桃粉",
            "红檀·奶油黄",
            "红檀·香槟金",
            "红檀·米灰",
            "红檀·燕麦",
            "绛桃·月白",
            "绛桃·玉色",
            "绛桃·松花",
            "绛桃·藕荷",
            "绛桃·桃粉",
            "绛桃·奶油黄",
            "绛桃·香槟金",
            "绛桃·米灰",
            "绛桃·燕麦",
            "朱槿·月白",
            "朱槿·玉色",
            "朱槿·松花",
            "朱槿·藕荷",
            "朱槿·桃粉",
            "朱槿·奶油黄",
            "朱槿·香槟金",
            "朱槿·米灰",
            "朱槿·燕麦",
            "藕红·月白",
            "藕红·玉色",
            "藕红·松花",
            "藕红·藕荷",
            "藕红·桃粉",
            "藕红·奶油黄",
            "藕红·香槟金",
            "藕红·米灰",
            "藕红·燕麦",
            "紫棠·月白",
            "紫棠·玉色",
            "紫棠·松花",
            "紫棠·藕荷",
            "紫棠·桃粉",
            "紫棠·奶油黄",
            "紫棠·香槟金",
            "紫棠·米灰",
            "紫棠·燕麦",
            "绛紫·月白",
            "绛紫·玉色",
            "绛紫·松花",
            "绛紫·藕荷",
            "绛紫·桃粉",
            "绛紫·奶油黄",
            "绛紫·香槟金",
            "绛紫·米灰",
            "绛紫·燕麦",
            "暗紫·月白",
            "暗紫·玉色",
            "暗紫·松花",
            "暗紫·藕荷",
            "暗紫·桃粉",
            "暗紫·奶油黄",
            "暗紫·香槟金",
            "暗紫·米灰",
            "暗紫·燕麦",
            "藕紫·月白",
            "藕紫·玉色",
            "藕紫·松花",
            "藕紫·藕荷",
            "藕紫·桃粉",
            "藕紫·奶油黄",
            "藕紫·香槟金",
            "藕紫·米灰",
            "藕紫·燕麦",
            "葡萄紫·月白",
            "葡萄紫·玉色",
            "葡萄紫·松花",
            "葡萄紫·藕荷",
            "葡萄紫·桃粉",
            "葡萄紫·奶油黄",
            "葡萄紫·香槟金",
            "葡萄紫·米灰",
            "葡萄紫·燕麦",
            "梅子紫·月白",
            "梅子紫·玉色",
            "梅子紫·松花",
            "梅子紫·藕荷",
            "梅子紫·桃粉",
            "梅子紫·奶油黄",
            "梅子紫·香槟金",
            "梅子紫·米灰",
            "梅子紫·燕麦",
            "暮紫·月白",
            "暮紫·玉色",
            "暮紫·松花",
            "暮紫·藕荷",
            "暮紫·桃粉",
            "暮紫·奶油黄",
            "暮紫·香槟金",
            "暮紫·米灰",
            "暮紫·燕麦",
            "品紫·月白",
            "品紫·玉色",
            "品紫·松花",
            "品紫·藕荷",
            "品紫·桃粉",
            "品紫·奶油黄",
            "品紫·香槟金",
            "品紫·米灰",
            "品紫·燕麦",
            "紫罗兰·月白",
            "紫罗兰·玉色",
            "紫罗兰·松花",
            "紫罗兰·藕荷",
            "紫罗兰·桃粉",
            "紫罗兰·奶油黄",
            "紫罗兰·香槟金",
            "紫罗兰·米灰",
            "紫罗兰·燕麦",
            "兰紫·月白",
            "兰紫·玉色",
            "兰紫·松花",
            "兰紫·藕荷",
            "兰紫·桃粉",
            "兰紫·奶油黄",
            "兰紫·香槟金",
            "兰紫·米灰",
            "兰紫·燕麦",
            "紫丁香·月白",
            "紫丁香·玉色",
            "紫丁香·松花",
            "紫丁香·藕荷",
            "紫丁香·桃粉",
            "紫丁香·奶油黄",
            "紫丁香·香槟金",
            "紫丁香·米灰",
            "紫丁香·燕麦",
            "烟紫·月白",
            "烟紫·玉色",
            "烟紫·松花",
            "烟紫·藕荷",
            "烟紫·桃粉",
            "烟紫·奶油黄",
            "烟紫·香槟金",
            "烟紫·米灰",
            "烟紫·燕麦",
            "墨紫·月白",
            "墨紫·玉色",
            "墨紫·松花",
            "墨紫·藕荷",
            "墨紫·桃粉",
            "墨紫·奶油黄",
            "墨紫·香槟金",
            "墨紫·米灰",
            "墨紫·燕麦",
            "紫檀·月白",
            "紫檀·玉色",
            "紫檀·松花",
            "紫檀·藕荷",
            "紫檀·桃粉",
            "紫檀·奶油黄",
            "紫檀·香槟金",
            "紫檀·米灰",
            "紫檀·燕麦",
            "紫晶·月白",
            "紫晶·玉色",
            "紫晶·松花",
            "紫晶·藕荷",
            "紫晶·桃粉",
            "紫晶·奶油黄",
            "紫晶·香槟金",
            "紫晶·米灰",
            "紫晶·燕麦",
            "绛珠·月白",
            "绛珠·玉色",
            "绛珠·松花",
            "绛珠·藕荷",
            "绛珠·桃粉",
            "绛珠·奶油黄",
            "绛珠·香槟金",
            "绛珠·米灰",
            "绛珠·燕麦",
            "青莲·月白",
            "青莲·玉色",
            "青莲·松花",
            "青莲·藕荷",
            "青莲·桃粉",
            "青莲·奶油黄",
            "青莲·香槟金",
            "青莲·米灰",
            "青莲·燕麦",
            "雪紫·月白",
            "雪紫·玉色",
            "雪紫·松花",
            "雪紫·藕荷",
            "雪紫·桃粉",
            "雪紫·奶油黄",
            "雪紫·香槟金",
            "雪紫·米灰",
            "雪紫·燕麦",
            "丁香紫·月白",
            "丁香紫·玉色",
            "丁香紫·松花",
            "丁香紫·藕荷",
            "丁香紫·桃粉",
            "丁香紫·奶油黄",
            "丁香紫·香槟金",
            "丁香紫·米灰",
            "丁香紫·燕麦",
            "淡紫·月白",
            "淡紫·玉色",
            "淡紫·松花",
            "淡紫·藕荷",
            "淡紫·桃粉",
            "淡紫·奶油黄",
            "淡紫·香槟金",
            "淡紫·米灰",
            "淡紫·燕麦",
            "浅紫·月白",
            "浅紫·玉色",
            "浅紫·松花",
            "浅紫·藕荷",
            "浅紫·桃粉",
            "浅紫·奶油黄",
            "浅紫·香槟金",
            "浅紫·米灰",
            "浅紫·燕麦",
            "紫藤·月白",
            "紫藤·玉色",
            "紫藤·松花",
            "紫藤·藕荷",
            "紫藤·桃粉",
            "紫藤·奶油黄",
            "紫藤·香槟金",
            "紫藤·米灰",
            "紫藤·燕麦",
            "藤紫·月白",
            "藤紫·玉色",
            "藤紫·松花",
            "藤紫·藕荷",
            "藤紫·桃粉",
            "藤紫·奶油黄",
            "藤紫·香槟金",
            "藤紫·米灰",
            "藤紫·燕麦",
            "紫云·月白",
            "紫云·玉色",
            "紫云·松花",
            "紫云·藕荷",
            "紫云·桃粉",
            "紫云·奶油黄",
            "紫云·香槟金",
            "紫云·米灰",
            "紫云·燕麦",
            "紫烟·月白",
            "紫烟·玉色",
            "紫烟·松花",
            "紫烟·藕荷",
            "紫烟·桃粉",
            "紫烟·奶油黄",
            "紫烟·香槟金",
            "紫烟·米灰",
            "紫烟·燕麦",
            "紫陌·月白",
            "紫陌·玉色",
            "紫陌·松花",
            "紫陌·藕荷",
            "紫陌·桃粉",
            "紫陌·奶油黄",
            "紫陌·香槟金",
            "紫陌·米灰",
            "紫陌·燕麦",
            "紫苑·月白",
            "紫苑·玉色",
            "紫苑·松花",
            "紫苑·藕荷",
            "紫苑·桃粉",
            "紫苑·奶油黄",
            "紫苑·香槟金",
            "紫苑·米灰",
            "紫苑·燕麦",
            "紫贝·月白",
            "紫贝·玉色",
            "紫贝·松花",
            "紫贝·藕荷",
            "紫贝·桃粉",
            "紫贝·奶油黄",
            "紫贝·香槟金",
            "紫贝·米灰",
            "紫贝·燕麦",
            "紫堇·月白",
            "紫堇·玉色",
            "紫堇·松花",
            "紫堇·藕荷",
            "紫堇·桃粉",
            "紫堇·奶油黄",
            "紫堇·香槟金",
            "紫堇·米灰",
            "紫堇·燕麦",
            "檀紫·月白",
            "檀紫·玉色",
            "檀紫·松花",
            "檀紫·藕荷",
            "檀紫·桃粉",
            "檀紫·奶油黄",
            "檀紫·香槟金",
            "檀紫·米灰",
            "檀紫·燕麦",
            "蓝紫·月白",
            "蓝紫·玉色",
            "蓝紫·松花",
            "蓝紫·藕荷",
            "蓝紫·桃粉",
            "蓝紫·奶油黄",
            "蓝紫·香槟金",
            "蓝紫·米灰",
            "蓝紫·燕麦",
            "霞紫·月白",
            "霞紫·玉色",
            "霞紫·松花",
            "霞紫·藕荷",
            "霞紫·桃粉",
            "霞紫·奶油黄",
            "霞紫·香槟金",
            "霞紫·米灰",
            "霞紫·燕麦",
            "葡萄·月白",
            "葡萄·玉色",
            "葡萄·松花",
            "葡萄·藕荷",
            "葡萄·桃粉",
            "葡萄·奶油黄",
            "葡萄·香槟金",
            "葡萄·米灰",
            "葡萄·燕麦",
            "梅紫·月白",
            "梅紫·玉色",
            "梅紫·松花",
            "梅紫·藕荷",
            "梅紫·桃粉",
            "梅紫·奶油黄",
            "梅紫·香槟金",
            "梅紫·米灰",
            "梅紫·燕麦",
            "乌紫·月白",
            "乌紫·玉色",
            "乌紫·松花",
            "乌紫·藕荷",
            "乌紫·桃粉",
            "乌紫·奶油黄",
            "乌紫·香槟金",
            "乌紫·米灰",
            "乌紫·燕麦",
            "夜紫·月白",
            "夜紫·玉色",
            "夜紫·松花",
            "夜紫·藕荷",
            "夜紫·桃粉",
            "夜紫·奶油黄",
            "夜紫·香槟金",
            "夜紫·米灰",
            "夜紫·燕麦",
            "紫萝·月白",
            "紫萝·玉色",
            "紫萝·松花",
            "紫萝·藕荷",
            "紫萝·桃粉",
            "紫萝·奶油黄",
            "紫萝·香槟金",
            "紫萝·米灰",
            "紫萝·燕麦",
            "紫珠·月白",
            "紫珠·玉色",
            "紫珠·松花",
            "紫珠·藕荷",
            "紫珠·桃粉",
            "紫珠·奶油黄",
            "紫珠·香槟金",
            "紫珠·米灰",
            "紫珠·燕麦",
            "紫萍·月白",
            "紫萍·玉色",
            "紫萍·松花",
            "紫萍·藕荷",
            "紫萍·桃粉",
            "紫萍·奶油黄",
            "紫萍·香槟金",
            "紫萍·米灰",
            "紫萍·燕麦",
            "紫茸·月白",
            "紫茸·玉色",
            "紫茸·松花",
            "紫茸·藕荷",
            "紫茸·桃粉",
            "紫茸·奶油黄",
            "紫茸·香槟金",
            "紫茸·米灰",
            "紫茸·燕麦",
            "紫茉莉·月白",
            "紫茉莉·玉色",
            "紫茉莉·松花",
            "紫茉莉·藕荷",
            "紫茉莉·桃粉",
            "紫茉莉·奶油黄",
            "紫茉莉·香槟金",
            "紫茉莉·米灰",
            "紫茉莉·燕麦",
            "紫薇·月白",
            "紫薇·玉色",
            "紫薇·松花",
            "紫薇·藕荷",
            "紫薇·桃粉",
            "紫薇·奶油黄",
            "紫薇·香槟金",
            "紫薇·米灰",
            "紫薇·燕麦",
            "紫葵·月白",
            "紫葵·玉色",
            "紫葵·松花",
            "紫葵·藕荷",
            "紫葵·桃粉",
            "紫葵·奶油黄",
            "紫葵·香槟金",
            "紫葵·米灰",
            "紫葵·燕麦",
            "紫荷·月白",
            "紫荷·玉色",
            "紫荷·松花",
            "紫荷·藕荷",
            "紫荷·桃粉",
            "紫荷·奶油黄",
            "紫荷·香槟金",
            "紫荷·米灰",
            "紫荷·燕麦",
            "紫鹃·月白",
            "紫鹃·玉色",
            "紫鹃·松花",
            "紫鹃·藕荷",
            "紫鹃·桃粉",
            "紫鹃·奶油黄",
            "紫鹃·香槟金",
            "紫鹃·米灰",
            "紫鹃·燕麦",
            "紫竹·月白",
            "紫竹·玉色",
            "紫竹·松花",
            "紫竹·藕荷",
            "紫竹·桃粉",
            "紫竹·奶油黄",
            "紫竹·香槟金",
            "紫竹·米灰",
            "紫竹·燕麦",
            "紫芸·月白",
            "紫芸·玉色",
            "紫芸·松花",
            "紫芸·藕荷",
            "紫芸·桃粉",
            "紫芸·奶油黄",
            "紫芸·香槟金",
            "紫芸·米灰",
            "紫芸·燕麦",
            "紫芝·月白",
            "紫芝·玉色",
            "紫芝·松花",
            "紫芝·藕荷",
            "紫芝·桃粉",
            "紫芝·奶油黄",
            "紫芝·香槟金",
            "紫芝·米灰",
            "紫芝·燕麦",
            "紫菱·月白",
            "紫菱·玉色",
            "紫菱·松花",
            "紫菱·藕荷",
            "紫菱·桃粉",
            "紫菱·奶油黄",
            "紫菱·香槟金",
            "紫菱·米灰",
            "紫菱·燕麦",
            "紫兰·月白",
            "紫兰·玉色",
            "紫兰·松花",
            "紫兰·藕荷",
            "紫兰·桃粉",
            "紫兰·奶油黄",
            "紫兰·香槟金",
            "紫兰·米灰",
            "紫兰·燕麦",
            "紫梅·月白",
            "紫梅·玉色",
            "紫梅·松花",
            "紫梅·藕荷",
            "紫梅·桃粉",
            "紫梅·奶油黄",
            "紫梅·香槟金",
            "紫梅·米灰",
            "紫梅·燕麦",
            "紫霜·月白",
            "紫霜·玉色",
            "紫霜·松花",
            "紫霜·藕荷",
            "紫霜·桃粉",
            "紫霜·奶油黄",
            "紫霜·香槟金",
            "紫霜·米灰",
            "紫霜·燕麦",
            "紫绡·月白",
            "紫绡·玉色",
            "紫绡·松花",
            "紫绡·藕荷",
            "紫绡·桃粉",
            "紫绡·奶油黄",
            "紫绡·香槟金",
            "紫绡·米灰",
            "紫绡·燕麦",
            "紫绫·月白",
            "紫绫·玉色",
            "紫绫·松花",
            "紫绫·藕荷",
            "紫绫·桃粉",
            "紫绫·奶油黄",
            "紫绫·香槟金",
            "紫绫·米灰",
            "紫绫·燕麦",
            "紫罗·月白",
            "紫罗·玉色",
            "紫罗·松花",
            "紫罗·藕荷",
            "紫罗·桃粉",
            "紫罗·奶油黄",
            "紫罗·香槟金",
            "紫罗·米灰",
            "紫罗·燕麦",
            "藤萝·月白",
            "藤萝·玉色",
            "藤萝·松花",
            "藤萝·藕荷",
            "藤萝·桃粉",
            "藤萝·奶油黄",
            "藤萝·香槟金",
            "藤萝·米灰",
            "藤萝·燕麦",
            "紫乌·月白",
            "紫乌·玉色",
            "紫乌·松花",
            "紫乌·藕荷",
            "紫乌·桃粉",
            "紫乌·奶油黄",
            "紫乌·香槟金",
            "紫乌·米灰",
            "紫乌·燕麦",
            "紫黛·月白",
            "紫黛·玉色",
            "紫黛·松花",
            "紫黛·藕荷",
            "紫黛·桃粉",
            "紫黛·奶油黄",
            "紫黛·香槟金",
            "紫黛·米灰",
            "紫黛·燕麦",
            "紫雾·月白",
            "紫雾·玉色",
            "紫雾·松花",
            "紫雾·藕荷",
            "紫雾·桃粉",
            "紫雾·奶油黄",
            "紫雾·香槟金",
            "紫雾·米灰",
            "紫雾·燕麦",
            "琥珀·月白",
            "琥珀·玉色",
            "琥珀·松花",
            "琥珀·藕荷",
            "琥珀·桃粉",
            "琥珀·奶油黄",
            "琥珀·香槟金",
            "琥珀·米灰",
            "琥珀·燕麦",
            "姜黄·月白",
            "姜黄·玉色",
            "姜黄·松花",
            "姜黄·藕荷",
            "姜黄·桃粉",
            "姜黄·奶油黄",
            "姜黄·香槟金",
            "姜黄·米灰",
            "姜黄·燕麦",
            "焦糖金·月白",
            "焦糖金·玉色",
            "焦糖金·松花",
            "焦糖金·藕荷",
            "焦糖金·桃粉",
            "焦糖金·奶油黄",
            "焦糖金·香槟金",
            "焦糖金·米灰",
            "焦糖金·燕麦",
            "南瓜橙·月白",
            "南瓜橙·玉色",
            "南瓜橙·松花",
            "南瓜橙·藕荷",
            "南瓜橙·桃粉",
            "南瓜橙·奶油黄",
            "南瓜橙·香槟金",
            "南瓜橙·米灰",
            "南瓜橙·燕麦",
            "琥珀橙·月白",
            "琥珀橙·玉色",
            "琥珀橙·松花",
            "琥珀橙·藕荷",
            "琥珀橙·桃粉",
            "琥珀橙·奶油黄",
            "琥珀橙·香槟金",
            "琥珀橙·米灰",
            "琥珀橙·燕麦",
            "杏橘·月白",
            "杏橘·玉色",
            "杏橘·松花",
            "杏橘·藕荷",
            "杏橘·桃粉",
            "杏橘·奶油黄",
            "杏橘·香槟金",
            "杏橘·米灰",
            "杏橘·燕麦",
            "银杏金·月白",
            "银杏金·玉色",
            "银杏金·松花",
            "银杏金·藕荷",
            "银杏金·桃粉",
            "银杏金·奶油黄",
            "银杏金·香槟金",
            "银杏金·米灰",
            "银杏金·燕麦",
            "柠檬黄·月白",
            "柠檬黄·玉色",
            "柠檬黄·松花",
            "柠檬黄·藕荷",
            "柠檬黄·桃粉",
            "柠檬黄·奶油黄",
            "柠檬黄·香槟金",
            "柠檬黄·米灰",
            "柠檬黄·燕麦",
            "麦穗·月白",
            "麦穗·玉色",
            "麦穗·松花",
            "麦穗·藕荷",
            "麦穗·桃粉",
            "麦穗·奶油黄",
            "麦穗·香槟金",
            "麦穗·米灰",
            "麦穗·燕麦",
            "蜜橘·月白",
            "蜜橘·玉色",
            "蜜橘·松花",
            "蜜橘·藕荷",
            "蜜橘·桃粉",
            "蜜橘·奶油黄",
            "蜜橘·香槟金",
            "蜜橘·米灰",
            "蜜橘·燕麦",
            "秋葵黄·月白",
            "秋葵黄·玉色",
            "秋葵黄·松花",
            "秋葵黄·藕荷",
            "秋葵黄·桃粉",
            "秋葵黄·奶油黄",
            "秋葵黄·香槟金",
            "秋葵黄·米灰",
            "秋葵黄·燕麦",
            "金桂·月白",
            "金桂·玉色",
            "金桂·松花",
            "金桂·藕荷",
            "金桂·桃粉",
            "金桂·奶油黄",
            "金桂·香槟金",
            "金桂·米灰",
            "金桂·燕麦",
            "鹅黄·月白",
            "鹅黄·玉色",
            "鹅黄·松花",
            "鹅黄·藕荷",
            "鹅黄·桃粉",
            "鹅黄·奶油黄",
            "鹅黄·香槟金",
            "鹅黄·米灰",
            "鹅黄·燕麦",
            "藤黄·月白",
            "藤黄·玉色",
            "藤黄·松花",
            "藤黄·藕荷",
            "藤黄·桃粉",
            "藤黄·奶油黄",
            "藤黄·香槟金",
            "藤黄·米灰",
            "藤黄·燕麦",
            "橙黄·月白",
            "橙黄·玉色",
            "橙黄·松花",
            "橙黄·藕荷",
            "橙黄·桃粉",
            "橙黄·奶油黄",
            "橙黄·香槟金",
            "橙黄·米灰",
            "橙黄·燕麦",
            "橘黄·月白",
            "橘黄·玉色",
            "橘黄·松花",
            "橘黄·藕荷",
            "橘黄·桃粉",
            "橘黄·奶油黄",
            "橘黄·香槟金",
            "橘黄·米灰",
            "橘黄·燕麦",
            "杏黄·月白",
            "杏黄·玉色",
            "杏黄·松花",
            "杏黄·藕荷",
            "杏黄·桃粉",
            "杏黄·奶油黄",
            "杏黄·香槟金",
            "杏黄·米灰",
            "杏黄·燕麦",
            "土黄·月白",
            "土黄·玉色",
            "土黄·松花",
            "土黄·藕荷",
            "土黄·桃粉",
            "土黄·奶油黄",
            "土黄·香槟金",
            "土黄·米灰",
            "土黄·燕麦",
            "沙金·月白",
            "沙金·玉色",
            "沙金·松花",
            "沙金·藕荷",
            "沙金·桃粉",
            "沙金·奶油黄",
            "沙金·香槟金",
            "沙金·米灰",
            "沙金·燕麦",
            "铜金·月白",
            "铜金·玉色",
            "铜金·松花",
            "铜金·藕荷",
            "铜金·桃粉",
            "铜金·奶油黄",
            "铜金·香槟金",
            "铜金·米灰",
            "铜金·燕麦",
            "蜜黄·月白",
            "蜜黄·玉色",
            "蜜黄·松花",
            "蜜黄·藕荷",
            "蜜黄·桃粉",
            "蜜黄·奶油黄",
            "蜜黄·香槟金",
            "蜜黄·米灰",
            "蜜黄·燕麦",
            "橘红·月白",
            "橘红·玉色",
            "橘红·松花",
            "橘红·藕荷",
            "橘红·桃粉",
            "橘红·奶油黄",
            "橘红·香槟金",
            "橘红·米灰",
            "橘红·燕麦",
            "落日橙·月白",
            "落日橙·玉色",
            "落日橙·松花",
            "落日橙·藕荷",
            "落日橙·桃粉",
            "落日橙·奶油黄",
            "落日橙·香槟金",
            "落日橙·米灰",
            "落日橙·燕麦",
            "蜜橙·月白",
            "蜜橙·玉色",
            "蜜橙·松花",
            "蜜橙·藕荷",
            "蜜橙·桃粉",
            "蜜橙·奶油黄",
            "蜜橙·香槟金",
            "蜜橙·米灰",
            "蜜橙·燕麦",
            "稻黄·月白",
            "稻黄·玉色",
            "稻黄·松花",
            "稻黄·藕荷",
            "稻黄·桃粉",
            "稻黄·奶油黄",
            "稻黄·香槟金",
            "稻黄·米灰",
            "稻黄·燕麦",
            "苇黄·月白",
            "苇黄·玉色",
            "苇黄·松花",
            "苇黄·藕荷",
            "苇黄·桃粉",
            "苇黄·奶油黄",
            "苇黄·香槟金",
            "苇黄·米灰",
            "苇黄·燕麦",
            "秋香·月白",
            "秋香·玉色",
            "秋香·松花",
            "秋香·藕荷",
            "秋香·桃粉",
            "秋香·奶油黄",
            "秋香·香槟金",
            "秋香·米灰",
            "秋香·燕麦",
            "金棕·月白",
            "金棕·玉色",
            "金棕·松花",
            "金棕·藕荷",
            "金棕·桃粉",
            "金棕·奶油黄",
            "金棕·香槟金",
            "金棕·米灰",
            "金棕·燕麦",
            "赭黄·月白",
            "赭黄·玉色",
            "赭黄·松花",
            "赭黄·藕荷",
            "赭黄·桃粉",
            "赭黄·奶油黄",
            "赭黄·香槟金",
            "赭黄·米灰",
            "赭黄·燕麦",
            "米黄·月白",
            "米黄·玉色",
            "米黄·松花",
            "米黄·藕荷",
            "米黄·桃粉",
            "米黄·奶油黄",
            "米黄·香槟金",
            "米黄·米灰",
            "米黄·燕麦",
            "象牙·月白",
            "象牙·玉色",
            "象牙·松花",
            "象牙·藕荷",
            "象牙·桃粉",
            "象牙·奶油黄",
            "象牙·香槟金",
            "象牙·米灰",
            "象牙·燕麦",
            "香槟·月白",
            "香槟·玉色",
            "香槟·松花",
            "香槟·藕荷",
            "香槟·桃粉",
            "香槟·奶油黄",
            "香槟·香槟金",
            "香槟·米灰",
            "香槟·燕麦",
            "蜜金·月白",
            "蜜金·玉色",
            "蜜金·松花",
            "蜜金·藕荷",
            "蜜金·桃粉",
            "蜜金·奶油黄",
            "蜜金·香槟金",
            "蜜金·米灰",
            "蜜金·燕麦",
            "稻金·月白",
            "稻金·玉色",
            "稻金·松花",
            "稻金·藕荷",
            "稻金·桃粉",
            "稻金·奶油黄",
            "稻金·香槟金",
            "稻金·米灰",
            "稻金·燕麦",
            "沙黄·月白",
            "沙黄·玉色",
            "沙黄·松花",
            "沙黄·藕荷",
            "沙黄·桃粉",
            "沙黄·奶油黄",
            "沙黄·香槟金",
            "沙黄·米灰",
            "沙黄·燕麦",
            "焦黄·月白",
            "焦黄·玉色",
            "焦黄·松花",
            "焦黄·藕荷",
            "焦黄·桃粉",
            "焦黄·奶油黄",
            "焦黄·香槟金",
            "焦黄·米灰",
            "焦黄·燕麦",
            "秋黄·月白",
            "秋黄·玉色",
            "秋黄·松花",
            "秋黄·藕荷",
            "秋黄·桃粉",
            "秋黄·奶油黄",
            "秋黄·香槟金",
            "秋黄·米灰",
            "秋黄·燕麦",
            "橙红·月白",
            "橙红·玉色",
            "橙红·松花",
            "橙红·藕荷",
            "橙红·桃粉",
            "橙红·奶油黄",
            "橙红·香槟金",
            "橙红·米灰",
            "橙红·燕麦",
            "橘橙·月白",
            "橘橙·玉色",
            "橘橙·松花",
            "橘橙·藕荷",
            "橘橙·桃粉",
            "橘橙·奶油黄",
            "橘橙·香槟金",
            "橘橙·米灰",
            "橘橙·燕麦",
            "金橘·月白",
            "金橘·玉色",
            "金橘·松花",
            "金橘·藕荷",
            "金橘·桃粉",
            "金橘·奶油黄",
            "金橘·香槟金",
            "金橘·米灰",
            "金橘·燕麦",
            "琥珀黄·月白",
            "琥珀黄·玉色",
            "琥珀黄·松花",
            "琥珀黄·藕荷",
            "琥珀黄·桃粉",
            "琥珀黄·奶油黄",
            "琥珀黄·香槟金",
            "琥珀黄·米灰",
            "琥珀黄·燕麦",
            "麦黄·月白",
            "麦黄·玉色",
            "麦黄·松花",
            "麦黄·藕荷",
            "麦黄·桃粉",
            "麦黄·奶油黄",
            "麦黄·香槟金",
            "麦黄·米灰",
            "麦黄·燕麦",
            "蜜柑·月白",
            "蜜柑·玉色",
            "蜜柑·松花",
            "蜜柑·藕荷",
            "蜜柑·桃粉",
            "蜜柑·奶油黄",
            "蜜柑·香槟金",
            "蜜柑·米灰",
            "蜜柑·燕麦",
            "落日金·月白",
            "落日金·玉色",
            "落日金·松花",
            "落日金·藕荷",
            "落日金·桃粉",
            "落日金·奶油黄",
            "落日金·香槟金",
            "落日金·米灰",
            "落日金·燕麦",
            "赭金·月白",
            "赭金·玉色",
            "赭金·松花",
            "赭金·藕荷",
            "赭金·桃粉",
            "赭金·奶油黄",
            "赭金·香槟金",
            "赭金·米灰",
            "赭金·燕麦",
            "铜黄·月白",
            "铜黄·玉色",
            "铜黄·松花",
            "铜黄·藕荷",
            "铜黄·桃粉",
            "铜黄·奶油黄",
            "铜黄·香槟金",
            "铜黄·米灰",
            "铜黄·燕麦",
            "玄色·月白",
            "玄色·玉色",
            "玄色·松花",
            "玄色·藕荷",
            "玄色·桃粉",
            "玄色·奶油黄",
            "玄色·香槟金",
            "玄色·米灰",
            "玄色·燕麦",
            "栗壳棕·月白",
            "栗壳棕·玉色",
            "栗壳棕·松花",
            "栗壳棕·藕荷",
            "栗壳棕·桃粉",
            "栗壳棕·奶油黄",
            "栗壳棕·香槟金",
            "栗壳棕·米灰",
            "栗壳棕·燕麦",
            "铁灰·月白",
            "铁灰·玉色",
            "铁灰·松花",
            "铁灰·藕荷",
            "铁灰·桃粉",
            "铁灰·奶油黄",
            "铁灰·香槟金",
            "铁灰·米灰",
            "铁灰·燕麦",
            "黛蓝·月白",
            "黛蓝·玉色",
            "黛蓝·松花",
            "黛蓝·藕荷",
            "黛蓝·桃粉",
            "黛蓝·奶油黄",
            "黛蓝·香槟金",
            "黛蓝·米灰",
            "黛蓝·燕麦",
            "石墨·月白",
            "石墨·玉色",
            "石墨·松花",
            "石墨·藕荷",
            "石墨·桃粉",
            "石墨·奶油黄",
            "石墨·香槟金",
            "石墨·米灰",
            "石墨·燕麦",
            "驼褐·月白",
            "驼褐·玉色",
            "驼褐·松花",
            "驼褐·藕荷",
            "驼褐·桃粉",
            "驼褐·奶油黄",
            "驼褐·香槟金",
            "驼褐·米灰",
            "驼褐·燕麦",
            "乌木·月白",
            "乌木·玉色",
            "乌木·松花",
            "乌木·藕荷",
            "乌木·桃粉",
            "乌木·奶油黄",
            "乌木·香槟金",
            "乌木·米灰",
            "乌木·燕麦",
            "霜雪蓝灰·月白",
            "霜雪蓝灰·玉色",
            "霜雪蓝灰·松花",
            "霜雪蓝灰·藕荷",
            "霜雪蓝灰·桃粉",
            "霜雪蓝灰·奶油黄",
            "霜雪蓝灰·香槟金",
            "霜雪蓝灰·米灰",
            "霜雪蓝灰·燕麦",
            "米灰·月白",
            "米灰·玉色",
            "米灰·松花",
            "米灰·藕荷",
            "米灰·桃粉",
            "米灰·奶油黄",
            "米灰·香槟金",
            "米灰·米灰",
            "米灰·燕麦",
            "燕麦·月白",
            "燕麦·玉色",
            "燕麦·松花",
            "燕麦·藕荷",
            "燕麦·桃粉",
            "燕麦·奶油黄",
            "燕麦·香槟金",
            "燕麦·米灰",
            "燕麦·燕麦",
            "赭石·月白",
            "赭石·玉色",
            "赭石·松花",
            "赭石·藕荷",
            "赭石·桃粉",
            "赭石·奶油黄",
            "赭石·香槟金",
            "赭石·米灰",
            "赭石·燕麦",
            "焦糖·月白",
            "焦糖·玉色",
            "焦糖·松花",
            "焦糖·藕荷",
            "焦糖·桃粉",
            "焦糖·奶油黄",
            "焦糖·香槟金",
            "焦糖·米灰",
            "焦糖·燕麦",
            "驼色·月白",
            "驼色·玉色",
            "驼色·松花",
            "驼色·藕荷",
            "驼色·桃粉",
            "驼色·奶油黄",
            "驼色·香槟金",
            "驼色·米灰",
            "驼色·燕麦",
            "岩石灰·月白",
            "岩石灰·玉色",
            "岩石灰·松花",
            "岩石灰·藕荷",
            "岩石灰·桃粉",
            "岩石灰·奶油黄",
            "岩石灰·香槟金",
            "岩石灰·米灰",
            "岩石灰·燕麦",
            "橄榄褐·月白",
            "橄榄褐·玉色",
            "橄榄褐·松花",
            "橄榄褐·藕荷",
            "橄榄褐·桃粉",
            "橄榄褐·奶油黄",
            "橄榄褐·香槟金",
            "橄榄褐·米灰",
            "橄榄褐·燕麦",
            "陶土·月白",
            "陶土·玉色",
            "陶土·松花",
            "陶土·藕荷",
            "陶土·桃粉",
            "陶土·奶油黄",
            "陶土·香槟金",
            "陶土·米灰",
            "陶土·燕麦",
            "烟灰·月白",
            "烟灰·玉色",
            "烟灰·松花",
            "烟灰·藕荷",
            "烟灰·桃粉",
            "烟灰·奶油黄",
            "烟灰·香槟金",
            "烟灰·米灰",
            "烟灰·燕麦",
            "银灰·月白",
            "银灰·玉色",
            "银灰·松花",
            "银灰·藕荷",
            "银灰·桃粉",
            "银灰·奶油黄",
            "银灰·香槟金",
            "银灰·米灰",
            "银灰·燕麦",
            "铅灰·月白",
            "铅灰·玉色",
            "铅灰·松花",
            "铅灰·藕荷",
            "铅灰·桃粉",
            "铅灰·奶油黄",
            "铅灰·香槟金",
            "铅灰·米灰",
            "铅灰·燕麦",
            "炭黑·月白",
            "炭黑·玉色",
            "炭黑·松花",
            "炭黑·藕荷",
            "炭黑·桃粉",
            "炭黑·奶油黄",
            "炭黑·香槟金",
            "炭黑·米灰",
            "炭黑·燕麦",
            "墨黑·月白",
            "墨黑·玉色",
            "墨黑·松花",
            "墨黑·藕荷",
            "墨黑·桃粉",
            "墨黑·奶油黄",
            "墨黑·香槟金",
            "墨黑·米灰",
            "墨黑·燕麦",
            "乌灰·月白",
            "乌灰·玉色",
            "乌灰·松花",
            "乌灰·藕荷",
            "乌灰·桃粉",
            "乌灰·奶油黄",
            "乌灰·香槟金",
            "乌灰·米灰",
            "乌灰·燕麦",
            "石灰·月白",
            "石灰·玉色",
            "石灰·松花",
            "石灰·藕荷",
            "石灰·桃粉",
            "石灰·奶油黄",
            "石灰·香槟金",
            "石灰·米灰",
            "石灰·燕麦",
            "灰白·月白",
            "灰白·玉色",
            "灰白·松花",
            "灰白·藕荷",
            "灰白·桃粉",
            "灰白·奶油黄",
            "灰白·香槟金",
            "灰白·米灰",
            "灰白·燕麦",
            "素灰·月白",
            "素灰·玉色",
            "素灰·松花",
            "素灰·藕荷",
            "素灰·桃粉",
            "素灰·奶油黄",
            "素灰·香槟金",
            "素灰·米灰",
            "素灰·燕麦",
            "银白·月白",
            "银白·玉色",
            "银白·松花",
            "银白·藕荷",
            "银白·桃粉",
            "银白·奶油黄",
            "银白·香槟金",
            "银白·米灰",
            "银白·燕麦",
            "白灰·月白",
            "白灰·玉色",
            "白灰·松花",
            "白灰·藕荷",
            "白灰·桃粉",
            "白灰·奶油黄",
            "白灰·香槟金",
            "白灰·米灰",
            "白灰·燕麦",
            "灰褐·月白",
            "灰褐·玉色",
            "灰褐·松花",
            "灰褐·藕荷",
            "灰褐·桃粉",
            "灰褐·奶油黄",
            "灰褐·香槟金",
            "灰褐·米灰",
            "灰褐·燕麦",
            "深褐·月白",
            "深褐·玉色",
            "深褐·松花",
            "深褐·藕荷",
            "深褐·桃粉",
            "深褐·奶油黄",
            "深褐·香槟金",
            "深褐·米灰",
            "深褐·燕麦",
            "檀褐·月白",
            "檀褐·玉色",
            "檀褐·松花",
            "檀褐·藕荷",
            "檀褐·桃粉",
            "檀褐·奶油黄",
            "檀褐·香槟金",
            "檀褐·米灰",
            "檀褐·燕麦",
            "茶褐·月白",
            "茶褐·玉色",
            "茶褐·松花",
            "茶褐·藕荷",
            "茶褐·桃粉",
            "茶褐·奶油黄",
            "茶褐·香槟金",
            "茶褐·米灰",
            "茶褐·燕麦",
            "石白·月白",
            "石白·玉色",
            "石白·松花",
            "石白·藕荷",
            "石白·桃粉",
            "石白·奶油黄",
            "石白·香槟金",
            "石白·米灰",
            "石白·燕麦",
            "灰蓝·月白",
            "灰蓝·玉色",
            "灰蓝·松花",
            "灰蓝·藕荷",
            "灰蓝·桃粉",
            "灰蓝·奶油黄",
            "灰蓝·香槟金",
            "灰蓝·米灰",
            "灰蓝·燕麦",
            "灰棕·月白",
            "灰棕·玉色",
            "灰棕·松花",
            "灰棕·藕荷",
            "灰棕·桃粉",
            "灰棕·奶油黄",
            "灰棕·香槟金",
            "灰棕·米灰",
            "灰棕·燕麦",
            "米褐·月白",
            "米褐·玉色",
            "米褐·松花",
            "米褐·藕荷",
            "米褐·桃粉",
            "米褐·奶油黄",
            "米褐·香槟金",
            "米褐·米灰",
            "米褐·燕麦",
            "灰紫·月白",
            "灰紫·玉色",
            "灰紫·松花",
            "灰紫·藕荷",
            "灰紫·桃粉",
            "灰紫·奶油黄",
            "灰紫·香槟金",
            "灰紫·米灰",
            "灰紫·燕麦",
            "素白·月白",
            "素白·玉色",
            "素白·松花",
            "素白·藕荷",
            "素白·桃粉",
            "素白·奶油黄",
            "素白·香槟金",
            "素白·米灰",
            "素白·燕麦",
            "浅灰·月白",
            "浅灰·玉色",
            "浅灰·松花",
            "浅灰·藕荷",
            "浅灰·桃粉",
            "浅灰·奶油黄",
            "浅灰·香槟金",
            "浅灰·米灰",
            "浅灰·燕麦",
            "深灰·月白",
            "深灰·玉色",
            "深灰·松花",
            "深灰·藕荷",
            "深灰·桃粉",
            "深灰·奶油黄",
            "深灰·香槟金",
            "深灰·米灰",
            "深灰·燕麦",
            "霜灰·月白",
            "霜灰·玉色",
            "霜灰·松花",
            "霜灰·藕荷",
            "霜灰·桃粉",
            "霜灰·奶油黄",
            "霜灰·香槟金",
            "霜灰·米灰",
            "霜灰·燕麦",
            "岩灰·月白",
            "岩灰·玉色",
            "岩灰·松花",
            "岩灰·藕荷",
            "岩灰·桃粉",
            "岩灰·奶油黄",
            "岩灰·香槟金",
            "岩灰·米灰",
            "岩灰·燕麦",
            "荧光青·月白",
            "荧光青·玉色",
            "荧光青·松花",
            "荧光青·藕荷",
            "荧光青·桃粉",
            "荧光青·奶油黄",
            "荧光青·香槟金",
            "荧光青·米灰",
            "荧光青·燕麦",
            "电光紫·月白",
            "电光紫·玉色",
            "电光紫·松花",
            "电光紫·藕荷",
            "电光紫·桃粉",
            "电光紫·奶油黄",
            "电光紫·香槟金",
            "电光紫·米灰",
            "电光紫·燕麦",
            "电光青·月白",
            "电光青·玉色",
            "电光青·松花",
            "电光青·藕荷",
            "电光青·桃粉",
            "电光青·奶油黄",
            "电光青·香槟金",
            "电光青·米灰",
            "电光青·燕麦",
            "荧光绿·月白",
            "荧光绿·玉色",
            "荧光绿·松花",
            "荧光绿·藕荷",
            "荧光绿·桃粉",
            "荧光绿·奶油黄",
            "荧光绿·香槟金",
            "荧光绿·米灰",
            "荧光绿·燕麦",
            "荧光橙·月白",
            "荧光橙·玉色",
            "荧光橙·松花",
            "荧光橙·藕荷",
            "荧光橙·桃粉",
            "荧光橙·奶油黄",
            "荧光橙·香槟金",
            "荧光橙·米灰",
            "荧光橙·燕麦",
            "洋红·月白",
            "洋红·玉色",
            "洋红·松花",
            "洋红·藕荷",
            "洋红·桃粉",
            "洋红·奶油黄",
            "洋红·香槟金",
            "洋红·米灰",
            "洋红·燕麦",
            "激光蓝·月白",
            "激光蓝·玉色",
            "激光蓝·松花",
            "激光蓝·藕荷",
            "激光蓝·桃粉",
            "激光蓝·奶油黄",
            "激光蓝·香槟金",
            "激光蓝·米灰",
            "激光蓝·燕麦",
            "荧光黄·月白",
            "荧光黄·玉色",
            "荧光黄·松花",
            "荧光黄·藕荷",
            "荧光黄·桃粉",
            "荧光黄·奶油黄",
            "荧光黄·香槟金",
            "荧光黄·米灰",
            "荧光黄·燕麦",
            "电光粉·月白",
            "电光粉·玉色",
            "电光粉·松花",
            "电光粉·藕荷",
            "电光粉·桃粉",
            "电光粉·奶油黄",
            "电光粉·香槟金",
            "电光粉·米灰",
            "电光粉·燕麦",
            "霓虹粉·月白",
            "霓虹粉·玉色",
            "霓虹粉·松花",
            "霓虹粉·藕荷",
            "霓虹粉·桃粉",
            "霓虹粉·奶油黄",
            "霓虹粉·香槟金",
            "霓虹粉·米灰",
            "霓虹粉·燕麦",
            "荧光紫·月白",
            "荧光紫·玉色",
            "荧光紫·松花",
            "荧光紫·藕荷",
            "荧光紫·桃粉",
            "荧光紫·奶油黄",
            "荧光紫·香槟金",
            "荧光紫·米灰",
            "荧光紫·燕麦",
            "电光绿·月白",
            "电光绿·玉色",
            "电光绿·松花",
            "电光绿·藕荷",
            "电光绿·桃粉",
            "电光绿·奶油黄",
            "电光绿·香槟金",
            "电光绿·米灰",
            "电光绿·燕麦",
            "霓虹黄·月白",
            "霓虹黄·玉色",
            "霓虹黄·松花",
            "霓虹黄·藕荷",
            "霓虹黄·桃粉",
            "霓虹黄·奶油黄",
            "霓虹黄·香槟金",
            "霓虹黄·米灰",
            "霓虹黄·燕麦",
            "朱砂·玄色",
            "孔雀青·杏橘",
            "翡翠·紫丁香",
            "松墨·奶油黄",
            "雨青·藕荷",
            "赭石·素月",
            "海棠红·霜白",
            "藏青·奶茶",
            "橄榄·芥末黄",
            "石青·琥珀",
            "藕粉·墨灰",
            "苔绿·杏黄",
            "葡萄紫·蜜桃",
            "乌木·象牙",
            "墨玉·霜白",
            "深青·秋香",
            "紫檀·素缟",
            "远山·苍葭",
            "陶朱·玄灰",
            "远青·骨白",
            "檀红·素月",
            "苍松·藕荷",
            "黄栌·墨玄",
            "青灰·米白",
            "赤霞·霜白",
            "青瓷·雪白",
            "竹月·霜白",
            "暮山·烟灰",
            "秋水·月白",
            "赤枫·玄青",
            "苍岩·米白",
            "琥珀·墨玉",
            "藕花·银灰",
            "松风·玉色",
            "玄墨·金砂",
            "黛青·素白",
            "柳绿·墨玄",
            "绯红·霜白",
            "青莲·骨白",
            "鹅黄·墨玄",
            "紫薇·霜白",
            "海蓝·玄色",
            "柿红·玄色",
            "紫竹·烟灰",
            "玄墨·银灰",
        };

        public static void SetAccent(Color c)
        {
            Accent1 = c;
            Accent2 = Gfx.Shift(c, 26f, 0.05f);
            Apply();
        }

        /// <summary>0–1 亮度，标题条判深浅用。</summary>
        public static float Lum(Color c)
        {
            return (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;
        }

        /// <summary>标题条 / 主按钮用的双色：古风搭配里「深主色 + 浅辅色」亮度差太大时，
        /// 把主色往辅色的亮度拉近，保证整条渐变上的文字色统一、都看得清。</summary>
        public static void HeadPair(out Color c1, out Color c2)
        {
            c1 = Accent1;
            c2 = Accent2;
            float l1 = Lum(c1), l2 = Lum(c2);
            if (Math.Abs(l1 - l2) > 0.16f)
                c1 = Gfx.Mix(c1, l2 > l1 ? Color.White : Color.Black, Math.Min(0.85f, Math.Abs(l1 - l2) * 1.15f));
        }

        /// <summary>按当前主色重算整套主题表面色：窗口底色、卡片、输入框、日志、光晕都跟着走。</summary>
        public static void Apply()
        {
            Color a = Accent1;
            BgTop = Gfx.Mix(Color.White, a, 0.05f);
            BgBottom = Gfx.Mix(Color.White, a, 0.16f);
            CardBg = Gfx.Mix(Color.White, a, 0.022f);
            CardLine = Gfx.Mix(Color.White, a, 0.15f);
            Line = Gfx.Mix(Color.White, a, 0.10f);
            FieldBg = Gfx.Mix(Color.White, a, 0.08f);
            FieldLine = Gfx.Mix(Color.White, a, 0.14f);
            Ink = InkOf(a);
            SubText = Color.FromArgb(126, 137, 156);
            // 天气主题底色偏亮偏暖，字再压深一点，小字才看得清
            if (Motion != "none")
            {
                double il = (0.299 * Ink.R + 0.587 * Ink.G + 0.114 * Ink.B) / 255.0;
                if (il > 0.34)
                    Ink = Gfx.Mix(Ink, Color.FromArgb(24, 28, 40), (float)Math.Min(0.55, 0.20 + (il - 0.34) * 1.7));
                SubText = Gfx.Mix(Ink, Color.White, 0.22f);   // 说明字跟着主色走，不飘
            }
            GlowA = Color.FromArgb(56, Gfx.Mix(a, Color.White, 0.28f));
            GlowB = Color.FromArgb(42, Gfx.Mix(a, Color.White, 0.60f));
            LogTop = Gfx.Mix(Color.FromArgb(36, 40, 50), a, 0.13f);
            LogBottom = Gfx.Mix(Color.FromArgb(21, 24, 31), a, 0.10f);
            LogBg = LogBottom;
            LogLine = Gfx.Mix(Color.FromArgb(92, 118, 160), a, 0.5f);
            LogFore = Gfx.Mix(Color.FromArgb(176, 190, 210), a, 0.22f);

            // 天气主题：卡片带一点透明，像隔着磨砂玻璃看天气
            if (Motion != "none")
            {
                if (Motion.IndexOf("fog") >= 0) CardBg = Color.FromArgb(190, CardBg);
                else CardBg = Color.FromArgb(196, CardBg);
            }
            if (GlassLevel < 0) GlassLevel = 0;
            if (GlassLevel > 2) GlassLevel = 2;
            Clear = GlassLevel > 0;
            if (GlassLevel == 1)
            {
                CardBg = Color.FromArgb(168, CardBg);
                if (Motion == "none") GlassAlpha = 0.78f; else GlassAlpha = 0.86f;
            }
            else if (GlassLevel == 2)
            {
                CardBg = Color.FromArgb(54, CardBg);      // 真透明：卡片几乎让开，只剩一层薄边
                GlassAlpha = 0.55f;
            }
            else GlassAlpha = 1f;
        }

        /// <summary>把主色压到能在白底上看清的深度，浅色主题（月白、奶油黄这类）写字/描边也不会糊掉。</summary>
        private static Color InkOf(Color c)
        {
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            if (lum <= 0.52) return c;
            float t = (float)Math.Min(0.70, (lum - 0.52) / 0.55) + 0.20f;
            Color k = Gfx.Mix(c, Color.FromArgb(24, 28, 40), t);
            double l2 = (0.299 * k.R + 0.587 * k.G + 0.114 * k.B) / 255.0;
            if (l2 > 0.56) k = Gfx.Mix(k, Color.FromArgb(24, 28, 40), 0.25f);
            return k;
        }

        /// <summary>主色当底时的文字色：浅底配深字，深底配白字，免得浅色主题上白字看不清。</summary>
        public static Color OnAccent()
        {
            Color mid = Gfx.Mix(Accent1, Accent2, 0.5f);
            double lum = (0.299 * mid.R + 0.587 * mid.G + 0.114 * mid.B) / 255.0;
            return lum > 0.62 ? Color.FromArgb(56, 44, 62) : Color.White;
        }
        public static readonly Color Text = Color.FromArgb(30, 34, 44);
        public static Color SubText = Color.FromArgb(126, 137, 156);

        // —— 主题表面色：都从当前主色派生，换任意颜色就是一整套主题 ——
        public static Color BgTop = Color.FromArgb(250, 251, 254);
        public static Color BgBottom = Color.FromArgb(236, 241, 250);
        public static Color CardBg = Color.White;
        public static Color CardLine = Color.FromArgb(233, 237, 245);
        public static Color Line = Color.FromArgb(233, 237, 245);
        public static Color FieldBg = Color.FromArgb(243, 246, 252);
        public static Color FieldLine = Color.FromArgb(228, 234, 245);
        public static Color Ink = Color.FromArgb(74, 126, 255);        // 浅色主题下写字/描边用的深一档主色
        public static Color GlowA = Color.FromArgb(64, 96, 152, 255);
        public static Color GlowB = Color.FromArgb(46, 150, 110, 250);
        public static Color LogTop = Color.FromArgb(34, 38, 48);
        public static Color LogBottom = Color.FromArgb(21, 24, 31);
        public static Color LogBg = Color.FromArgb(26, 30, 38);
        public static Color LogLine = Color.FromArgb(86, 116, 168);
        public static Color LogFore = Color.FromArgb(174, 188, 208);
        public static readonly Color Green = Color.FromArgb(36, 178, 112);
        public static readonly Color Orange = Color.FromArgb(240, 150, 40);
        public static readonly Color Blue = Color.FromArgb(70, 120, 220);
        public static readonly Color Red = Color.FromArgb(228, 84, 84);
        public static readonly Color Gray = Color.FromArgb(140, 150, 168);

        public static readonly Font Title = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
        public static readonly Font Subtle = new Font("Microsoft YaHei UI", 8.25f);
        public static readonly Font Body = new Font("Microsoft YaHei UI", 9.25f);
        public static readonly Font BodyBold = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Bold);
        public static readonly Font Btn = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        public static readonly Font CardTitle = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Bold);
        public static readonly Font Log = new Font("Consolas", 8.25f);

        public static readonly Font MiniCount = new Font("Microsoft YaHei UI", 15.5f, FontStyle.Bold);
        public static readonly Font MiniUnit = new Font("Microsoft YaHei UI", 8.25f);
        public static readonly Font MiniState = new Font("Microsoft YaHei UI", 8.5f);
        public static readonly Font MiniTime = new Font("Consolas", 8.5f);
        public static readonly Font Hex = new Font("Consolas", 10.5f, FontStyle.Bold);
    }

    // ======================= 自定义控件 =======================

    /// <summary>圆角扁平按钮，支持悬停/按下/禁用三种状态。</summary>
    /// <summary>天气动效：雨 / 雾 / 太阳。画在背景层（主窗在卡片后面，小窗整块都画），
    /// 只用渐变色和线，不贴图；每帧按时间推进，所以同一套主题每秒钟都在动。</summary>
    internal static class Weather
    {
        // ================= 真随机 =================
        // 种子取自系统加密随机源：每次开机、每次换天气主题都重掷，
        // 于是雨点的位置/速度/长短/斜度/落点/水痕全都是新的，不会周期性重复。
        private static int _wseed = NewSeed();

        private static int NewSeed()
        {
            try
            {
                byte[] b = new byte[4];
                using (System.Security.Cryptography.RandomNumberGenerator g =
                       System.Security.Cryptography.RandomNumberGenerator.Create())
                    g.GetBytes(b);
                int v = BitConverter.ToInt32(b, 0) & 0x7FFFFFFF;
                return v == 0 ? 1 : v;
            }
            catch { return (Environment.TickCount & 0x7FFFFFFF) | 1; }
        }

        /// <summary>换一套天气就重掷一次随机种子，等于换一场雨。</summary>
        internal static void Reseed() { _wseed = NewSeed(); }

        /// <summary>现在是不是「雨正被太阳蒸」：有雨、有太阳，且雨只是毛毛雨/小雨。</summary>
        internal static bool Evaporating
        {
            get
            {
                if (!Theme.HasRain || !Theme.MotionOn("sun")) return false;
                int lv = Theme.RainLevel;
                return lv == 1 || lv == 2;
            }
        }

        /// <summary>真随机的 0..1（每次调用都掷一次，不做缓存）。</summary>
        internal static float Rand01()
        {
            try
            {
                byte[] b = new byte[2];
                using (System.Security.Cryptography.RandomNumberGenerator g =
                       System.Security.Cryptography.RandomNumberGenerator.Create())
                    g.GetBytes(b);
                return (b[0] * 256 + b[1]) / 65536f;
            }
            catch { return (float)(new Random(Environment.TickCount).NextDouble()); }
        }

        /// <summary>真随机挑一档雨：1 毛毛雨 / 2 小雨 / 3 中雨 / 4 大雨。</summary>
        internal static int RandomLevel()
        {
            try
            {
                byte[] b = new byte[1];
                using (System.Security.Cryptography.RandomNumberGenerator g =
                       System.Security.Cryptography.RandomNumberGenerator.Create())
                    g.GetBytes(b);
                return 1 + (b[0] & 3);
            }
            catch { return 1 + (Environment.TickCount & 3); }
        }

        /// <summary>整型哈希 → [0,1)。同一个 (a,b,salt) 在整段下落里稳定，换个 b（轮次）就整颗换新。</summary>
        internal static float H(int a, int b, int salt)
        {
            unchecked
            {
                uint h = (uint)_wseed;
                h ^= (uint)a * 0x9E3779B1u;
                h ^= (uint)b * 0x85EBCA6Bu;
                h ^= (uint)salt * 0xC2B2AE35u;
                h ^= h >> 15; h *= 0x2545F491u;
                h ^= h >> 13; h *= 0x27220A95u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777216f;
            }
        }

        /// <summary>平滑随机：雨势时大时小的“阵风”，不是正弦那种死板循环。</summary>
        internal static float Gust(double t)
        {
            int i = (int)Math.Floor(t);
            float f = (float)(t - i);
            f = f * f * (3f - 2f * f);
            float a = H(i, 777, 5), b = H(i + 1, 777, 5);
            return a + (b - a) * f;
        }
        public static void Paint(Graphics g, RectangleF box, double t, Color accent, float strength, bool backdrop)
        {
            PaintKind(g, box, t, accent, strength, Theme.Motion, backdrop);
        }

        public static void PaintKind(Graphics g, RectangleF box, double t, Color accent, float strength, string kinds)
        {
            PaintKind(g, box, t, accent, strength, kinds, false);
        }

        /// <summary>backdrop=true 时先铺一层“天气的天色”（主窗用，整窗变成雨天的灰蓝 / 雾天的灰白 / 晴天的暖橙）；
        /// 小窗不铺天色，只叠动效，保证白数字还看得清。</summary>
        public static void PaintKind(Graphics g, RectangleF box, double t, Color accent, float strength, string kinds, bool backdrop)
        {
            PaintAll(g, box, t, accent, strength, kinds, backdrop, false, null);
        }

        /// <summary>主窗背景层：只画天色 / 雾 / 阳光。雨留给前景层，这样雨才能落到卡片上。</summary>
        public static void PaintBack(Graphics g, RectangleF box, double t, Color accent, float strength)
        {
            PaintAll(g, box, t, accent, strength, Theme.Motion, true, true, null);
        }

        private static void PaintAll(Graphics g, RectangleF box, double t, Color accent, float strength,
            string kinds, bool sky, bool noRain, Rectangle[] raised)
        {
            if (box.Width < 8 || box.Height < 8 || string.IsNullOrEmpty(kinds) || kinds == "none") return;
            GraphicsState st = g.Save();
            g.SetClip(box, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (sky) DrawSky(g, box, kinds);
            if (Theme.Clear) DrawGlass(g, box, t, accent, strength);
            if (kinds.IndexOf("fog") >= 0)
            {
                float fs = strength * Theme.FogK;
                if (fs > 0.01f)
                {
                    if (Theme.Clear && box.Height >= 200f) ClearFog(g, box, t, accent, fs);
                    else DrawFog(g, box, t, accent, fs);
                }
            }
            if (!noRain && kinds.IndexOf("rain") >= 0)
            {
                if (raised == null) DrawRain(g, box, t, accent, strength);
                else DrawRainHitting(g, box, t, accent, strength, raised, false);
            }
            if (kinds.IndexOf("sun") >= 0) SunLayer(g, box, t, accent, strength, 0);
            g.Restore(st);
        }

        /// <summary>最前面一层：每张卡片（凸起）里面都下自己的雨，整窗也一直在下，
        /// 雨压到卡片顶边就跳一下、跳完继续往下。</summary>
        public static void PaintFront(Graphics g, RectangleF box, double t, Color accent, Rectangle[] raised)
        {
            if (box.Width < 8 || box.Height < 8) return;
            GraphicsState st = g.Save();
            g.SetClip(box, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Theme.HasRain)
            {
                // ① 每张卡片自己的玻璃雨：水痕顺着卡片面往下淌，一颗都不落
                if (raised != null)
                {
                    for (int i = 0; i < raised.Length; i++)
                    {
                        Rectangle rr = raised[i];
                        if (rr.Width < 40 || rr.Height < 24) continue;
                        RectangleF cbox = new RectangleF(rr.X, rr.Y, rr.Width, rr.Height);
                        GraphicsState s2 = g.Save();
                        using (GraphicsPath cp = Gfx.Round(cbox, 12f))
                            g.SetClip(cp, CombineMode.Intersect);
                        DrawGlassRain(g, cbox, t + i * 1.37, accent, 1f, i + 1);
                        g.Restore(s2);
                    }
                }
                // ② 整窗的雨：穿过卡片继续落，撞到每层卡口跳一下
                DrawRainHitting(g, box, t, accent, 1f, raised, true);
            }
            // ②.5 雨被太阳蒸成的水汽：顺着风往上飘
            if (Evaporating) DrawVapor(g, box, t, raised);
            if (Theme.MotionOn("sun"))
            {
                GraphicsState s2 = g.Save();
                if (raised != null && raised.Length > 0)
                {
                    using (Region r2 = new Region(box))
                    {
                        for (int i = 0; i < raised.Length; i++) r2.Exclude(raised[i]);
                        g.SetClip(r2, CombineMode.Intersect);
                    }
                }
                DrawSunFront(g, box, t, accent);
                g.Restore(s2);
            }
            // ③ 窗口前飘过的一层薄雾：压在卡片之上，才看得出「雾就在眼前」
            if (Theme.MotionOn("fog") && !Theme.Clear && Theme.FogK > 0.01f)
            {
                float mk = (box.Height < 130f ? 0.40f : 1f) * Theme.FogK;
                Color fc = Gfx.Mix(accent, Color.White, 0.95f);
                FogStack(g, box, t, fc, new FogSpec[]
                {
                    new FogSpec(6.5f, 17f, 0.24f, 0.32f, 34f * mk, 6607, 1.0f, 2, 1.60f),
                    new FogSpec(9f, 26f, 0.34f, 0.40f, 46f * mk, 9911, 1.05f, 2, 1.25f)
                }, 2);
            }
            if (Theme.Clear) DrawGlassFront(g, box, t);
            g.Restore(st);
        }

        /// <summary>卡片这块“凸起”上的玻璃雨：一条条水痕慢慢往下淌，尾巴挂一颗水珠。
        /// 每条水痕的起点、长短、快慢、粗细、透明度都是真随机，每淌完一趟换一颗新的。</summary>
        private static void DrawGlassRain(Graphics g, RectangleF box, double t, Color accent, float strength, int seed)
        {
            float W = box.Width, HH = box.Height;
            Color line = Gfx.Mix(accent, Color.FromArgb(20, 32, 46), 0.46f);
            Color bead = Gfx.Mix(accent, Color.White, 0.88f);
            float wave = 0.65f + 0.70f * Gust(t * 0.42 + seed * 3.1);
            // 卡片上的水痕跟着雨量走：毛毛雨只挂几颗，大雨糊成一片
            float[] lvlK = { 0.30f, 0.55f, 1.00f, 1.70f };
            int lv = Theme.RainLevel; if (lv < 1) lv = 1; if (lv > 4) lv = 4;
            int n = Math.Max(2, (int)(W * HH / 8000f * wave * lvlK[lv - 1]));
            for (int i = 0; i < n; i++)
            {
                int id = seed * 311 + i;
                float sp = 2.5f + 15f * H(id, 0, 41);              // 淌得快慢差很多，才像真的
                float span = HH + 60f;
                double tt = t * sp + H(id, 0, 43) * span;
                long round = (long)Math.Floor(tt / span);
                int rd = (int)(round % 1000003);
                float p = (float)(tt - round * span);

                float x = box.X + 8f + (W - 16f) * H(id, rd, 45);
                float len = 5f + 34f * H(id, rd, 47) * (0.4f + 0.6f * H(id, rd, 49));
                float y = box.Y - 8f + p;
                float k = 0.45f + 0.55f * H(id, rd, 51);
                int al = (int)((24 + 50 * k) * strength);
                if (al < 6) continue;

                using (Pen pn = new Pen(Color.FromArgb(al, line), 0.9f + 0.7f * H(id, rd, 53)))
                {
                    pn.StartCap = LineCap.Round;
                    pn.EndCap = LineCap.Round;
                    // 卡片上的水痕也被风推歪：风大时歪得明显
                    float drift = 1.4f + Theme.WindNow(t) * (6f + 11f * H(id, rd, 57));
                    g.DrawLine(pn, x + drift, y, x, y + len);
                }
                float ty = y + len;
                if (ty < box.Bottom - 2f && ty > box.Y)
                {
                    int ba = Math.Min(220, al * 2);
                    float br = 1.8f + 2.2f * H(id, rd, 55);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(ba, bead)))
                        g.FillEllipse(b, x - br * 0.5f, ty - br * 0.5f, br, br);
                }
            }
        }

        // ---- 雨被太阳蒸成水蒸气：轻雨 + 出太阳时，一缕缕白汽从窗底、从卡片顶上往上飘 ----
        private static Bitmap _puffBmp;
        private static ImageAttributes[] _puffAlpha;

        private static Bitmap PuffBmp()
        {
            if (_puffBmp != null) return _puffBmp;
            int n = 64;
            Bitmap b = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(1, 1, n - 3, n - 3);
                    using (PathGradientBrush pb = new PathGradientBrush(p))
                    {
                        pb.CenterColor = Color.FromArgb(255, 255, 255, 255);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 255, 255) };
                        pb.FocusScales = new PointF(0.10f, 0.10f);
                        g.FillPath(pb, p);
                    }
                }
            }
            _puffBmp = b;
            return b;
        }

        private static ImageAttributes PuffAlpha(int al)
        {
            if (_puffAlpha == null)
            {
                _puffAlpha = new ImageAttributes[25];
                for (int i = 1; i <= 24; i++)
                {
                    ColorMatrix m = new ColorMatrix();
                    m.Matrix33 = i / 24f;
                    ImageAttributes ia = new ImageAttributes();
                    ia.SetColorMatrix(m);
                    _puffAlpha[i] = ia;
                }
            }
            int q = (int)Math.Round(al / 255f * 24f); if (q < 1) q = 1; if (q > 24) q = 24;
            return _puffAlpha[q];
        }

        /// <summary>三次贝塞尔取点（只要位置，q 是 0..1）。</summary>
        private static float QBez(float a, float b, float c, float d, float q)
        {
            float u = 1f - q;
            return u * u * u * a + 3f * u * u * q * b + 3f * u * q * q * c + q * q * q * d;
        }

        /// <summary>雨被太阳蒸起来的水汽：从窗底和每张卡片的顶边冒白汽，
        /// 边升边散、还会被太阳那侧的光带亮一点。只有毛毛雨/小雨才蒸得明显。</summary>
        private static void DrawVapor(Graphics g, RectangleF box, double t, Rectangle[] raised)
        {
            float W = box.Width, HH = box.Height;
            if (W < 80f || HH < 90f) return;
            int lv = Theme.RainLevel; if (lv < 1) lv = 1;
            float dens = lv <= 1 ? 1f : 0.70f;
            int n = (int)(Math.Round(14f * dens * Math.Min(1f, W / 620f) * Math.Min(1f, 0.4f + HH / 620f)));
            if (n < 6) n = 6;

            Bitmap pf = PuffBmp();
            bool fogOn = Theme.MotionOn("fog");
            float wind = Theme.WindNow(t);
            float wUp = Theme.WindRise(t);          // 上下风：正 = 往上托，水汽窜得更快更高
            for (int i = 0; i < n; i++)
            {
                int id = 4200 + i * 131;
                bool fromCard = raised != null && raised.Length > 0 && H(id, 0, 3) < 0.45f;
                float bx, by, rise;
                if (fromCard)
                {
                    Rectangle rr = raised[(int)(H(id, 0, 5) * raised.Length) % raised.Length];
                    if (rr.Width < 40 || rr.Height < 24) continue;
                    bx = rr.X + 12f + (rr.Width - 24f) * H(id, 0, 7);
                    by = rr.Y + 3f;
                    rise = 58f + 86f * H(id, 0, 9);
                }
                else
                {
                    bx = box.X + 14f + (W - 28f) * H(id, 0, 7);
                    by = box.Bottom - 4f;
                    rise = HH * (0.42f + 0.42f * H(id, 0, 9));
                }

                // 每一缕的生灭、长短、粗细都是独立的随机，不按同一个节奏走
                float dur = 4.2f + 5.6f * H(id, 0, 11);
                float p = (float)((t / dur + H(id, 0, 13)) % 1.0);
                float env = (float)Math.Sin(Math.PI * p);
                env *= env;
                int al = (int)((16f + 26f * H(id, 0, 15)) * env * (fogOn ? 1.1f : 1f));
                if (al < 3) continue;

                float wf = 0.45f + 1.15f * H(id, 0, 23);              // 这缕汽自己受风多少，随机
                float wig = (float)Math.Sin(t * 1.5 + i * 1.7) * 12f * (0.45f + 0.6f * Math.Abs(wind))
                          + (H(id, 0, 17) - 0.5f) * 12f;
                // 被风吹偏多少：风越大越歪，但有上限，不然就成了斜着射出去的线
                float lean = wind * wf * (46f + 74f * H(id, 0, 27));
                if (lean > 84f) lean = 84f; if (lean < -84f) lean = -84f;
                float y0 = by;
                float riseK = 1f + 1.10f * wUp;                  // 往上托时汽冲得远，往下压时矮一截
                if (riseK < 0.35f) riseK = 0.35f;
                if (riseK > 1.75f) riseK = 1.75f;
                float riseN = rise * riseK;
                float y1 = by - riseN * p;
                if (y1 >= y0 - 4f) continue;

                // 一缕汽：S 形往上翻卷的淡线，线上串几团汽，像真的水汽在散
                float n1x = bx + wig;
                float n1y = y0 - riseN * p * 0.30f;
                float n2x = bx + lean - wig * 0.9f;
                float n2y = y0 - riseN * p * 0.66f;
                float n3x = bx + lean + wig * 0.35f;
                float n3y = y1 - 4f * H(id, 0, 37);
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddBezier(bx, y0, n1x, n1y, n2x, n2y, n3x, n3y);
                    using (Pen pen = new Pen(Color.FromArgb(Math.Max(3, al / 2), Color.White), 2.6f + 2.2f * H(id, 0, 29)))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawPath(pen, path);
                    }
                }

                // 沿着这条线串几团汽：中间最浓，两头淡，收尾就散了
                Bitmap pf2 = PuffBmp();
                for (int k = 0; k < 4; k++)
                {
                    float q = 0.10f + 0.27f * k;
                    float qx = QBez(bx, n1x, n2x, n3x, q);
                    float qy = QBez(y0, n1y, n2y, n3y, q);
                    float pz = 34f + 10f * H(id, k, 39);
                    float peak = (float)Math.Sin(Math.PI * (0.15f + 0.24f * k));
                    int pa = (int)(al * 1.5f * peak);
                    if (pa < 3) continue;
                    g.DrawImage(pf2, new Rectangle((int)(qx - pz * 0.5f), (int)(qy - pz * 0.62f), (int)pz, (int)(pz * 1.25f)),
                        0, 0, pf2.Width, pf2.Height, GraphicsUnit.Pixel, PuffAlpha(pa));
                }
            }
        }

        // ---- 雨（落地版）：在一个区域里下，到底边就溅开 ----
        private static void DrawRainHitting(Graphics g, RectangleF box, double t, Color accent, float strength,
            Rectangle[] raised, bool splashBottom)
        {
            float W = box.Width, HH = box.Height;
            Color drop = Gfx.Mix(accent, Color.White, 0.92f);
            Color dark = Gfx.Mix(accent, Color.FromArgb(16, 26, 40), 0.42f);
            // 雨点数量同时按宽和高缩：矮卡片里少下几颗，免得糊成一片
            float k = Math.Max(0.40f, W / 620f) * Math.Min(1f, (HH - 8f) / 230f);

            // 雨量四档：毛毛雨 / 小雨 / 中雨 / 大雨（条数、速度、粗细、长短、雨势风斜全不一样）
            int lv = Theme.RainLevel; if (lv < 1) lv = 1; if (lv > 4) lv = 4;
            int[][] cntT =
            {
                new int[] { 20, 10, 4 }, new int[] { 36, 22, 11 },
                new int[] { 56, 42, 24 }, new int[] { 95, 72, 46 }
            };
            float[][] spdT =
            {
                new float[] { 120f, 195f, 300f }, new float[] { 185f, 300f, 470f },
                new float[] { 250f, 420f, 650f }, new float[] { 330f, 540f, 830f }
            };
            float[][] lenT =
            {
                new float[] { 5f, 8f, 13f }, new float[] { 7f, 14f, 23f },
                new float[] { 9f, 18f, 32f }, new float[] { 12f, 26f, 46f }
            };
            float[][] widT =
            {
                new float[] { 0.8f, 1.0f, 1.3f }, new float[] { 0.9f, 1.2f, 1.7f },
                new float[] { 1.0f, 1.4f, 2.1f }, new float[] { 1.2f, 1.8f, 2.7f }
            };
            int[][] alpT =
            {
                new int[] { 26, 42, 62 }, new int[] { 34, 56, 80 },
                new int[] { 42, 68, 98 }, new int[] { 52, 82, 112 }
            };
            float[] windT = { 0.16f, 0.22f, 0.30f, 0.46f };     // 大雨横着扫，毛毛雨几乎直着飘
            float[] gustT = { 0.35f, 0.55f, 0.95f, 1.35f };     // 雨势起伏：毛毛雨很匀，大雨一阵一阵
            float[] splashK = { 0.25f, 0.45f, 0.85f, 1.20f };   // 水花多少

            int[] cnt = cntT[lv - 1];
            float[] spd = spdT[lv - 1];
            float[] len = lenT[lv - 1];
            float[] wid = widT[lv - 1];
            int[] alp = alpT[lv - 1];
            float gust = (1f - gustT[lv - 1] * 0.4f) + gustT[lv - 1] * 0.95f * Gust(t * 0.55);

            // 出太阳时雨被蒸掉一部分：先稀下去、再淡下去，剩下的才轮到水汽接手
            float evap = Evaporating ? (lv <= 1 ? 0.62f : 0.80f) : 1f;
            float evapA = Evaporating ? 0.86f : 1f;
            float vUp = Theme.WindRise(t);                                  // 上下风：往上托时雨会慢下来
            float spdK = 1f - 0.55f * vUp;
            if (spdK < 0.30f) spdK = 0.30f;
            if (spdK > 1.70f) spdK = 1.70f;

            for (int L = 0; L < 3; L++)
            {
                int n = (int)(cnt[L] * k * (0.72f + 0.60f * gust) * evap);
                for (int i = 0; i < n; i++)
                {
                    int id = 300 + L * 70 + i;
                    float sp = spd[L] * (0.70f + 0.65f * H(id, 0, 3)) * spdK;      // 每颗雨速度都不同，再吃一口上下风
                    float period = HH + 46f;
                    double tt = t * sp + H(id, 0, 9) * period;
                    long round = (long)Math.Floor(tt / period);              // 第几趟：每趟参数全换新
                    int rd = (int)(round % 1000003);
                    float p = (float)(tt - round * period);

                    float ln = len[L] * (0.60f + 0.95f * H(id, rd, 7));
                    float x = box.X - 10f + (W + 20f) * H(id, rd, 11);
                    float slant = windT[lv - 1] * (0.35f + 0.95f * H(id, rd, 13)) + Theme.WindNow(t) * 0.62f + vUp * 0.10f;   // 斜度随机，再被风推一把
                    int a = (int)(alp[L] * strength * gust * evapA * (0.55f + 0.90f * H(id, rd, 2)));
                    if (a < 5) continue;

                    float y = box.Top - ln + p;
                    if (y < box.Bottom + 4f && y + ln > box.Top - 4f)
                    {
                        // 一条雨水：暗的一道 + 亮的一道，浅色卡片和暗色日志上都看得清
                        using (Pen pen = new Pen(Color.FromArgb((int)(a * 0.55f), dark), wid[L] * (0.8f + 0.5f * H(id, rd, 23))))
                        {
                            pen.StartCap = LineCap.Round;
                            pen.EndCap = LineCap.Round;
                            g.DrawLine(pen, x + ln * slant, y, x, y + ln);
                        }
                        using (Pen pen = new Pen(Color.FromArgb((int)(a * 0.70f), drop),
                                                  Math.Max(0.8f, wid[L] * 0.62f * (0.8f + 0.5f * H(id, rd, 23)))))
                        {
                            pen.StartCap = LineCap.Round;
                            pen.EndCap = LineCap.Round;
                            g.DrawLine(pen, x + ln * slant + 0.9f, y + 0.6f, x + 0.9f, y + ln);
                        }
                    }

                    // 撞到凸起：每层卡片顶边都跳一下，跳完继续往下落（下面一层还会再跳）
                    if (raised != null && H(id, rd, 17) < splashK[lv - 1])
                    {
                        float dur = sp * (0.11f + 0.07f * H(id, rd, 19));
                        for (int r = 0; r < raised.Length; r++)
                        {
                            Rectangle rr = raised[r];
                            if (x < rr.Left + 4 || x > rr.Right - 4) continue;
                            float d = p - (rr.Top - box.Top);
                            if (d < 0f || d > dur) continue;
                            // 每张卡片上的落点高低略有不同，四层边缘才不会连成一条珠链
                            float jy = rr.Top + 1f + H(id * 5 + r, rd, 29) * 6f;
                            DrawSplash(g, x, jy, d / dur, id * 3 + r + rd, L, accent, strength * (0.8f + 0.4f * H(id, rd, 31)));
                        }
                    }
                }
            }
        }

        /// <summary>撞到凸起那一瞬的水花：压扁的圆环 + 几颗弹起来又落下的小水珠。
        /// 圆环用偏深的水色（浅色卡片上才看得见），水珠用亮色（暗底上也亮）。</summary>
        private static void DrawSplash(Graphics g, float x, float y, float age, int id, int layer, Color accent, float strength)
        {
            float a0 = 1f - age;
            if (a0 <= 0f) return;
            Color ringC = Gfx.Mix(accent, Color.White, 0.58f);
            Color ringD = Gfx.Mix(accent, Color.FromArgb(20, 30, 44), 0.50f);
            Color beadC = Gfx.Mix(accent, Color.White, 0.94f);
            y += 1.5f;   // 水花落在卡片顶面靠里一点，不会一半压在背景上

            // 溅开的圆环（横着压扁一点，像落在平面上）：深一圈＋亮一圈，浅卡暗卡都看得见
            int ring = (int)(80 * a0 * strength);
            float r = 1.0f + 4.0f * age;
            if (ring > 3)
                using (Pen pen = new Pen(Color.FromArgb((int)(ring * 0.85f), ringD), 1f))
                    g.DrawEllipse(pen, x - r, y - r * 0.26f, r * 2f, r * 0.52f);
            if (ring > 3)
            {
                float r2 = r * 0.55f;
                using (Pen pen = new Pen(Color.FromArgb(Math.Min(255, ring + 24), beadC), 1f))
                    g.DrawEllipse(pen, x - r2, y - r2 * 0.26f, r2 * 2f, r2 * 0.52f);
            }

            // 弹起来的那一下：一小截往上回弹的水丝（暗一道打底 + 亮一道）
            int ra = (int)(86 * a0 * strength);
            if (ra > 4)
            {
                float rl = 3f + 7f * age;
                using (Pen pen = new Pen(Color.FromArgb((int)(ra * 0.8f), ringD), 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, x + rl * 0.12f, y - 1f, x, y - rl);
                }
                using (Pen pen = new Pen(Color.FromArgb(ra, beadC), 1.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, x + rl * 0.12f, y - 1f, x, y - rl);
                }
            }

            // 弹起来的小水珠：三颗，带一点重力
            int beads = layer == 2 ? 4 : 3;
            for (int j = 0; j < beads; j++)
            {
                int bid = id * 7 + j;
                float vx = (Rnd(bid, 4.4f) - 0.5f) * 34f;
                float vy = -(18f + 28f * Rnd(bid, 6.2f));
                float px = x + vx * age;
                float py = y + vy * age + 170f * age * age;
                if (py > y + 1.5f) continue;
                int da = (int)(120 * a0 * strength);
                if (da < 6) continue;
                float br = 1.0f + 0.9f * Rnd(bid, 8.8f);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(da, beadC)))
                    g.FillEllipse(b, px - br * 0.5f, py - br * 0.5f, br, br);
            }
        }

        /// <summary>透明主题最前面那一道扫光：整窗都盖，但只有一点点，像玻璃反光从屏幕上划过去。</summary>
        private static void DrawGlassFront(Graphics g, RectangleF box, double t)
        {
            float W = box.Width, H = box.Height;
            float ph = (float)((t * 0.06) % 1.0);
            float cx = box.X - W * 0.4f + ph * (W * 1.8f);
            float rw = W * 1.1f, rh = H * 0.9f;
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(cx - rw * 0.5f, box.Y + H * 0.55f - rh * 0.5f, rw, rh);
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = Color.FromArgb(10, Color.White);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, Color.White) };
                    g.FillPath(pb, p);
                }
            }
        }

        private static void DrawRainFront(Graphics g, RectangleF box, double t, Color accent)
        {
            float W = box.Width, H = box.Height;
            Color line = Color.FromArgb(238, 248, 255);
            for (int i = 0; i < 16; i++)
            {
                float sp = 300f + 300f * Rnd(i, 1.3f);
                float ln = 22f + 26f * Rnd(i, 4.7f);
                float x0 = box.X + Rnd(i, 7.7f) * (W + 60f) - 30f;
                float period = H + ln * 3f + 24f;
                float y = box.Y + (float)((t * sp + Rnd(i, 3.9f) * period) % period) - ln;
                int a = 16 + (int)(16 * Rnd(i, 6.2f));
                using (Pen pen = new Pen(Color.FromArgb(a, line), 1.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, x0 + ln * 0.22f, y, x0, y + ln);
                }
            }
        }

        private static void DrawSunFront(Graphics g, RectangleF box, double t, Color accent)
        {
            float W = box.Width, H = box.Height;
            Color beam = Color.FromArgb(255, 246, 220);
            using (LinearGradientBrush veil = new LinearGradientBrush(box,
                      Color.FromArgb(9, beam), Color.FromArgb(0, beam), 60f))
                g.FillRectangle(veil, box);
            float sway = (float)Math.Sin(t * 0.09) * 0.05f;
            for (int i = 0; i < 4; i++)
            {
                float ang = 1.55f + i * 0.13f + sway;
                float wAng = 0.05f + 0.02f * Rnd(i, 2.2f);
                float len = H * 1.4f;
                PointF p1 = new PointF(box.X + W * 0.86f, box.Y - 10f);
                PointF p2 = new PointF(p1.X + (float)Math.Cos(ang - wAng) * len, p1.Y + (float)Math.Sin(ang - wAng) * len);
                PointF p3 = new PointF(p1.X + (float)Math.Cos(ang + wAng) * len, p1.Y + (float)Math.Sin(ang + wAng) * len);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddPolygon(new PointF[] { p1, p2, p3 });
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(10, beam)))
                        g.FillPath(b, p);
                }
            }
        }

        /// <summary>天气的天色：上下渐变，一眼就是“阴天 / 起雾 / 下午的太阳”。</summary>
        private static void DrawSky(Graphics g, RectangleF box, string kinds)
        {
            bool rain = kinds.IndexOf("rain") >= 0, fog = kinds.IndexOf("fog") >= 0, sun = kinds.IndexOf("sun") >= 0;
            Color c1, c2;
            if (rain && sun) { c1 = Color.FromArgb(118, 138, 152); c2 = Color.FromArgb(240, 216, 182); }
            else if (rain && fog) { c1 = Color.FromArgb(104, 120, 130); c2 = Color.FromArgb(188, 196, 201); }
            else if (fog && sun) { c1 = Color.FromArgb(178, 170, 158); c2 = Color.FromArgb(244, 224, 194); }
            else if (rain) { c1 = Color.FromArgb(112, 134, 150); c2 = Color.FromArgb(184, 199, 209); }
            else if (fog) { c1 = Color.FromArgb(110, 126, 138); c2 = Color.FromArgb(176, 187, 196); }
            else if (kinds.IndexOf("clear") >= 0) { c1 = Color.FromArgb(248, 251, 255); c2 = Color.FromArgb(223, 233, 243); }
            else { c1 = Color.FromArgb(255, 240, 212); c2 = Color.FromArgb(246, 205, 158); }

            // 雨越大天越沉：毛毛雨亮一点，大雨压暗压青
            if (rain)
            {
                float dk = 0f;
                if (kinds.IndexOf("rain4") >= 0) dk = 0.42f;
                else if (kinds.IndexOf("rain3") >= 0) dk = 0.20f;
                else if (kinds.IndexOf("rain2") >= 0) dk = 0.08f;
                else if (kinds.IndexOf("rain1") >= 0) dk = -0.10f;
                if (dk != 0f)
                {
                    Color mood = Color.FromArgb(46, 62, 78);
                    c1 = dk > 0 ? Gfx.Mix(c1, mood, dk) : Gfx.Mix(c1, Color.White, -dk);
                    c2 = dk > 0 ? Gfx.Mix(c2, mood, dk * 0.85f) : Gfx.Mix(c2, Color.White, -dk * 0.7f);
                }
            }
            using (LinearGradientBrush b = new LinearGradientBrush(box, c1, c2, 90f))
                g.FillRectangle(b, box);
        }

        // 稳定伪随机：同一个编号在整段动画里始终是同一个 0..1（画面不会每帧乱跳），
        // 但把真随机种子拌进去，所以每次开程序 / 换主题，雨、雾、光斑的布局全是新的。
        private static float Rnd(int i, float salt)
        {
            float s = _wseed * 0.0001f;
            float v = (float)Math.Sin((i + s) * 12.9898f + salt * 78.233f + s * 61.7f) * 43758.5453f;
            return v - (float)Math.Floor(v);
        }

        // ---- 雨：三层雨丝（远细淡慢、近粗亮快）+ 斜雨幕 + 少量溅点 ----
        private static void DrawRain(Graphics g, RectangleF box, double t, Color accent, float strength)
        {
            float W = box.Width, H = box.Height;
            Color drop = Gfx.Mix(accent, Color.White, 0.88f);
            float k = W / 620f;
            // 小窗也分雨量四档
            int lv = Theme.RainLevel; if (lv < 1) lv = 1; if (lv > 4) lv = 4;
            float lk = lv == 4 ? 1.9f : lv == 3 ? 1f : lv == 2 ? 0.62f : 0.3f;
            float[] cnt = { 44f * lk, 30f * lk, 16f * lk };
            float[] spd = lv == 4 ? new float[] { 330f, 540f, 830f } : lv == 2 ? new float[] { 185f, 300f, 470f } : lv == 1 ? new float[] { 120f, 195f, 300f } : new float[] { 250f, 410f, 640f };
            float[] len = lv == 4 ? new float[] { 13f, 26f, 46f } : lv == 2 ? new float[] { 7f, 14f, 23f } : lv == 1 ? new float[] { 5f, 8f, 13f } : new float[] { 10f, 20f, 38f };
            float[] wid = { 1.0f, 1.5f, 2.3f };
            int[] alp = lv == 4 ? new int[] { 64, 96, 130 } : lv == 1 ? new int[] { 30, 46, 66 } : new int[] { 52, 84, 120 };
            float slant = lv == 4 ? 0.48f : lv == 1 ? 0.10f : 0.22f;
            float sdx = (float)Math.Sin(slant), sdy = (float)Math.Cos(slant);

            for (int L = 0; L < 3; L++)
            {
                int n = (int)(cnt[L] * (k < 0.6f ? 0.6f : k));
                if (n < 5) n = 5;
                for (int i = 0; i < n; i++)
                {
                    int id = L * 40 + i;
                    float sp = spd[L] * (0.8f + 0.45f * Rnd(id, 3.1f));
                    float ln = len[L] * (0.75f + 0.55f * Rnd(id, 7.3f));
                    float x0 = box.X + Rnd(id, 1.7f) * (W + 90f) - 45f;
                    float period = H + ln * 3f + 24f;
                    float y = box.Y + (float)((t * sp + Rnd(id, 9.1f) * period) % period) - ln * 1.5f;
                    int a = (int)(alp[L] * strength * (0.65f + 0.55f * Rnd(id, 2.3f)));
                    if (a > 235) a = 235;
                    if (a < 5) continue;
                    using (Pen pen = new Pen(Color.FromArgb(a, drop), wid[L]))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, x0 + sdx * ln, y, x0, y + sdy * ln);
                    }
                    if (L == 2)
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(Math.Min(255, a + 50), Color.White)))
                            g.FillEllipse(b, x0 - 1.1f, y + sdy * ln - 1.1f, 2.2f, 2.2f);
                }
            }

            // 玻璃水痕：几道顺着窗面往下淌的水线，前面挂一颗亮珠，比纯斜线更像下雨天
            for (int i = 0; i < 5; i++)
            {
                int tid = 200 + i;
                float x0 = box.X + (0.12f + 0.76f * Rnd(tid, 3.3f)) * W;
                float ph = (float)((t * (0.16f + 0.12f * Rnd(tid, 5.7f)) + Rnd(tid, 8.1f)) % 1.0);
                float ty = box.Y + ph * (H + 140f);
                float lh = 26f + 46f * Rnd(tid, 2.9f);
                int ta = (int)(62 * strength);
                using (Pen pen = new Pen(Color.FromArgb(ta, Color.FromArgb(238, 247, 255)), 1.4f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, x0 + (float)Math.Sin(t * 0.9 + i) * 2f, Math.Max(box.Y, ty - lh),
                        x0, ty);
                }
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(150 * strength), Color.White)))
                    g.FillEllipse(b, x0 - 1.9f, ty - 1.9f, 3.8f, 3.8f);
            }

            // 溅点：贴底的一条细碎亮斑，像雨落在地面上反弹
            for (int i = 0; i < 10; i++)
            {
                float sx0 = box.X + Rnd(i * 7 + 3, 4.2f) * W;
                float ph = (float)((t * 1.6 + Rnd(i * 7 + 3, 6.6f)) % 1.0);
                if (ph > 0.45f) continue;
                float r = 1.5f + 3.5f * ph;
                int a = (int)((1f - ph / 0.45f) * 46f * strength);
                using (Pen pen = new Pen(Color.FromArgb(a, drop), 1f))
                    g.DrawEllipse(pen, sx0 - r, box.Bottom - 6f - r * 0.45f, r * 2f, r * 0.9f);
            }

            // 斜向雨幕：给整体压一层极淡的冷色，雨天才有的那种发灰的空气感
            using (LinearGradientBrush veil = new LinearGradientBrush(box,
                      Color.FromArgb((int)(12 * strength), drop), Color.FromArgb((int)(4 * strength), drop), 90f))
                g.FillRectangle(veil, box);
        }

        // ---- 透明：干净玻璃，两道缓慢扫过的反光 + 一角冷色厚度 ----
        private static void DrawGlass(Graphics g, RectangleF box, double t, Color accent, float strength)
        {
            float W = box.Width, H = box.Height;
            float sc = H < 130f ? 0.75f : 1f;

            for (int i = 0; i < 2; i++)
            {
                float ph = (float)((t * (0.05f + 0.03f * i) + i * 0.45f) % 1.0);
                float cx = box.X - W * 0.35f + ph * (W * 1.7f);
                float cy = box.Y - H * 0.20f + ph * (H * 0.55f);
                float rw = W * (0.85f - 0.22f * i);
                float rh = Math.Max(H * 0.9f, rw * 0.55f);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(cx - rw * 0.5f, cy - rh * 0.5f, rw, rh);
                    using (PathGradientBrush pb = new PathGradientBrush(p))
                    {
                        pb.CenterColor = Color.FromArgb((int)((i == 0 ? 30 : 22) * strength * sc), Color.White);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, Color.White) };
                        g.FillPath(pb, p);
                    }
                }
            }

            // 左下角一点冷色反光，玻璃才有厚度
            Color cool = Color.FromArgb(206, 226, 240);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(box.X - W * 0.20f, box.Bottom - H * 0.60f, W * 0.80f, H * 1.05f);
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = Color.FromArgb((int)(16 * strength), cool);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, cool) };
                    g.FillPath(pb, p);
                }
            }
        }

        // ================= 真正的雾：程序化噪声密度场 =================
        // 雾的浓淡由 fbm 噪声算出来，再放大铺满窗口，得到一缕一缕翻涌的雾团，而不是几个白圆

        private static float Hash2(int x, int y, int seed)
        {
            int n = x * 374761393 + y * 668265263 + seed * 1274126177;
            n = (n ^ (int)((uint)n >> 13)) * 1274126177;
            n = n ^ (int)((uint)n >> 16);
            return (n & 0x7FFFFFFF) / 2147483647f;
        }

        private static float VNoise(float x, float y, int seed)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float v00 = Hash2(xi, yi, seed), v10 = Hash2(xi + 1, yi, seed);
            float v01 = Hash2(xi, yi + 1, seed), v11 = Hash2(xi + 1, yi + 1, seed);
            float a = v00 + (v10 - v00) * fx, b = v01 + (v11 - v01) * fx;
            return a + (b - a) * fy;
        }

        private static float Fbm(float x, float y, int seed, int oct)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < oct; o++)
            {
                sum += VNoise(x, y, seed + o * 131) * amp;
                norm += amp;
                x *= 2.03f; y *= 2.01f; amp *= 0.5f;
            }
            return sum / norm;
        }

        /// <summary>一层雾的参数。freqX/freqY 控团块大小，spd 流动快慢，th 越大雾越稀，
        /// maxA 最浓处不透明度，warp 是「域扭曲」强度（雾团翻卷、变形靠它）。</summary>
        private struct FogSpec
        {
            public float fx, fy, spd, th, maxA, bottomK, warp;
            public int seed, oct;
            public FogSpec(float fx, float fy, float spd, float th, float maxA, int seed, float bottomK, int oct, float warp)
            {
                this.fx = fx; this.fy = fy; this.spd = spd; this.th = th; this.maxA = maxA;
                this.seed = seed; this.bottomK = bottomK; this.oct = oct; this.warp = warp;
            }
        }

        // 每种用途一张缓存（1=背景雾 2=前景薄雾 3=透明水汽），互不覆盖
        private static readonly Bitmap[] _fogCache = new Bitmap[4];
        private static readonly long[] _fogKey = { long.MinValue, long.MinValue, long.MinValue, long.MinValue };

        /// <summary>把几层流动噪声雾合成到同一张低分辨率密度图，只放大一次，再缓存成整窗位图。
        /// 这样每帧只有一次贴图，雾再浓也不会拖慢主线程。</summary>
        private static void FogStack(Graphics g, RectangleF box, double t, Color c, FogSpec[] spec, int tag)
        {
            if (spec == null || spec.Length == 0 || box.Width < 8 || box.Height < 8) return;
            int iw = (int)box.Width, ih = (int)box.Height;
            long key = ((long)iw << 44) ^ ((long)ih << 24) ^ ((long)tag << 16) ^ (long)(t / 0.45) ^ ((long)c.ToArgb() << 8);
            int slot = tag & 3;
            Bitmap cache = _fogCache[slot];
            if (cache != null && _fogKey[slot] == key && cache.Width == iw && cache.Height == ih)
            {
                g.DrawImage(cache, box.X, box.Y, iw, ih);
                return;
            }

            int gw = iw / 12; if (gw < 22) gw = 22; if (gw > 170) gw = 170;
            int gh = ih / 13; if (gh < 22) gh = 22; if (gh > 280) gh = 280;
            float[] acc = new float[gw * gh];
            float invH = 1f / (gh - 1);
            float wn = Theme.WindNow(t);
            float wfk = wn == 0f ? 0.22f : 1f + 1.15f * wn;   // 雾跟着风走；无风时就只剩自己的慢慢呼吸，不飘了

            for (int L = 0; L < spec.Length; L++)
            {
                FogSpec s = spec[L];
                if (s.maxA < 3f) continue;
                float ox = (float)(t * s.spd * wfk);
                float oy = (float)(t * s.spd * 0.32) * (((s.seed & 1) == 0) ? -1f : 1f);   // 一层往上飘、一层往下沉
                oy -= (float)(t * 0.95) * Theme.WindRise(t);                                // 上下风：雾整体被托起来或被压下去
                float wox = (float)(t * s.spd * 0.85);                                      // 扭曲场自己也在慢慢走
                float inv = 1f / (1f - s.th);
                float ampK = s.maxA / 255f;
                for (int y = 0; y < gh; y++)
                {
                    float fy = (float)y / gh * s.fy - oy;
                    float rowK = 0.70f + s.bottomK * 0.55f * (y * invH);
                    float layerK = ampK * rowK;
                    int row = y * gw;
                    for (int x = 0; x < gw; x++)
                    {
                        float nx = (float)x / gw * s.fx + ox;
                        float wx = Fbm(nx * 0.42f + wox, fy * 0.42f, s.seed + 77, 2) - 0.5f;
                        float wy = Fbm(nx * 0.42f + 4.3f, fy * 0.42f + wox, s.seed + 137, 2) - 0.5f;
                        float d = Fbm(nx + wx * s.warp, fy + wy * s.warp * 0.7f, s.seed, s.oct);
                        d = (d - s.th) * inv;
                        if (d <= 0f) continue;
                        if (d > 1f) d = 1f;
                        d = (float)Math.Pow(d, 0.62);            // 中间调留厚：雾有体积，不是一层灰
                        float a = d * layerK;
                        int k = row + x;
                        acc[k] = a + acc[k] * (1f - a);          // 逐层 over 叠上去
                    }
                }
            }

            int[] buf = new int[gw * gh];
            int cr = c.R, cg2 = c.G, cb = c.B;
            for (int i = 0; i < buf.Length; i++)
            {
                int a = (int)(acc[i] * 255f + 0.5f);
                if (a <= 0) continue;
                if (a > 255) a = 255;
                buf[i] = (a << 24) | (cr << 16) | (cg2 << 8) | cb;
            }

            if (cache != null) { cache.Dispose(); _fogCache[slot] = null; }            using (Bitmap small = new Bitmap(gw, gh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                BitmapData bd = small.LockBits(new Rectangle(0, 0, gw, gh),
                    ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                System.Runtime.InteropServices.Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
                small.UnlockBits(bd);

                Bitmap big = new Bitmap(iw, ih, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(big))
                {
                    bg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    bg.PixelOffsetMode = PixelOffsetMode.Half;
                    bg.CompositingMode = CompositingMode.SourceCopy;
                    bg.DrawImage(small, new Rectangle(-2, -2, iw + 4, ih + 4));
                }
                _fogCache[slot] = big;
                _fogKey[slot] = key;
                cache = big;
            }
            g.DrawImage(cache, box.X, box.Y, iw, ih);
        }

        // ---- 雾：三层噪声雾（远的大而淡 → 近的浓而碎 → 细丝缕）+ 顶部雾光 ----
        private static void DrawFog(Graphics g, RectangleF box, double t, Color accent, float strength)
        {
            float W = box.Width, H = box.Height;
            bool small = H < 130f;                        // 小窗扁：雾压薄，别糊成一片奶白
            Color c = Gfx.Mix(accent, Color.White, 0.92f);
            float k = small ? 0.42f : 1f;

            // 远的大而淡 → 近的浓而碎 → 细丝缕，三层合成一张，只放大一次
            FogSpec[] sp = small
                ? new FogSpec[]
                  {
                      new FogSpec(6.0f, 10f, 0.14f, 0.30f, 108f * strength * k, 1201, 0.85f, 2, 1.45f),
                      new FogSpec(11f, 22f, 0.30f, 0.38f, 172f * strength * k, 7717, 1.0f, 3, 1.00f)
                  }
                : new FogSpec[]
                  {
                      new FogSpec(6.0f, 10f, 0.14f, 0.30f, 108f * strength * k, 1201, 0.85f, 2, 1.45f),
                      new FogSpec(11f, 22f, 0.30f, 0.38f, 172f * strength * k, 7717, 1.0f, 3, 1.00f),
                      new FogSpec(17f, 46f, 0.46f, 0.46f, 104f * strength, 3301, 1.15f, 2, 0.75f)
                  };
            FogStack(g, box, t, c, sp, 1);

            // ④ 顶部那缕更亮的雾光：像日头刚起来还没穿透雾
            RectangleF top = new RectangleF(box.X, box.Y, W, H * 0.34f);
            using (LinearGradientBrush lb = new LinearGradientBrush(top,
                      Color.FromArgb((int)(26 * strength * k), Color.White), Color.FromArgb(0, Color.White), 90f))
                g.FillRectangle(lb, top);
        }

        // ---- 透明模式下的雾：不是「窗外起雾」，而是「玻璃上结了一层水汽」----
        // 五层横向拉长的雾片 + 竖向水汽流痕 + 四边凝结 + 玻璃上的雾滴微粒
        private static void ClearFog(Graphics g, RectangleF box, double t, Color accent, float strength)
        {
            float W = box.Width, H = box.Height;
            Color c = Gfx.Mix(accent, Color.White, 0.93f);

            // ① 极淡的整体水汽：透明时不能把后面的窗口全糊死
            int veil = (int)((11 + 4 * Math.Sin(t * 0.18)) * strength);
            if (veil > 0)
                using (SolidBrush br = new SolidBrush(Color.FromArgb(veil, c)))
                    g.FillRectangle(br, box);

            // ② 玻璃上的雾：用噪声做，薄而连绵，透过去还能认出后面的字
            FogStack(g, box, t, c, new FogSpec[]
            {
                new FogSpec(7.0f, 13f, 0.16f, 0.38f, 76f * strength, 4409, 0.95f, 3, 1.10f),
                new FogSpec(14f, 34f, 0.30f, 0.48f, 56f * strength, 8821, 1.05f, 2, 0.85f)
            }, 3);

            // ③ 水汽流痕：几道极淡的竖条，慢慢往下淌
            for (int i = 0; i < 9; i++)
            {
                int id = 90 + i;
                float bw = 6f + 12f * Rnd(id, 3.1f);
                float bx = box.X + W * Rnd(id, 7.7f);
                float speed = 3f + 5f * Rnd(id, 2.2f);
                float bh = H * (0.22f + 0.30f * Rnd(id, 4.4f));
                float by = box.Y + (float)((t * speed + Rnd(id, 9.3f) * H * 1.6f) % (H + bh)) - bh;
                int mA = (int)(15 * strength * (0.6f + 0.8f * Rnd(id, 6.1f)));
                if (mA < 3) continue;
                RectangleF rb = new RectangleF(bx, by, bw, bh);
                using (LinearGradientBrush lb = new LinearGradientBrush(rb, Color.FromArgb(0, Color.White),
                          Color.FromArgb(mA, Color.White), 90f))
                    g.FillRectangle(lb, rb);
            }

            // ④ 四边凝结：贴近玻璃边沿的水汽更厚，一眼就看得出是玻璃
            float ew = Math.Min(30f, W * 0.06f), eh = Math.Min(34f, H * 0.09f);
            int ea = (int)(30 * strength);
            if (ea > 0)
            {
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(box.X, box.Y, W, eh),
                          Color.FromArgb(ea, c), Color.FromArgb(0, c), 90f))
                    g.FillRectangle(lb, box.X, box.Y, W, eh);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(box.X, box.Bottom - eh, W, eh),
                          Color.FromArgb(0, c), Color.FromArgb(ea, c), 90f))
                    g.FillRectangle(lb, box.X, box.Bottom - eh, W, eh);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(box.X, box.Y, ew, H),
                          Color.FromArgb(ea, c), Color.FromArgb(0, c), 0f))
                    g.FillRectangle(lb, box.X, box.Y, ew, H);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(box.Right - ew, box.Y, ew, H),
                          Color.FromArgb(0, c), Color.FromArgb(ea, c), 0f))
                    g.FillRectangle(lb, box.Right - ew, box.Y, ew, H);
            }

            // ⑤ 雾滴微粒：位置固定（只极慢漂移），像玻璃上的水汽颗粒
            int dots = (int)Math.Min(230, W * H / 2600f);
            using (SolidBrush b = new SolidBrush(Color.White))
            {
                for (int i = 0; i < dots; i++)
                {
                    float px = box.X + W * Rnd(i, 11.3f);
                    float py = box.Y + H * Rnd(i, 13.7f) + (float)(Math.Sin(t * 0.12 + i * 0.7) * 2.0);
                    float s = 1.0f + Rnd(i, 15.1f) * 1.7f;
                    b.Color = Color.FromArgb((int)(7 + 19 * Rnd(i, 17.9f) * strength), Color.White);
                    g.FillEllipse(b, px, py, s, s);
                }
            }
        }

        // ---- 太阳：暖光核 + 光晕 + 斜下来的光束 + 空气里的细亮尘 ----
        // 太阳整层缓存：光晕和光束算一次能用一阵，省得每帧重算几张大渐变
        private static readonly Bitmap[] _sunCache = new Bitmap[2];
        private static readonly long[] _sunKey = { long.MinValue, long.MinValue };

        private static void SunLayer(Graphics g, RectangleF box, double t, Color accent, float strength, int slot)
        {
            int iw = (int)box.Width, ih = (int)box.Height;
            if (iw < 8 || ih < 8) return;
            long key = ((long)iw << 44) ^ ((long)ih << 24) ^ ((long)slot << 18)
                     ^ (long)(t / 0.60) ^ ((long)accent.ToArgb() << 8) ^ (long)(strength * 64f);
            Bitmap c = _sunCache[slot];
            if (c != null && _sunKey[slot] == key && c.Width == iw && c.Height == ih)
            {
                g.DrawImage(c, box.X, box.Y, iw, ih);
                return;
            }
            if (c != null) { c.Dispose(); _sunCache[slot] = null; }
            Bitmap b = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb);
            using (Graphics bg = Graphics.FromImage(b))
            {
                bg.SmoothingMode = SmoothingMode.AntiAlias;
                DrawSun(bg, new RectangleF(0, 0, iw, ih), t, accent, strength);
            }
            _sunCache[slot] = b;
            _sunKey[slot] = key;
            g.DrawImage(b, box.X, box.Y, iw, ih);
        }

        private static void DrawSun(Graphics g, RectangleF box, double t, Color accent, float strength)
        {
            float W = box.Width, H = box.Height;
            Color warm = Gfx.Mix(accent, Color.FromArgb(255, 214, 140), 0.55f);
            Color beam = Color.FromArgb(255, 249, 228);
            float cx = box.X + W * (H < 120f ? 0.97f : 0.84f);
            float cy = box.Y - H * (H < 120f ? 0.55f : 0.03f);

            // 光束：从光源斜着扫下来，离光源越远越淡
            float sway = (float)Math.Sin(t * 0.09) * 0.06f;
            for (int i = 0; i < 9; i++)
            {
                float baseAng = 1.30f + i * 0.075f + sway;
                float wAng = 0.013f + 0.012f * Rnd(i, 3.7f);
                float len = H * 1.8f;
                float bright = 0.40f + 0.60f * Rnd(i, 5.1f);
                PointF p1 = new PointF(cx + (float)Math.Cos(baseAng) * 14f, cy + (float)Math.Sin(baseAng) * 14f);
                PointF p2 = new PointF(cx + (float)Math.Cos(baseAng - wAng) * len, cy + (float)Math.Sin(baseAng - wAng) * len);
                PointF p3 = new PointF(cx + (float)Math.Cos(baseAng + wAng) * len, cy + (float)Math.Sin(baseAng + wAng) * len);
                PointF far = new PointF(cx + (float)Math.Cos(baseAng) * len, cy + (float)Math.Sin(baseAng) * len);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddPolygon(new PointF[] { p1, p2, p3 });
                    using (LinearGradientBrush b = new LinearGradientBrush(new PointF(cx, cy), far,
                              Color.FromArgb((int)(34 * bright * strength), beam), Color.FromArgb(0, beam)))
                        g.FillPath(b, p);
                }
            }

            // 光晕：三层由外到内渐亮
            for (int k = 3; k >= 1; k--)
            {
                float r = W * (0.16f + 0.22f * k);
                RectangleF gr = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(gr);
                    using (PathGradientBrush pb = new PathGradientBrush(p))
                    {
                        pb.CenterColor = Color.FromArgb((int)((k == 3 ? 46 : k == 2 ? 40 : 52) * strength), warm);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, warm) };
                        g.FillPath(pb, p);
                    }
                }
            }

            // 光核：太阳本体，白里透暖
            using (GraphicsPath p = new GraphicsPath())
            {
                float r = W * 0.075f;
                p.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = Color.FromArgb((int)(235 * strength), Color.FromArgb(255, 252, 242));
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, warm) };
                    g.FillPath(pb, p);
                }
            }

            // 细亮尘：逆光里飘的浮尘
            for (int i = 0; i < 24; i++)
            {
                float px = box.X + Rnd(i * 3 + 1, 2.7f) * W;
                float py = box.Y + (float)((Rnd(i * 3 + 1, 6.1f) * H + t * (3f + 6f * Rnd(i, 4.4f))) % H);
                float r = 0.8f + 1.6f * Rnd(i, 8.3f);
                int a = (int)((30 + 50 * Rnd(i, 9.7f)) * strength);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, Color.FromArgb(255, 246, 220))))
                    g.FillEllipse(b, px, py, r, r);
            }

            // 整体一层暖纱
            using (LinearGradientBrush veil = new LinearGradientBrush(box,
                      Color.FromArgb((int)(10 * strength), warm), Color.FromArgb((int)(2 * strength), warm), 45f))
                g.FillRectangle(veil, box);
        }
    }

    internal sealed class FlatButton : Control
    {
        private bool _hot, _down;

        public int Radius = 10;
        public Color Fill1 = Color.White;
        public Color Fill2 = Color.White;
        public Color BorderColor = Color.Empty;
        public Color TextColor = Theme.Text;
        public bool Bold = true;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = Theme.Btn;
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);

            Color c1 = Fill1, c2 = Fill2, tc = TextColor;
            if (!Enabled)
            {
                c1 = Gfx.Mix(Fill1, Color.FromArgb(248, 249, 252), 0.75f);
                c2 = Gfx.Mix(Fill2, Color.FromArgb(240, 242, 247), 0.75f);
                tc = Color.FromArgb(170, 178, 192);
            }
            else if (_down)
            {
                c1 = Gfx.Mix(Fill1, Color.Black, 0.10f);
                c2 = Gfx.Mix(Fill2, Color.Black, 0.10f);
            }
            else if (_hot)
            {
                c1 = Gfx.Mix(Fill1, Color.White, 0.10f);
                c2 = Gfx.Mix(Fill2, Color.White, 0.06f);
            }

            using (GraphicsPath p = Gfx.Round(r, Radius))
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(0, 0, Math.Max(2, Width), Math.Max(2, Height)), c1, c2, 90f))
                g.FillPath(b, p);

            if (BorderColor != Color.Empty)
            {
                using (GraphicsPath p = Gfx.Round(r, Radius))
                using (Pen pen = new Pen(BorderColor, 1f))
                    g.DrawPath(pen, p);
            }

            TextRenderer.DrawText(g, Text, Bold ? Theme.Btn : Theme.Body, ClientRectangle, tc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>数字输入框：自己画底，没有系统那对丑陋的上下箭头。</summary>
    internal sealed class NumBox : TextBox
    {
        public decimal Min = 0m, Max = 100m;
        private decimal _step = 1m;
        private int _decimals;
        private decimal _value;

        public int Decimals
        {
            get { return _decimals; }
            set
            {
                _decimals = value;
                _step = value > 0 ? 0.1m : 1m;
                SyncText();
            }
        }

        public decimal Value
        {
            get { return _value; }
            set
            {
                decimal v = value;
                if (v < Min) v = Min;
                if (v > Max) v = Max;
                _value = v;
                SyncText();
            }
        }

        public NumBox()
        {
            BorderStyle = BorderStyle.None;
            BackColor = Theme.FieldBg;
            ForeColor = Theme.Text;
            Font = Theme.BodyBold;
            TextAlign = HorizontalAlignment.Center;
        }

        private void SyncText()
        {
            string s = _value.ToString("F" + _decimals);
            if (Text != s) Text = s;
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            char c = e.KeyChar;
            if (char.IsControl(c)) return;
            bool ok = char.IsDigit(c) || (_decimals > 0 && (c == '.' || c == ','));
            if (!ok) e.Handled = true;
            base.OnKeyPress(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) { Value = _value + _step; e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { Value = _value - _step; e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { Commit(); SelectAll(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!Focused) { base.OnMouseWheel(e); return; }
            Value = _value + (e.Delta > 0 ? _step : -_step);
        }

        protected override void OnLeave(EventArgs e)
        {
            Commit();
            base.OnLeave(e);
        }

        internal void Commit()
        {
            decimal v;
            if (decimal.TryParse(Text.Replace(",", "."), out v)) Value = v;
            else SyncText();
        }
    }

    /// <summary>状态胶囊：小圆点 + 文字，颜色跟着运行状态走。</summary>
    internal sealed class StatusPill : Control
    {
        private string _text = "";
        private Color _tone = Theme.Blue;

        public StatusPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public Color Tone
        {
            get { return _tone; }
            set { _tone = value; Invalidate(); }
        }

        public override string Text
        {
            get { return _text; }
            set { _text = value == null ? "" : value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            using (GraphicsPath p = Gfx.Round(r, Height / 2f))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(24, _tone)))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(r, Height / 2f))
            using (Pen pen = new Pen(Color.FromArgb(60, _tone), 1f))
                g.DrawPath(pen, p);

            using (SolidBrush dot = new SolidBrush(_tone))
                g.FillEllipse(dot, 14, Height / 2f - 4, 8, 8);

            Rectangle textRect = new Rectangle(30, 0, Width - 42, Height);
            TextRenderer.DrawText(g, _text, Theme.Body, textRect, Gfx.Mix(_tone, Color.Black, 0.42f),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }

    // ======================= 发送引擎 =======================

    internal sealed class Engine
    {
        private Thread _thread;
        private volatile bool _running;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);

        public double IntervalMs = 1000;
        public int HoldMs = 30;
        public int Count = 0;
        public double DurationSec = 0;      // >0 时到点自动停
        public bool ScanMode = true;
        public DateTime StartedAt = DateTime.Now;

        public event Action<int> Ticked;
        public event Action<string> Stopped;

        public bool Running { get { return _running; } }

        public void Start(double intervalMs, int holdMs, int count, bool scanMode, double durationSec)
        {
            if (_running) return;
            IntervalMs = Math.Max(10, intervalMs);
            HoldMs = holdMs;
            Count = count;
            ScanMode = scanMode;
            DurationSec = durationSec;
            StartedAt = DateTime.Now;
            _stop.Reset();
            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public void Stop(string reason)
        {
            if (!_running) return;
            _stop.Set();
            _running = false;
            if (Stopped != null) Stopped(reason);
        }

        private void Loop()
        {
            int sent = 0;
            try
            {
                while (!_stop.WaitOne(0))
                {
                    Native.SendSpace(HoldMs, ScanMode);
                    sent++;
                    if (Ticked != null) Ticked(sent);
                    if (Count > 0 && sent >= Count)
                    {
                        Stop("已完成 " + sent + " 次");
                        return;
                    }
                    // 限时模式：跑满设定时长就收工
                    if (DurationSec > 0 && (DateTime.Now - StartedAt).TotalSeconds >= DurationSec)
                    {
                        Stop("已跑满 " + FmtSpan(DurationSec));
                        return;
                    }
                    if (_stop.WaitOne(TimeSpan.FromMilliseconds(IntervalMs))) return;
                }
            }
            finally
            {
                Native.SendSpace(1, ScanMode);
            }
        }

        /// <summary>把秒数说成人话：60 → 1 分钟，90 → 1 分 30 秒。</summary>
        public static string FmtSpan(double sec)
        {
            int total = (int)Math.Round(sec);
            if (total < 60) return total + " 秒";
            int m = total / 60, s = total % 60;
            if (s == 0) return m + " 分钟";
            return m + " 分 " + s + " 秒";
        }

        /// <summary>这条停止原因属于"任务跑完"，而不是"被人为暂停/停止"。</summary>
        public static bool IsDone(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return false;
            return reason.StartsWith("已完成") || reason.StartsWith("已跑满");
        }
    }

    // ======================= 迷你悬浮小窗 =======================

internal sealed class MiniForm : Form
    {
        private readonly MainForm _owner;
        private WinTimer _timer;      // 常规刷新（时长 / 透明度）
        private WinTimer _anim;       // 动画帧

        public double IdleOpacity = 0.88;
        private const double OpacityHover = 1.0;

        private const int ZoneNone = -1, ZonePause = 0, ZoneStop = 1, ZoneMain = 2, ZoneColor = 3;

        private Rectangle _rPause, _rStop, _rMain, _rColorDot;
        private int _hotZone = ZoneNone;

        private bool _dragging, _moved;
        private Point _dragStart, _formStart;

        private string _stateText = "待机";
        private Color _stateColor = Color.FromArgb(150, 155, 165);
        private int _count;
        private bool _ticking;
        private int _cdSec = -1;          // >= 0 表示正在倒计时，左侧大数字显示剩余秒
        private int _rem = -1;            // >= 0 表示限次运行，状态行显示还剩多少次

        // ---- 动画状态 ----
        private double _enter = 1;        // 入场进度 0→1
        private double _exit;             // 退场进度 0→1
        private bool _exiting;
        private Action _exitDone;
        private Point _home;              // 入场结束后停稳的位置
        private double _flash;            // 计数跳动 1→0
        private double _pulse;            // 呼吸相位（毫秒）
        private DateTime _frameAt = DateTime.Now;

        private static Point _lastLocation = Point.Empty;

        public MiniForm(MainForm owner)
        {
            _owner = owner;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(380, 64);
            BackColor = Color.FromArgb(20, 22, 28);
            DoubleBuffered = true;
            Cursor = Cursors.SizeAll;

            int d = 30, gap = 4, rightPad = 12;
            int by = (ClientSize.Height - d) / 2;
            _rMain = new Rectangle(ClientSize.Width - rightPad - d, by, d, d);
            _rStop = new Rectangle(_rMain.X - gap - d, by, d, d);
            _rPause = new Rectangle(_rStop.X - gap - d, by, d, d);
            // 左侧一个显示当前小窗色的圆点，点它就调小窗颜色
            _rColorDot = new Rectangle(_rPause.X - 14 - 20, by + (d - 20) / 2, 20, 20);

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("回到大窗口", null, delegate { _owner.RestoreFromMini(); });
            menu.Items.Add("暂停 / 继续", null, delegate { _owner.Toggle(); });
            menu.Items.Add("停止", null, delegate { _owner.StopNow(); });
            menu.Items.Add("小窗颜色…", null, delegate { _owner.PickMiniColor(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出程序", null, delegate { Application.Exit(); });
            ContextMenuStrip = menu;

            _timer = new WinTimer { Interval = 200 };
            _timer.Tick += delegate
            {
                RefreshElapsed();
                if (_enter >= 1 && !_exiting) UpdateOpacity();
            };

            _anim = new WinTimer { Interval = 16 };
            _anim.Tick += AnimFrame;

            Opacity = IdleOpacity;
            Location = _lastLocation == Point.Empty ? DefaultLocation() : _lastLocation;
            _home = Location;
        }

        private Point DefaultLocation()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            return new Point(wa.Right - Width - 24, wa.Bottom - Height - 24);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 说明：Win10 的系统模糊会铺满整个矩形窗口、不吃圆角，四角会留下方块色斑，
            // 所以默认用自绘的磨砂玻璃（半透明 + 渐层 + 高光 + 内描边）；设 SPACE_GLASS=1 可开系统模糊。
            if (Environment.GetEnvironmentVariable("SPACE_GLASS") == "1")
                Glass.Apply(Handle, Color.FromArgb(150, 16, 18, 24), true);
            ApplyRoundRegion();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyRoundRegion();
            _timer.Start();
            BeginEnter();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _lastLocation = Location;
            _timer.Stop();
            _anim.Stop();
            base.OnFormClosing(e);
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (Visible && _enter >= 1 && !_exiting) { _lastLocation = Location; _home = Location; }
        }

        private void ApplyRoundRegion()
        {
            using (GraphicsPath p = Gfx.Round(new RectangleF(0, 0, Width, Height), 18f))
                Region = new Region(p);
        }

        // ---------------- 动画 ----------------

        private static double EaseOut(double t)
        {
            double u = 1.0 - t;
            return 1.0 - u * u * u;
        }

        /// <summary>淡入 + 自下而上滑入。</summary>
        public void BeginEnter()
        {
            if (!Visible) return;
            _home = Location;
            _enter = 0;
            _exiting = false;
            Opacity = 0.0;
            Location = new Point(_home.X, _home.Y + 12);
            _frameAt = DateTime.Now;
            _anim.Start();
        }

        /// <summary>淡出后再执行回调（切回大窗时用）。</summary>
        public void BeginExit(Action done)
        {
            if (!Visible)
            {
                if (done != null) done();
                return;
            }
            _exitDone = done;
            _exit = 0;
            _exiting = true;
            _frameAt = DateTime.Now;
            _anim.Start();
        }

        private void AnimFrame(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            double dt = Math.Min(80.0, (now - _frameAt).TotalMilliseconds);
            _frameAt = now;
            bool more = false;

            if (_exiting)
            {
                _exit = Math.Min(1.0, _exit + dt / 150.0);
                Opacity = Math.Max(0.0, IdleOpacity * (1.0 - _exit));
                if (_exit >= 1.0)
                {
                    _anim.Stop();
                    Hide();
                    Location = _home;
                    Opacity = IdleOpacity;
                    _exiting = false;
                    Action done = _exitDone;
                    _exitDone = null;
                    if (done != null) done();
                    return;
                }
                more = true;
            }
            else if (_enter < 1.0)
            {
                _enter = Math.Min(1.0, _enter + dt / 210.0);
                double k = EaseOut(_enter);
                double baseOp = Bounds.Contains(Cursor.Position) ? OpacityHover : IdleOpacity;
                Opacity = baseOp * k;
                Location = new Point(_home.X, _home.Y + (int)Math.Round(12 * (1.0 - k)));
                more = _enter < 1.0;
            }

            if (_flash > 0.0)
            {
                _flash = Math.Max(0.0, _flash - dt / 280.0);
                more = true;
            }
            if (_ticking)
            {
                _pulse = (_pulse + dt) % 1500.0;
                more = true;
            }

            if (Visible) Invalidate();
            if (!more && !_exiting) _anim.Stop();
        }

        public void RefreshOpacity()
        {
            if (_enter >= 1 && !_exiting)
                Opacity = Bounds.Contains(Cursor.Position) ? OpacityHover : IdleOpacity;
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            RectangleF shell = new RectangleF(0, 0, Width, Height);

            // 玻璃底：底色随主色调染色，换色时整块小窗一起变
            Color tintTop = Gfx.Mix(Color.FromArgb(34, 37, 47), Theme.MiniAccent, 0.27f);
            Color tintBottom = Gfx.Mix(Color.FromArgb(15, 16, 21), Theme.MiniAccent, 0.14f);
            using (GraphicsPath p = Gfx.Round(shell, 18f))
            using (LinearGradientBrush b = new LinearGradientBrush(shell, tintTop, tintBottom, 90f))
                g.FillPath(b, p);

            // 天气动效：小窗整块都画（数字在上面），强度比主窗高，看得很清楚
            if (Theme.Motion != "none")
            {
                GraphicsState ms = g.Save();
                using (GraphicsPath mp = Gfx.Round(shell, 18f)) g.SetClip(mp);
                Weather.Paint(g, shell, _owner.MotionSeconds, Theme.Accent1, 1.0f, false);
                g.Restore(ms);
            }

            // 内描边 + 顶部反光，玻璃质感（反光带一点主色）
            using (GraphicsPath p = Gfx.Round(new RectangleF(0.7f, 0.7f, Width - 1.4f, Height - 1.4f), 17.3f))
            using (Pen pen = new Pen(Color.FromArgb(30, 255, 255, 255), 1.4f))
                g.DrawPath(pen, p);
            using (Pen pen = new Pen(Color.FromArgb(78, Theme.MiniAccent), 1.6f))
                g.DrawLine(pen, 26f, 1.7f, Width - 26f, 1.7f);

            // ---- 次数 / 倒计时秒数 ----
            bool counting = _cdSec >= 0;
            string num = counting ? _cdSec.ToString() : _count.ToString("N0");
            int nw = TextRenderer.MeasureText(g, num, Theme.MiniCount, Size.Empty, TextFormatFlags.NoPadding).Width;
            int bump = (int)Math.Round(2.4 * _flash);

            // 计数跳动时，数字后面泛起一圈主色光晕
            if (_flash > 0.01)
            {
                RectangleF gr = new RectangleF(16f + nw / 2f - 26f, 18f - 24f, 52f, 48f);
                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddEllipse(gr);
                    using (PathGradientBrush pb = new PathGradientBrush(gp))
                    {
                        pb.CenterColor = Color.FromArgb((int)(120 * _flash), Theme.MiniAccent);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, Theme.MiniAccent) };
                        g.FillEllipse(pb, gr);
                    }
                }
            }

            Rectangle band1 = new Rectangle(16, 2 - bump, 150, 32);
            TextRenderer.DrawText(g, num, Theme.MiniCount, band1, Color.FromArgb(250, 251, 254),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Rectangle bandUnit = new Rectangle(16 + nw + 5, 4 - bump, 34, 28);
            TextRenderer.DrawText(g, counting ? "秒" : "次", Theme.MiniUnit, bandUnit, Color.FromArgb(162, 172, 190),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // 倒计时时，秒数后面再跟一个“几点开始”的时间
            if (counting)
            {
                string at = DateTime.Now.AddSeconds(_cdSec).ToString("HH:mm:ss");
                Rectangle bandAt = new Rectangle(16 + nw + 34, 2 - bump, 90, 30);
                TextRenderer.DrawText(g, at, Theme.MiniTime, bandAt, Color.FromArgb(186, 195, 212),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            // 限时模式：右上角挂一个“限 mm:ss”，就是离自动收工还有多久
            int limLeft = _owner.LimitLeftSec;
            if (limLeft >= 0)
            {
                string lt = "限 " + FmtClock(limLeft);
                Font lf = Theme.MiniTime;
                int lw = TextRenderer.MeasureText(g, lt, lf, Size.Empty, TextFormatFlags.NoPadding).Width;
                int limRight = _rPause.X - 12;
                // 跟左边的大数字贴太近就降一档字号
                if (limRight - lw < 16 + nw + 44)
                {
                    lf = Theme.MiniUnit;
                    lw = TextRenderer.MeasureText(g, lt, lf, Size.Empty, TextFormatFlags.NoPadding).Width;
                }
                Color lc = limLeft <= 10
                    ? Color.FromArgb(251, 146, 60)
                    : Gfx.Lift(Gfx.Mix(Theme.MiniAccent, Color.White, 0.60f), 0.76f);
                Rectangle lb = new Rectangle(limRight - lw - 10, 2 - bump, lw + 10, 30);
                TextRenderer.DrawText(g, lt, lf, lb, lc,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            // ---- 状态 ----
            int cy = 47;
            float rr = 4f;
            if (_ticking)
            {
                // 运行中：状态点呼吸，外圈用主色，换色时一起变
                rr = 4f + 0.9f * (float)(0.5 + 0.5 * Math.Sin(_pulse / 1500.0 * Math.PI * 2.0));
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(58, Theme.MiniAccent)))
                    g.FillEllipse(halo, 20f - rr - 3.2f, cy - rr - 3.2f, (rr + 3.2f) * 2f, (rr + 3.2f) * 2f);
            }
            Color stateCol = _ticking ? Gfx.Lift(Gfx.Mix(Theme.MiniAccent, Color.White, 0.72f), 0.72f)
                                      : Gfx.Lift(_stateColor, 0.70f);
            using (SolidBrush dot = new SolidBrush(stateCol))
                g.FillEllipse(dot, 20f - rr, cy - rr, rr * 2f, rr * 2f);

            Rectangle bandState = new Rectangle(30, cy - 10, 100, 20);
            TextRenderer.DrawText(g, _stateText, Theme.MiniState, bandState, stateCol,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            int sw = TextRenderer.MeasureText(g, _stateText, Theme.MiniState, Size.Empty, TextFormatFlags.NoPadding).Width;
            {
                int x = 30 + sw + 6;
                int sec2 = (int)Math.Max(0, _owner.ElapsedSeconds);
                int rightLimit = _rPause.X - 8;

                // 剩余次数：倒计时阶段也显示，这样能同时看到“还剩几秒”和“还要发几次”
                if (_rem >= 0)
                {
                    string remTxt = "剩 " + Kfmt(_rem);
                    int timeW = TextRenderer.MeasureText(g, "00:00", Theme.MiniTime, Size.Empty,
                        TextFormatFlags.NoPadding).Width;
                    // 数字很长时自动降一档字号，保证“剩余 + 时长”都能塞进按钮左边
                    Font remFont = Theme.MiniTime;
                    int rw = TextRenderer.MeasureText(g, remTxt, remFont, Size.Empty,
                        TextFormatFlags.NoPadding).Width;
                    if (x + rw + 8 + timeW > rightLimit)
                    {
                        remFont = Theme.MiniUnit;
                        rw = TextRenderer.MeasureText(g, remTxt, remFont, Size.Empty,
                            TextFormatFlags.NoPadding).Width;
                    }
                    if (x + rw <= rightLimit)
                    {
                        Rectangle rb = new Rectangle(x, cy - 10, rw + 6, 20);
                        TextRenderer.DrawText(g, remTxt, remFont, rb,
                            Gfx.Lift(Gfx.Mix(Theme.MiniAccent, Color.White, 0.40f), 0.66f),
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        x += rw + 8;
                    }
                }

                // 运行时长：倒计时阶段也占位显示（00:00），开始后走表
                string runTxt = string.Format("{0:00}:{1:00}", sec2 / 60, sec2 % 60);
                if (x + 34 <= rightLimit)
                {
                    Rectangle tb = new Rectangle(x, cy - 10, 90, 20);
                    TextRenderer.DrawText(g, runTxt, Theme.MiniTime, tb, Color.FromArgb(186, 195, 212),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }

            // ---- 三个按钮 ----
            // 当前小窗色圆点
            bool dotHot = _hotZone == ZoneColor;
            if (dotHot)
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(60, Theme.MiniAccent)))
                    g.FillEllipse(halo, _rColorDot.X - 3, _rColorDot.Y - 3, _rColorDot.Width + 6, _rColorDot.Height + 6);
            using (SolidBrush b = new SolidBrush(Theme.MiniAccent))
                g.FillEllipse(b, _rColorDot);
            using (Pen p = new Pen(Color.FromArgb(dotHot ? 240 : 150, 255, 255, 255), dotHot ? 2.0f : 1.4f))
                g.DrawEllipse(p, _rColorDot.X + 0.5f, _rColorDot.Y + 0.5f, _rColorDot.Width - 1f, _rColorDot.Height - 1f);
            using (SolidBrush sp = new SolidBrush(Color.FromArgb(dotHot ? 150 : 90, 255, 255, 255)))
                g.FillEllipse(sp, _rColorDot.X + 5, _rColorDot.Y + 4, 4, 3);

            DrawHot(g, _rPause, ZonePause);
            DrawHot(g, _rStop, ZoneStop);
            DrawHot(g, _rMain, ZoneMain);

            Color fgColor = Color.FromArgb(233, 237, 246);
            int px = _rPause.X + _rPause.Width / 2;
            int py = _rPause.Y + _rPause.Height / 2;

            using (SolidBrush fg = new SolidBrush(fgColor))
            {
                if (_ticking)
                {
                    Gfx.FillRound(g, fg, new RectangleF(px - 4.8f, py - 6.5f, 3.4f, 13), 1.7f);
                    Gfx.FillRound(g, fg, new RectangleF(px + 1.4f, py - 6.5f, 3.4f, 13), 1.7f);
                }
                else
                {
                    PointF[] tri = {
                        new PointF(px - 4f, py - 6.6f),
                        new PointF(px + 6.2f, py),
                        new PointF(px - 4f, py + 6.6f)
                    };
                    g.FillPolygon(fg, tri);
                    using (Pen pen = new Pen(fgColor, 1.8f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPolygon(pen, tri);
                    }
                }

                // 停止：圆角方块
                Gfx.FillRound(g, fg, new RectangleF(_rStop.X + 10.5f, _rStop.Y + 10.5f, 9f, 9f), 2.6f);
            }

            // 回到大窗口：右上箭头
            using (Pen pen = new Pen(fgColor, 2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                int cx = _rMain.X + _rMain.Width / 2;
                int cyy = _rMain.Y + _rMain.Height / 2;
                PointF a = new PointF(cx - 5.2f, cyy + 5.2f);
                PointF b = new PointF(cx + 5.4f, cyy - 5.4f);
                g.DrawLine(pen, a, b);
                g.DrawLines(pen, new PointF[] {
                    new PointF(cx + 0.4f, cyy - 5.4f),
                    b,
                    new PointF(cx + 5.4f, cyy - 0.4f)
                });
                g.DrawLines(pen, new PointF[] {
                    new PointF(cx - 5.2f, cyy + 0.4f),
                    a,
                    new PointF(cx - 0.4f, cyy + 5.2f)
                });
            }
        }

        /// <summary>剩余次数：填多少显示多少（带千分位），不做 k 缩写。</summary>
        private static string Kfmt(int n)
        {
            return n.ToString("N0");
        }

        /// <summary>秒数转时钟：90 → 01:30，3700 → 1:01:40。</summary>
        private static string FmtClock(int sec)
        {
            if (sec < 0) sec = 0;
            if (sec >= 3600) return string.Format("{0}:{1:00}:{2:00}", sec / 3600, (sec % 3600) / 60, sec % 60);
            return string.Format("{0:00}:{1:00}", sec / 60, sec % 60);
        }

        private void DrawHot(Graphics g, Rectangle r, int zone)
        {
            if (_hotZone != zone) return;
            // 悬停光圈用主色，换色时同步
            using (SolidBrush b = new SolidBrush(Color.FromArgb(56, Theme.MiniAccent)))
                g.FillEllipse(b, r);
            using (Pen pen = new Pen(Color.FromArgb(120, Theme.MiniAccent), 1.2f))
                g.DrawEllipse(pen, r);
        }

        // ---------------- 鼠标：拖动 / 单击 ----------------

        private int ZoneAt(Point p)
        {
            if (_rColorDot.Contains(p)) return ZoneColor;
            if (_rPause.Contains(p)) return ZonePause;
            if (_rStop.Contains(p)) return ZoneStop;
            if (_rMain.Contains(p)) return ZoneMain;
            return ZoneNone;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _moved = false;
            _dragStart = Cursor.Position;
            _formStart = Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragging)
            {
                Point p = Cursor.Position;
                int dx = p.X - _dragStart.X;
                int dy = p.Y - _dragStart.Y;
                if (Math.Abs(dx) > 5 || Math.Abs(dy) > 5) _moved = true;
                if (_moved) MoveClamped(_formStart.X + dx, _formStart.Y + dy);
                return;
            }

            int zone = ZoneAt(e.Location);
            if (zone != _hotZone)
            {
                _hotZone = zone;
                Cursor = zone == ZoneNone ? Cursors.SizeAll : Cursors.Hand;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hotZone != ZoneNone)
            {
                _hotZone = ZoneNone;
                Cursor = Cursors.SizeAll;
                Invalidate();
            }
        }

        // 拖动时把窗口夹在当前屏幕工作区内，永远拖不出屏幕
        private void MoveClamped(int nx, int ny)
        {
            Rectangle wa = Screen.FromPoint(new Point(nx + Width / 2, ny + Height / 2)).WorkingArea;
            int maxX = wa.Right - Width;
            int maxY = wa.Bottom - Height;
            if (maxX < wa.Left) maxX = wa.Left;
            if (maxY < wa.Top) maxY = wa.Top;
            nx = Math.Max(wa.Left, Math.Min(maxX, nx));
            ny = Math.Max(wa.Top, Math.Min(maxY, ny));
            if (Location.X != nx || Location.Y != ny) Location = new Point(nx, ny);
        }

        // 启动/唤出时校正一次，防止上次位置把窗口落在屏幕外
        public void ClampToScreen()
        {
            MoveClamped(Location.X, Location.Y);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_dragging) return;
            _dragging = false;
            Capture = false;
            if (_moved) { _owner.RememberMiniPos(Location); return; }

            switch (ZoneAt(e.Location))
            {
                case ZoneColor:
                    _owner.PickMiniColor();
                    break;
                case ZonePause:
                    _owner.Toggle();
                    break;
                case ZoneStop:
                    _owner.StopNow();
                    break;
                default:
                    _owner.RestoreFromMini();
                    break;
            }
        }

        // ---------------- 半透明 ----------------

        private void UpdateOpacity()
        {
            double target = Bounds.Contains(Cursor.Position) ? OpacityHover : IdleOpacity;
            if (Math.Abs(Opacity - target) > 0.01) Opacity = target;
        }

        // ---------------- 数据更新 ----------------

        public void SetCount(int n)
        {
            if (_count == n) return;
            _count = n;
            _flash = 1.0;                 // 数字上跳 + 光晕
            _frameAt = DateTime.Now;
            if (Visible) _anim.Start();
            Invalidate();
        }

        public void ResetCount()
        {
            SetCount(0);
        }

        public void SetState(string state, Color color, bool ticking)
        {
            _stateText = state;
            _stateColor = color;
            _ticking = ticking;
            if (ticking) _anim.Start();
            Invalidate();
        }

        /// <summary>倒计时剩余秒（传 -1 表示不在倒计时）。</summary>
        public void SetCountdown(int sec)
        {
            if (_cdSec == sec) return;
            _cdSec = sec;
            Invalidate();
        }

        /// <summary>还剩多少次（传 -1 表示不限次数）。</summary>
        public void SetRemain(int n)
        {
            if (_rem == n) return;
            _rem = n;
            Invalidate();
        }

        private void RefreshElapsed()
        {
            if (Visible) Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0010 /*WM_CLOSE*/)
            {
                Hide();
                return;
            }
            if (m.Msg == 0x0021 /*WM_MOUSEACTIVATE*/)
            {
                m.Result = (IntPtr)1;   // MA_ACTIVATE
                return;
            }
            base.WndProc(ref m);
        }
    }

    // ======================= 主窗口 =======================

    /// <summary>自绘调色盘：饱和度/明度方块 + 色相条 + HEX 输入，和主窗同一套视觉。</summary>
    internal sealed class ColorPickerForm : Form
    {
        private readonly Rectangle _rSV = new Rectangle(20, 58, 270, 168);
        private readonly Rectangle _rHue = new Rectangle(304, 58, 24, 168);
        private readonly Rectangle _rHex = new Rectangle(20, 242, 150, 36);
        private readonly Rectangle _rPrev = new Rectangle(182, 242, 36, 36);
        private readonly Rectangle _rClose;

        private float _h, _s, _v;
        private bool _dragSV, _dragHue, _hotClose, _syncing;
        private TextBox _hex;
        private FlatButton _ok, _cancel;

        public Color SelectedColor { get; private set; }

        public ColorPickerForm(Color start)
        {
            SelectedColor = start;
            FromRgb(start);

            Text = "自定义主题色";
            Font = Theme.Body;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(348, 352);
            BackColor = Color.FromArgb(246, 248, 252);
            ShowInTaskbar = false;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            _rClose = new Rectangle(ClientSize.Width - 46, 16, 30, 28);

            _hex = new TextBox();
            _hex.BorderStyle = BorderStyle.None;
            _hex.BackColor = Theme.FieldBg;
            _hex.ForeColor = Theme.Text;
            _hex.Font = Theme.Hex;
            _hex.Location = new Point(_rHex.X + 14, _rHex.Y + 9);
            _hex.Size = new Size(_rHex.Width - 28, 20);
            _syncing = true;
            _hex.Text = HexOf(Current);
            _syncing = false;
            _hex.TextChanged += OnHexChanged;
            _hex.KeyDown += OnHexKey;
            Controls.Add(_hex);

            _ok = MakeBtn("确定", new Rectangle(268, 306, 60, 34), true);
            _ok.Click += delegate { CommitColor(); };
            Controls.Add(_ok);

            _cancel = MakeBtn("取消", new Rectangle(200, 306, 60, 34), false);
            _cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(_cancel);

            UpdateOkTint();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;    // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath p = Gfx.Round(new RectangleF(0, 0, Width, Height), 14f))
                Region = new Region(p);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _hex.Select(0, 0);
        }

        // ---------------- 颜色换算 ----------------

        private Color Current { get { return HsvToRgb(_h, _s, _v); } }

        private void FromRgb(Color c)
        {
            float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float d = max - min;
            _v = max;
            _s = max <= 0.0001f ? 0f : d / max;
            if (d > 0.0001f)
            {
                if (max == r) _h = 60f * (((g - b) / d) % 6f);
                else if (max == g) _h = 60f * (((b - r) / d) + 2f);
                else _h = 60f * (((r - g) / d) + 4f);
            }
            if (_h < 0f) _h += 360f;
            if (_h >= 360f) _h -= 360f;
        }

        private static Color HsvToRgb(float h, float s, float v)
        {
            h = ((h % 360f) + 360f) % 360f;
            float c = v * s;
            float x = c * (1f - Math.Abs((h / 60f) % 2f - 1f));
            float m = v - c;
            float r = 0f, g = 0f, b = 0f;
            if (h < 60f) { r = c; g = x; }
            else if (h < 120f) { r = x; g = c; }
            else if (h < 180f) { g = c; b = x; }
            else if (h < 240f) { g = x; b = c; }
            else if (h < 300f) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromArgb(
                (int)Math.Round((r + m) * 255f),
                (int)Math.Round((g + m) * 255f),
                (int)Math.Round((b + m) * 255f));
        }

        private static string HexOf(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        private static bool ParseHex(string text, out Color c)
        {
            c = Color.Empty;
            if (text == null) return false;
            string s = text.Trim().TrimStart('#').Trim();
            if (s.Length == 3)
                s = new string(new char[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            if (s.Length != 6) return false;
            int v;
            if (!int.TryParse(s, System.Globalization.NumberStyles.HexNumber,
                              System.Globalization.CultureInfo.InvariantCulture, out v)) return false;
            c = Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
            return true;
        }

        private static float Luma(Color c)
        {
            return (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;
        }

        // ---------------- 交互 ----------------

        private void SetFromSV(Point pt)
        {
            float s = (pt.X - _rSV.X) / (float)_rSV.Width;
            float v = 1f - (pt.Y - _rSV.Y) / (float)_rSV.Height;
            _s = Math.Max(0f, Math.Min(1f, s));
            _v = Math.Max(0f, Math.Min(1f, v));
            SyncHex();
            UpdateOkTint();
            Invalidate();
        }

        private void SetFromHue(Point pt)
        {
            float t = (pt.Y - _rHue.Y) / (float)_rHue.Height;
            _h = Math.Max(0f, Math.Min(0.9986f, t)) * 360f;
            SyncHex();
            UpdateOkTint();
            Invalidate();
        }

        private void SyncHex()
        {
            string s = HexOf(Current);
            if (_hex.Text == s) return;
            _syncing = true;
            _hex.Text = s;
            _syncing = false;
        }

        private void UpdateOkTint()
        {
            if (_ok == null) return;
            Color c = Current;
            _ok.Fill1 = c;
            _ok.Fill2 = Gfx.Shift(c, 26f, 0.05f);
            _ok.TextColor = Luma(c) > 0.74f ? Color.FromArgb(40, 44, 54) : Color.White;
            _ok.Invalidate();
        }

        private void OnHexChanged(object sender, EventArgs e)
        {
            if (_syncing) return;
            Color c;
            if (!ParseHex(_hex.Text, out c)) { Invalidate(); return; }
            FromRgb(c);
            UpdateOkTint();
            Invalidate();
        }

        private void OnHexKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                CommitColor();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        private void CommitColor()
        {
            Color c;
            if (ParseHex(_hex.Text, out c)) FromRgb(c);
            SelectedColor = Current;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (e.KeyCode == Keys.Enter && !_hex.Focused)
            {
                CommitColor();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_rSV.Contains(e.Location)) { _dragSV = true; SetFromSV(e.Location); }
            else if (_rHue.Contains(e.Location)) { _dragHue = true; SetFromHue(e.Location); }
            else if (e.Button == MouseButtons.Left && _rClose.Contains(e.Location))
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragSV) SetFromSV(e.Location);
            else if (_dragHue) SetFromHue(e.Location);

            bool hot = _rClose.Contains(e.Location);
            if (hot != _hotClose) { _hotClose = hot; Invalidate(_rClose); }
            Cursor = (_rSV.Contains(e.Location) || _rHue.Contains(e.Location) || hot)
                     ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragSV = false;
            _dragHue = false;
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color now = Current;
            Color alt = Gfx.Shift(now, 26f, 0.05f);

            // 顶部渐变条随所选颜色实时变化
            using (GraphicsPath p = Gfx.TopRound(new RectangleF(0, 0, ClientSize.Width, 20), 8f))
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(0, 0, ClientSize.Width, 20), now, alt, 0f))
                g.FillPath(b, p);

            TextRenderer.DrawText(g, "自定义主题色", Theme.Title, new Rectangle(20, 20, 140, 28),
                Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "拖动或输入 HEX", Theme.Subtle,
                new Rectangle(150, 22, 132, 24), Theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // 关闭按钮
            using (Pen pen = new Pen(_hotClose ? Theme.Red : Color.FromArgb(126, 137, 156), 1.8f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                int cx = _rClose.X + _rClose.Width / 2;
                int cy = _rClose.Y + _rClose.Height / 2;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
            }

            // 饱和度 / 明度方块
            Rectangle sr = _rSV;
            using (GraphicsPath p = Gfx.Round(sr, 8f))
            using (LinearGradientBrush b = new LinearGradientBrush(sr, Color.White, HsvToRgb(_h, 1f, 1f), 0f))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(sr, 8f))
            using (LinearGradientBrush b = new LinearGradientBrush(sr, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(255, 0, 0, 0), 90f))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(sr, 8f))
            using (Pen pen = new Pen(Color.FromArgb(46, 120, 134, 160), 1f))
                g.DrawPath(pen, p);

            float px = sr.X + _s * sr.Width;
            float py = sr.Y + (1f - _v) * sr.Height;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(60, 10, 14, 22)))
                g.FillEllipse(b, px - 7.5f, py - 7.5f, 15f, 15f);
            using (Pen pen = new Pen(Color.White, 2f))
                g.DrawEllipse(pen, px - 6, py - 6, 12f, 12f);
            using (Pen pen = new Pen(Color.FromArgb(110, 20, 26, 36), 1f))
                g.DrawEllipse(pen, px - 7.5f, py - 7.5f, 15f, 15f);

            // 色相条
            Rectangle hr = _rHue;
            using (GraphicsPath p = Gfx.Round(hr, 8f))
            {
                ColorBlend blend = new ColorBlend();
                blend.Positions = new float[] { 0f, 1f / 6f, 2f / 6f, 0.5f, 4f / 6f, 5f / 6f, 1f };
                blend.Colors = new Color[]
                {
                    Color.FromArgb(255, 0, 0), Color.FromArgb(255, 255, 0), Color.FromArgb(0, 255, 0),
                    Color.FromArgb(0, 255, 255), Color.FromArgb(0, 0, 255), Color.FromArgb(255, 0, 255),
                    Color.FromArgb(255, 0, 0)
                };
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new Rectangle(hr.X - 1, hr.Y - 1, hr.Width + 2, hr.Height + 2), Color.White, Color.Black, 90f))
                {
                    b.InterpolationColors = blend;
                    g.FillPath(b, p);
                }
            }
            using (GraphicsPath p = Gfx.Round(hr, 8f))
            using (Pen pen = new Pen(Color.FromArgb(46, 120, 134, 160), 1f))
                g.DrawPath(pen, p);

            float hy = hr.Y + (_h / 360f) * hr.Height;
            using (GraphicsPath p = Gfx.Round(new RectangleF(hr.X - 4, hy - 3.5f, hr.Width + 8, 7f), 3.5f))
            {
                using (Pen pen = new Pen(Color.FromArgb(150, 10, 14, 22), 3.4f)) g.DrawPath(pen, p);
                using (Pen pen = new Pen(Color.White, 1.9f)) g.DrawPath(pen, p);
            }

            // HEX 输入框与预览块
            using (GraphicsPath p = Gfx.Round(_rHex, 9f))
            using (SolidBrush b = new SolidBrush(Theme.FieldBg))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(_rHex, 9f))
            using (Pen pen = new Pen(_hex.Focused ? Theme.Ink : Theme.FieldLine, 1.2f))
                g.DrawPath(pen, p);

            using (GraphicsPath p = Gfx.Round(_rPrev, 9f))
            using (LinearGradientBrush b = new LinearGradientBrush(_rPrev, now, alt, 90f))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(_rPrev, 9f))
            using (Pen pen = new Pen(Color.FromArgb(56, 20, 26, 36), 1f))
                g.DrawPath(pen, p);

            TextRenderer.DrawText(g, "R " + now.R + "  G " + now.G + "  B " + now.B, Theme.Subtle,
                new Rectangle(_rPrev.Right + 12, _rPrev.Y - 1, 108, 20), Theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "整窗与按钮同步", Theme.Subtle,
                new Rectangle(_rPrev.Right + 12, _rPrev.Y + 18, 108, 20), Theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            using (Pen pen = new Pen(Theme.Line, 1f))
                g.DrawLine(pen, 20, 292, ClientSize.Width - 20, 292);
        }

        private static FlatButton MakeBtn(string text, Rectangle r, bool primary)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.Location = r.Location;
            b.Size = r.Size;
            b.Radius = 9;
            if (primary)
            {
                b.Fill1 = Theme.Accent1;
                b.Fill2 = Theme.Accent2;
                b.TextColor = Color.White;
            }
            else
            {
                b.Fill1 = Color.White;
                b.Fill2 = Color.FromArgb(247, 249, 253);
                b.TextColor = Color.FromArgb(60, 72, 92);
                b.BorderColor = Color.FromArgb(226, 232, 243);
            }
            return b;
        }
    }

    /// <summary>小窗取色：直接列出主页色板里已经加过的颜色，点一下就换上。</summary>
    internal sealed class SwatchPickerForm : Form
    {
        public Color SelectedColor = Color.Empty;

        private readonly Color _current;
        private readonly Rectangle[] _cells;
        private readonly Rectangle _rClose;
        private readonly Rectangle _rMore;
        private int _hot = -1;

        private const int Cols = 9, Gap = 32, Dot = 24, LeftPad = 18, TopY = 68;

        public SwatchPickerForm(Color current)
        {
            _current = current;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.ResizeRedraw, true);

            int rows = (Theme.Swatches.Length + Cols - 1) / Cols;
            ClientSize = new Size(LeftPad * 2 + Cols * Gap, TopY + rows * Gap + 52);

            _cells = new Rectangle[Theme.Swatches.Length];
            for (int i = 0; i < _cells.Length; i++)
                _cells[i] = new Rectangle(LeftPad + (i % Cols) * Gap, TopY + (i / Cols) * Gap, Dot, Dot);

            _rClose = new Rectangle(ClientSize.Width - 46, 14, 30, 28);
            _rMore = new Rectangle(LeftPad, ClientSize.Height - 40, 104, 28);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath p = Gfx.Round(new RectangleF(0, 0, Width, Height), 14f))
                Region = new Region(p);
        }

        private static string HexOf(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(247, 248, 251)))
                g.FillRectangle(bg, ClientRectangle);
            using (SolidBrush head = new SolidBrush(Color.FromArgb(255, 255, 255)))
                g.FillRectangle(head, 0, 0, ClientSize.Width, 54);

            const TextFormatFlags headFlag = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | TextFormatFlags.Left;
            Rectangle rTitle = new Rectangle(LeftPad, 6, 58, 40);
            TextRenderer.DrawText(g, "小窗颜色", Theme.Body, rTitle, Color.FromArgb(58, 70, 92), headFlag);

            string cap;
            Color capColor;
            if (_hot >= 0)
            {
                cap = Theme.SwatchNames[_hot] + "  " + HexOf(Theme.Swatches[_hot]);
                capColor = Color.FromArgb(58, 70, 92);
            }
            else
            {
                cap = "点一个颜色，立刻用上";
                capColor = Color.FromArgb(150, 156, 168);
            }
            Rectangle rCap = new Rectangle(LeftPad + 62, 6, ClientSize.Width - LeftPad - 62 - 42, 40);
            TextRenderer.DrawText(g, cap, Theme.Body, rCap, capColor, headFlag);

            // 关闭
            TextRenderer.DrawText(g, "×", Theme.Body, _rClose, Color.FromArgb(140, 148, 162),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            for (int i = 0; i < _cells.Length; i++)
            {
                Rectangle r = _cells[i];
                Color col = Theme.Swatches[i];
                bool sel = col.ToArgb() == _current.ToArgb();
                bool hot = _hot == i;

                if (hot)
                    using (SolidBrush halo = new SolidBrush(Color.FromArgb(46, col)))
                        g.FillEllipse(halo, r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);

                using (SolidBrush b = new SolidBrush(col))
                    g.FillEllipse(b, r);

                if (sel)
                {
                    using (Pen pen = new Pen(Color.FromArgb(70, 80, 100), 2f))
                        g.DrawEllipse(pen, r.X - 2.5f, r.Y - 2.5f, r.Width + 5f, r.Height + 5f);
                }
                else if (hot)
                {
                    using (Pen pen = new Pen(Color.White, 1.6f))
                        g.DrawEllipse(pen, r.X + 0.8f, r.Y + 0.8f, r.Width - 1.6f, r.Height - 1.6f);
                }
            }

            // 更多颜色
            bool moreHot = _hot == -2;
            using (SolidBrush mb = new SolidBrush(moreHot ? Color.FromArgb(236, 240, 248) : Color.White))
                using (GraphicsPath mp = Gfx.Round(new RectangleF(_rMore.X, _rMore.Y, _rMore.Width, _rMore.Height), 8f))
                    g.FillPath(mb, mp);
            using (Pen mp2 = new Pen(Color.FromArgb(226, 232, 243), 1f))
                using (GraphicsPath mp = Gfx.Round(new RectangleF(_rMore.X, _rMore.Y, _rMore.Width, _rMore.Height), 8f))
                    g.DrawPath(mp2, mp);
            TextRenderer.DrawText(g, "更多颜色…", Theme.Body, _rMore, Color.FromArgb(70, 84, 106),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hot = -1;
            if (_rMore.Contains(e.Location)) hot = -2;
            else
                for (int i = 0; i < _cells.Length; i++)
                {
                    Rectangle r = _cells[i];
                    float dx = e.X - (r.X + r.Width / 2f);
                    float dy = e.Y - (r.Y + r.Height / 2f);
                    if (dx * dx + dy * dy <= 13 * 13) { hot = i; break; }
                }
            if (hot != _hot) { _hot = hot; Invalidate(); }
            Cursor = (_rClose.Contains(e.Location) || hot != -1) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hot != -1) { _hot = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.Y < 54) { if (_rClose.Contains(e.Location)) { DialogResult = DialogResult.Cancel; Close(); } return; }
            if (_rMore.Contains(e.Location))
            {
                DialogResult = DialogResult.Retry;
                Close();
                return;
            }
            for (int i = 0; i < _cells.Length; i++)
            {
                Rectangle r = _cells[i];
                float dx = e.X - (r.X + r.Width / 2f);
                float dy = e.Y - (r.Y + r.Height / 2f);
                if (dx * dx + dy * dy <= 15 * 15)
                {
                    SelectedColor = Theme.Swatches[i];
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            base.OnKeyDown(e);
        }
    }
    /// <summary>主题专区：一屏预览整套主题库，按色系 / 搭配分组翻页，点一张整套换上去。</summary>
    internal sealed class ThemeGalleryForm : Form
    {
        private readonly MainForm _owner;
        private readonly Rectangle _rClose;
        private Rectangle _rPrev, _rNext;
        private readonly int[] _colStart, _colCount;
        private readonly string[] _colName;
        private int _tab = 1, _page, _hot = -1, _hotTab = -1;
        private int[] _slots;
        private Rectangle[] _cards;

        private const int RailX = 18, RailW = 172;
        private readonly int _cardW, _cardH;
        private int _cols = 4;
        private const int GapX = 16, GapY = 16, TopY = 84, LeftX = 192, Cols = 4, Rows = 4;
        private const int PageSize = Cols * Rows;

        public ThemeGalleryForm(MainForm owner)
        {
            _owner = owner;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.ResizeRedraw, true);

            int wantW = LeftX + Cols * 300 + (Cols - 1) * GapX + 20;
            int wantH = TopY + Rows * 212 + (Rows - 1) * GapY + 54;
            int maxW = Screen.PrimaryScreen.WorkingArea.Width - 60;
            int maxH = Screen.PrimaryScreen.WorkingArea.Height - 60;
            ClientSize = new Size(Math.Min(wantW, maxW), Math.Min(wantH, maxH));
            _cardW = (ClientSize.Width - LeftX - 20 - (Cols - 1) * GapX) / Cols;
            _cardH = (ClientSize.Height - TopY - 54 - (Rows - 1) * GapY) / Rows;
            _rClose = new Rectangle(ClientSize.Width - 50, 20, 32, 30);

            int bk = Theme.BucketNames.Length;
            int n = 2 + bk + 2;          // 单色 / 古风 / 7 个色系组 / 混搭 / 天气
            _colStart = new int[n];
            _colCount = new int[n];
            _colName = new string[n];

            _colName[0] = "单色";
            _colStart[0] = 0;
            _colCount[0] = Theme.SinglesCount;

            _colName[1] = "古风精选";
            _colStart[1] = Theme.SinglesCount;
            _colCount[1] = Theme.CuratedPairs;

            for (int k = 0; k < bk; k++)
            {
                _colName[2 + k] = Theme.BucketNames[k] + "色系";
                _colStart[2 + k] = Theme.FamilyStart + Theme.BucketStart[k] * Theme.FamilySize;
                _colCount[2 + k] = Theme.BucketCount[k] * Theme.FamilySize;
            }
            _colName[n - 2] = "混搭";
            _colStart[n - 2] = Theme.MixStart;
            _colCount[n - 2] = Theme.MixCount;

            // 天气：不是配色槽位，起始值用 -1 当标记（雨 / 雾 / 太阳 这些是颜色 + 动效）
            _colName[n - 1] = "天气";
            _colStart[n - 1] = -1;
            _colCount[n - 1] = Theme.WeatherNames.Length;

            _tab = 1;
            _page = 0;
            BuildCards();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath p = Gfx.Round(new RectangleF(0, 0, Width, Height), 18f))
                Region = new Region(p);
        }

        private int PageCount
        {
            get { return Math.Max(1, (_colCount[_tab] + PageSize - 1) / PageSize); }
        }

        private void BuildCards()
        {
            int total = _colCount[_tab];
            _cols = total <= 9 ? 3 : Cols;
            int start = _page * PageSize;
            int count = Math.Min(PageSize, total - start);
            if (count < 0) count = 0;
            _slots = new int[count];
            _cards = new Rectangle[count];
            int fullW = Cols * _cardW + (Cols - 1) * GapX;
            int blockW = _cols * _cardW + (_cols - 1) * GapX;
            int ox = LeftX + (fullW - blockW) / 2;
            int fullH = Rows * _cardH + (Rows - 1) * GapY;
            int rows = (count + _cols - 1) / _cols;
            if (rows < 1) rows = 1;
            int blockH = rows * _cardH + (rows - 1) * GapY;
            int oy = TopY + (fullH - blockH) / 2;
            for (int i = 0; i < count; i++)
            {
                int row = i / _cols;
                int inRow = count - row * _cols;
                if (inRow > _cols) inRow = _cols;
                int rowPad = (_cols - inRow) * (_cardW + GapX) / 2;
                _slots[i] = _colStart[_tab] < 0 ? (-1 - (start + i)) : (_colStart[_tab] + start + i);
                _cards[i] = new Rectangle(ox + rowPad + (i % _cols) * (_cardW + GapX),
                                          oy + row * (_cardH + GapY), _cardW, _cardH);
            }
        }

        private void TurnPage(int delta)
        {
            int np = _page + delta;
            int max = PageCount - 1;
            if (np < 0) np = 0;
            if (np > max) np = max;
            if (np == _page) return;
            _page = np;
            _hot = -1;
            BuildCards();
            Invalidate();
        }

        private static void HeadColors(Color a1, Color a2, out Color h1, out Color h2)
        {
            h1 = a1;
            h2 = a2;
            float l1 = Theme.Lum(h1), l2 = Theme.Lum(h2);
            if (Math.Abs(l1 - l2) > 0.16f)
                h1 = Gfx.Mix(h1, l2 > l1 ? Color.White : Color.Black, Math.Min(0.85f, Math.Abs(l1 - l2) * 1.15f));
        }

        /// <summary>画一张主题缩略图：标题条、白卡、输入框、色点、日志，和真窗口同一套推导。</summary>
        private static void DrawPreview(Graphics g, Rectangle box, Color a1, Color a2)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(box.X, box.Y);
            g.ScaleTransform(box.Width / 236f, box.Height / 156f);
            Rectangle r = new Rectangle(0, 0, 236, 156);
            Color bgTop = Gfx.Mix(Color.White, a1, 0.05f);
            Color bgBottom = Gfx.Mix(Color.White, a1, 0.16f);
            Color cardBg = Gfx.Mix(Color.White, a1, 0.022f);
            Color cardLine = Gfx.Mix(Color.White, a1, 0.15f);
            Color fieldBg = Gfx.Mix(Color.White, a1, 0.08f);
            Color logTop = Gfx.Mix(Color.FromArgb(36, 40, 50), a1, 0.13f);
            Color logBottom = Gfx.Mix(Color.FromArgb(21, 24, 31), a1, 0.10f);
            Color h1, h2;
            HeadColors(a1, a2, out h1, out h2);
            Color fg = Theme.Lum(Gfx.Mix(h1, h2, 0.5f)) > 0.60f ? Color.FromArgb(24, 28, 38) : Color.White;

            using (GraphicsPath p = Gfx.Round(r, 16f))
            using (LinearGradientBrush b = new LinearGradientBrush(r, bgTop, bgBottom, 90f))
                g.FillPath(b, p);

            RectangleF hr = new RectangleF(r.X, r.Y, r.Width, 34);
            using (GraphicsPath p = Gfx.TopRound(hr, 16f))
            using (LinearGradientBrush b = new LinearGradientBrush(new PointF(hr.X, hr.Y),
                new PointF(hr.Right, hr.Bottom), h1, h2))
                g.FillPath(b, p);

            using (SolidBrush b = new SolidBrush(Color.FromArgb(215, fg)))
                g.FillRectangle(b, r.X + 12, r.Y + 10, 14, 14);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(200, fg)))
                g.FillRectangle(b, r.X + 33, r.Y + 12, 50, 4);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(120, fg)))
                g.FillRectangle(b, r.X + 33, r.Y + 20, 34, 3);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(120, fg)))
            {
                g.FillRectangle(b, r.Right - 50, r.Y + 16, 14, 2);
                g.FillRectangle(b, r.Right - 26, r.Y + 16, 10, 2);
            }

            RectangleF cr = new RectangleF(r.X + 11, r.Y + 44, r.Width - 22, 50);
            using (GraphicsPath p = Gfx.Round(cr, 9f))
            using (SolidBrush b = new SolidBrush(cardBg))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(cr, 9f))
            using (Pen pen = new Pen(cardLine, 1f))
                g.DrawPath(pen, p);
            for (int k = 0; k < 3; k++)
            {
                RectangleF fr = new RectangleF(cr.X + 10, cr.Y + 9 + k * 12, 52, 6);
                using (GraphicsPath p = Gfx.Round(fr, 3f))
                using (SolidBrush b = new SolidBrush(fieldBg))
                    g.FillPath(b, p);
                RectangleF fr2 = new RectangleF(cr.X + 74, cr.Y + 9 + k * 12, 46, 6);
                using (GraphicsPath p = Gfx.Round(fr2, 3f))
                using (SolidBrush b = new SolidBrush(fieldBg))
                    g.FillPath(b, p);
            }

            // 色点阵：第一颗主色，往后同色系渐淡
            for (int k = 0; k < 18; k++)
            {
                int cx = r.X + 18 + (k % 9) * 19, cy = r.Y + 104 + (k / 9) * 15;
                Color dot = k == 0 ? a1 : Gfx.Mix(Color.White, a1, 0.10f + 0.06f * (k % 9));
                using (SolidBrush b = new SolidBrush(dot))
                    g.FillEllipse(b, cx, cy, 10, 10);
            }

            RectangleF lr = new RectangleF(r.X + 11, r.Y + 132, r.Width - 22, 14);
            using (GraphicsPath p = Gfx.Round(lr, 5f))
            using (LinearGradientBrush b = new LinearGradientBrush(lr, logTop, logBottom, 90f))
                g.FillPath(b, p);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 214, 224, 240)))
                g.FillRectangle(b, lr.X + 8, lr.Y + 5, 44, 3);
            g.Restore(st);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (LinearGradientBrush bg = new LinearGradientBrush(new Rectangle(0, 0, Width, Height),
                Theme.BgTop, Theme.BgBottom, 90f))
                g.FillRectangle(bg, ClientRectangle);

            using (SolidBrush head = new SolidBrush(Color.FromArgb(252, 253, 255)))
                g.FillRectangle(head, 0, 0, ClientSize.Width, 66);
            using (Pen line = new Pen(Color.FromArgb(232, 237, 246), 1f))
                g.DrawLine(line, 0, 66, ClientSize.Width, 66);

            using (Font ft = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold))
                TextRenderer.DrawText(g, "主题专区", ft, new Rectangle(RailX, 12, 220, 30),
                    Color.FromArgb(32, 38, 52), TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "共 " + Theme.Swatches.Length + " 套 · 单色 " + Theme.SinglesCount + " / 古风 " + Theme.CuratedPairs
                + " / 色系 " + (Theme.FamilyNames.Length * Theme.FamilySize) + " / 混搭 " + Theme.MixCount
                + " / 天气 " + Theme.WeatherNames.Length + " · 点任意一张整套换上",
                Theme.Body, new Rectangle(RailX, 42, 560, 20), Color.FromArgb(138, 148, 166), TextFormatFlags.NoPadding);

            // 关闭
            if (_hotTab == -2)
                using (GraphicsPath p = Gfx.Round(new RectangleF(_rClose.X, _rClose.Y, _rClose.Width, _rClose.Height), 8f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(28, 220, 90, 90)))
                    g.FillPath(b, p);
            using (Pen pen = new Pen(Color.FromArgb(120, 130, 150), 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, _rClose.X + 11, _rClose.Y + 10, _rClose.X + 21, _rClose.Y + 20);
                g.DrawLine(pen, _rClose.X + 21, _rClose.Y + 10, _rClose.X + 11, _rClose.Y + 20);
            }

            // 左侧分类
            for (int i = 0; i < _colName.Length; i++)
            {
                Rectangle t = new Rectangle(RailX, TopY + i * 34, RailW, 30);
                bool on = i == _tab;
                if (on || _hotTab == i)
                {
                    using (GraphicsPath p = Gfx.Round(t, 10f))
                    using (SolidBrush b = new SolidBrush(on ? Color.FromArgb(255, 255, 255) : Color.FromArgb(30, 120, 140, 190)))
                        g.FillPath(b, p);
                    if (on)
                        using (GraphicsPath p = Gfx.Round(t, 10f))
                        using (Pen pen = new Pen(Color.FromArgb(214, 224, 240), 1f))
                            g.DrawPath(pen, p);
                }
                if (on)
                    using (GraphicsPath p = Gfx.Round(new RectangleF(t.X + 6, t.Y + 8, 4, 14), 2f))
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new Rectangle(t.X + 6, t.Y + 8, 4, 14), Theme.Accent1, Theme.Accent2, 90f))
                        g.FillPath(b, p);

                TextRenderer.DrawText(g, _colName[i], Theme.Body,
                    new Rectangle(t.X + (on ? 18 : 12), t.Y, t.Width - 44, t.Height),
                    on ? Color.FromArgb(34, 40, 54) : Color.FromArgb(104, 114, 132),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, _colCount[i].ToString(), Theme.Body,
                    new Rectangle(t.Right - 30, t.Y, 22, t.Height), Color.FromArgb(168, 176, 192),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            // 卡片
            int sel = _owner.CurrentThemeSlot;
            for (int i = 0; i < _cards.Length; i++)
            {
                Rectangle c = _cards[i];
                int slot = _slots[i];
                bool isW = slot < 0;
                int wi = isW ? (-1 - slot) : -1;
                Color a1 = isW ? Theme.WeatherA[wi] : Theme.Swatches[slot];
                Color a2 = isW ? Theme.WeatherB[wi] : Theme.SecondOf(slot);

                if (_hot == i)
                    using (GraphicsPath p = Gfx.Round(new RectangleF(c.X + 1, c.Y + 3, c.Width - 2, c.Height - 4), 18f))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(16, a1)))
                        g.FillPath(b, p);

                using (GraphicsPath p = Gfx.Round(new RectangleF(c.X + 0.5f, c.Y + 0.5f, c.Width - 1, c.Height - 1), 18f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(_hot == i ? 255 : 242, 255, 255, 255)))
                    g.FillPath(b, p);

                int pvH = c.Height - 64;
                int pvW = pvH * 236 / 156;
                if (pvW > c.Width - 20) { pvW = c.Width - 20; pvH = pvW * 156 / 236; }
                Rectangle pv = new Rectangle(c.X + (c.Width - pvW) / 2, c.Y + 10, pvW, pvH);
                Color second = a2.IsEmpty ? Gfx.Shift(a1, 26f, 0.05f) : a2;
                DrawPreview(g, pv, a1, second);
                if (isW)
                {
                    // 天气卡：缩略图上直接盖一层动效，一眼看出是雨 / 雾 / 太阳
                    GraphicsState ws = g.Save();
                    using (GraphicsPath wp = Gfx.Round(pv, 8f)) g.SetClip(wp);
                    Weather.PaintKind(g, pv, 4.6, a1, 1f, Theme.WeatherKinds[wi], true);
                    g.Restore(ws);
                }

                bool isSel = isW ? (Theme.Motion == Theme.WeatherKinds[wi]) : (slot == sel);
                using (GraphicsPath p = Gfx.Round(new RectangleF(c.X + 0.5f, c.Y + 0.5f, c.Width - 1, c.Height - 1), 18f))
                using (Pen pen = new Pen(isSel ? a1 : Color.FromArgb(234, 239, 247), isSel ? 2f : 1f))
                    g.DrawPath(pen, p);

                TextRenderer.DrawText(g, isW ? ("天气 · " + Theme.WeatherNames[wi]) : Theme.SwatchNames[slot], Theme.CardTitle,
                    new Rectangle(c.X + 12, c.Y + c.Height - 48, c.Width - 24, 20), Color.FromArgb(34, 40, 54), TextFormatFlags.NoPadding);
                string hex = "#" + a1.R.ToString("X2") + a1.G.ToString("X2") + a1.B.ToString("X2");
                if (!a2.IsEmpty) hex += " / #" + a2.R.ToString("X2") + a2.G.ToString("X2") + a2.B.ToString("X2");
                TextRenderer.DrawText(g, hex, Theme.Body, new Rectangle(c.X + 12, c.Y + c.Height - 30, c.Width - 24, 18),
                    Color.FromArgb(142, 152, 170), TextFormatFlags.NoPadding);

                if (!a2.IsEmpty)
                {
                    RectangleF tag = new RectangleF(c.X + c.Width - 56, c.Y + c.Height - 50, 44, 16);
                    using (GraphicsPath p = Gfx.Round(tag, 8f))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(24, a1)))
                        g.FillPath(b, p);
                    TextRenderer.DrawText(g, isW ? "动效" : "双色", Theme.Body, Rectangle.Round(tag), a1,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }

            // 底部翻页
            int fy = ClientSize.Height - 44;
            string foot = _colName[_tab] + " · 第 " + (_page + 1) + " / " + PageCount + " 页";
            if (_colStart[_tab] < 0)
                foot += "   （雨量 / 雾 / 太阳 在标题条三个胶囊里单独叠加）";
            foot += "   （滚轮或 ← → 翻页，Esc 关闭）";
            TextRenderer.DrawText(g, foot, Theme.Body, new Rectangle(LeftX, fy, 760, 26), Color.FromArgb(150, 160, 178),
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            for (int k = 0; k < 2; k++)
            {
                Rectangle btn = k == 0 ? _rPrev : _rNext;
                bool on = k == 0 ? _page > 0 : _page < PageCount - 1;
                bool hot = _hotTab == (k == 0 ? -3 : -4);
                using (GraphicsPath p = Gfx.Round(btn, 13f))
                using (SolidBrush b = new SolidBrush(hot && on ? Color.FromArgb(255, 255, 255) : Color.FromArgb(238, 242, 249)))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(btn, 13f))
                using (Pen pen = new Pen(Color.FromArgb(222, 229, 241), 1f))
                    g.DrawPath(pen, p);
                using (Pen pen = new Pen(on ? Color.FromArgb(70, 86, 112) : Color.FromArgb(190, 198, 212), 1.8f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float cx = btn.X + btn.Width / 2f, cy = btn.Y + btn.Height / 2f;
                    if (k == 0)
                    {
                        g.DrawLine(pen, cx + 3, cy - 5, cx - 3, cy);
                        g.DrawLine(pen, cx - 3, cy, cx + 3, cy + 5);
                    }
                    else
                    {
                        g.DrawLine(pen, cx - 3, cy - 5, cx + 3, cy);
                        g.DrawLine(pen, cx + 3, cy, cx - 3, cy + 5);
                    }
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hot = -1, hotTab = -1;
            if (_rClose.Contains(e.Location)) hotTab = -2;
            else if (_rPrev.Contains(e.Location)) hotTab = -3;
            else if (_rNext.Contains(e.Location)) hotTab = -4;
            for (int i = 0; i < _colName.Length; i++)
                if (new Rectangle(RailX, TopY + i * 34, RailW, 30).Contains(e.Location)) hotTab = i;
            for (int i = 0; i < _cards.Length; i++) if (_cards[i].Contains(e.Location)) hot = i;
            if (hot != _hot || hotTab != _hotTab)
            {
                _hot = hot;
                _hotTab = hotTab;
                Cursor = (hot >= 0 || hotTab != -1) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hot = -1;
            _hotTab = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.Y < 66 && !_rClose.Contains(e.Location))
                Native.DragWindow(Handle);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (_rClose.Contains(e.Location)) { Close(); return; }
            if (_rPrev.Contains(e.Location)) { TurnPage(-1); return; }
            if (_rNext.Contains(e.Location)) { TurnPage(1); return; }
            for (int i = 0; i < _colName.Length; i++)
                if (new Rectangle(RailX, TopY + i * 34, RailW, 30).Contains(e.Location))
                {
                    if (_tab != i) { _tab = i; _page = 0; _hot = -1; BuildCards(); Invalidate(); }
                    return;
                }
            for (int i = 0; i < _cards.Length; i++)
                if (_cards[i].Contains(e.Location))
                {
                    if (_slots[i] < 0) _owner.ApplyWeather(-1 - _slots[i]);
                    else _owner.ApplyThemeSlot(_slots[i]);
                    Invalidate();
                    Close();
                    return;
                }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            TurnPage(e.Delta > 0 ? -1 : 1);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.Left) TurnPage(-1);
            else if (e.KeyCode == Keys.Right) TurnPage(1);
            base.OnKeyDown(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _rPrev = new Rectangle(ClientSize.Width - 132, ClientSize.Height - 46, 30, 30);
            _rNext = new Rectangle(ClientSize.Width - 54, ClientSize.Height - 46, 30, 30);
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly Engine _engine = new Engine();
        private MiniForm _mini;

        private NumBox _numInterval, _numHold, _numCount, _numDelay, _numDuration;
        private bool _scanMode = true, _alwaysTop;
        private int _hotOpt = -1;
        private FlatButton _btnOnce, _btnToggle, _btnMini, _btnExit;
        private StatusPill _pill;
        private TextBox _txtLog;
        private WinTimer _hotkeyTimer, _countdownTimer;

        private const int HeaderH = 76;
        private const int Pad = 20;

        private Rectangle _rWinClose, _rWinMin;
        private Rectangle _rRain, _rFog, _rSun, _rGlass;   // 标题条四颗独立胶囊：雨量 / 雾 / 太阳 / 透明
        private Rectangle _rWindRow, _rWindTrack;  // 选项卡片里的风滑杆
        private bool _dragWind;
        private int _hotChip;
        private int _hotWinBtn;

        private bool _pendingStart;
        private int _remainSeconds;
        private WinTimer _fadeOutTimer;
        private Point _fadeOutHome;
        private double _fadeOutK, _fadeDx, _fadeDy;
        private double _pendingIntervalMs;
        private int _pendingHold, _pendingCount;
        private double _pendingDuration;
        private bool _pendingScan;

        private bool _f8Held, _f9Held;
        private int _lastCount;
        private int _totalCount;
        private int _baseCount;
        private double _accumSeconds;
        private DateTime _segStart = DateTime.Now;
        private bool _resuming;

        private Rectangle _cardParams, _cardOptions, _cardLook, _cardLog;
        private Rectangle _rTrack;
        private NumBox _numOpacity;
        private bool _syncingOpacity;

        // 天气动效：只有当前主题带动效时才跑，静止时完全停掉，不占 CPU
        private WinTimer _motionTimer;
        private DateTime _motionStart = DateTime.Now;
        private double _rainSwitchAt = 1e9;      // 「随机雨」下一次换档的时刻
        // 色板网格：每行固定 9 格，行高 21，色点 17（11 行刚好放在同一张卡片里）
        private const int SwatchCols = 12, SwatchStepX = 38, SwatchStepY = 23, SwatchDot = 17;
        private const int GroupTop = 34;

        // 色系分组：起始索引 / 个数 / 名称 / 组内首行相对 Y
        private static readonly int[] GroupStart = { 0, 9, 18, 27, 36, 45, 54, 63, 72, 80, 89, 98 };
        private static readonly int[] GroupCount = { 9, 9, 9, 9, 9, 9, 9, 9, 8, 9, 9, 9 };
        private static readonly string[] GroupName = { "蓝", "青", "绿", "黄橙", "红粉", "紫", "棕灰", "霓虹", "莫兰迪", "国风", "古风", "雅集" };
        // 12 组竖着一列排下来（跟鼠标模拟器的色板一样一列一列看），每组一行
        private static readonly int[] GroupY = { 42, 65, 88, 111, 134, 157, 180, 203, 226, 249, 272, 295 };
        private static readonly int[] GroupTagX = { 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20 };
        private static readonly int[] GroupDotX = { 96, 96, 96, 96, 96, 96, 96, 96, 96, 96, 96, 96 };

        // 主题专区窗口共用这一套分组数据，避免两处维护
        internal static int GroupTotal { get { return GroupStart.Length; } }
        internal static int ThemeTotal { get { return Theme.Swatches.Length; } }
        internal static int GroupFirst(int gi) { return GroupStart[gi]; }
        internal static int GroupCount2(int gi) { return GroupCount[gi]; }
        internal static string GroupTitle(int gi) { return GroupName[gi]; }
        internal static int GroupIndex(string name)
        {
            for (int i = 0; i < GroupName.Length; i++) if (GroupName[i] == name) return i;
            return 0;
        }

        private const int MainPaletteCount = Theme.SinglesCount + Theme.CuratedPairs;   // 主窗色板展示的格数
        private Rectangle[] _swatches;
        private int _hotSwatch = -1;
        private Color _customColor = Color.Empty;
        private bool _hasCustom;
        private Color _miniAccent = Color.FromArgb(74, 126, 255);   // 小窗单独的主色
        private Color _miniCustom = Color.Empty;                    // 小窗的自定义色
        private bool _hasMiniCustom;
        private bool _editMini;                                     // 色板当前编辑的是不是小窗颜色
        private bool _miniAccentSet;                                // 配置里有没有存过小窗色
        private WinTimer _colorTimer;
        private double _colorT = 1.0;
        private Color _colorFrom, _colorTo;
        private Color _colorFrom2 = Color.Empty, _colorTo2 = Color.Empty;   // 古风双色主题的辅色
        private int _pairIdx = -1;                                          // 当前生效的古风搭配序号（-1 = 单色主题）
        private bool _hotSlider, _dragSlider;
        private double _miniOpacity = 0.88;
        private Point _miniPos = Point.Empty;
        private bool _headLight;              // 当前主色偏亮 → 标题条改用深色文字
        private Color _headFg, _headSub, _headIcon;
        private bool _exitFading, _exitReady;
        private double _exitK;
        private int _exitTop0;
        private WinTimer _exitTimer;
        private Form _exitTarget;
        private FlatButton _btnCustom;
        private FlatButton _btnInvert;
        private Rectangle _rGallery;          // 外观卡片底部的「主题专区」入口
        private bool _hotGallery;
        private WinTimer _fadeTimer;
        private bool _wasMin;                 // 刚从任务栏最小化状态回来
        private WinTimer _restoreTimer;       // 还原时的淡入动画
        private WinTimer _backFromMiniGuard;  // 从小窗回来卡住时的兜底
        private RectangleF _optBox1, _optBox2, _optBox3;
        private Rectangle _optText1, _optText2, _optText3;
        private int[] _rowY;

        public double ElapsedSeconds
        {
            get
            {
                double extra = _engine.Running ? (DateTime.Now - _segStart).TotalSeconds : 0;
                return _accumSeconds + extra;
            }
        }

        public MainForm()
        {
            Text = "空格键模拟器 " + AppInfo.Version;
            Font = Theme.Body;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1180, 720);
            BackColor = Color.FromArgb(246, 248, 252);
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);

            LoadSettings();
            if (!_miniAccentSet) _miniAccent = Theme.Accent1;
            Theme.Apply();          // 恢复上次的天气主题时，卡片透明 / 底色一并还原
            SyncMotionTimer();
            ApplyGlassAlpha();      // 上次是「透明」主题的话，开机就带上透明度

            Theme.MiniAccent = _miniAccent;
            Theme.Apply();
            BuildUi();

            _engine.Ticked += OnTicked;
            _engine.Stopped += OnStopped;

            _hotkeyTimer = new WinTimer { Interval = 60 };
            _hotkeyTimer.Tick += HotkeyTick;
            _hotkeyTimer.Start();

            _countdownTimer = new WinTimer { Interval = 1000 };
            _countdownTimer.Tick += CountdownTick;

            // 从任务栏（状态栏）点图标还原时也走一段淡入，避免硬弹出
            Resize += delegate(object s, EventArgs re)
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    _wasMin = true;
                    if (_restoreTimer != null) _restoreTimer.Stop();
                    Opacity = Theme.GlassAlpha;
                }
                else if (_wasMin)
                {
                    _wasMin = false;
                    PlayRestoreFade();
                }
            };

            FormClosing += delegate(object s, FormClosingEventArgs ce)
            {
                // 先播一段淡出动画，播完再真正关
                if (!_exitReady)
                {
                    ce.Cancel = true;
                    if (!_exitFading) StartExitFade();
                    return;
                }

                if (_backFromMiniGuard != null) _backFromMiniGuard.Stop();
                _engine.Stop("关闭窗口");
                _hotkeyTimer.Stop();
                if (_fadeOutTimer != null) _fadeOutTimer.Stop();
                if (_exitTimer != null) _exitTimer.Stop();
                if (_mini != null) { _mini.Close(); _mini.Dispose(); }
            };

            Log(AppInfo.Display + " 已启动。");
            Log("F8 开始/暂停，F9 急停，点「小窗」切成悬浮窗。");

            // 关键：在窗口第一次出现之前就设成全透明，否则会先完整闪一帧再淡入
            Opacity = 0.0;
        }

        // 退出：当前显示的那个窗口淡出并微微下沉，播完再真正关闭
        private void StartExitFade()
        {
            _exitFading = true;
            _exitTarget = (_mini != null && !_mini.IsDisposed && _mini.Visible) ? (Form)_mini : (Form)this;
            _exitK = 0.0;
            _exitTop0 = _exitTarget.Top;
            _exitTimer = new WinTimer { Interval = 16 };
            _exitTimer.Tick += delegate
            {
                _exitK += 0.022;              // 16ms 一帧，约 45 帧 ≈ 720ms，慢一点更从容
                if (_exitK >= 1.0)
                {
                    _exitTimer.Stop();
                    _exitTimer = null;
                    _exitReady = true;
                    try { _exitTarget.Opacity = 1.0; } catch { }
                    Close();
                    return;
                }
                try
                {
                    double e = _exitK * _exitK;                 // 先慢后快，末尾干脆地消失
                    _exitTarget.Opacity = 1.0 - e;
                    _exitTarget.Top = _exitTop0 + (int)(18 * e); // 一共下沉 18px
                }
                catch { }
            };
            _exitTimer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;    // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath p = Gfx.Round(new RectangleF(0, 0, Width, Height), 14f))
                Region = new Region(p);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _btnToggle.Focus();          // 避免启动时数字框被整段选中
            FadeIn();
        }

        // ---------------- 布局 ----------------

        private void BuildUi()
        {
            _rWinClose = new Rectangle(ClientSize.Width - 46, 20, 34, 30);
            _rWinMin = new Rectangle(_rWinClose.X - 38, 20, 34, 30);
            // 三颗胶囊现在贴在版本徽标左边，窗口加宽后不再缩在标题底下
            _rSun = new Rectangle(_rWinMin.X - 14 - 68 - 6 - 64, 45, 64, 23);      // 太阳
            _rFog = new Rectangle(_rSun.X - 6 - 68, 45, 68, 23);                   // 雾（浓雾 / 薄雾 两个字也放得下）
            _rRain = new Rectangle(_rFog.X - 6 - 86, 45, 86, 23);                  // 雨量
            _rGlass = new Rectangle(_rRain.X - 6 - 86, 45, 86, 23);                // 透明（关 / 淡透明 / 真透明）

            // 跟鼠标模拟器一个排法：左边一列参数，右边上色板上日志，底下按钮行 + 状态条
            _cardParams = new Rectangle(Pad, 88, 560, 512);
            _cardOptions = _cardParams;                       // 三个小开关现在做成参数卡标题行上的胶囊
            _cardLook = new Rectangle(592, 88, 568, 372);
            _cardLog = new Rectangle(592, 472, 568, 128);

            // 风：参数卡最后一行，一条可拖的滑杆（中间 = 无风，两端 = 左右强风）
            _rWindRow = new Rectangle(_cardParams.X + 24, _cardParams.Y + 412, _cardParams.Width - 48, 26);
            _rWindTrack = new Rectangle(_rWindRow.X + 30, _rWindRow.Y + 10, _rWindRow.Width - 30 - 120, 6);

            // 色板：12 组竖着一列排下来，每组一行 12 个色点（含双色搭配）
            _swatches = new Rectangle[MainPaletteCount + 1];
            for (int gi = 0; gi < GroupStart.Length; gi++)
            {
                int y0 = _cardLook.Y + GroupY[gi];
                int x0 = _cardLook.X + GroupDotX[gi];
                for (int j = 0; j < GroupCount[gi]; j++)
                {
                    int i = GroupStart[gi] + j;
                    _swatches[i] = new Rectangle(x0 + (j % SwatchCols) * SwatchStepX,
                        y0 + (j / SwatchCols) * SwatchStepY, SwatchDot, SwatchDot);
                }
            }
            // 自定义取色格：接在第一个没排满的色系后面
            int slotGi = GroupStart.Length - 1;
            for (int k = 0; k < GroupCount.Length; k++)
                if (GroupCount[k] % SwatchCols != 0) { slotGi = k; break; }
            _swatches[MainPaletteCount] = new Rectangle(
                _cardLook.X + GroupDotX[slotGi] + (GroupCount[slotGi] % SwatchCols) * SwatchStepX,
                _cardLook.Y + GroupY[slotGi] + (GroupCount[slotGi] / SwatchCols) * SwatchStepY,
                SwatchDot, SwatchDot);

            // 小窗透明度滑杆
            _rTrack = new Rectangle(_cardLook.X + 126, _cardLook.Y + 326, _cardLook.Width - 126 - 130, 8);
            // 「主题专区」现在也是标题行上的一颗胶囊
            _rGallery = new Rectangle(_cardLook.X + 312, _cardLook.Y + 10, 84, 26);

            // 滑杆右侧：可直接填数字（0.55 – 1.00，最大 1）
            _numOpacity = new NumBox
            {
                Location = new Point(_cardLook.Right - 16 - 98, _cardLook.Y + 316),
                Width = 98,
                Min = 0.55m,
                Max = 1m,
                Decimals = 2
            };
            _numOpacity.BackColor = Theme.FieldBg;
            _numOpacity.Value = (decimal)_miniOpacity;
            _numOpacity.TextChanged += delegate { ApplyOpacityFromBox(); };
            _numOpacity.GotFocus += delegate { Invalidate(_cardLook); };
            _numOpacity.LostFocus += delegate { Invalidate(_cardLook); };
            Controls.Add(_numOpacity);

            _rowY = new int[5];
            for (int i = 0; i < 5; i++) _rowY[i] = _cardParams.Y + 68 + i * 72;

            int labelX = _cardParams.X + 24;
            int fieldX = _cardParams.X + 200;

            AddLabel("间隔（秒）", labelX, _rowY[0]);
            _numInterval = AddNum(fieldX, _rowY[0], 0.01m, 3600m, 2, 5m);

            AddLabel("按住时长（毫秒）", labelX, _rowY[1]);
            _numHold = AddNum(fieldX, _rowY[1], 1m, 2000m, 0, 30m);

            AddLabel("次数（0 = 无限）", labelX, _rowY[2]);
            _numCount = AddNum(fieldX, _rowY[2], 0m, 100000000m, 0, 0m);

            AddLabel("开始前延迟（秒）", labelX, _rowY[3]);
            _numDelay = AddNum(fieldX, _rowY[3], 0m, 600m, 0, 3m);

            AddLabel("敲多久（分钟，0 = 不限）", labelX, _rowY[4]);
            _numDuration = AddNum(fieldX, _rowY[4], 0m, 1440m, 0, 1m);

            // 三个开关做成参数卡标题行右边的胶囊（跟鼠标模拟器「真透明 / 拾取坐标 / 双击 / 置顶」那样）
            _optText1 = new Rectangle(_cardParams.Right - 16 - 92, _cardParams.Y + 10, 92, 26);            // 兼容模式
            _optText2 = new Rectangle(_optText1.X - 8 - 60, _cardParams.Y + 10, 60, 26);                   // 置顶
            _optText3 = new Rectangle(_optText2.X - 8 - 84, _cardParams.Y + 10, 84, 26);                   // 透明

            // 按钮行：左边四个按钮，右边一条状态条（跟鼠标模拟器一样）
            int by = 620;
            _btnOnce = MakeButton("按一次", Pad, by, 150, false);
            _btnOnce.Click += delegate { DoOnce(); };

            _btnToggle = MakeButton("开始（F8）", Pad + 162, by, 240, true);
            _btnToggle.Click += delegate { Toggle(); };

            _btnMini = MakeButton("小窗", Pad + 414, by, 110, false);
            _btnMini.Click += delegate { ShowMini(); };

            _btnExit = MakeButton("退出", Pad + 536, by, 100, false);
            _btnExit.Fill1 = Color.FromArgb(255, 240, 240);
            _btnExit.Fill2 = Color.FromArgb(255, 232, 232);
            _btnExit.TextColor = Color.FromArgb(200, 64, 64);
            _btnExit.BorderColor = Color.FromArgb(250, 214, 214);
            _btnExit.Click += delegate { Close(); };

            _btnCustom = new FlatButton();
            _btnCustom.Text = "自定义…";
            _btnCustom.Location = new Point(_cardLook.Right - 16 - 84, _cardLook.Y + 9);
            _btnCustom.Size = new Size(84, 26);
            _btnCustom.Fill1 = Color.White;
            _btnCustom.Fill2 = Color.FromArgb(247, 249, 253);
            _btnCustom.TextColor = Color.FromArgb(60, 72, 92);
            _btnCustom.BorderColor = Color.FromArgb(226, 232, 243);
            _btnCustom.Radius = 9;
            _btnCustom.Click += delegate { PickCustomAccent(); };
            Controls.Add(_btnCustom);

            _btnInvert = new FlatButton();
            _btnInvert.Text = "反转";
            _btnInvert.Location = new Point(_btnCustom.Left - 8 - 56, _cardLook.Y + 9);
            _btnInvert.Size = new Size(56, 26);
            _btnInvert.Fill1 = Color.White;
            _btnInvert.Fill2 = Color.FromArgb(247, 249, 253);
            _btnInvert.TextColor = Color.FromArgb(60, 72, 92);
            _btnInvert.BorderColor = Color.FromArgb(226, 232, 243);
            _btnInvert.Radius = 9;
            _btnInvert.Click += delegate { InvertAccent(); };
            Controls.Add(_btnInvert);

            _pill = new StatusPill
            {
                Text = "待机中 —— F8 开始 / 暂停，F9 紧急停止",
                Location = new Point(672, 626),
                Size = new Size(ClientSize.Width - 672 - Pad, 30)
            };
            Controls.Add(_pill);

            _txtLog = new TextBox
            {
                Location = new Point(_cardLog.X + 16, _cardLog.Y + 34),
                Size = new Size(_cardLog.Width - 32, _cardLog.Height - 44),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.None,
                BackColor = Theme.LogBg,
                ForeColor = Theme.LogFore,
                BorderStyle = BorderStyle.None,
                Font = Theme.Log
            };
            Controls.Add(_txtLog);
            ApplyControlTheme();
        }

        /// <summary>输入框、日志这些系统控件的底色也跟着主题走。</summary>
        private void ApplyControlTheme()
        {
            NumBox[] boxes = { _numInterval, _numHold, _numCount, _numDelay, _numDuration, _numOpacity };
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] == null) continue;
                boxes[i].BackColor = Theme.FieldBg;
                boxes[i].ForeColor = Theme.Text;
                boxes[i].Invalidate();
            }
            if (_txtLog != null)
            {
                _txtLog.BackColor = Theme.LogBg;
                _txtLog.ForeColor = Theme.LogFore;
            }
            BackColor = Theme.BgBottom;
            foreach (Control c in Controls)          // 说明字跟着主题走（天气主题底色亮，得压深一点）
            {
                Label lb = c as Label;
                if (lb != null) lb.ForeColor = Theme.SubText;
            }
            if (_pill != null) _pill.Invalidate();
        }

        private void AddLabel(string text, int x, int y)
        {
            Label lb = new Label
            {
                Text = text,
                Location = new Point(x, y + 6),
                AutoSize = true,
                ForeColor = Theme.SubText,
                Font = Theme.Body,
                BackColor = Color.Transparent
            };
            Controls.Add(lb);
        }

        private NumBox AddNum(int x, int y, decimal min, decimal max, int decimals, decimal value)
        {
            NumBox n = new NumBox
            {
                Location = new Point(x + 10, y + 7),
                Width = _cardParams.Right - 16 - (x + 10),
                Min = min,
                Max = max,
                Decimals = decimals
            };
            n.Value = value;
            Controls.Add(n);
            return n;
        }

        private FlatButton MakeButton(string text, int x, int y, int w, bool primary)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 44);
            if (primary)
            {
                b.Fill1 = Theme.Accent1;
                b.Fill2 = Theme.Accent2;
                b.TextColor = Theme.OnAccent();
                b.Radius = 12;
            }
            else
            {
                b.Fill1 = Color.White;
                b.Fill2 = Color.FromArgb(247, 249, 253);
                b.TextColor = Color.FromArgb(60, 72, 92);
                b.BorderColor = Color.FromArgb(226, 232, 243);
                b.Radius = 12;
            }
            Controls.Add(b);
            return b;
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = Theme.SoftText ? TextRenderingHint.AntiAliasGridFit : TextRenderingHint.ClearTypeGridFit;
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Rectangle(0, 0, Width, Height), Theme.BgTop, Theme.BgBottom, 90f))
                g.FillRectangle(bg, ClientRectangle);

            // 两团柔光，营造磨砂感
            DrawGlow(g, new RectangleF(-150, -170, 460, 460), Theme.GlowA);
            DrawGlow(g, new RectangleF(Width - 260, Height - 300, 460, 460), Theme.GlowB);

            // 天气动效（雨 / 雾 / 太阳）：天色垫在卡片后面；雨在前景层单独落（见 OnPaint 末尾）
            if (Theme.Motion != "none")
                Weather.PaintBack(g, ClientRectangle, MotionSeconds, Theme.Accent1, 0.62f);

            // 顶部渐变条：左端主色、右端搭配辅色（亮度差过大时自动拉近，见 Theme.HeadPair）
            Color head1, head2;
            Theme.HeadPair(out head1, out head2);
            RectangleF hr = new RectangleF(0, 0, Width, HeaderH);
            using (GraphicsPath hp = Gfx.TopRound(hr, 14f))
            using (LinearGradientBrush hb = new LinearGradientBrush(
                new PointF(0, 0), new PointF(Width, HeaderH), head1, head2))
                g.FillPath(hb, hp);

            // 主色偏亮时（如金黄、草绿、黄绿），标题条文字改深色，避免白字糊在亮底上
            Color headMid = Gfx.Mix(head1, head2, 0.5f);
            float headLum = (0.299f * headMid.R + 0.587f * headMid.G + 0.114f * headMid.B) / 255f;
            _headLight = headLum > 0.60f;
            if (_headLight)
            {
                _headFg = Color.FromArgb(24, 28, 38);
                _headSub = Color.FromArgb(58, 64, 78);
                _headIcon = Color.FromArgb(40, 46, 60);
            }
            else
            {
                _headFg = Color.White;
                _headSub = Color.FromArgb(214, 226, 255);
                _headIcon = Color.FromArgb(232, 240, 255);
            }

            // 标题条里的柔光
            using (GraphicsPath hp = Gfx.TopRound(hr, 14f))
            {
                Region old = g.Clip;
                g.SetClip(hp);
                if (_headLight)
                    DrawGlow(g, new RectangleF(Width - 210, -120, 340, 340), Color.FromArgb(26, 40, 46, 60));
                else
                    DrawGlow(g, new RectangleF(Width - 210, -120, 340, 340), Color.FromArgb(70, 255, 255, 255));
                g.Clip = old;
            }

            DrawKeyMark(g, new RectangleF(24, 18, 40, 40));

            TextRenderer.DrawText(g, "空格键模拟器", Theme.Title, new Point(78, 20), _headFg, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "自动连发空格 · F8 开始/暂停 · F9 应急停止", Theme.Subtle, new Point(79, 46),
                _headSub, TextFormatFlags.NoPadding);

            DrawVersionBadge(g);
            DrawRainBadge(g);
            DrawWindowButtons(g);

            // 卡片
            DrawCard(g, _cardParams, "发送参数");
            DrawCard(g, _cardLook, "");
            DrawCard(g, _cardLog, "运行日志");

            // 输入框底衬
            for (int i = 0; i < _rowY.Length; i++)
            {
                RectangleF fr = new RectangleF(_cardParams.X + 200, _rowY[i] + 2, _cardParams.Width - 200 - 24, 30);
                using (GraphicsPath p = Gfx.Round(fr, 9f))
                using (SolidBrush b = new SolidBrush(Theme.FieldBg))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(fr, 9f))
                using (Pen pen = new Pen(Theme.FieldLine, 1f))
                    g.DrawPath(pen, p);
            }

            // 标题行右边的三个小胶囊（兼容模式 / 置顶 / 透明）
            DrawOptChip(g, _optText3, GlassCap(), Theme.GlassLevel > 0, _hotOpt == 2);
            DrawOptChip(g, _optText2, "置顶", _alwaysTop, _hotOpt == 1);
            DrawOptChip(g, _optText1, "兼容模式", _scanMode, _hotOpt == 0);
            DrawWindRow(g);

            // 卡片底下给一句操作提示，跟鼠标模拟器一样把空处用上
            TextRenderer.DrawText(g, "点数字框可直接输入 · 风滑杆按住拖或滚轮微调",
                Theme.Subtle, new Rectangle(_cardParams.X + 24, _cardParams.Bottom - 44, _cardParams.Width - 48, 20),
                Theme.SubText, TextFormatFlags.Left | TextFormatFlags.NoPadding);

            DrawLookCard(g);

            // 最前面再压一层天气：雨整窗下、落到卡片上会弹起来；晴天是一点斜光
            if (Theme.Motion != "none")
            {
                RectangleF rbox = new RectangleF(0, HeaderH, Width, Height - HeaderH);
                Weather.PaintFront(g, rbox, MotionSeconds, Theme.Accent1,
                    new Rectangle[] { _cardParams, _cardLook, _cardLog });
            }

            // 日志卡片做成深色控制台（底色在 DrawCard 里画）
        }

        // 选项卡片第四行：风 —— 就一条线，中间是无风，往左拖是左风，往右拖是右风
        // 跟鼠标模拟器同一套调节手感：按住就能拖，滚轮也能一格一格地推，风本身看不见
        private void DrawWindRow(Graphics g)
        {
            Rectangle r = _rWindRow, tr = _rWindTrack;
            TextRenderer.DrawText(g, "风", Theme.Body, new Rectangle(r.X + 4, r.Y, 30, r.Height),
                Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            float cy = tr.Y + tr.Height / 2f;
            float mid = tr.X + tr.Width / 2f;
            float wv = Theme.Wind;
            if (wv > 1f) wv = 1f;
            if (wv < -1f) wv = -1f;
            float kx = mid + wv * (tr.Width / 2f);

            // 轨道本身就是一条线，2px，两头圆
            using (Pen tp = new Pen(Theme.FieldLine, 2f))
            {
                tp.StartCap = LineCap.Round;
                tp.EndCap = LineCap.Round;
                g.DrawLine(tp, tr.X, cy, tr.Right, cy);
            }
            // 从正中往这边吹的那一截，换成主色
            if (Math.Abs(kx - mid) > 1.5f)
                using (Pen fp = new Pen(Theme.Accent1, 2f))
                {
                    fp.StartCap = LineCap.Round;
                    fp.EndCap = LineCap.Round;
                    g.DrawLine(fp, mid, cy, kx, cy);
                }
            // 正中的刻度：无风的位置（旋钮正好压在正中时就不画，免得穿进旋钮里）
            if (Math.Abs(kx - mid) > 5f)
                using (Pen mp = new Pen(Color.FromArgb(140, 152, 170), 1.4f))
                    g.DrawLine(mp, mid, cy - 4.5f, mid, cy + 4.5f);

            // 旋钮：12px 小白点，拖动时描边变主色
            using (SolidBrush kb = new SolidBrush(Color.White))
                g.FillEllipse(kb, kx - 6f, cy - 6f, 12f, 12f);
            using (Pen kp = new Pen(_dragWind ? Theme.Accent1 : Color.FromArgb(190, 202, 220), 1.5f))
                g.DrawEllipse(kp, kx - 6f, cy - 6f, 12f, 12f);

            // 右侧状态：无风 / → 微风 0.12 / ← 强风 0.86（无风时用深灰，看得出是「停住了」）
            bool calm = Math.Abs(Theme.Wind) < 0.02f;
            TextRenderer.DrawText(g, Theme.WindText, Theme.BodyBold,
                new Rectangle(tr.Right + 10, r.Y + 2, r.Right - tr.Right - 14, r.Height),
                calm ? Color.FromArgb(96, 104, 120) : Theme.Accent1,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private void DrawGlow(Graphics g, RectangleF r, Color c)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(r);
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = c;
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                    g.FillPath(pb, p);
                }
            }
        }

        private void DrawOption(Graphics g, RectangleF box, Rectangle textRect, string text, bool on, bool hot)
        {
            if (on)
            {
                using (GraphicsPath p = Gfx.Round(box, 6f))
                using (LinearGradientBrush b = new LinearGradientBrush(box, Theme.Accent1, Theme.Accent2, 135f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(Color.White, 2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(box.X + 5f, box.Y + 9f),
                        new PointF(box.X + 8f, box.Y + 12.5f),
                        new PointF(box.X + 13.5f, box.Y + 5.5f)
                    });
                }
            }
            else
            {
                using (GraphicsPath p = Gfx.Round(box, 6f))
                using (SolidBrush b = new SolidBrush(Color.White))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(box, 6f))
                using (Pen pen = new Pen(hot ? Theme.Ink : Color.FromArgb(206, 214, 228), 1.2f))
                    g.DrawPath(pen, p);
            }

            TextRenderer.DrawText(g, text, Theme.Body, textRect, hot ? Theme.Ink : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        /// <summary>透明胶囊上的字：关 / 淡透明 / 真透明。</summary>
        private static string GlassCap()
        {
            return Theme.GlassLevel == 0 ? "透明" : (Theme.GlassLevel == 1 ? "淡透明" : "真透明");
        }

        /// <summary>卡片标题行上的小胶囊（浅底，选中用主色填）。</summary>
        private void DrawOptChip(Graphics g, Rectangle r, string cap, bool on, bool hot)
        {
            Color ink = on ? Theme.OnAccent() : (hot ? Theme.Ink : Color.FromArgb(74, 86, 106));
            if (on)
            {
                using (GraphicsPath p = Gfx.Round(r, 9f))
                using (LinearGradientBrush b = new LinearGradientBrush(r, Theme.Accent1, Theme.Accent2, 135f))
                    g.FillPath(b, p);
            }
            else
            {
                using (GraphicsPath p = Gfx.Round(r, 9f))
                using (SolidBrush b = new SolidBrush(hot ? Color.FromArgb(250, 252, 255) : Color.White))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(r, 9f))
                using (Pen pen = new Pen(hot ? Gfx.Mix(Color.White, Theme.Ink, 0.45f) : Color.FromArgb(224, 230, 242), 1f))
                    g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, cap, Theme.Body, r, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private void DrawCard(Graphics g, Rectangle card, string title)
        {
            RectangleF r = new RectangleF(card.X, card.Y, card.Width, card.Height);
            bool dark = title == "运行日志";
            if (!dark) Gfx.Shadow(g, r, 12f, 30);

            if (dark)
            {
                using (GraphicsPath p = Gfx.Round(r, 12f))
                using (LinearGradientBrush b = new LinearGradientBrush(card,
                    Theme.LogTop, Theme.LogBottom, 90f))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(r, 12f))
                using (Pen pen = new Pen(Theme.LogLine, 1f))
                    g.DrawPath(pen, p);
            }
            else
            {
                using (GraphicsPath p = Gfx.Round(r, 12f))
                using (SolidBrush b = new SolidBrush(Theme.CardBg))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(r, 12f))
                using (Pen pen = new Pen(Theme.CardLine, 1f))
                    g.DrawPath(pen, p);
            }

            if (title.Length > 0)
            {
                Color tc = dark ? Color.FromArgb(138, 172, 205) : Theme.SubText;
                TextRenderer.DrawText(g, title, Theme.CardTitle, new Point(card.X + 20, card.Y + 14), tc,
                    TextFormatFlags.NoPadding);
            }
        }

        private void DrawKeyMark(Graphics g, RectangleF r)
        {
            using (GraphicsPath p = Gfx.Round(r, 12f))
            using (LinearGradientBrush b = new LinearGradientBrush(r,
                _headLight ? Color.FromArgb(226, 255, 255, 255) : Color.FromArgb(255, 255, 255),
                _headLight ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(226, 235, 255), 90f))
                g.FillPath(b, p);

            float x = r.X, y = r.Y, w = r.Width, h = r.Height;
            Color keyCol = _headLight ? Color.FromArgb(72, 86, 108) : Color.FromArgb(92, 128, 226);
            using (SolidBrush key = new SolidBrush(keyCol))
            {
                Gfx.FillRound(g, key, new RectangleF(x + 8, y + 9, 9, 7), 2f);
                Gfx.FillRound(g, key, new RectangleF(x + 20, y + 9, 9, 7), 2f);
                Gfx.FillRound(g, key, new RectangleF(x + 8, y + 19, 21, 11), 3f);
            }
        }

        private string SwatchName(int slot)
        {
            if (slot >= 0 && slot < Theme.SwatchNames.Length) return Theme.SwatchNames[slot];
            return "自定义";
        }

        private int AccentSlot()
        {
            return SlotOf(AccentTarget);
        }

        /// <summary>某个颜色在色板里的格位；不在色板里返回 -1。</summary>
        private int SlotOf(Color c)
        {
            for (int i = 0; i < Theme.Swatches.Length; i++)
                if (Theme.Swatches[i].ToArgb() == c.ToArgb()) return i;
            return -1;
        }
        // 外观卡片：主色调色板 + 小窗透明度滑杆
        private Color SwatchColor(int i)
        {
            if (i < Theme.Swatches.Length) return Theme.Swatches[i];
            return _editMini ? (_hasMiniCustom ? _miniCustom : Color.Empty) : (_hasCustom ? _customColor : Color.Empty);
        }

        private void DrawLookCard(Graphics g)
        {
            // 左侧「主色调 / 小窗色」可点，切换色板到底改哪个窗
            TextRenderer.DrawText(g, _editMini ? "小窗色" : "主题", Theme.Body,
                new Point(_cardLook.X + 20, _cardLook.Y + 13),
                _editMini ? Theme.Ink : Theme.SubText, TextFormatFlags.NoPadding);
            using (Pen ul = new Pen(Color.FromArgb(_editMini ? 150 : 70, _editMini ? Theme.Ink : Theme.SubText), 1.2f))
                g.DrawLine(ul, _cardLook.X + 20, _cardLook.Y + 31, _cardLook.X + 20 + (_editMini ? 40 : 40), _cardLook.Y + 31);

            // 顶部：正在查看的颜色名 + 色值（鼠标悬停优先，否则显示当前编辑目标的颜色）
            int selSlot = _editMini ? SlotOf(_miniAccent)
                : (_pairIdx >= 0 ? Theme.PairStart + _pairIdx : SlotOf(Theme.Accent1));
            int showSlot = _hotSwatch >= 0 ? _hotSwatch : selSlot;
            Color showColor = showSlot >= 0 ? SwatchColor(showSlot) : EditTarget;
            if (!showColor.IsEmpty)
            {
                string cap = SwatchName(showSlot) + "  #" + showColor.R.ToString("X2") + showColor.G.ToString("X2") + showColor.B.ToString("X2");
                Color second = Theme.SecondOf(showSlot);
                if (!second.IsEmpty)
                    cap += "  /  #" + second.R.ToString("X2") + second.G.ToString("X2") + second.B.ToString("X2");
                TextRenderer.DrawText(g, cap, Theme.Body,
                    new Rectangle(_cardLook.X + 64, _cardLook.Y + 13, 240, 18),
                    _hotSwatch >= 0 ? Theme.Ink : Theme.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }

            for (int i = 0; i < _swatches.Length; i++)
            {
                Rectangle r = _swatches[i];
                bool customSlot = (i >= MainPaletteCount);
                Color c = SwatchColor(i);

                if (customSlot && !_hasCustom)
                {
                    using (Pen pen = new Pen(Color.FromArgb(_hotSwatch == i ? 116 : 172, 180, 194), 1.4f))
                    {
                        pen.DashStyle = DashStyle.Dash;
                        g.DrawEllipse(pen, r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                    }
                    using (Pen pen = new Pen(Color.FromArgb(118, 128, 148), 1.8f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        float mx = r.X + r.Width / 2f, my = r.Y + r.Height / 2f;
                        g.DrawLine(pen, mx - 4.5f, my, mx + 4.5f, my);
                        g.DrawLine(pen, mx, my - 4.5f, mx, my + 4.5f);
                    }
                    continue;
                }

                bool sel = (i == selSlot);
                Color mate = Theme.SecondOf(i);      // 古风格：第二色
                if (sel || _hotSwatch == i)
                {
                    using (SolidBrush halo = new SolidBrush(Color.FromArgb(sel ? 48 : 26, c)))
                        g.FillEllipse(halo, r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);
                }
                using (SolidBrush b = new SolidBrush(c))
                    g.FillEllipse(b, r);
                if (!mate.IsEmpty)
                {
                    // 双色搭配：左半主色、右半辅色，中间留一道细缝，一眼看出这是「搭配」不是一个纯色
                    GraphicsState st = g.Save();
                    using (GraphicsPath clip = new GraphicsPath())
                    {
                        clip.AddEllipse(r);
                        using (Region rg = new Region(clip))
                        {
                            rg.Intersect(new Rectangle(r.X + r.Width / 2, r.Y - 1, r.Width, r.Height + 2));
                            g.SetClip(rg, CombineMode.Replace);
                        }
                        using (SolidBrush b2 = new SolidBrush(mate))
                            g.FillEllipse(b2, r);
                    }
                    g.Restore(st);
                    using (Pen gapPen = new Pen(Color.FromArgb(210, Color.White), 1f))
                        g.DrawLine(gapPen, r.X + r.Width / 2f, r.Y + 1.5f, r.X + r.Width / 2f, r.Bottom - 1.5f);
                }
                if (sel)
                {
                    using (Pen pen = new Pen(Color.White, 2f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(r.X + 5.0f * (r.Width / 18f), r.Y + 9.5f * (r.Width / 18f)),
                            new PointF(r.X + 8.2f * (r.Width / 18f), r.Y + 12.6f * (r.Width / 18f)),
                            new PointF(r.X + 13.0f * (r.Width / 18f), r.Y + 5.9f * (r.Width / 18f))
                        });
                    }
                }
            }

            // 组名
            for (int gi = 0; gi < GroupStart.Length; gi++)
            {
                Rectangle tag = new Rectangle(_cardLook.X + GroupTagX[gi], _cardLook.Y + GroupY[gi], 76, 18);
                TextRenderer.DrawText(g, GroupName[gi], Theme.Body, tag, Theme.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            TextRenderer.DrawText(g, "小窗透明度", Theme.Body, new Point(_cardLook.X + 20, _cardLook.Y + 322),
                Theme.SubText, TextFormatFlags.NoPadding);

            using (GraphicsPath p = Gfx.Round(new RectangleF(_rTrack.X, _rTrack.Y, _rTrack.Width, _rTrack.Height), 4f))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(227, 233, 243)))
                g.FillPath(b, p);

            double k = (_miniOpacity - 0.55) / 0.45;
            k = Math.Max(0, Math.Min(1, k));
            int fillW = (int)Math.Round(_rTrack.Width * k);
            if (fillW > 2)
            {
                using (GraphicsPath p = Gfx.Round(new RectangleF(_rTrack.X, _rTrack.Y, fillW, _rTrack.Height), 4f))
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new Rectangle(_rTrack.X, _rTrack.Y, Math.Max(2, _rTrack.Width), _rTrack.Height),
                    Theme.Ink, Gfx.Mix(Theme.Ink, Theme.Accent2, 0.45f), 0f))
                    g.FillPath(b, p);
            }

            float kx = _rTrack.X + fillW;
            float ky = _rTrack.Y + _rTrack.Height / 2f;
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillEllipse(b, kx - 7f, ky - 7f, 14f, 14f);
            using (Pen pen = new Pen(_hotSlider || _dragSlider ? Theme.Ink : Color.FromArgb(212, 220, 236), 1.4f))
                g.DrawEllipse(pen, kx - 7f, ky - 7f, 14f, 14f);
            if (_hotSlider || _dragSlider)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(40, Theme.Accent1)))
                    g.FillEllipse(b, kx - 10f, ky - 10f, 20f, 20f);
            }

            // 滑杆右侧数字框的外框（输入框本体是子控件，这里只画框）
            if (_numOpacity != null)
            {
                Rectangle fr = new Rectangle(_numOpacity.Left - 6, _numOpacity.Top - 6,
                                             _numOpacity.Width + 12, _numOpacity.Height + 12);
                using (GraphicsPath p = Gfx.Round(new RectangleF(fr.X, fr.Y, fr.Width, fr.Height), 9f))
                using (SolidBrush b = new SolidBrush(Theme.FieldBg))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(new RectangleF(fr.X + 0.5f, fr.Y + 0.5f, fr.Width - 1f, fr.Height - 1f), 8.6f))
                using (Pen pen = new Pen(_numOpacity.Focused ? Theme.Ink : Theme.FieldLine, 1f))
                    g.DrawPath(pen, p);
            }
            // 右上：主题专区入口，做成标题行上的一颗胶囊
            DrawOptChip(g, _rGallery, "主题专区", _hotGallery, _hotGallery);

            // 数值由滑杆右侧的输入框显示（_numOpacity），这里不再自绘
        }

        // 标题条右侧的版本徽标
        private void DrawVersionBadge(Graphics g)
        {
            int w = 58, h = 20;
            int x = _rWinMin.X - 14 - w, y = 25;
            RectangleF r = new RectangleF(x, y, w, h);
            using (GraphicsPath p = Gfx.Round(r, 10f))
            using (SolidBrush b = new SolidBrush(_headLight ? Color.FromArgb(46, 30, 34, 44) : Color.FromArgb(38, 255, 255, 255)))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(r, 10f))
            using (Pen pen = new Pen(_headLight ? Color.FromArgb(70, 26, 30, 40) : Color.FromArgb(72, 255, 255, 255), 1f))
                g.DrawPath(pen, p);
            TextRenderer.DrawText(g, AppInfo.Display, Theme.CardTitle, new Rectangle(x, y - 1, w, h),
                _headLight ? Color.FromArgb(30, 34, 44) : Color.FromArgb(236, 244, 255),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // 标题条第二行：三个独立小胶囊 —— 雨量（点=换档）/ 雾（点=开关）/ 太阳（点=开关）
        private void DrawRainBadge(Graphics g)
        {
            int lv = Theme.RainLevel;
            bool fog = Theme.Motion != null && Theme.Motion.IndexOf("fog") >= 0;
            bool sun = Theme.Motion != null && Theme.Motion.IndexOf("sun") >= 0;
            string rainCap = Theme.RainRandom ? "随机" : (lv > 0 ? Theme.RainName : "关");

            DrawChip(g, _rRain, rainCap, lv > 0, 1);
            DrawChip(g, _rFog, fog ? Theme.FogNames[Theme.FogLevel] : "雾", fog, 2);
            DrawChip(g, _rSun, "太阳", sun, 3);
            DrawChip(g, _rGlass, Theme.GlassLevel == 0 ? "透明" : (Theme.GlassLevel == 1 ? "淡透明" : "真透明"), Theme.GlassLevel > 0, 4);
        }

        // 一颗胶囊：on 时用主色实底，off 时半透明白底
        private void DrawChip(Graphics g, Rectangle r, string cap, bool on, int id)
        {
            bool hot = (_hotChip == id);
            Color inkOn = Color.FromArgb(252, 253, 255);
            Color inkOff = _headLight ? Color.FromArgb(96, 102, 114) : Color.FromArgb(196, 206, 222);
            Color ink = on ? inkOn : (_hotChip == id ? (_headLight ? Color.FromArgb(40, 44, 56) : Color.FromArgb(240, 246, 255)) : inkOff);

            if (on)
            {
                using (GraphicsPath p = Gfx.Round(r, 11f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(hot ? 255 : 232, Theme.Accent1)))
                    g.FillPath(b, p);
            }
            else
            {
                using (GraphicsPath p = Gfx.Round(r, 11f))
                using (SolidBrush b = new SolidBrush(hot ? Color.FromArgb(64, 255, 255, 255) : Color.FromArgb(30, 255, 255, 255)))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(r, 11f))
                using (Pen pen = new Pen(hot ? Color.FromArgb(150, 255, 255, 255) : Color.FromArgb(64, 255, 255, 255), 1f))
                    g.DrawPath(pen, p);
            }

            // 图标：雨=斜线雨丝 / 雾=三条横雾 / 太阳=小圆加光芒
            int cx = r.X + 13, cy = r.Y + r.Height / 2;
            using (Pen pen = new Pen(Color.FromArgb(on ? 240 : 150, ink), 1.5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (id == 1)
                {
                    g.DrawLine(pen, cx - 4, cy - 4, cx - 2, cy + 1);
                    g.DrawLine(pen, cx + 0, cy - 5, cx + 2, cy + 0);
                    g.DrawLine(pen, cx + 4, cy - 3, cx + 6, cy + 2);
                }
                else if (id == 2)
                {
                    g.DrawLine(pen, cx - 5, cy - 3, cx + 3, cy - 3);
                    g.DrawLine(pen, cx - 3, cy + 0, cx + 6, cy + 0);
                    g.DrawLine(pen, cx - 5, cy + 3, cx + 2, cy + 3);
                }
                else if (id == 3)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(on ? 240 : 150, ink)))
                        g.FillEllipse(b, cx - 3, cy - 3, 7, 7);
                    g.DrawLine(pen, cx + 0, cy - 7, cx + 0, cy - 6);
                    g.DrawLine(pen, cx + 0, cy + 5, cx + 0, cy + 6);
                    g.DrawLine(pen, cx - 7, cy + 0, cx - 6, cy + 0);
                    g.DrawLine(pen, cx + 6, cy + 0, cx + 7, cy + 0);
                }
                else
                {
                    // 风：三条被吹弯的线
                    g.DrawLine(pen, cx - 6, cy - 3, cx + 2, cy - 3);
                    g.DrawLine(pen, cx + 2, cy - 3, cx + 5, cy - 1);
                    g.DrawLine(pen, cx - 6, cy + 0, cx + 4, cy + 0);
                    g.DrawLine(pen, cx - 6, cy + 3, cx + 1, cy + 3);
                    g.DrawLine(pen, cx + 1, cy + 3, cx + 3, cy + 4);
                }
            }

            TextRenderer.DrawText(g, cap, Theme.CardTitle,
                new Rectangle(r.X + 21, r.Y - 1, r.Width - 27, r.Height),
                ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // 把 Motion 拆成「雨档 + 雾 + 太阳」，三个按钮共用
        private void ParseMotion(out int lv, out bool fog, out bool sun)
        {
            string m = Theme.Motion == null ? "none" : Theme.Motion;
            lv = Theme.RainLevel;
            fog = m.IndexOf("fog") >= 0;
            if (fog && Theme.FogLevel <= 0) Theme.FogLevel = 2;
            sun = m.IndexOf("sun") >= 0;
        }

        private static string Compose(int lv, bool fog, bool sun)
        {
            string s = lv > 0 ? "rain" + lv : "";
            if (fog) s = s.Length == 0 ? "fog" : s + "+fog";
            if (sun) s = s.Length == 0 ? "sun" : s + "+sun";
            return s.Length == 0 ? "none" : s;
        }

        // 真正落地：雨档 / 雾 / 太阳 任意组合，都只改动效，不动配色
        private void ApplyAmbience(int lv, bool fog, bool sun, bool rand, string what)
        {
            Theme.RainRandom = rand && lv > 0;
            Theme.MotionSet(Compose(lv, fog, sun));
            Weather.Reseed();
            Theme.Apply();
            ApplyGlassAlpha();
            SyncMotionTimer();
            _rainSwitchAt = Theme.RainRandom ? MotionSeconds + 10 + 26 * Weather.Rand01() : 1e9;
            Log(what);
            SaveSettings();
            Invalidate();
            if (_mini != null && !_mini.IsDisposed) _mini.Invalidate();
        }

        // 点一下换一档；本来没雨就直接开中雨，雾和太阳保持不变
        internal void CycleRainLevel()
        {
            int lv; bool fog, sun;
            ParseMotion(out lv, out fog, out sun);
            int pick;
            if (Theme.RainRandom) pick = 0;                     // 「随机」之后再点 = 关雨
            else if (lv <= 0) pick = 3;                          // 本来没雨，先给个中雨
            else if (lv >= 4) pick = 5;                          // 大雨之后是「随机」
            else pick = lv + 1;
            SetRainLevel(pick);
        }

        internal void SetRainLevel(int pick)   // 0 关 / 1 毛毛雨 / 2 小雨 / 3 中雨 / 4 大雨 / 5 随机
        {
            int lv; bool fog, sun;
            ParseMotion(out lv, out fog, out sun);
            bool rand = (pick >= 5);
            int nl = rand ? Weather.RandomLevel() : (pick < 0 ? 0 : pick);
            string what = nl <= 0
                ? "雨已关闭" + (fog ? "（雾还在）" : "") + (sun ? "（太阳还在）" : "")
                : "雨量已调为「" + (rand ? "随机（会自己变）" : NameOfLevel(nl)) + "」" + (fog ? " · 雾" : "") + (sun ? " · 太阳" : "");
            ApplyAmbience(nl, fog, sun, rand, what);
        }

        private static string NameOfLevel(int lv)
        {
            return lv == 4 ? "大雨" : lv == 3 ? "中雨" : lv == 2 ? "小雨" : lv == 1 ? "毛毛雨" : "关";
        }

        // 雾：点一下换一档 —— 关 → 薄雾 → 雾 → 浓雾 → 关，雨档与太阳不受影响
        internal void ToggleFog()
        {
            int lv; bool fog, sun;
            ParseMotion(out lv, out fog, out sun);
            int nl;
            if (!fog || Theme.FogLevel <= 0) nl = 1;
            else nl = Theme.FogLevel + 1;
            bool on = nl >= 1 && nl <= 3;
            Theme.FogLevel = on ? nl : 0;
            ApplyAmbience(lv, on, sun, Theme.RainRandom,
                on ? "雾已调为「" + Theme.FogNames[Theme.FogLevel] + "」" : "雾已关闭");
        }

        internal void ToggleSun()
        {
            int lv; bool fog, sun;
            ParseMotion(out lv, out fog, out sun);
            ApplyAmbience(lv, fog, !sun, Theme.RainRandom, !sun ? "太阳已打开" : "太阳已关闭");
        }

        // 风滑杆：中间 0 = 无风，左右两端 = 强风；拖到中间附近就吸回正中
        private void SetWindFromX(int x)
        {
            Rectangle tr = _rWindTrack;
            float v = (x - (tr.X + tr.Width / 2f)) / (tr.Width / 2f);
            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
            if (Math.Abs(v) < 0.06f) v = 0f;
            Theme.Wind = v;
            Invalidate(_cardOptions);
            if (_mini != null && !_mini.IsDisposed) _mini.Invalidate();
        }

        private void DrawWindowButtons(Graphics g)
        {
            // 关闭
            if (_hotWinBtn == 2)
                using (SolidBrush b = new SolidBrush(Color.FromArgb(60, 255, 90, 90)))
                    g.FillRectangle(b, _rWinClose);
            using (Pen pen = new Pen(_headIcon, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                int cx = _rWinClose.X + _rWinClose.Width / 2, cy = _rWinClose.Y + _rWinClose.Height / 2;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
            }

            // 最小化
            if (_hotWinBtn == 1)
                using (SolidBrush b = new SolidBrush(_headLight ? Color.FromArgb(26, 20, 24, 32) : Color.FromArgb(46, 255, 255, 255)))
                    g.FillRectangle(b, _rWinMin);
            using (Pen pen = new Pen(_headIcon, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                int cx = _rWinMin.X + _rWinMin.Width / 2, cy = _rWinMin.Y + _rWinMin.Height / 2 + 1;
                g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
            }
        }

        // ---------------- 标题条交互 ----------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragWind)
            {
                SetWindFromX(e.X);
                Cursor = Cursors.Hand;
                return;
            }
            int hot = 0;
            if (_rWinClose.Contains(e.Location)) hot = 2;
            else if (_rWinMin.Contains(e.Location)) hot = 1;
            if (hot != _hotWinBtn)
            {
                _hotWinBtn = hot;
                Invalidate(new Rectangle(0, 0, Width, HeaderH));
            }

            int hc = _rRain.Contains(e.Location) ? 1 : _rFog.Contains(e.Location) ? 2 : _rSun.Contains(e.Location) ? 3 : _rGlass.Contains(e.Location) ? 4 : 0;
            if (hc != _hotChip)
            {
                _hotChip = hc;
                Invalidate(new Rectangle(ClientSize.Width - 420, 38, 350, 36));
            }
            bool overWind = new Rectangle(_rWindTrack.X - 8, _rWindTrack.Y - 12, _rWindTrack.Width + 16, 30).Contains(e.Location);
            Cursor = (hot != 0 || hc != 0 || overWind) ? Cursors.Hand : Cursors.Default;

            int opt = -1;
            if (_optText1.Contains(e.Location)) opt = 0;
            else if (_optText2.Contains(e.Location)) opt = 1;
            else if (_optText3.Contains(e.Location)) opt = 2;
            if (opt != _hotOpt)
            {
                _hotOpt = opt;
                Invalidate(_cardOptions);
            }

            if (_dragSlider)
            {
                SetMiniOpacityFromX(e.X);
                Cursor = Cursors.Hand;
                return;
            }

            // 色板 / 滑杆的悬停反馈
            int sw = -1;
            float hoverDist = 100f;   // 10px 内高亮
            for (int i = 0; i < _swatches.Length; i++)
            {
                Rectangle r = _swatches[i];
                float dx = e.X - (r.X + r.Width / 2f);
                float dy = e.Y - (r.Y + r.Height / 2f);
                float d = dx * dx + dy * dy;
                if (d < hoverDist) { hoverDist = d; sw = i; }
            }
            bool sl = new Rectangle(_rTrack.X - 10, _rTrack.Y - 14, _rTrack.Width + 20, 36).Contains(e.Location);
            bool galHot = _rGallery.Contains(e.Location);
            if (sw != _hotSwatch || sl != _hotSlider || galHot != _hotGallery)
            {
                _hotSwatch = sw;
                _hotSlider = sl;
                _hotGallery = galHot;
                Invalidate(_cardLook);
            }

            Cursor = (e.Y < HeaderH && hot == 0) ? Cursors.SizeAll : (sw >= 0 || sl || galHot ? Cursors.Hand : Cursors.Default);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hotWinBtn != 0)
            {
                _hotWinBtn = 0;
                Invalidate(new Rectangle(0, 0, Width, HeaderH));
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_rWinClose.Contains(e.Location)) { Close(); return; }
            if (_rWinMin.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
            if (_rRain.Contains(e.Location)) { CycleRainLevel(); return; }   // 雨量：点一下换档
            if (_rFog.Contains(e.Location)) { ToggleFog(); return; }          // 雾：独立开关
            if (_rSun.Contains(e.Location)) { ToggleSun(); return; }          // 太阳：独立开关
            if (_rGlass.Contains(e.Location)) { SetGlassLevel((Theme.GlassLevel + 1) % 3); return; }   // 透明：关 → 淡透明 → 真透明 → 关
            if (new Rectangle(_rWindTrack.X - 8, _rWindTrack.Y - 12, _rWindTrack.Width + 16, 30).Contains(e.Location))
            {
                _dragWind = true;                                             // 风：按住拖，和鼠标模拟器一个手感
                SetWindFromX(e.X);
                return;
            }

            if (_optText1.Contains(e.Location))
            {
                _scanMode = !_scanMode;
                Invalidate(_cardOptions);
                Log(_scanMode ? "已切换为兼容模式（扫描码）" : "已切换为虚拟键模式");
                SaveSettings();
                return;
            }
            if (_optText2.Contains(e.Location))
            {
                _alwaysTop = !_alwaysTop;
                TopMost = _alwaysTop;
                Invalidate(_cardOptions);
                SaveSettings();
                return;
            }
            if (_optText3.Contains(e.Location))
            {
                SetGlassLevel((Theme.GlassLevel + 1) % 3);     // 关 → 淡透明 → 真透明 → 关
                return;
            }

            // 点「主色调 / 小窗色」切换色板编辑目标
            if (new Rectangle(_cardLook.X + 14, _cardLook.Y + 6, 88, 28).Contains(e.Location))
            {
                _editMini = !_editMini;
                SaveSettings();
                Invalidate(_cardLook);
                return;
            }

            // 色板：取最近的色块中心，避免小色块热区重叠时点错颜色
            if (_rGallery.Contains(e.Location))
            {
                OpenThemeGallery();
                return;
            }

            int hitSw = -1;
            float bestDist = 169f;   // 13px 内才算点中
            for (int i = 0; i < _swatches.Length; i++)
            {
                Rectangle r = _swatches[i];
                float dx = e.X - (r.X + r.Width / 2f);
                float dy = e.Y - (r.Y + r.Height / 2f);
                float d = dx * dx + dy * dy;
                if (d < bestDist) { bestDist = d; hitSw = i; }
            }
            if (hitSw >= 0)
            {
                if (hitSw >= MainPaletteCount)
                {
                    // 自定义格：已经存过自定义色、且当前不是它，就直接切回去（和色板色互不覆盖）；
                    // 已经停在自定义色上时再点一次，才打开调色盘换色
                    Color mine = _editMini ? _miniCustom : _customColor;
                    bool has = _editMini ? _hasMiniCustom : _hasCustom;
                    Color cur = _editMini ? _miniAccent : Theme.Accent1;
                    if (has && cur.ToArgb() != mine.ToArgb())
                    {
                        if (_editMini) SetMiniAccent(mine); else SetAccent(mine);
                    }
                    else PickCustomAccent();
                }
                else
                {
                    Color mate = Theme.SecondOf(hitSw);
                    if (_editMini) SetMiniAccent(Theme.Swatches[hitSw]);
                    else if (!mate.IsEmpty) SetAccent(Theme.Swatches[hitSw], mate);
                    else SetAccent(Theme.Swatches[hitSw]);
                }
                return;
            }
            // 滑杆
            if (new Rectangle(_rTrack.X - 10, _rTrack.Y - 14, _rTrack.Width + 20, 36).Contains(e.Location))
            {
                _dragSlider = true;
                Capture = true;
                SetMiniOpacityFromX(e.X);
                return;
            }

            if (e.Y < HeaderH) Native.DragWindow(Handle);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragWind)
            {
                _dragWind = false;
                Capture = false;
                // 不重新播种雨：风是连续的，松手时雨滴不该突然换一批位置（会看得见一跳）
                Log("风力「" + Theme.WindText + "」");
                SaveSettings();
                Invalidate(_cardOptions);
            }
            if (_dragSlider)
            {
                _dragSlider = false;
                Capture = false;
                SaveSettings();
            }
        }

        // 鼠标滚轮放在滑杆上：一格 0.02，想调多细都行，不用非得拖
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!new Rectangle(_rWindTrack.X - 8, _rWindTrack.Y - 14, _rWindTrack.Width + 16, 34).Contains(e.Location)) return;
            float v = Theme.Wind + (e.Delta > 0 ? 0.02f : -0.02f);
            if (v > 1f) v = 1f;
            if (v < -1f) v = -1f;
            if (Math.Abs(v) < 0.025f) v = 0f;
            if (v == Theme.Wind) return;
            Theme.Wind = v;
            SaveSettings();
            Invalidate(_cardOptions);
            if (_mini != null && !_mini.IsDisposed) _mini.Invalidate();
        }

        // ---------------- 日志与状态 ----------------

        private void Log(string text)
        {
            if (_txtLog.Lines.Length > 200) _txtLog.Clear();
            _txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
        }

        private void SetStatus(string text)
        {
            _pill.Text = text;
            if (text.Contains("运行中")) _pill.Tone = Theme.Green;
            else if (text.Contains("暂停") || text.Contains("倒计时") || text.Contains("秒后")) _pill.Tone = Theme.Orange;
            else if (text.Contains("停止") || text.Contains("完成")) _pill.Tone = Theme.Gray;
            else if (text.Contains("失败") || text.Contains("出错") || text.Contains("必须")) _pill.Tone = Theme.Red;
            else _pill.Tone = Theme.Blue;
        }

        // ---------------- 迷你小窗 ----------------

        /// <summary>还差多少次发完；0 次表示不限，返回 -1。</summary>
        private int RemainCount()
        {
            if (_pendingCount <= 0) return -1;
            int left = _pendingCount - _totalCount;
            return left < 0 ? 0 : left;
        }

        // 拖动结束：记住位置，下次唤出小窗还在这儿
        public void RememberMiniPos(Point p)
        {
            if (_miniPos == p) return;
            _miniPos = p;
            SaveSettings();
        }

        // 倒计时阶段还没开始发，剩余 = 本次总次数（续跑时减去已发过的）
        private int PendingRemain()
        {
            if (_pendingCount <= 0) return -1;
            int used = _resuming ? _baseCount : 0;
            int left = _pendingCount - used;
            return left < 0 ? 0 : left;
        }

        private void EnsureMini()
        {
            if (_mini == null || _mini.IsDisposed)
            {
                _mini = new MiniForm(this);
                if (!_miniPos.IsEmpty) _mini.Location = _miniPos;
                _mini.IdleOpacity = _miniOpacity;
                _mini.SetCount(_lastCount);
                _mini.SetState(StateForUi(), StateColor(), _engine.Running);
                _mini.SetCountdown(_pendingStart ? _remainSeconds : -1);
                _mini.SetRemain(RemainCount());
            }
        }

        public void ShowMini()
        {
            EnsureMini();
            if (_pendingStart)          // 倒计时中途切到小窗也要看到剩余秒数
            {
                _mini.SetState("即将开始", StateColor(), false);
                _mini.SetRemain(PendingRemain());
                _mini.SetCountdown(_remainSeconds);
            }
            if (!Visible)               // 大窗已经收起了，直接进小窗
            {
                ShowMiniNow();
                return;
            }
            if (_fadeOutTimer != null && _fadeOutTimer.Enabled) return;   // 正在收起，别叠加
            AnimateToMini();
        }

        private void ShowMiniNow()
        {
            _mini.ClampToScreen();
            _mini.Opacity = 0.0;        // 先透明再显示，避免弹出瞬间闪一帧实心
            _mini.Show();
            _mini.BringToFront();
            _mini.BeginEnter();
            Hide();
        }

        /// <summary>大窗淡出 + 微微上收，再把小窗弹出来。</summary>
        private void AnimateToMini()
        {
            if (_fadeOutTimer == null)
            {
                _fadeOutTimer = new WinTimer { Interval = 16 };
                _fadeOutTimer.Tick += FadeOutTick;
            }
            _fadeOutHome = Location;

            // 朝小窗的方向轻微漂移，让“收进小窗”有方向感
            Rectangle mb = _mini.Bounds;
            double dx = (mb.X + mb.Width / 2.0) - (Location.X + Width / 2.0);
            double dy = (mb.Y + mb.Height / 2.0) - (Location.Y + Height / 2.0);
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) { dx = 0; dy = 1; len = 1; }
            _fadeDx = dx / len * 26.0;
            _fadeDy = dy / len * 26.0;

            _fadeOutK = 0;
            _fadeOutTimer.Start();
        }

        private void FadeOutTick(object sender, EventArgs e)
        {
            _fadeOutK = Math.Min(1.0, _fadeOutK + 0.095);
            double k = _fadeOutK;
            Opacity = Math.Max(0.0, 1.0 - k);
            Location = new Point(_fadeOutHome.X + (int)Math.Round(_fadeDx * k),
                                 _fadeOutHome.Y + (int)Math.Round(_fadeDy * k));
            if (k >= 1.0)
            {
                _fadeOutTimer.Stop();
                Opacity = Theme.GlassAlpha;
                Location = _fadeOutHome;
                ShowMiniNow();
            }
        }

        public void RestoreFromMini()
        {
            if (_mini != null && !_mini.IsDisposed && _mini.Visible)
            {
                // 小窗先淡出，再让大窗淡入
                _mini.BeginExit(delegate { DoRestoreFromMini(); });

                // 兜底：小窗退场动画万一没回调，450ms 后强制把大窗拉回来
                if (_backFromMiniGuard == null)
                {
                    _backFromMiniGuard = new WinTimer { Interval = 450 };
                    _backFromMiniGuard.Tick += delegate
                    {
                        _backFromMiniGuard.Stop();
                        if (!Visible) DoRestoreFromMini();
                    };
                }
                _backFromMiniGuard.Start();
                return;
            }
            DoRestoreFromMini();
        }

        /// <summary>把大窗拉回屏幕内并显示；小窗若还留着就一并收起。</summary>
        private void DoRestoreFromMini()
        {
            if (_backFromMiniGuard != null) _backFromMiniGuard.Stop();
            if (_mini != null && !_mini.IsDisposed && _mini.Visible)
            {
                try { _mini.Hide(); } catch { }
            }
            Show();
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            ClampToWorkingArea();
            Activate();
            BringToFront();
            FadeIn();
        }

        /// <summary>窗口跑到屏幕外就拽回来，免得“点回来却看不到”。</summary>
        private void ClampToWorkingArea()
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int x = Location.X, y = Location.Y;
            if (x > wa.Right - 80) x = wa.Right - Width;
            if (y > wa.Bottom - 80) y = wa.Bottom - Height;
            if (x < wa.Left - Width + 80) x = wa.Left;
            if (y < wa.Top - 40) y = wa.Top;
            if (x != Location.X || y != Location.Y) Location = new Point(x, y);
        }

        // ---------------- 外观：颜色与透明度 ----------------

        /// <summary>换色时正在动画过渡，这里给出目标色，勾选/落盘都用它。</summary>
        private Color AccentTarget
        {
            get { return _colorT < 1.0 ? _colorTo : Theme.Accent1; }
        }

        /// <summary>色板当前在改哪一个窗的颜色。</summary>
        private Color EditTarget
        {
            get { return _editMini ? _miniAccent : AccentTarget; }
        }

        /// <summary>改小窗颜色：只动小窗，不碰主窗。</summary>
        private void SetMiniAccent(Color c)
        {
            _miniAccent = c;
            Theme.MiniAccent = c;
            if (_mini != null) { _mini.Invalidate(); }
            Log("小窗颜色已改为 #" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"));
            SaveSettings();
            Invalidate(_cardLook);
            if (_pill != null) Invalidate();
        }

        /// <summary>当前套用的主题槽位（古风搭配优先），主题专区里用它高亮。</summary>
        internal int CurrentThemeSlot
        {
            get
            {
                if (_pairIdx >= 0) return Theme.PairStart + _pairIdx;
                return SlotOf(Theme.Accent1);
            }
        }

        /// <summary>按槽位套用主题：古风格连辅色一起上。</summary>
        internal void ApplyThemeSlot(int slot)
        {
            Theme.MotionSet("none");       // 换回普通配色主题，动效关掉
            Theme.RainRandom = false;
            _rainSwitchAt = 1e9;
            Theme.Apply();                 // 卡片恢复不透明
            ApplyGlassAlpha();             // 整窗恢复不透明
            Color mate = Theme.SecondOf(slot);
            if (mate.IsEmpty) SetAccent(Theme.Swatches[slot]);
            else SetAccent(Theme.Swatches[slot], mate);
            SyncMotionTimer();
        }

        /// <summary>套用一套天气主题：颜色 + 背景动效一起上。</summary>
        internal void ApplyWeather(int k)
        {
            if (k < 0 || k >= Theme.WeatherNames.Length) return;
            string kind = Theme.WeatherKinds[k];
            Theme.RainRandom = (kind == "rain?");                  // 「随机雨」：这档随手挑，隔一阵再换
            if (kind == "rain?")
            {
                kind = "rain" + Weather.RandomLevel();             // 先随便落一档，运行中继续变
                if (Theme.Motion.IndexOf("fog") >= 0) kind = kind + "+fog";
                else if (Theme.Motion.IndexOf("sun") >= 0) kind = kind + "+sun";
            }
            Theme.MotionSet(kind);                    // 先定动效，配色推导时卡片才会带透明
            if (Theme.MotionOn("fog") && Theme.FogLevel <= 0) Theme.FogLevel = 2;   // 换到带雾的天气档，雾按中档开
            Weather.Reseed();                         // 换一套天气就换一场雨
            Theme.Apply();                            // 立刻按新动效重算（含整窗透明度）
            SetAccent(Theme.WeatherA[k], Theme.WeatherB[k]);
            _rainSwitchAt = Theme.RainRandom ? MotionSeconds + 10 + 26 * Weather.Rand01() : 1e9;
            SyncMotionTimer();
            ApplyGlassAlpha();
            Log("天气主题「" + Theme.WeatherNames[k] + "」已应用" +
                (Theme.RainLevel > 0 ? "（" + Theme.RainName + "）" : ""));
            Invalidate();
        }

        /// <summary>整窗透明度分级：0 关 / 1 淡透明 / 2 真透明。</summary>
        private void SetGlassLevel(int lv)
        {
            if (lv < 0) lv = 0;
            if (lv > 2) lv = 2;
            Theme.GlassLevel = lv;
            Theme.Clear = lv > 0;
            Theme.Apply();
            ApplyGlassAlpha();
            Invalidate();
            if (_mini != null && !_mini.IsDisposed) _mini.Invalidate();
            Log(lv == 0 ? "整窗透明已关闭" : (lv == 1 ? "淡透明：像隔着一层磨砂玻璃" : "真透明：底色和卡片都让开了"));
            SaveSettings();
        }

        /// <summary>按当前主题调整整窗不透明度（「透明」主题降到 0.80，能看见后面的窗口）。
        /// 正在淡入淡出的那一下先不动，免得跟动画抢。</summary>
        private void ApplyGlassAlpha()
        {
            bool fading = (_fadeTimer != null && _fadeTimer.Enabled)
                       || (_restoreTimer != null && _restoreTimer.Enabled)
                       || (_fadeOutTimer != null && _fadeOutTimer.Enabled) || _exitFading;
            if (fading) return;
            double g = Theme.GlassAlpha;
            if (Math.Abs(Opacity - g) > 0.005) Opacity = g;
        }

        /// <summary>当前动效已经跑了多少秒（主窗小窗共用同一个时间轴）。</summary>
        internal double MotionSeconds { get { return (DateTime.Now - _motionStart).TotalSeconds; } }

        /// <summary>按当前主题决定动效定时器开还是关。</summary>
        private void SyncMotionTimer()
        {
            bool on = Theme.Motion != "none";
            if (on)
            {
                if (_motionTimer == null)
                {
                    _motionTimer = new WinTimer { Interval = 66 };   // 约 15 帧，够顺，不烧 CPU
                    _motionTimer.Tick += MotionTick;
                }
                if (!_motionTimer.Enabled)
                {
                    _motionStart = DateTime.Now;
                    _rainSwitchAt = Theme.RainRandom ? 10 + 26 * Weather.Rand01() : 1e9;   // 随机雨：开机后开始自己变
                    _motionTimer.Start();
                }
            }
            else if (_motionTimer != null && _motionTimer.Enabled)
            {
                _motionTimer.Stop();
            }
            if (_mini != null && !_mini.IsDisposed) _mini.Invalidate();
        }

        private void MotionTick(object sender, EventArgs e)
        {
            // 「随机雨」：隔一阵自己换档（毛毛雨 → 大雨随时可能变），雾和太阳原样保留
            if (Theme.RainRandom && MotionSeconds > _rainSwitchAt)
            {
                int lv; bool fog, sun;
                ParseMotion(out lv, out fog, out sun);
                Theme.MotionSet(Compose(Weather.RandomLevel(), fog, sun));
                _rainSwitchAt = MotionSeconds + 10 + 26 * Weather.Rand01();
                Theme.Apply();
            }
            if (Visible && WindowState != FormWindowState.Minimized) Invalidate();
            if (_mini != null && !_mini.IsDisposed && _mini.Visible) _mini.Invalidate();
        }

        /// <summary>打开主题专区（一屏看全部主题）。</summary>
        private void OpenThemeGallery()
        {
            Point p = PointToScreen(new Point(0, 0));
            using (ThemeGalleryForm gal = new ThemeGalleryForm(this))
            {
                gal.StartPosition = FormStartPosition.Manual;
                gal.Location = new Point(p.X + (Width - gal.Width) / 2, p.Y + 40);
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                if (gal.Location.Y + gal.Height > wa.Bottom - 8)
                    gal.Location = new Point(gal.Location.X, Math.Max(wa.Top + 8, wa.Bottom - 8 - gal.Height));
                if (gal.Location.X < wa.Left + 8) gal.Location = new Point(wa.Left + 8, gal.Location.Y);
                gal.ShowDialog(this);
            }
            Invalidate();
        }

        private void SetAccent(Color c)
        {
            SetAccent(c, Color.Empty);
        }

        /// <summary>换主题：c 是主色，c2 是辅色（古风双色搭配用；留空则按主色自动派生辅色）。</summary>
        private void SetAccent(Color c, Color c2)
        {
            if (c2.IsEmpty) c2 = Gfx.Shift(c, 26f, 0.05f);
            if (c.ToArgb() == Theme.Accent1.ToArgb() && c2.ToArgb() == Theme.Accent2.ToArgb() && _colorT >= 1.0) return;   // 点的就是当前色

            if (_colorTimer == null)
            {
                _colorTimer = new WinTimer { Interval = 10 };   // 30 帧 × 10ms ≈ 300ms 过渡
                _colorTimer.Tick += ColorTick;
            }
            _colorFrom = (Color)Theme.Accent1;
            _colorTo = c;
            _colorFrom2 = (Color)Theme.Accent2;
            _colorTo2 = c2;
            _pairIdx = IndexOfPair(c, c2);
            _colorT = 0.0;
            _colorTimer.Start();

            if (_pairIdx >= 0)
                Log("古风主题「" + Theme.SwatchNames[Theme.PairStart + _pairIdx] + "」已应用 " + Hex(c) + " / " + Hex(c2));
            else
                Log("主题已改为 " + Hex(c));
            SaveSettings();
        }

        /// <summary>主+辅两色若正好是一套古风搭配，返回它的序号；否则 -1。</summary>
        private static int IndexOfPair(Color c, Color c2)
        {
            for (int k = 0; k < Theme.PairSecond.Length; k++)
                if (Theme.Swatches[Theme.PairStart + k].ToArgb() == c.ToArgb()
                    && Theme.PairSecond[k].ToArgb() == c2.ToArgb()) return k;
            return -1;
        }

        private static string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        /// <summary>换色过渡，固定 30 帧：1/30 … 30/30。</summary>
        private void ColorTick(object sender, EventArgs e)
        {
            _colorT += 1.0 / 30.0;                  // 固定 30 帧走完
            bool last = _colorT >= 0.999;
            Theme.SetAccent(last ? _colorTo : Gfx.Mix(_colorFrom, _colorTo, (float)_colorT));
            if (!_colorTo2.IsEmpty)
            {
                // 古风搭配：辅色也一起过渡，标题条渐变 / 光晕 / 滑杆跟着走
                Theme.Accent2 = last ? _colorTo2 : Gfx.Mix(_colorFrom2, _colorTo2, (float)_colorT);
            }

            Color btn1, btn2;
            Theme.HeadPair(out btn1, out btn2);
            _btnToggle.Fill1 = btn1;
            _btnToggle.Fill2 = btn2;
            _btnToggle.TextColor = Theme.OnAccent();
            _btnToggle.Invalidate();
            ApplyControlTheme();
            Invalidate();
            if (_mini != null && !_mini.IsDisposed) _mini.Invalidate();

            if (last) { _colorTimer.Stop(); ApplyGlassAlpha(); }
        }

        /// <summary>颜色反转：把当前主色的 RGB 取反，点一次翻一次。</summary>
        private void InvertAccent()
        {
            Color c = Theme.Accent1;
            Color inv = Color.FromArgb(255 - c.R, 255 - c.G, 255 - c.B);
            // 个别极深色反相后会黑得发闷，往亮里提一档保证能用
            double lum = (0.299 * inv.R + 0.587 * inv.G + 0.114 * inv.B) / 255.0;
            if (lum < 0.14) inv = Gfx.Lift(inv, 0.34f);

            SetAccent(inv);
            SetStatus("主题已反转 —— #" + inv.R.ToString("X2") + inv.G.ToString("X2") + inv.B.ToString("X2"));
        }

        /// <summary>模态框的 owner：小窗开着就以小窗为准，免得主窗隐藏时对话框飘到屏幕角落。</summary>
        private IWin32Window DialogOwner
        {
            get
            {
                if (_mini != null && !_mini.IsDisposed && _mini.Visible) return _mini;
                return this;
            }
        }

        /// <summary>把弹出的取色面板放到小窗（或主窗）旁边，并保证整个落在屏幕内。</summary>
        private void PlaceNear(Form dlg, Rectangle anchor)
        {
            Rectangle wa = Screen.FromRectangle(anchor).WorkingArea;
            int x = anchor.X + anchor.Width / 2 - dlg.Width / 2;
            int y = anchor.Y - dlg.Height - 10;
            if (y < wa.Top + 8) y = anchor.Bottom + 10;
            if (y + dlg.Height > wa.Bottom - 8) y = Math.Max(wa.Top + 8, wa.Bottom - dlg.Height - 8);
            if (x < wa.Left + 8) x = wa.Left + 8;
            if (x + dlg.Width > wa.Right - 8) x = wa.Right - dlg.Width - 8;
            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Location = new Point(x, y);
        }

        /// <summary>从小窗上直接调小窗颜色。</summary>
        internal void PickMiniColor()
        {
            Rectangle anchor = (_mini != null && !_mini.IsDisposed && _mini.Visible) ? _mini.Bounds : Bounds;
            using (SwatchPickerForm dlg = new SwatchPickerForm(_miniAccent))
            {
                if (TopMost) dlg.TopMost = true;
                PlaceNear(dlg, anchor);
                DialogResult r = dlg.ShowDialog(DialogOwner);
                if (r == DialogResult.OK)
                {
                    _miniCustom = dlg.SelectedColor;
                    _hasMiniCustom = true;
                    SetMiniAccent(dlg.SelectedColor);
                }
                else if (r == DialogResult.Retry)
                {
                    bool old = _editMini;
                    _editMini = true;
                    try { PickCustomAccent(); }
                    finally { _editMini = old; }
                }
            }
        }

        private void PickCustomAccent()
        {
            Color start = _editMini ? _miniAccent : Theme.Accent1;
            Rectangle anchor = (_mini != null && !_mini.IsDisposed && _mini.Visible) ? _mini.Bounds : Bounds;
            using (SelfColorPickerForm dlg = new SelfColorPickerForm(start, false))
            {
                if (TopMost) dlg.TopMost = true;
                PlaceNear(dlg, anchor);
                if (dlg.ShowDialog(DialogOwner) == DialogResult.OK)
                {
                    if (_editMini)
                    {
                        _miniCustom = dlg.SelectedColor;
                        _hasMiniCustom = true;
                        SetMiniAccent(dlg.SelectedColor);
                    }
                    else
                    {
                        _customColor = dlg.SelectedColor;
                        _hasCustom = true;
                        SetAccent(dlg.SelectedColor);
                    }
                }
            }
        }

        private void SetMiniOpacityFromX(int x)
        {
            double k = (x - _rTrack.X) / (double)_rTrack.Width;
            if (k < 0) k = 0;
            if (k > 1) k = 1;
            double v = Math.Round(0.55 + 0.45 * k, 2);
            if (Math.Abs(v - _miniOpacity) < 0.005) return;
            ApplyMiniOpacity(v, false);
        }

        /// <summary>拖滑杆或直接填数字都走这里；fromBox 为 true 表示来自输入框。</summary>
        private void ApplyMiniOpacity(double v, bool fromBox)
        {
            if (v > 1.0) v = 1.0;
            if (v < 0.55) v = 0.55;
            _miniOpacity = v;

            if (_mini != null && !_mini.IsDisposed)
            {
                _mini.IdleOpacity = v;
                _mini.RefreshOpacity();
            }

            // 两边互相同步，避免来回触发
            _syncingOpacity = true;
            if (_numOpacity != null) _numOpacity.Value = (decimal)v;
            _syncingOpacity = false;

            if (fromBox) SaveSettings();
            Invalidate(_cardLook);
        }

        /// <summary>输入框里改数字：0.55–1.00，超过 1 按 1 处理。</summary>
        private void ApplyOpacityFromBox()
        {
            if (_syncingOpacity || _numOpacity == null) return;
            double v;
            if (!double.TryParse(_numOpacity.Text.Replace(",", "."), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out v)) return;      // 输到一半（如 "0."）先不管

            bool clamp = false;
            if (v > 1.0) { v = 1.0; clamp = true; }
            if (v < 0.55) { v = 0.55; clamp = true; }

            if (Math.Abs(v - _miniOpacity) < 0.0005 && !clamp) return;
            ApplyMiniOpacity(v, true);

            if (clamp)      // 只有真的越界时才回写规范化后的数字，正常输入不打断
            {
                _syncingOpacity = true;
                _numOpacity.Value = (decimal)v;
                _syncingOpacity = false;
            }
        }

        // ---------------- 设置持久化 ----------------

        private static string SettingsPath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "空格键模拟器");
            try { Directory.CreateDirectory(dir); }
            catch { }
            return Path.Combine(dir, "settings.txt");
        }

        private void LoadSettings()
        {
            try
            {
                string path = SettingsPath();
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "accent")
                    {
                        try { Theme.SetAccent(ColorTranslator.FromHtml(v)); }
                        catch { }
                    }
                    else if (k == "accent2")
                    {
                        try
                        {
                            Color a2 = ColorTranslator.FromHtml(v);
                            Theme.Accent2 = Color.FromArgb(a2.R, a2.G, a2.B);
                            _pairIdx = IndexOfPair(Theme.Accent1, Theme.Accent2);
                        }
                        catch { }
                    }
                    else if (k == "miniAccent")
                    {
                        try { _miniAccent = ColorTranslator.FromHtml(v); Theme.MiniAccent = _miniAccent; _miniAccentSet = true; }
                        catch { }
                    }
                    else if (k == "miniCustom")
                    {
                        try
                        {
                            Color mc = ColorTranslator.FromHtml(v);
                            _miniCustom = Color.FromArgb(mc.R, mc.G, mc.B);
                            _hasMiniCustom = true;
                        }
                        catch { }
                    }
                    else if (k == "editMini") _editMini = (v == "1");
                    else if (k == "miniOpacity")
                    {
                        double d;
                        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                            _miniOpacity = Math.Max(0.55, Math.Min(1.0, d));
                    }
                    else if (k == "custom")
                    {
                        try
                        {
                            Color cc = ColorTranslator.FromHtml(v);
                            _customColor = Color.FromArgb(cc.R, cc.G, cc.B);
                            _hasCustom = true;
                        }
                        catch { }
                    }
                    else if (k == "motion")
                    {
                        Theme.MotionSet(v);
                        if (v == "clear") { Theme.Clear = true; Theme.MotionSet("none"); }   // 老版本的「透明」主题转成开关
                    }
                    else if (k == "glass")
                    {
                        int gl = 0;
                        if (!int.TryParse(v, out gl)) gl = (v == "1" || v == "true") ? 1 : 0;
                        if (gl < 0) gl = 0;
                        if (gl > 2) gl = 2;
                        Theme.GlassLevel = gl; Theme.Clear = gl > 0;
                    }
                    else if (k == "rand") Theme.RainRandom = (v == "1");
                    else if (k == "wind")
                    {
                        float wv;
                        if (v.IndexOf('.') >= 0)   // 新版：-1…0…+1 的连续值
                        {
                            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out wv))
                            {
                                if (wv < -1f) wv = -1f;
                                if (wv > 1f) wv = 1f;
                                Theme.Wind = wv;
                            }
                        }
                        else                       // 老版本的 0/1/2/3 四档，换成新刻度，别让老设置读成大狂风
                        {
                            int ow;
                            if (int.TryParse(v, out ow))
                            {
                                float[] old = { 0f, 0.35f, 0.65f, 0.90f };
                                if (ow < 0) ow = 0;
                                if (ow > 3) ow = 3;
                                Theme.Wind = old[ow];
                            }
                        }
                    }
                    else if (k == "fog") { int fv; if (int.TryParse(v, out fv)) { if (fv < 0) fv = 0; if (fv > 3) fv = 3; Theme.FogLevel = fv; } }
                    else if (k == "scan") _scanMode = (v == "1");
                    else if (k == "miniPos")
                    {
                        string[] xy = v.Split(',');
                        int px, py;
                        if (xy.Length == 2 && int.TryParse(xy[0].Trim(), out px)
                            && int.TryParse(xy[1].Trim(), out py))
                            _miniPos = new Point(px, py);
                    }
                    else if (k == "top")
                    {
                        _alwaysTop = (v == "1");
                        TopMost = _alwaysTop;
                    }
                }
            }
            catch { }
        }

        private void SaveSettings()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                Color accentToSave = AccentTarget;
                sb.AppendLine("accent=" + ColorTranslator.ToHtml(Color.FromArgb(accentToSave.R, accentToSave.G, accentToSave.B)));
                Color accent2ToSave = _colorT < 1.0 && !_colorTo2.IsEmpty ? _colorTo2 : Theme.Accent2;
                sb.AppendLine("accent2=" + ColorTranslator.ToHtml(Color.FromArgb(accent2ToSave.R, accent2ToSave.G, accent2ToSave.B)));
                if (_pairIdx >= 0) sb.AppendLine("pair=" + _pairIdx);
                if (Theme.Motion != "none") sb.AppendLine("motion=" + Theme.Motion);
                if (Theme.RainRandom) sb.AppendLine("rand=1");
            sb.AppendLine("wind=" + Theme.Wind.ToString("0.000", CultureInfo.InvariantCulture));
            sb.AppendLine("fog=" + Theme.FogLevel);
                if (Theme.GlassLevel > 0) sb.AppendLine("glass=" + Theme.GlassLevel);
                if (_hasCustom)
                    sb.AppendLine("custom=" + ColorTranslator.ToHtml(Color.FromArgb(_customColor.R, _customColor.G, _customColor.B)));
                sb.AppendLine("miniOpacity=" + _miniOpacity.ToString("0.00", CultureInfo.InvariantCulture));
                sb.AppendLine("miniAccent=" + ColorTranslator.ToHtml(Color.FromArgb(_miniAccent.R, _miniAccent.G, _miniAccent.B)));
                if (_hasMiniCustom)
                    sb.AppendLine("miniCustom=" + ColorTranslator.ToHtml(Color.FromArgb(_miniCustom.R, _miniCustom.G, _miniCustom.B)));
                sb.AppendLine("editMini=" + (_editMini ? "1" : "0"));
                if (!_miniPos.IsEmpty) sb.AppendLine("miniPos=" + _miniPos.X + "," + _miniPos.Y);
                sb.AppendLine("scan=" + (_scanMode ? "1" : "0"));
                sb.AppendLine("top=" + (_alwaysTop ? "1" : "0"));
                File.WriteAllText(SettingsPath(), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ---------------- 大窗淡入 ----------------

        /// <summary>从任务栏还原：0.30 → 1.00，10 帧 × 14ms ≈ 140ms。</summary>
        private void PlayRestoreFade()
        {
            if (_fadeTimer != null) _fadeTimer.Stop();
            Opacity = 0.30;
            if (_restoreTimer == null)
            {
                _restoreTimer = new WinTimer { Interval = 14 };
                _restoreTimer.Tick += delegate
                {
                    double next = Opacity + 0.07;
                    if (next >= Theme.GlassAlpha) { Opacity = Theme.GlassAlpha; _restoreTimer.Stop(); }
                    else Opacity = next;
                };
            }
            _restoreTimer.Start();
        }

        private void FadeIn()
        {
            if (_fadeTimer == null)
            {
                _fadeTimer = new WinTimer { Interval = 16 };
                _fadeTimer.Tick += delegate
                {
                    Opacity = Math.Min(Theme.GlassAlpha, Opacity + 0.10);
                    if (Opacity >= Theme.GlassAlpha - 0.001) _fadeTimer.Stop();
                };
            }
            Opacity = 0.0;
            _fadeTimer.Start();
        }

        public void StopNow()
        {
            StopRun("手动停止");
        }

        private string StateForUi()
        {
            if (_engine.Running) return "运行中";
            if (_pendingStart) return "即将开始";
            if (_totalCount > 0 || _accumSeconds > 0) return "已暂停";
            return "待机";
        }

        private Color StateColor()
        {
            if (_engine.Running) return Color.FromArgb(74, 222, 128);
            if (_pendingStart) return Color.FromArgb(250, 204, 21);
            if (_totalCount == 0 && _accumSeconds == 0) return Color.FromArgb(150, 155, 165);
            return Color.FromArgb(251, 146, 60);
        }

        // ---------------- 核心操作 ----------------

        private void DoOnce()
        {
            if (_engine.Running) return;
            try
            {
                bool ok = Native.SendSpace((int)_numHold.Value, _scanMode);
                SetStatus(ok ? "已发送一次空格" : "发送失败（可能被安全软件拦截）");
                Log("单次发送 " + (ok ? "成功" : "失败"));
            }
            catch (Exception ex)
            {
                SetStatus("出错：" + ex.Message);
            }
        }

        public void Toggle()
        {
            if (_engine.Running)
            {
                StopRun("已暂停");
                return;
            }
            if (_pendingStart) return;
            BeginStart();
        }

        private void BeginStart()
        {
            // 输入框平时只在失焦/回车时把文字转成数值，这里先收一遍，
            // 免得改完数字直接按 F8 还按旧值跑
            _numInterval.Commit();
            _numHold.Commit();
            _numCount.Commit();
            _numDelay.Commit();
            _numDuration.Commit();

            double interval = (double)_numInterval.Value;
            int hold = (int)_numHold.Value;
            int count = (int)_numCount.Value;
            bool scan = _scanMode;
            int delay = (int)_numDelay.Value;
            double duration = (double)_numDuration.Value * 60.0;   // 界面填分钟，内部按秒算

            if (interval <= 0)
            {
                SetStatus("间隔必须大于 0");
                return;
            }

            _pendingIntervalMs = interval * 1000.0;
            _pendingHold = hold;
            _pendingCount = count;
            _pendingScan = scan;
            _pendingDuration = duration;
            _btnOnce.Enabled = false;

            // 上一轮限时已经跑满 → 这次按全新一轮算，不然会一发就停
            if (duration > 0 && !_engine.Running && !_resuming && _accumSeconds >= duration)
            {
                _accumSeconds = 0;
                _totalCount = 0;
                _baseCount = 0;
            }

            if (delay <= 0)
            {
                Launch();
                return;
            }

            _pendingStart = true;
            _remainSeconds = delay;
            _btnToggle.Text = "取消（F8）";
            SetStatus(_remainSeconds + " 秒后开始，请切到目标窗口…");
            if (_mini != null && !_mini.IsDisposed)
            {
                _mini.SetState("即将开始", StateColor(), false);
                _mini.SetRemain(PendingRemain());   // 倒计时阶段也要显示“还要发几次”
                _mini.SetCountdown(_remainSeconds);
            }
            _countdownTimer.Start();
        }

        private void CountdownTick(object sender, EventArgs e)
        {
            _remainSeconds--;
            if (_remainSeconds > 0)
            {
                SetStatus(_remainSeconds + " 秒后开始，请切到目标窗口…");
                if (_mini != null && !_mini.IsDisposed) _mini.SetCountdown(_remainSeconds);
                return;
            }
            _countdownTimer.Stop();
            Launch();
        }

        private void Launch()
        {
            _pendingStart = false;
            _lastCount = 0;
            if (_resuming)
            {
                _baseCount = _totalCount;
            }
            else
            {
                _baseCount = 0;
                _totalCount = 0;
                _accumSeconds = 0;
            }
            _segStart = DateTime.Now;

            // 限时按“累计敲满”算：续跑时把剩余时长交给引擎，暂停过的时间不计
            double dur = 0;
            if (_pendingDuration > 0) dur = Math.Max(0.5, _pendingDuration - _accumSeconds);
            _engine.Start(_pendingIntervalMs, _pendingHold, _pendingCount, _pendingScan, dur);
            _btnToggle.Text = "暂停（F8）";
            string limitTxt = _pendingCount > 0 ? "共 " + _pendingCount + " 次" : "无限循环";
            if (_pendingDuration > 0) limitTxt += "，限时 " + Engine.FmtSpan(_pendingDuration);
            SetStatus("运行中：" + limitTxt);
            Log(string.Format("{0}模拟，间隔 {1:0.##} 秒，按住 {2} 毫秒{3}{4}",
                _resuming ? "继续" : "开始", _pendingIntervalMs / 1000.0, _pendingHold,
                _pendingScan ? "，扫描码模式" : "，虚拟键模式",
                _pendingDuration > 0 ? "，限时 " + Engine.FmtSpan(_pendingDuration) : ""));

            if (_mini != null && !_mini.IsDisposed)
            {
                _mini.SetCountdown(-1);
                _mini.SetCount(_totalCount);
                _mini.SetRemain(RemainCount());
                _mini.SetState("运行中", Color.FromArgb(74, 222, 128), true);
            }
        }

        private void StopRun(string reason)
        {
            _countdownTimer.Stop();
            bool wasRunning = _engine.Running;
            bool wasPendingOrRunning = _pendingStart || wasRunning;
            _pendingStart = false;
            if (wasRunning) _accumSeconds += (DateTime.Now - _segStart).TotalSeconds;

            _engine.Stop(reason);
            if (wasPendingOrRunning) ResetUi();

            bool finished = Engine.IsDone(reason) || reason.Contains("停止");
            _resuming = !finished;
            ApplyMiniState(reason);
        }

        private void ApplyMiniState(string reason)
        {
            if (_mini == null || _mini.IsDisposed) return;
            _mini.SetCountdown(-1);
            bool done = Engine.IsDone(reason);
            bool stopped = !done && reason.Contains("停止");
            string text = done ? "已完成" : (stopped ? "已停止" : "已暂停");
            Color color = done ? Color.FromArgb(96, 165, 250)
                        : (stopped ? Color.FromArgb(148, 163, 184) : Color.FromArgb(251, 146, 60));
            _mini.SetCount(_totalCount);
            _mini.SetRemain(RemainCount());
            _mini.SetState(text, color, false);
        }

        private void OnTicked(int n)
        {
            if (IsDisposed) return;
            if (n == _lastCount) return;
            _lastCount = n;
            _totalCount = _baseCount + n;
            BeginInvoke((MethodInvoker)delegate
            {
                SetStatus("运行中 —— 已发送 " + _totalCount + " 次" + LimitLeftText());
                if (_mini != null && !_mini.IsDisposed)
                {
                    _mini.SetCount(_totalCount);
                    _mini.SetRemain(RemainCount());
                }
            });
        }

        private void OnStopped(string reason)
        {
            if (IsDisposed) return;
            BeginInvoke((MethodInvoker)delegate
            {
                ResetUi();
                string why = reason;
                if (why.StartsWith("已跑满") && _pendingDuration > 0) why = "已跑满 " + Engine.FmtSpan(_pendingDuration);
                bool finished = Engine.IsDone(reason) || why.Contains("停止");
                SetStatus((finished ? "已停止（" : "已暂停（") + why + "）");
                Log(finished ? "停止：" + why : "暂停：" + why);
                ApplyMiniState(why);
            });
        }

        /// <summary>限时模式下离到点还剩几秒；不限时返回 -1（小窗据此决定显不显示）。</summary>
        internal int LimitLeftSec
        {
            get
            {
                if (_pendingDuration <= 0) return -1;
                double used = _accumSeconds;
                if (_engine.Running) used += (DateTime.Now - _segStart).TotalSeconds;
                double left = _pendingDuration - used;
                if (left < 0) left = 0;
                return (int)Math.Ceiling(left);
            }
        }

        /// <summary>限时模式下状态栏的剩余时间后缀，未限时返回空串。</summary>
        private string LimitLeftText()
        {
            if (_pendingDuration <= 0) return "";
            int s = LimitLeftSec;
            if (s < 0) s = 0;
            if (s >= 60) return s % 60 == 0 ? "，还剩 " + (s / 60) + " 分钟" : "，还剩 " + (s / 60) + " 分 " + (s % 60) + " 秒";
            return "，还剩 " + s + " 秒";
        }

        private void ResetUi()
        {
            _btnToggle.Text = "开始（F8）";
            _btnOnce.Enabled = true;
        }

        private void HotkeyTick(object sender, EventArgs e)
        {
            bool f8 = Native.IsDown(Native.VK_F8);
            if (f8 && !_f8Held) Toggle();
            _f8Held = f8;

            bool f9 = Native.IsDown(Native.VK_F9);
            if (f9 && !_f9Held && (_engine.Running || _pendingStart)) StopRun("F9 紧急停止");
            _f9Held = f9;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool created;
            using (Mutex mutex = new Mutex(true, "SpaceSimulator_SingleInstance_B7C1", out created))
            {
                if (!created)
                {
                    MessageBox.Show("空格键模拟器已经在运行了。", "提示",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                try { Native.SetProcessDPIAware(); }
                catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm form = new MainForm();
                form.Shown += delegate { PushToFront(form); };
                Application.Run(form);
            }
        }

        // 启动时把窗口提到最前面：抖音全屏在前台时窗口会落在它后面，看着像没打开
        private static void PushToFront(Form form)
        {
            try
            {
                form.Activate();
                form.TopMost = true;
                form.TopMost = false;
                form.Activate();
                form.BringToFront();
            }
            catch { }
        }
    }
}
