using System;
using System.Collections.Generic;
using VpProj.Ui.Design;

namespace VpProj.Ui.Core
{
    /// <summary>
    /// 输入事件：由系统窗口把键盘、指针、滚轮翻译成本结构后交给页面。
    /// 页面只认这些事件，不直接读平台输入 API，因此同一套交互规则在两端行为相同。
    /// </summary>
    public sealed class InputEvent
    {
        public InputEventKind Kind { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double DeltaX { get; set; }
        public double DeltaY { get; set; }
        public string Key { get; set; }
        /// <summary>Ctrl（Windows）或 Command（macOS）；两端映射到同一语义键。</summary>
        public bool PrimaryModifier { get; set; }
        public bool Shift { get; set; }
        /// <summary>Alt（Windows）/ Option（macOS）。</summary>
        public bool Alt { get; set; }
        /// <summary>指针按键：0 左键、1 右键、2 中键。</summary>
        public int Button { get; set; }
        /// <summary>光标所在的逻辑焦点键（如 “objects:12”），供页面在键盘事件里定位。</summary>
        public string FocusKey { get; set; }
        /// <summary>是否由键盘触发（按钮按 Enter/Space）。</summary>
        public bool FromKeyboard { get; set; }

        /// <summary>事件时间戳（毫秒），由系统层按单调时钟填写；双击与动画计时使用同一时基。</summary>
        public double Time { get; set; }

        /// <summary>指针双击（系统层按平台双击间隔归一后直接给出，无需页面自行计时）。</summary>
        public bool IsDoubleClick { get; set; }

        public static InputEvent Down(double x, double y, string focusKey = null) =>
            new InputEvent { Kind = InputEventKind.PointerDown, X = x, Y = y, FocusKey = focusKey };

        public static InputEvent Move(double x, double y) =>
            new InputEvent { Kind = InputEventKind.PointerMove, X = x, Y = y };

        public static InputEvent Up(double x, double y) =>
            new InputEvent { Kind = InputEventKind.PointerUp, X = x, Y = y };

        public static InputEvent RightDown(double x, double y) =>
            new InputEvent { Kind = InputEventKind.PointerDown, X = x, Y = y, Button = 1 };

        public static InputEvent RightUp(double x, double y) =>
            new InputEvent { Kind = InputEventKind.PointerUp, X = x, Y = y, Button = 1 };

        public static InputEvent Scroll(double x, double y, double dy) =>
            new InputEvent { Kind = InputEventKind.Scroll, X = x, Y = y, DeltaY = dy };

        public static InputEvent KeyPress(string key, bool primary = false, bool shift = false) =>
            new InputEvent { Kind = InputEventKind.Key, Key = key, PrimaryModifier = primary, Shift = shift };
    }

    /// <summary>
    /// 系统剪贴板：文字可读可写，图片只读。由窗口层在启动时接上；没有接上时（自检、无桌面）文字读写都落在
    /// 进程内的一份缓冲上、图片视为没有，页面逻辑不需要区分两种情况。
    /// </summary>
    public static class SystemClipboard
    {
        private static string _local = string.Empty;
        public static Func<string> Reader { get; set; }
        public static Action<string> Writer { get; set; }

        /// <summary>剪贴板里现在有没有图片（截图、别的程序复制的图片、复制的图片文件）。要便宜：界面每帧都会问。</summary>
        public static Func<bool> ImageProbe { get; set; }

        /// <summary>取剪贴板里的图片，返回图片文件的字节（PNG / JPEG / GIF / BMP）；没有图片返回 null。</summary>
        public static Func<byte[]> ImageReader { get; set; }

        public static bool HasImage
        {
            get
            {
                try { return ImageProbe != null && ImageProbe(); }
                catch (Exception) { return false; }
            }
        }

        public static byte[] Image
        {
            get
            {
                try { return ImageReader?.Invoke(); }
                catch (Exception) { return null; }
            }
        }

        public static string Text
        {
            get
            {
                try { return (Reader != null ? Reader() : _local) ?? string.Empty; }
                catch (Exception) { return _local ?? string.Empty; }
            }
            set
            {
                _local = value ?? string.Empty;
                try { Writer?.Invoke(_local); }
                catch (Exception) { /* 剪贴板被别的程序占用：进程内缓冲仍然可用 */ }
            }
        }
    }

    /// <summary>指针形状（页面按悬停区域给出语义名，窗口层映射到系统光标）。</summary>
    public static class Cursors
    {
        public const string Arrow = "arrow";
        public const string IBeam = "ibeam";
        public const string Cross = "cross";
        public const string Move = "move";
        public const string SizeNWSE = "nwse";
        public const string SizeNESW = "nesw";
        public const string SizeWE = "we";
        public const string SizeNS = "ns";
        public const string Hand = "hand";
    }

    public enum InputEventKind
    {
        PointerDown = 1,
        PointerMove = 2,
        PointerUp = 3,
        Scroll = 4,
        Key = 5,
        PointerLeave = 6,
    }

    /// <summary>
    /// 一个可交互区域。页面按绘制顺序登记区域，命中检测逆序进行（后绘制者在上层）。
    /// 组件的每种状态（默认、悬浮、选中、禁用、加载、错误）都必须是同一区域尺寸，切换状态不得改变布局。
    /// </summary>
    public sealed class HitTarget
    {
        public HitTarget(Rect rect, string key, Action<InputEvent> onEvent, Argb? focusRing = null)
        {
            Rect = rect; Key = key; OnEvent = onEvent; FocusRing = focusRing;
        }

        public Rect Rect { get; }
        public string Key { get; }
        public Action<InputEvent> OnEvent { get; }
        /// <summary>键盘焦点描边色：不显示外围光晕，只用 1px 描边，且在给定矩形内绘制不改变尺寸。</summary>
        public Argb? FocusRing { get; }
        public bool Disabled { get; set; }

        public void Dispatch(InputEvent e)
        {
            if (Disabled) return;
            OnEvent?.Invoke(e);
        }
    }

    /// <summary>页面的命中层与悬浮层。</summary>
    public sealed class InputLayer
    {
        private readonly List<HitTarget> _targets = new List<HitTarget>(64);

        public IReadOnlyList<HitTarget> Targets => _targets;
        public double PointerX { get; private set; } = -1;
        public double PointerY { get; private set; } = -1;
        public string HoverKey { get; private set; }

        /// <summary>
        /// 指针捕获：按下后到抬起前，移动与抬起事件都发给按下时命中的区域，而不是按光标当前位置重新命中。
        /// 否则拖动对象时指针一旦移出对象范围，抬起事件就落到别的区域（画布 / 另一个对象），拖动永远不会提交。
        /// 命中区每帧重建，因此按命中键保存；若键已不存在（页面切换等），仍把事件送给最初命中的目标，保证拖动状态能收尾。
        /// </summary>
        private HitTarget _captured;

        public void Clear()
        {
            _targets.Clear();
            if (_captured == null) return;
            foreach (var t in _targets)
                if (t.Key == _captured.Key) { _captured = t; return; }
        }

        public HitTarget Add(Rect rect, string key, Action<InputEvent> onEvent, Argb? focusRing = null)
        {
            var t = new HitTarget(rect, key, onEvent, focusRing);
            _targets.Add(t);
            return t;
        }

        public HitTarget HitTest(double x, double y)
        {
            for (var i = _targets.Count - 1; i >= 0; i--)
                if (_targets[i].Rect.Contains(x, y)) return _targets[i];
            return null;
        }

        public bool IsHover(string key) => HoverKey != null && string.Equals(HoverKey, key, StringComparison.Ordinal);

        /// <summary>
        /// 把事件分发给最上层命中的区域；返回是否被消费。
        /// 键盘事件只认“键盘焦点”，不按指针位置投递：否则鼠标停在画面任意位置时，按键都会被画面区域吞掉。
        /// </summary>
        public bool Dispatch(InputEvent e)
        {
            if (e == null) return false;
            if (e.Kind == InputEventKind.Key) return false;
            switch (e.Kind)
            {
                case InputEventKind.PointerMove:
                    PointerX = e.X; PointerY = e.Y;
                    HoverKey = HitTest(e.X, e.Y)?.Key;
                    break;
                case InputEventKind.PointerLeave:
                    HoverKey = null; PointerX = PointerY = -1;
                    // 宿主在指针按下期间做了系统级捕获，离开窗口不会发此事件；这里到达即说明没有拖动在进行。
                    _captured = null;
                    return false;
                case InputEventKind.PointerDown:
                    PointerX = e.X; PointerY = e.Y;
                    HoverKey = HitTest(e.X, e.Y)?.Key;
                    if (HitTest(e.X, e.Y) is { } down) _captured = down;
                    break;
                case InputEventKind.PointerUp:
                    var up = _captured;
                    _captured = null;
                    if (up != null) { up.Dispatch(e); return true; }
                    break;
            }
            if (_captured != null && e.Kind == InputEventKind.PointerMove)
            {
                _captured.Dispatch(e);
                return true;
            }
            var target = HitTest(e.X, e.Y);
            if (target == null) return false;
            target.Dispatch(e);
            return true;
        }
    }
}