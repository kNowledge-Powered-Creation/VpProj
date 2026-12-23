using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using VpProj.Play.Platform;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Hosts
{
    /// <summary>窗口几何与缩放（设备无关像素）。</summary>
    public readonly struct HostMetrics
    {
        public HostMetrics(double width, double height, double interfaceScale)
        {
            Width = width;
            Height = height;
            InterfaceScale = interfaceScale;
        }

        public double Width { get; }
        public double Height { get; }

        /// <summary>系统界面缩放（Windows 显示缩放 / macOS 背景缩放）：只用于把设计单位换成设备像素，不改变布局。</summary>
        public double InterfaceScale { get; }
    }

    /// <summary>
    /// 系统桌面窗口：文件对话框、窗口生命周期（标题、最小尺寸、全屏）与输入法候选窗定位。
    /// 界面层只出现一个平台差异落点——构造时选择哪一种桌面实现；页面、组件、绘制与文件读写不出现任何平台分支。
    /// </summary>
    public abstract class DesktopHost
    {
        protected DesktopHost(string appName, string version)
        {
            AppName = appName ?? throw new ArgumentNullException(nameof(appName));
            Version = version ?? "1.0.0";
        }

        public string AppName { get; }

        public string Version { get; }

        /// <summary>本宿主对应的平台取值，交给界面层装配。</summary>
        public abstract PlatformKind Platform { get; }

        /// <summary>
        /// 本机窗口句柄：Windows 为窗口句柄，macOS 为窗口对象指针；无图形会话或窗口尚未建立时为 <see cref="IntPtr.Zero"/>。
        /// 应用外壳建好窗口后把它交给放映模块，放映才能走系统全屏、空闲计时与提示音。
        /// </summary>
        public virtual IntPtr WindowHandle => IntPtr.Zero;

        /// <summary>窗口当前是否可选文件（有系统桌面时）。</summary>
        public abstract bool HasNativeWindow { get; }

        /// <summary>显示打开/保存对话框；取消时返回 (null, true)。</summary>
        public abstract (string Path, bool Canceled) PickFile(string action, string suggestedPath);

        /// <summary>
        /// 把文件交给系统：print 为 true 时请系统直接打印，否则用默认程序打开。
        /// 返回实际做了什么："printed"（已送去打印）、"opened"（已用默认程序打开）、null（都没做成）。
        /// </summary>
        public virtual string HandOver(string path, bool print) => null;

        /// <summary>建立主窗口并立即呈现一帧；返回是否建立了系统窗口。</summary>
        public abstract bool CreateAndShow(HostMetrics metrics);

        /// <summary>设置窗口标题（编辑窗口显示文件名，放映窗口显示文稿名）。</summary>
        public abstract void SetTitle(string title);

        /// <summary>切换全屏（放映）。两端都由放映模块先给出方案，这里只执行。</summary>
        public abstract void SetFullScreen(bool fullScreen);

        /// <summary>
        /// 放映模块的全屏执行面：应用外壳建好窗口并接入放映宿主后，把宿主的全屏调用交给这里，
        /// 使窗口层成为全屏的唯一执行处（Windows 去边框铺满屏幕、macOS 原生全屏）。为空表示未接入，全屏不生效。
        /// </summary>
        public virtual Func<bool, RectD, string> FullScreenSwitch
        {
            get => _fullScreenSwitch ??= (fullScreen, _) =>
            {
                // 未指定专用执行处时：本机窗口存在就交给窗口层（Windows 去边框铺满屏幕、macOS 原生全屏），
                // 否则如实报告未接入，不假装已全屏。
                if (WindowHandle == IntPtr.Zero) return "窗口尚未建立";
                SetFullScreen(fullScreen);
                return null;
            };
            set => _fullScreenSwitch = value;
        }

        private Func<bool, RectD, string> _fullScreenSwitch;

        /// <summary>把输入法候选窗定位到光标处（编辑态）；无系统窗口时为空操作。</summary>
        public abstract void PositionCandidateWindow(Rect caret);

        public abstract void Close();

        /// <summary>
        /// 窗口绘制来源：系统在 WM_PAINT 时调用，返回“按当前窗口尺寸铺满一帧”的绘制面。
        /// 由应用外壳在启动时接上（页面渲染管线）；为空时窗口呈空白。
        /// </summary>
        public Func<Surface> FrameSource { get; set; }

        /// <summary>指针形状来源：返回当前页面希望的指针（<see cref="Cursors"/> 的取值），窗口层据此设置系统光标。</summary>
        public Func<string> CursorSource { get; set; }

        /// <summary>系统自带标题栏（显示标题与最小化 / 最大化 / 关闭按钮）时为 true：页面不必再自绘一条标题栏。</summary>
        public virtual bool UsesSystemTitleBar => false;

        /// <summary>窗口输入来源：指针、键盘与滚轮事件从这里交给应用外壳，再路由到当前页面。</summary>
        public Action<InputEvent> InputSink { get; set; }

        /// <summary>
        /// 关窗前的确认：返回 false 表示本次不关（应用还要弹“保存 / 不保存 / 取消”）。
        /// 为空时按“直接关闭”处理；应用外壳在启动时接上。
        /// </summary>
        public Func<bool> CloseQuery { get; set; }

        /// <summary>
        /// 标记窗口内容失效：下一次消息泵取到 WM_PAINT 时，窗口从 <see cref="FrameSource"/> 取当前页重新画一帧。
        /// 页面状态变化（输入、计时、放映翻页）都经这里触发重绘；无系统窗口时为空操作。
        /// </summary>
        public virtual void Invalidate() { }

        /// <summary>最小化窗口（应用自绘标题栏的最小化按钮）；无系统窗口时为空操作。</summary>
        public virtual void Minimize() { }

        /// <summary>最大化 / 还原窗口（应用自绘标题栏的最大化按钮）；无系统窗口时为空操作。</summary>
        public virtual void ToggleMaximize() { }

        /// <summary>最近一次渲染失败的原因（成功时为空）；用于把“窗口停在上一帧”变成可见诊断信息。</summary>
        public string LastRenderError { get; protected set; }

        /// <summary>当前窗口尺寸（设计单位）。</summary>
        public virtual HostMetrics Metrics => new HostMetrics(Window.MinWidth, Window.MinHeight, 1.0);

        /// <summary>把一帧绘制指令落成图片（用于自检与无桌面环境的呈现核对）；返回落盘路径。</summary>
        public virtual string RenderFrame(Surface surface, HostMetrics metrics, string outPath) => null;

        /// <summary>
        /// 处理一段窗口消息，最多等待 <paramref name="milliseconds"/> 毫秒。
        /// 返回 Painted 表示窗口需要重绘一帧；返回 Closed 表示窗口已关闭、应用应退出。
        /// 消息循环本身在启动程序里，只此一处平台相关。
        /// </summary>
        public abstract HostPulse PumpMessages(int milliseconds);
    }

    /// <summary>一次消息处理的结果。</summary>
    public enum HostPulse
    {
        /// <summary>无待处理事件。</summary>
        Idle = 0,
        /// <summary>窗口内容失效，需要重绘。</summary>
        Painted = 1,
        /// <summary>窗口已关闭，应用应退出。</summary>
        Closed = 2,
    }

    /// <summary>
    /// 无图形会话的桌面宿主：构建机、无桌面的远程会话、自动化核对时使用。
    /// 不建窗口、不出系统对话框，其余行为与有桌面时一致（同一套装配、同一份绘制与文件读写）。
    /// </summary>
    public sealed class HeadlessHost : DesktopHost
    {
        private bool _open;

        public HeadlessHost(string appName, string version) : base(appName, version) { }

        public override PlatformKind Platform => PlatformKind.Other;

        public override bool HasNativeWindow => false;

        public override (string Path, bool Canceled) PickFile(string action, string suggestedPath)
        {
            var spec = new FileDialogSpec(action, suggestedPath);
            return (Path.Combine(spec.InitialDirectory ?? string.Empty, spec.SuggestedName ?? string.Empty), spec.SuggestedName == null);
        }

        public override bool CreateAndShow(HostMetrics metrics) => false;

        public override void SetTitle(string title) => Title = title;

        public string Title { get; private set; }

        public override void SetFullScreen(bool fullScreen) => FullScreen = fullScreen;

        public bool FullScreen { get; private set; }

        public override void PositionCandidateWindow(Rect caret) { }

        public override string RenderFrame(Surface surface, HostMetrics metrics, string outPath)
        {
            var raster = RasterizeTo(surface, metrics);
            File.WriteAllBytes(outPath, raster.ToPng());
            return Path.GetFullPath(outPath);
        }

        /// <summary>按“设计单位 × 界面缩放”出设备像素位图；两端与离屏核对用同一换算，保证同场景同位图。</summary>
        private static Rasterizer RasterizeTo(Surface surface, HostMetrics metrics)
        {
            var scale = metrics.InterfaceScale <= 0 ? 1.0 : metrics.InterfaceScale;
            var w = (int)Math.Max(1, Math.Round(metrics.Width * scale));
            var h = (int)Math.Max(1, Math.Round(metrics.Height * scale));
            var raster = new Rasterizer(w, h, scale);
            raster.Render(surface);
            return raster;
        }

        public override HostPulse PumpMessages(int milliseconds) => _open ? HostPulse.Idle : HostPulse.Closed;

        public override HostMetrics Metrics => _headlessMetrics;

        private readonly HostMetrics _headlessMetrics = new HostMetrics(Window.MinWidth, Window.MinHeight, 1.0);

        /// <summary>模拟“窗口已建立”（自动化核对用）。</summary>
        public void MarkOpen() => _open = true;

        public override void Close() => _open = false;
    }

    /// <summary>
    /// Windows 桌面宿主：调用 user32 / comdlg32 / gdi32 / kernel32 建窗口、出文件对话框、画位图。
    /// 只实现窗口层所需的最小调用面，不引入任何第三方 UI 框架。
    /// </summary>
    public sealed class WindowsDesktopHost : DesktopHost
    {
        private const int WsOverlappedWindow = 0x00CF0000;
        private const int WsVisible = 0x10000000;
        private const int CwUseDefault = unchecked((int)0x80000000);
        private const int SwShow = 5;
        private const int SwRestore = 9;
        private const int WmDestroy = 0x0002;
        private const int WmClose = 0x0010;
        private const int WmPaint = 0x000F;
        private const int WmSize = 0x0005;
        private const int CsHredraw = 0x0002;
        private const int WmQuit = 0x0012;
        private const int WmMouseMove = 0x0200;
        private const int WmLButtonDown = 0x0201;
        private const int WmLButtonUp = 0x0202;
        private const int WmMouseWheel = 0x020A;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmChar = 0x0102;
        private const int VkControl = 0x11;
        private const int VkEscape = 0x1B;
        private const int VkReturn = 0x0D;
        private const int VkBack = 0x08;
        private const int VkDelete = 0x2E;
        private const int VkTab = 0x09;
        private const int VkLeft = 0x25;
        private const int VkRight = 0x27;
        private const int VkUp = 0x26;
        private const int VkDown = 0x28;
        private const int VkHome = 0x24;
        private const int VkEnd = 0x23;
        private const int VkPageUp = 0x21;
        private const int VkPageDown = 0x22;
        private const int VkF5 = 0x74;
        private const int VkShift = 0x10;
        private const int VkMenu = 0x12;
        private const int VkS = 0x53;
        private const int VkO = 0x4F;
        private const int VkN = 0x4E;
        private const int VkM = 0x4D;
        private const int VkZ = 0x5A;
        private const int VkY = 0x59;
        private const int VkC = 0x43;
        private const int VkV = 0x56;
        private const int VkX = 0x58;
        private const int VkD = 0x44;
        private const int VkF = 0x46;
        private const int VkA = 0x41;
        private const int VkB = 0x42;
        private const int VkL = 0x4C;
        private const int VkE = 0x45;
        private const int VkR = 0x52;
        private const int VkOemOpenBracket = 0xDB;   // [
        private const int VkOemCloseBracket = 0xDD;  // ]
        private const int WmGetMinMaxInfo = 0x0024;
        private const int WmDpiChanged = 0x02E0;
        private const int WmSysCommand = 0x0112;
        private const int WmKillFocus = 0x0008;
        private const int WmSetFocus = 0x0007;
        private const int WmMouseLeave = 0x02A3;
        private const int ScMinimize = 0xF020;
        private const int ScMaximize = 0xF030;
        private const int ScClose = 0xF060;
        private const int SwMinimize = 6;
        private const uint PmRemove = 0x0001;
        private const uint PmNoRemove = 0x0000;
        private const int QsInput = 0x0400;
        private const int QsPaint = 0x0020;
        private const int QsSendMessage = 0x0040;
        private const int QsAllInput = QsInput | QsPaint | QsSendMessage;
        private const uint MwmoInputAvailable = 0x0004;
        private const uint TrackMouseEventLeave = 0x00000002;
        private const int CsVredraw = 0x0001;
        private const int Bilboffset = 0x40000000;
        private const uint Srccopy = 0x00CC0020;

        // 全屏所需的窗口样式与定位常量（与放映模块 WindowsSurface 取同一组取值，两端只此一处平台差异）。
        private const int GwlStyle = -16;
        private const int GwlExStyle = -20;
        private const long WsCaption = 0x00C00000L;
        private const long WsThickFrame = 0x00040000L;
        private const long WsSysMenu = 0x00080000L;
        private const long WsMinimizeBox = 0x00020000L;
        private const long WsMaximizeBox = 0x00010000L;
        private const long WsPopup = 0x80000000L;
        private const long WsExTopmost = 0x00000008L;
        private const uint SwpFrameChanged = 0x0020;
        private const uint SwpShowWindow = 0x0040;
        private const uint SwpNoZOrder = 0x0004;
        private const uint MonitorDefaultToNearest = 0x00000002;
        private const uint MonitorDefaultToPrimary = 0x00000001;
        private const int SwMaximize = 3;

        private WndProc _proc;                 // 委托必须存活，否则 GC 回收后窗口消息无处理函数
        private IntPtr _hwnd;
        private int _width;
        private int _height;
        // 当前帧的 BGRA 像素与尺寸：WM_PAINT 里按位图贴到窗口，重绘逻辑只在 window proc 中。
        private byte[] _bgra;
        private int _frameWidth;
        private int _frameHeight;
        private bool _needsPaint;
        private bool _inPaint;
        private bool _closed;
        private bool _trackingLeave;
        private double _dpiScale = 1.0;
        private readonly List<IntPtr> _monitors = new List<IntPtr>(2);

        public WindowsDesktopHost(string appName, string version) : base(appName, version) { }

        public override PlatformKind Platform => PlatformKind.Windows;

        public override IntPtr WindowHandle => _hwnd;

        public override bool HasNativeWindow => _hwnd != IntPtr.Zero;

        private HostMetrics _metrics = new HostMetrics(Window.MinWidth, Window.MinHeight, 1.0);

        public override HostMetrics Metrics => _metrics;

        /// <summary>Windows 上自检进程没有桌面窗口：文件对话框走同一条参数规范，由窗口宿主在有桌面时打开。</summary>
        /// <summary>打印走系统对该类文件登记的“打印”动作；没有登记（例如默认 PDF 程序是浏览器）时改为打开，由用户在查看器里打印。</summary>
        public override string HandOver(string path, bool print)
        {
            if (!HasNativeWindow || string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (print && ShellExecuteW(_hwnd, "print", path, null, null, 0).ToInt64() > 32) return "printed";
            return ShellExecuteW(_hwnd, "open", path, null, null, 1).ToInt64() > 32 ? "opened" : null;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ShellExecuteW(IntPtr hwnd, string verb, string file, string parameters, string directory, int show);

        public override (string Path, bool Canceled) PickFile(string action, string suggestedPath)
        {
            var spec = new FileDialogSpec(action, suggestedPath);
            var filter = spec.Filter;
            var initial = spec.InitialDirectory;
            var name = spec.SuggestedName;
            if (!HasNativeWindow)
                return (Path.Combine(initial ?? string.Empty, name ?? string.Empty), name == null);

            // 文件名字段必须是可写的非托管缓冲区：系统会把用户选择写回这块内存，
            // 托管字符串一旦被固定就无法回写，读回来永远是入参的原值。
            var buffer = IntPtr.Zero;
            var dirBuffer = IntPtr.Zero;
            try
            {
                buffer = Marshal.AllocHGlobal(BufferChars * 2);
                for (var i = 0; i < BufferChars * 2; i += 2) Marshal.WriteInt16(buffer, i, 0);
                if (name != null) Marshal.Copy(ToUtf16(name), 0, buffer, name.Length + 1);
                if (initial != null)
                {
                    dirBuffer = Marshal.AllocHGlobal(BufferChars * 2);
                    for (var i = 0; i < BufferChars * 2; i += 2) Marshal.WriteInt16(dirBuffer, i, 0);
                    Marshal.Copy(ToUtf16(initial), 0, dirBuffer, initial.Length + 1);
                }

                var open = spec.IsOpen;
                var ofn = new OpenFileName
                {
                    structSize = Marshal.SizeOf(typeof(OpenFileName)),
                    hwndOwner = _hwnd,
                    filter = filter,
                    file = buffer,
                    maxFile = BufferChars,
                    initialDir = dirBuffer,
                    title = spec.Title,
                    // OFN_PATHMUSTEXIST | OFN_FILEMUSTEXIST | OFN_EXPLORER 是十进制 0x00001800；
                    // 保存时另加 OFN_OVERWRITEPROMPT（0x2）。
                    // OFN_NOCHANGEDIR（0x8）：对话框不改动进程的当前目录。
                    flags = 0x00000800 | 0x00080000 | 0x00000008
                            | (open ? 0x00001000 : 0x00000002),
                    defExt = open ? null : spec.Extension,
                };
                var ok = open ? GetOpenFileName(ref ofn) : GetSaveFileName(ref ofn);
                // 对话框期间的按键 / 鼠标状态不属于本窗口：回来后从干净状态开始。
                _buttonsDown = 0;
                ReleaseCapture();
                if (!ok)
                {
                    // 系统取消返回 0（含“用户直接关闭”的错误码 0x3002）；其它错误码按取消处理并交给上层提示。
                    return (null, true);
                }
                var picked = Marshal.PtrToStringUni(buffer) ?? string.Empty;
                if (!open && picked.Length > 0 && !picked.EndsWith("." + spec.Extension, StringComparison.OrdinalIgnoreCase)) picked += "." + spec.Extension;
                return (picked, false);
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if (dirBuffer != IntPtr.Zero) Marshal.FreeHGlobal(dirBuffer);
            }
        }

        private const int BufferChars = 1024;

        private static char[] ToUtf16(string value) => new[] { value + "\0" }.SelectMany(x => x).ToArray();

        /// <summary>
        /// 进程级 DPI 感知：必须在建第一个窗口之前设置。默认的“不知道”会让系统把 96 DPI 的位图
        /// 拉伸到真实分辨率，文字发虚；按监视器感知后，窗口自己按设备像素出图，文字清晰。
        /// </summary>
        private static void EnsureDpiAwareness()
        {
            try
            {
                // PER_MONITOR_AWARE_V2 = -4（Windows 10 1703+）；旧系统退到 shcore 的按监视器感知。
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            try { SetProcessDpiAwareness(2 /*PROCESS_PER_MONITOR_DPI_AWARE*/); }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            catch (UnauthorizedAccessException) { }   // 已由清单或宿主进程设定：按既有感知继续
        }

        public override bool CreateAndShow(HostMetrics metrics)
        {
            if (_hwnd != IntPtr.Zero) return true;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return false;
            try
            {
                EnsureDpiAwareness();
                // 界面缩放取本窗口所在显示器的 DPI：建窗后按 WM_DPICHANGED 持续跟随，
                // 布局始终按设计单位计算，只在出设备像素时乘系数。
                _dpiScale = CurrentDpiScale();
                _proc = WindowProc;
                var wc = new WindowClass
                {
                    style = CsHredraw | CsVredraw,
                    lpfnWndProc = _proc,
                    hInstance = GetModuleHandle(null),
                    lpszClassName = "VpProjDesktopHost",
                };
                if (RegisterClass(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410) return false;
                _metrics = new HostMetrics(metrics.Width, metrics.Height, _dpiScale);
                var width = (int)Math.Round(metrics.Width * _dpiScale);
                var height = (int)Math.Round(metrics.Height * _dpiScale);
                // 入参是期望的客户区尺寸：按当前样式换算出含标题栏与边框的窗口尺寸，
                // 否则建出来的窗口客户区比设计稿小一圈，首帧布局与离屏核对对不上。
                var outer = new NativeRect { Left = 0, Top = 0, Right = width, Bottom = height };
                AdjustWindowRect(ref outer, WsOverlappedWindow, false);
                var winW = outer.Right - outer.Left;
                var winH = outer.Bottom - outer.Top;
                // 期望尺寸超出屏幕可用区时按可用区收窄并居中：默认位置加默认尺寸会把窗口底部的状态栏
                // 压到任务栏后面（实测窗口底边落在任务栏之下）。这里显式给出落在可用区内的位置与尺寸。
                var work = PrimaryWorkArea();
                var workW = work.Right - work.Left;
                var workH = work.Bottom - work.Top;
                var posX = CwUseDefault;
                var posY = CwUseDefault;
                if (workW > 0 && workH > 0)
                {
                    winW = Math.Min(winW, workW);
                    winH = Math.Min(winH, workH);
                    posX = work.Left + Math.Max(0, (workW - winW) / 2);
                    posY = work.Top + Math.Max(0, (workH - winH) / 2);
                }
                _hwnd = CreateWindowEx(0, wc.lpszClassName, AppName, WsOverlappedWindow,
                    posX, posY, winW, winH,
                    IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
                if (_hwnd == IntPtr.Zero) return false;
                if (GetClientRect(_hwnd, out var client) && client.Right > 0 && client.Bottom > 0)
                {
                    _width = client.Right - client.Left;
                    _height = client.Bottom - client.Top;
                    _metrics = MetricsForClient(_width, _height);
                }
                InstallSystemServices();
                ShowWindow(_hwnd, SwShow);
                UpdateWindow(_hwnd);
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>本窗口所在显示器的界面缩放系数（96 DPI = 1.0）；取不到时按 1.0，不猜系统设置。</summary>
        private double CurrentDpiScale()
        {
            try
            {
                var dpi = _hwnd != IntPtr.Zero ? GetDpiForWindow(_hwnd) : GetDpiForSystem();
                return dpi <= 0 ? 1.0 : dpi / 96.0;
            }
            catch (EntryPointNotFoundException) { return 1.0; }   // 旧系统没有 DPI 查询入口：按 1.0 出图，不阻断启动
        }

        /// <summary>主显示器的可用区（去掉任务栏等系统占用）；取不到时返回空矩形，调用方按不限制处理。</summary>
        private static NativeRect PrimaryWorkArea()
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            var monitor = MonitorFromPoint(new NativePoint { X = 0, Y = 0 }, MonitorDefaultToPrimary);
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)) return info.Work;
            return default;
        }

        /// <summary>把客户区像素尺寸换算成设计单位（布局只认设计单位，设备像素只在出图时乘系数）。</summary>
        private HostMetrics MetricsForClient(int clientWidth, int clientHeight)
        {
            var scale = _dpiScale <= 0 ? 1.0 : _dpiScale;
            return new HostMetrics(Math.Max(Window.MinWidth, clientWidth / scale),
                Math.Max(Window.MinHeight, clientHeight / scale), scale);
        }

        public override bool UsesSystemTitleBar => true;

        private string _title;

        public override void SetTitle(string title)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (string.Equals(title, _title, StringComparison.Ordinal)) return;
            _title = title;
            // 必须走宽字符入口：本窗口是 Unicode 窗口，若经 ANSI 入口写入，DefWindowProc 会按窄字符
            // 解读 WM_SETTEXT 的字符串指针，标题变成逐字节错位的乱码。
            SetWindowTextW(_hwnd, title ?? AppName);
        }

        public override void Invalidate()
        {
            if (_hwnd == IntPtr.Zero) return;
            _needsPaint = true;
            InvalidateRect(_hwnd, IntPtr.Zero, false);
        }

        public override void Minimize()
        {
            if (_hwnd == IntPtr.Zero) return;
            ShowWindow(_hwnd, SwMinimize);
        }

        public override void ToggleMaximize()
        {
            if (_hwnd == IntPtr.Zero) return;
            ShowWindow(_hwnd, IsZoomed(_hwnd) ? SwRestore : SwMaximize);
        }

        public override void SetFullScreen(bool fullScreen)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (fullScreen && !_fullScreen)
            {
                // 真全屏：保存原样式与窗口矩形，去掉标题栏与边框后铺满该窗口所在显示器（不进独占显示模式）。
                _savedStyle = GetWindowLongPtr(_hwnd, GwlStyle).ToInt64();
                _savedExStyle = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
                GetWindowRect(_hwnd, out _savedRect);
                var monitor = MonitorFromWindow(_hwnd, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref _monitorInfo))
                {
                    _monitorInfo.Size = Marshal.SizeOf(typeof(MonitorInfo));
                    GetMonitorInfo(monitor, ref _monitorInfo);
                    var style = (WsPopup | WsVisible) & ~(WsCaption | WsThickFrame | WsSysMenu | WsMinimizeBox | WsMaximizeBox);
                    SetWindowLongPtr(_hwnd, GwlStyle, new IntPtr(style));
                    SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(_savedExStyle | WsExTopmost));
                    var r = _monitorInfo.Monitor;
                    SetWindowPos(_hwnd, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
                        SwpFrameChanged | SwpShowWindow | SwpNoZOrder);
                    _fullScreen = true;
                    return;
                }
                ShowWindow(_hwnd, SwMaximize);   // 取不到显示器信息时退到最大化：仍是窗口模式，不假装已全屏
                _fullScreen = true;
                return;
            }
            if (!fullScreen && _fullScreen)
            {
                SetWindowLongPtr(_hwnd, GwlStyle, new IntPtr(_savedStyle));
                SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(_savedExStyle));
                SetWindowPos(_hwnd, IntPtr.Zero, _savedRect.Left, _savedRect.Top,
                    _savedRect.Right - _savedRect.Left, _savedRect.Bottom - _savedRect.Top,
                    SwpFrameChanged | SwpShowWindow | SwpNoZOrder);
                _fullScreen = false;
            }
        }

        private bool _fullScreen;
        private long _savedStyle;
        private long _savedExStyle;
        private NativeRect _savedRect;
        private MonitorInfo _monitorInfo = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };

        public override void PositionCandidateWindow(Rect caret)
        {
            if (caret.X == CaretPosition.X && caret.Y == CaretPosition.Y && caret.H == CaretPosition.H) return;
            CaretAt(caret);
            if (_hwnd == IntPtr.Zero || caret.H <= 0) return;
            // 输入法的组字窗 / 候选窗贴着文字光标（设备像素）。
            try
            {
                var himc = ImmGetContext(_hwnd);
                if (himc == IntPtr.Zero) return;
                var scale = Math.Max(0.5, _metrics.InterfaceScale);
                var form = new CompositionForm
                {
                    Style = 0x0002 /*CFS_POINT*/,
                    Point = new NativePoint { X = (int)Math.Round(caret.X * scale), Y = (int)Math.Round(caret.Y * scale) },
                };
                ImmSetCompositionWindow(himc, ref form);
                var cand = new CandidateForm
                {
                    Index = 0, Style = 0x0080 /*CFS_EXCLUDE*/,
                    Point = new NativePoint { X = (int)Math.Round(caret.X * scale), Y = (int)Math.Round((caret.Y + caret.H) * scale) },
                    Area = new NativeRect
                    {
                        Left = (int)Math.Round(caret.X * scale), Top = (int)Math.Round(caret.Y * scale),
                        Right = (int)Math.Round((caret.X + 2) * scale), Bottom = (int)Math.Round((caret.Y + caret.H) * scale),
                    },
                };
                ImmSetCandidateWindow(himc, ref cand);
                ImmReleaseContext(_hwnd, himc);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        public Rect CaretPosition { get; private set; }

        private void CaretAt(Rect caret) => CaretPosition = caret;

        /// <summary>
        /// 消息泵：取消息 → 翻译 → 分派；没有待处理消息时阻塞等待（最多 <paramref name="milliseconds"/> 毫秒）。
        /// 阻塞等待而不是空转：空闲时本进程不应占用一整个 CPU 核。
        /// WM_PAINT 在 window proc 中从帧来源取当前页并贴图，这里只把“本轮画过”报告给消息循环。
        /// </summary>
        public override HostPulse PumpMessages(int milliseconds)
        {
            if (_hwnd == IntPtr.Zero) return _closed ? HostPulse.Closed : HostPulse.Idle;
            var painted = false;
            // 先把队列里已有的消息处理完（不等待），再按需阻塞等待新消息。
            while (PeekMessageW(out var msg, IntPtr.Zero, 0, 0, PmRemove))
            {
                if (msg.message == WmQuit)
                {
                    _closed = true;
                    return HostPulse.Closed;
                }
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
                if (_closed) return HostPulse.Closed;
                if (_needsPaint) painted = true;
            }
            if (painted)
            {
                _needsPaint = false;
                UpdateWindow(_hwnd);
            }
            if (milliseconds > 0)
            {
                // 队列已空：等待输入、绘制或线程消息。超时返回即视为空闲帧，交给上层推进计时。
                MsgWaitForMultipleObjects(0, IntPtr.Zero, false, (uint)milliseconds, QsAllInput);
            }
            return _closed ? HostPulse.Closed : HostPulse.Idle;
        }

        private readonly FrameCompositor _compositor = new FrameCompositor
        {
            Incremental = Environment.GetEnvironmentVariable("VP_FULL_REDRAW") != "1",
        };

        public override string RenderFrame(Surface surface, HostMetrics metrics, string outPath)
        {
            // 保留上一帧，只重画变化的区域（悬浮、光标闪烁、打字不再整窗重画）；尺寸或缩放变化时自动整帧重画。
            var scale = metrics.InterfaceScale <= 0 ? 1.0 : metrics.InterfaceScale;
            var raster = _compositor.Render(surface,
                (int)Math.Max(1, Math.Round(metrics.Width * scale)), (int)Math.Max(1, Math.Round(metrics.Height * scale)), scale);
            _bgra = raster.Pixels;
            _frameWidth = raster.Width;
            _frameHeight = raster.Height;
            if (_hwnd != IntPtr.Zero && !_inPaint)
            {
                _needsPaint = true;
                InvalidateRect(_hwnd, IntPtr.Zero, false);
                UpdateWindow(_hwnd);
            }
            if (string.IsNullOrEmpty(outPath)) return null;
            File.WriteAllBytes(outPath, raster.ToPng());
            return Path.GetFullPath(outPath);
        }

        private static Rasterizer Rasterize(Surface surface, HostMetrics metrics)
        {
            var scale = metrics.InterfaceScale <= 0 ? 1.0 : metrics.InterfaceScale;
            var w = (int)Math.Max(1, Math.Round(metrics.Width * scale));
            var h = (int)Math.Max(1, Math.Round(metrics.Height * scale));
            var raster = new Rasterizer(w, h, scale);
            raster.Render(surface);
            return raster;
        }

        public override void Close()
        {
            if (_hwnd == IntPtr.Zero) return;
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case WmPaint:
                    Paint(hwnd);
                    return IntPtr.Zero;
                case WmSize:
                    _width = (int)(lParam.ToInt64() & 0xFFFF);
                    _height = (int)((lParam.ToInt64() >> 16) & 0xFFFF);
                    // 客户区尺寸即应用自绘界面的全部区域（系统标题栏不占客户区），按当前 DPI 换算回设计单位。
                    _metrics = MetricsForClient(_width, _height);
                    InvalidateRect(hwnd, IntPtr.Zero, false);
                    _needsPaint = true;
                    return IntPtr.Zero;
                case WmDpiChanged:
                    _dpiScale = CurrentDpiScale();
                    _metrics = MetricsForClient(_width, _height);
                    InvalidateRect(hwnd, IntPtr.Zero, false);
                    _needsPaint = true;
                    return IntPtr.Zero;
                case WmGetMinMaxInfo:
                    if (lParam != IntPtr.Zero)
                    {
                        // MINMAXINFO 只改最小跟踪尺寸，其余字段按系统给出的原值写回（结构体与系统逐字节同形）。
                        var scale = _dpiScale <= 0 ? 1.0 : _dpiScale;
                        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                        mmi.MinTrackSize.X = (int)Math.Ceiling(Window.MinWidth * scale);
                        mmi.MinTrackSize.Y = (int)Math.Ceiling(Window.MinHeight * scale);
                        Marshal.StructureToPtr(mmi, lParam, false);
                    }
                    return IntPtr.Zero;
                case WmKillFocus:
                    // 失焦时修饰键状态作废：否则在别的窗口松开 Ctrl 后回来，Ctrl+S 会被误判成组合键。
                    _ctrlDown = false;
                    _shiftDown = false;
                    _altDown = false;
                    _buttonsDown = 0;
                    ReleaseCapture();
                    // 失焦同时结束指针捕获：否则切走窗口时若正按着鼠标，回来后的抬起事件会送给早已失效的区域。
                    if (InputSink != null) InputSink(new InputEvent { Kind = InputEventKind.PointerLeave });
                    return DefWindowProcW(hwnd, msg, wParam, lParam);
                case WmMouseLeave:
                    _trackingLeave = false;
                    _lastMoveParam = -1;
                    if (InputSink != null) InputSink(new InputEvent { Kind = InputEventKind.PointerLeave });
                    return IntPtr.Zero;
                case WmEraseBkgnd:
                    // 整个客户区每帧都由位图铺满：不让系统先擦一遍背景（否则重绘时闪白）。
                    return new IntPtr(1);
                case WmSetCursor:
                    if ((lParam.ToInt64() & 0xFFFF) == 1 /*HTCLIENT*/ && ApplyCursor()) return new IntPtr(1);
                    return DefWindowProcW(hwnd, msg, wParam, lParam);
                case WmSysCommand:
                    // 系统菜单与快捷键（Alt+空格、Alt+F4 等）走同一套关闭确认，不绕过未保存检查。
                    var command = (int)(wParam.ToInt64() & 0xFFF0);
                    if (command == ScClose)
                    {
                        if (CloseQuery != null && !CloseQuery()) return IntPtr.Zero;
                        DestroyWindow(hwnd);
                        return IntPtr.Zero;
                    }
                    // 单按 Alt / F10 会让系统进入“菜单模式”吞掉下一次按键：本窗口没有系统菜单栏，不进入。
                    if (command == 0xF100 /*SC_KEYMENU*/ && lParam.ToInt64() == 0) return IntPtr.Zero;
                    return DefWindowProcW(hwnd, msg, wParam, lParam);
                case WmMouseMove:
                    if (!_trackingLeave)
                    {
                        var track = new TrackMouseEventInfo { size = (uint)Marshal.SizeOf(typeof(TrackMouseEventInfo)), flags = TrackMouseEventLeave, track = hwnd };
                        TrackMouseEvent(ref track);
                        _trackingLeave = true;
                    }
                    // 系统在窗口层次变化、重绘之后会补发位置没变的 WM_MOUSEMOVE：不当作“指针动了”交给页面
                    //（否则放映控制条永远不会因为静止而收起，悬停提示也会被反复重置）。
                    if (lParam.ToInt64() == _lastMoveParam && _buttonsDown == 0) return IntPtr.Zero;
                    _lastMoveParam = lParam.ToInt64();
                    if (InputSink != null) InputSink(WithModifiers(InputEvent.Move(ClientX(lParam), ClientY(lParam))));
                    ApplyCursor();
                    return IntPtr.Zero;
                case WmLButtonDown:
                    if (InputSink != null)
                    {
                        var down = WithModifiers(InputEvent.Down(ClientX(lParam), ClientY(lParam)));
                        // 双击：两次按下的间隔在系统双击时间内，且落点基本没动。
                        down.IsDoubleClick = _lastClickTime > 0 && down.Time - _lastClickTime <= GetDoubleClickTime()
                            && Math.Abs(down.X - _lastClickX) <= 4 && Math.Abs(down.Y - _lastClickY) <= 4;
                        _lastClickTime = down.IsDoubleClick ? 0 : (long)down.Time;
                        _lastClickX = down.X; _lastClickY = down.Y;
                        InputSink(down);
                    }
                    _buttonsDown |= 1;
                    SetCapture(hwnd);
                    return IntPtr.Zero;
                case WmLButtonUp:
                    if (InputSink != null) InputSink(WithModifiers(InputEvent.Up(ClientX(lParam), ClientY(lParam))));
                    _buttonsDown &= ~1;
                    if (_buttonsDown == 0) ReleaseCapture();
                    ApplyCursor();
                    return IntPtr.Zero;
                case WmRButtonDown:
                    if (InputSink != null) InputSink(WithModifiers(InputEvent.RightDown(ClientX(lParam), ClientY(lParam))));
                    _buttonsDown |= 2;
                    SetCapture(hwnd);
                    return IntPtr.Zero;
                case WmRButtonUp:
                    if (InputSink != null) InputSink(WithModifiers(InputEvent.RightUp(ClientX(lParam), ClientY(lParam))));
                    _buttonsDown &= ~2;
                    if (_buttonsDown == 0) ReleaseCapture();
                    return IntPtr.Zero;
                case WmMouseWheel:
                    if (InputSink != null)
                    {
                        // 滚轮消息给的是屏幕坐标：换成客户区坐标后再换算到设计单位。
                        var pt = new NativePoint { X = (short)(lParam.ToInt64() & 0xFFFF), Y = (short)((lParam.ToInt64() >> 16) & 0xFFFF) };
                        ScreenToClient(hwnd, ref pt);
                        var scale = Math.Max(0.5, _metrics.InterfaceScale);
                        InputSink(WithModifiers(InputEvent.Scroll(pt.X / scale, pt.Y / scale, (short)((wParam.ToInt64() >> 16) & 0xFFFF) * 3.0)));
                    }
                    return IntPtr.Zero;
                case WmChar:
                {
                    // Ctrl / Alt 组合键已由按键消息作为快捷键发出；系统随后为同一按键补发的字符必须丢弃，
                    // 否则快捷键的字母会被当作文字输入到文本框里。AltGr（Ctrl+Alt）输入的字符照常接收。
                    var ctrl = IsDown(VkControl); var alt = IsDown(VkMenu);
                    if (ctrl != alt) return IntPtr.Zero;
                    var ch = (char)(wParam.ToInt64() & 0xFFFF);
                    if (InputSink == null || char.IsControl(ch)) return IntPtr.Zero;
                    // 基本平面之外的字符（部分汉字、表情）分成两个 WM_CHAR 送来：凑齐一对再交出去。
                    if (char.IsHighSurrogate(ch)) { _pendingSurrogate = ch; return IntPtr.Zero; }
                    var text = char.IsLowSurrogate(ch) && _pendingSurrogate != '\0' ? new string(new[] { _pendingSurrogate, ch }) : ch.ToString();
                    _pendingSurrogate = '\0';
                    InputSink(InputEvent.KeyPress(text));
                    return IntPtr.Zero;
                }
                case WmSysChar:
                    // Alt+字母不发系统提示音；Alt+空格（系统菜单）照常交给系统。
                    if ((wParam.ToInt64() & 0xFFFF) == 0x20) return DefWindowProcW(hwnd, msg, wParam, lParam);
                    return IntPtr.Zero;
                case WmKeyDown:
                    HandleKey(wParam.ToInt64());
                    return IntPtr.Zero;
                case WmSysKeyDown:
                {
                    // Alt 组合键（Alt+↑ / Alt+↓ / Alt+F5）走系统键消息；Alt+F4、Alt+空格留给系统。
                    var code = (int)wParam.ToInt64();
                    if (code == 0x73 /*F4*/ || code == 0x20 /*Space*/ || code == VkMenu || code == 0x79 /*F10*/)
                        return DefWindowProcW(hwnd, msg, wParam, lParam);
                    HandleKey(code);
                    return IntPtr.Zero;
                }
                case WmKeyUp:
                case WmSysKeyUp:
                    if ((int)wParam == VkControl) _ctrlDown = false;
                    else if ((int)wParam == VkShift) _shiftDown = false;
                    else if ((int)wParam == VkMenu) _altDown = false;
                    return msg == WmSysKeyUp ? DefWindowProcW(hwnd, msg, wParam, lParam) : IntPtr.Zero;
                case WmClose:
                    if (CloseQuery != null && !CloseQuery()) return IntPtr.Zero;
                    DestroyWindow(hwnd);
                    return IntPtr.Zero;
                case WmDestroy:
                    PostQuitMessage(0);
                    _hwnd = IntPtr.Zero;
                    _closed = true;
                    return IntPtr.Zero;
                default:
                    return DefWindowProcW(hwnd, msg, wParam, lParam);
            }
        }

        private long _lastClickTime;
        private bool _ctrlDown;
        private bool _shiftDown;
        private bool _altDown;

        /// <summary>客户区坐标 → 设计单位。系统按设备像素给出坐标，这里只做缩放换算，不做布局调整。</summary>
        private double ClientX(IntPtr lParam) => (short)(lParam.ToInt64() & 0xFFFF) / Math.Max(0.5, _metrics.InterfaceScale);

        private double ClientY(IntPtr lParam) => (short)((lParam.ToInt64() >> 16) & 0xFFFF) / Math.Max(0.5, _metrics.InterfaceScale);

        private const int WmRButtonDown = 0x0204;
        private const int WmRButtonUp = 0x0205;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const int WmSysChar = 0x0106;
        private const int WmSetCursor = 0x0020;
        private const int WmEraseBkgnd = 0x0014;

        private int _buttonsDown;
        private long _lastMoveParam = -1;
        private double _lastClickX, _lastClickY;
        private char _pendingSurrogate;

        private static bool IsDown(int vk) => (GetKeyState(vk) & 0x8000) != 0;

        /// <summary>给指针事件补上时间与修饰键（Ctrl / Shift 多选、Shift 约束方向、Alt 关闭吸附、Ctrl+滚轮缩放）。</summary>
        private static InputEvent WithModifiers(InputEvent e)
        {
            e.Time = Environment.TickCount64;
            e.PrimaryModifier = IsDown(VkControl);
            e.Shift = IsDown(VkShift);
            e.Alt = IsDown(VkMenu);
            return e;
        }

        /// <summary>系统键 → 交互语义键：平台键位差异只在这张表里出现，页面只看到语义键。</summary>
        private void HandleKey(long vk)
        {
            var code = (int)vk;
            var ctrl = IsDown(VkControl);
            var shift = IsDown(VkShift);
            var alt = IsDown(VkMenu);
            _ctrlDown = ctrl; _shiftDown = shift; _altDown = alt;
            string name = null;
            switch (code)
            {
                case VkControl: case VkShift: case VkMenu: return;
                case VkEscape: name = "Escape"; break;
                case VkReturn: name = "Enter"; break;
                case VkBack: name = "Backspace"; break;
                case VkDelete: name = "Delete"; break;
                case VkTab: name = "Tab"; break;
                case VkLeft: name = "ArrowLeft"; break;
                case VkRight: name = "ArrowRight"; break;
                case VkUp: name = "ArrowUp"; break;
                case VkDown: name = "ArrowDown"; break;
                case VkHome: name = "Home"; break;
                case VkEnd: name = "End"; break;
                case VkPageUp: name = "PageUp"; break;
                case VkPageDown: name = "PageDown"; break;
            }
            if (name == null && code >= 0x70 && code <= 0x7B) name = "F" + (code - 0x6F);
            if (name != null) { Emit(name, ctrl && !alt, shift, alt && !ctrl); return; }
            // Ctrl 组合键：字母、数字与少数符号键（字号 ]、[，缩放 =、-、0）。不带 Ctrl 的可见字符由 WM_CHAR 送达。
            if (!ctrl || alt) return;
            if (code >= 0x41 && code <= 0x5A) { Emit(((char)(code + 32)).ToString(), true, shift); return; }
            if (code >= 0x30 && code <= 0x39) { Emit(((char)code).ToString(), true, shift); return; }
            if (code >= 0x60 && code <= 0x69) { Emit(((char)(code - 0x30)).ToString(), true, shift); return; }
            switch (code)
            {
                case VkOemCloseBracket: Emit("]", true, shift); return;
                case VkOemOpenBracket: Emit("[", true, shift); return;
                case 0xBB: case 0x6B: Emit("=", true, shift); return;
                case 0xBD: case 0x6D: Emit("-", true, shift); return;
                case 0xBE: Emit(".", true, shift); return;
                case 0xBC: Emit(",", true, shift); return;
            }
        }

        private void Emit(string key, bool primary = false, bool shift = false, bool alt = false)
        {
            if (InputSink == null) return;
            var e = InputEvent.KeyPress(key, primary, shift);
            e.Alt = alt;
            e.Time = Environment.TickCount64;
            InputSink(e);
        }

        // ---------------------------------------------------------------- 指针形状

        private readonly Dictionary<string, IntPtr> _cursors = new Dictionary<string, IntPtr>(8);

        /// <summary>按页面给出的指针形状设置系统光标；返回是否已设置。</summary>
        private bool ApplyCursor()
        {
            var name = CursorSource?.Invoke() ?? Cursors.Arrow;
            if (!_cursors.TryGetValue(name, out var handle))
            {
                int id;
                switch (name)
                {
                    case Cursors.IBeam: id = 32513; break;
                    case Cursors.Cross: id = 32515; break;
                    case Cursors.Move: id = 32646; break;
                    case Cursors.SizeNWSE: id = 32642; break;
                    case Cursors.SizeNESW: id = 32643; break;
                    case Cursors.SizeWE: id = 32644; break;
                    case Cursors.SizeNS: id = 32645; break;
                    case Cursors.Hand: id = 32649; break;
                    default: id = 32512; break;
                }
                handle = LoadCursorW(IntPtr.Zero, new IntPtr(id));
                _cursors[name] = handle;
            }
            if (handle == IntPtr.Zero) return false;
            SetCursor(handle);
            return true;
        }

        // ---------------------------------------------------------------- 系统剪贴板与图片解码

        private bool _servicesInstalled;

        /// <summary>把系统剪贴板（文字）与系统图片解码器（JPEG / GIF / BMP）接给界面层。</summary>
        private void InstallSystemServices()
        {
            if (_servicesInstalled) return;
            _servicesInstalled = true;
            SystemClipboard.Reader = ReadClipboardText;
            SystemClipboard.Writer = WriteClipboardText;
            SystemClipboard.ImageProbe = ClipboardHasImage;
            SystemClipboard.ImageReader = ReadClipboardImage;
            VpProj.Ui.Rendering.SlideImages.SystemDecoder = DecodeImage;
        }

        private static uint _pngClipboardFormat;
        private bool _imageProbeCache;
        private long _imageProbeTick = -100000;

        private static uint PngClipboardFormat()
        {
            if (_pngClipboardFormat == 0) _pngClipboardFormat = RegisterClipboardFormatW("PNG");
            return _pngClipboardFormat;
        }

        /// <summary>剪贴板里有没有图片：PNG、位图（截图工具给的就是它），或资源管理器里复制的图片文件。结果短时间内复用。</summary>
        private bool ClipboardHasImage()
        {
            var now = Environment.TickCount64;
            if (now - _imageProbeTick < 300) return _imageProbeCache;
            _imageProbeTick = now;
            _imageProbeCache = false;
            try
            {
                if (IsClipboardFormatAvailable(PngClipboardFormat()) || IsClipboardFormatAvailable(8 /*CF_DIB*/)) _imageProbeCache = true;
                else if (IsClipboardFormatAvailable(15 /*CF_HDROP*/)) _imageProbeCache = ClipboardImageFile() != null;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return _imageProbeCache;
        }

        /// <summary>取剪贴板图片的文件字节：优先 PNG（保留透明度），其次位图（补上文件头成为 BMP），再次复制的图片文件。</summary>
        private byte[] ReadClipboardImage()
        {
            try
            {
                var file = (string)null;
                if (!OpenClipboard(_hwnd)) return null;
                try
                {
                    var png = CopyGlobal(GetClipboardData(PngClipboardFormat()));
                    if (png != null && png.Length > 8) return png;
                    var dib = CopyGlobal(GetClipboardData(8 /*CF_DIB*/));
                    var bmp = BmpFromDib(dib);
                    if (bmp != null) return bmp;
                    file = FirstImageFile(GetClipboardData(15 /*CF_HDROP*/));
                }
                finally { CloseClipboard(); }
                return file == null ? null : ReadImageFile(file);
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        private string ClipboardImageFile()
        {
            if (!OpenClipboard(_hwnd)) return null;
            try { return FirstImageFile(GetClipboardData(15 /*CF_HDROP*/)); }
            finally { CloseClipboard(); }
        }

        private static byte[] CopyGlobal(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return null;
            var size = (long)GlobalSize(handle).ToUInt64();
            if (size <= 0 || size > 512L * 1024 * 1024) return null;
            var ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero) return null;
            try
            {
                var bytes = new byte[size];
                Marshal.Copy(ptr, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { GlobalUnlock(handle); }
        }

        /// <summary>
        /// 剪贴板位图（设备无关位图：信息头 + 可选的掩码 / 调色板 + 像素）前面补 14 字节文件头，就是一个 BMP 文件。
        /// 关键是算对像素数据的起点。
        /// </summary>
        internal static byte[] BmpFromDib(byte[] dib)
        {
            if (dib == null || dib.Length < 40) return null;
            var headerSize = BitConverter.ToInt32(dib, 0);
            if (headerSize < 40 || headerSize > dib.Length) return null;
            int bitCount = BitConverter.ToUInt16(dib, 14);
            var compression = BitConverter.ToInt32(dib, 16);
            var colorsUsed = BitConverter.ToInt32(dib, 32);
            // 40 字节信息头且用位掩码时，掩码紧跟在信息头之后（更长的信息头里掩码已包含在头内）。
            var masks = headerSize == 40 ? (compression == 3 ? 12 : compression == 6 ? 16 : 0) : 0;
            var palette = bitCount <= 8 ? (colorsUsed > 0 ? colorsUsed : 1 << bitCount) : Math.Max(0, colorsUsed);
            var offset = 14L + headerSize + masks + palette * 4L;
            if (offset >= 14L + dib.Length) return null;
            var file = new byte[14 + dib.Length];
            file[0] = (byte)'B'; file[1] = (byte)'M';
            BitConverter.GetBytes(file.Length).CopyTo(file, 2);
            BitConverter.GetBytes((int)offset).CopyTo(file, 10);
            Buffer.BlockCopy(dib, 0, file, 14, dib.Length);
            return file;
        }

        private static string FirstImageFile(IntPtr drop)
        {
            if (drop == IntPtr.Zero) return null;
            var count = DragQueryFileW(drop, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count && i < 64; i++)
            {
                var length = DragQueryFileW(drop, i, null, 0);
                if (length == 0 || length > 32767) continue;
                var buffer = new char[length + 1];
                if (DragQueryFileW(drop, i, buffer, (uint)buffer.Length) == 0) continue;
                var path = new string(buffer, 0, (int)length);
                if (IsImagePath(path)) return path;
            }
            return null;
        }

        private static bool IsImagePath(string path)
        {
            var ext = System.IO.Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".bmp";
        }

        private static byte[] ReadImageFile(string path)
        {
            try
            {
                var info = new System.IO.FileInfo(path);
                if (!info.Exists || info.Length <= 0 || info.Length > 256L * 1024 * 1024) return null;
                return System.IO.File.ReadAllBytes(path);
            }
            catch (System.IO.IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private string ReadClipboardText()
        {
            try
            {
                if (!OpenClipboard(_hwnd)) return null;
                try
                {
                    var handle = GetClipboardData(13 /*CF_UNICODETEXT*/);
                    if (handle == IntPtr.Zero) return string.Empty;
                    var ptr = GlobalLock(handle);
                    if (ptr == IntPtr.Zero) return string.Empty;
                    try { return Marshal.PtrToStringUni(ptr) ?? string.Empty; }
                    finally { GlobalUnlock(handle); }
                }
                finally { CloseClipboard(); }
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        private void WriteClipboardText(string text)
        {
            try
            {
                if (!OpenClipboard(_hwnd)) return;
                try
                {
                    EmptyClipboard();
                    var chars = (text ?? string.Empty).ToCharArray();
                    var bytes = (chars.Length + 1) * 2;
                    var handle = GlobalAlloc(0x0002 /*GMEM_MOVEABLE*/, new UIntPtr((uint)bytes));
                    if (handle == IntPtr.Zero) return;
                    var ptr = GlobalLock(handle);
                    if (ptr == IntPtr.Zero) return;
                    Marshal.Copy(chars, 0, ptr, chars.Length);
                    Marshal.WriteInt16(ptr, chars.Length * 2, 0);
                    GlobalUnlock(handle);
                    // 交给剪贴板后内存归系统所有，不再由本进程释放。
                    SetClipboardData(13, handle);
                }
                finally { CloseClipboard(); }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        private static IntPtr _gdiplusToken;
        private static bool _gdiplusTried;

        /// <summary>用系统自带的 GDI+ 解码图片（JPEG / GIF / BMP / TIFF…）为 BGRA 位图；失败返回 null。</summary>
        private static ImageBitmap DecodeImage(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                if (!_gdiplusTried)
                {
                    _gdiplusTried = true;
                    var input = new GdiplusStartupInput { GdiplusVersion = 1 };
                    if (GdiplusStartup(out _gdiplusToken, ref input, IntPtr.Zero) != 0) _gdiplusToken = IntPtr.Zero;
                }
                if (_gdiplusToken == IntPtr.Zero) return null;
                var stream = SHCreateMemStream(bytes, (uint)bytes.Length);
                if (stream == IntPtr.Zero) return null;
                var bitmap = IntPtr.Zero;
                try
                {
                    if (GdipCreateBitmapFromStream(stream, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;
                    GdipGetImageWidth(bitmap, out var w);
                    GdipGetImageHeight(bitmap, out var h);
                    if (w == 0 || h == 0 || w > 30000 || h > 30000) return null;
                    var rect = new GpRect { X = 0, Y = 0, Width = (int)w, Height = (int)h };
                    var data = new BitmapData();
                    if (GdipBitmapLockBits(bitmap, ref rect, 1 /*读*/, 0x0026200A /*32bppARGB*/, ref data) != 0) return null;
                    try
                    {
                        // 大图按步长抽样到长边不超过 2400 像素：画布与放映都用不到更高的分辨率，内存与绘制开销小一个量级。
                        var step = Math.Max(1, (int)Math.Ceiling(Math.Max(w, h) / 2400.0));
                        var ow = (int)(w / step); var oh = (int)(h / step);
                        var bgra = new byte[ow * oh * 4];
                        var row = new byte[(int)w * 4];
                        var opaque = true;
                        for (var y = 0; y < oh; y++)
                        {
                            Marshal.Copy(IntPtr.Add(data.Scan0, y * step * data.Stride), row, 0, row.Length);
                            if (step == 1) Buffer.BlockCopy(row, 0, bgra, y * ow * 4, ow * 4);
                            else
                                for (var x = 0; x < ow; x++)
                                {
                                    var si = x * step * 4; var di = (y * ow + x) * 4;
                                    bgra[di] = row[si]; bgra[di + 1] = row[si + 1]; bgra[di + 2] = row[si + 2]; bgra[di + 3] = row[si + 3];
                                }
                        }
                        for (var i = 3; i < bgra.Length; i += 4) if (bgra[i] != 255) { opaque = false; break; }
                        return new ImageBitmap(ow, oh, bgra) { Opaque = opaque };
                    }
                    finally { GdipBitmapUnlockBits(bitmap, ref data); }
                }
                finally
                {
                    if (bitmap != IntPtr.Zero) GdipDisposeImage(bitmap);
                    Marshal.Release(stream);
                }
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GdiplusStartupInput
        {
            public uint GdiplusVersion;
            public IntPtr DebugEventCallback;
            public int SuppressBackgroundThread;
            public int SuppressExternalCodecs;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GpRect { public int X, Y, Width, Height; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapData
        {
            public uint Width, Height;
            public int Stride;
            public int PixelFormat;
            public IntPtr Scan0;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CompositionForm
        {
            public uint Style;
            public NativePoint Point;
            public NativeRect Area;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CandidateForm
        {
            public uint Index;
            public uint Style;
            public NativePoint Point;
            public NativeRect Area;
        }

        [DllImport("gdiplus.dll")] private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput input, IntPtr output);
        [DllImport("gdiplus.dll")] private static extern int GdipCreateBitmapFromStream(IntPtr stream, out IntPtr bitmap);
        [DllImport("gdiplus.dll")] private static extern int GdipGetImageWidth(IntPtr image, out uint width);
        [DllImport("gdiplus.dll")] private static extern int GdipGetImageHeight(IntPtr image, out uint height);
        [DllImport("gdiplus.dll")] private static extern int GdipBitmapLockBits(IntPtr bitmap, ref GpRect rect, uint flags, int format, ref BitmapData data);
        [DllImport("gdiplus.dll")] private static extern int GdipBitmapUnlockBits(IntPtr bitmap, ref BitmapData data);
        [DllImport("gdiplus.dll")] private static extern int GdipDisposeImage(IntPtr image);
        [DllImport("shlwapi.dll")] private static extern IntPtr SHCreateMemStream(byte[] init, uint size);
        [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref NativePoint point);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursorW(IntPtr instance, IntPtr name);
        [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(IntPtr drop, uint index, [Out] char[] buffer, uint size);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hwnd);
        [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hwnd, IntPtr himc);
        [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(IntPtr himc, ref CompositionForm form);
        [DllImport("imm32.dll")] private static extern bool ImmSetCandidateWindow(IntPtr himc, ref CandidateForm form);

        private static readonly string PerfLog = InitPerfLog();

        private static string InitPerfLog()
        {
            var path = Environment.GetEnvironmentVariable("VP_PERF_LOG");
            if (!string.IsNullOrEmpty(path)) Rasterizer.Profile = true;
            return string.IsNullOrEmpty(path) ? null : path;
        }

        /// <summary>把当前帧贴到窗口：BeginPaint → 建 DIB → StretchDIBits → EndPaint。</summary>
        private void Paint(IntPtr hwnd)
        {
            var ps = new PaintStruct();
            var hdc = BeginPaint(hwnd, ref ps);
            if (hdc != IntPtr.Zero)
            {
                // 每次重绘都从页面渲染管线取一帧：窗口尺寸变化、状态栏提示与放映切换都靠这条路径呈现。
                if (FrameSource != null && !_inPaint)
                {
                    _inPaint = true;
                    try
                    {
                        if (PerfLog == null) RenderFrame(FrameSource(), _metrics, null);
                        else
                        {
                            // 诊断：设了环境变量 VP_PERF_LOG=<文件> 时逐帧记录“生成绘制指令 / 光栅化”耗时。
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            var frame = FrameSource();
                            var buildMs = sw.Elapsed.TotalMilliseconds;
                            sw.Restart();
                            RenderFrame(frame, _metrics, null);
                            try { File.AppendAllText(PerfLog, $"build={buildMs:F1} raster={sw.Elapsed.TotalMilliseconds:F1} cmds={frame.Commands.Count} size={_frameWidth}x{_frameHeight} mode={_compositor.LastMode} px={_compositor.LastPixels} kinds={string.Join(",", Array.ConvertAll(Rasterizer.KindMs, v => v.ToString("F0")))}\n"); } catch (IOException) { }
                        }
                        LastRenderError = null;
                    }
                    catch (Exception ex)
                    {
                        // 单帧异常不终止消息循环（窗口保持上一帧），但必须留痕：否则界面会无声停更。
                        LastRenderError = ex.GetType().Name + ": " + ex.Message;
                    }
                    finally { _inPaint = false; }
                }
                if (_bgra != null && _frameWidth > 0 && _frameHeight > 0)
                {
                    var info = new BitmapInfo
                    {
                        header = new BitmapInfoHeader
                        {
                            size = (uint)Marshal.SizeOf(typeof(BitmapInfoHeader)),
                            width = _frameWidth,
                            height = -_frameHeight,   // 负高度：按自上而下的行序解释
                            planes = 1,
                            bitCount = 32,
                            compression = 0,
                        },
                    };
                    StretchDIBits(hdc, 0, 0, _frameWidth, _frameHeight, 0, 0, _frameWidth, _frameHeight,
                        _bgra, ref info, 0 /*DIB_RGB_COLORS*/, Srccopy);
                }
                EndPaint(hwnd, ref ps);
            }
            _needsPaint = false;
        }

        private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint style;
            public WndProc lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            // 窗口类名字段在 wndclassw 中为 LPCWSTR（按平台固定为 UTF-16），不能交给自动字符串编组
            // （默认按变长编码，经 Unicode 入口时会读到半个指针），因此显式按 UTF-16 空结尾传递。
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpszClassName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public int structSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string filter;
            public IntPtr customFilter;
            public int maxCustomFilter;
            public int filterIndex;
            public IntPtr file;
            public int maxFile;
            public IntPtr fileTitle;
            public int maxFileTitle;
            public IntPtr initialDir;
            public string title;
            public int flags;
            public short fileOffset;
            public short fileExtension;
            public string defExt;
            public IntPtr custData;
            public IntPtr hook;
            public string templateName;
            public IntPtr reservedPtr;
            public int reservedInt;
            public int flagsEx;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClass(ref WindowClass windowClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int command);

        [DllImport("user32.dll")]
        private static extern bool UpdateWindow(IntPtr hwnd);

        [DllImport("user32.dll", EntryPoint = "SetWindowTextW", CharSet = CharSet.Unicode)]
        private static extern bool SetWindowTextW(IntPtr hwnd, string text);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        // 64 位 user32 只导出带 W/A 后缀的版本；显式指定宽字符入口，避免依赖按 CharSet 的入口名回退。
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool AdjustWindowRect(ref NativeRect rect, int style, bool menu);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        private static extern bool TrackMouseEvent(ref TrackMouseEventInfo track);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr handles, bool waitAll, uint milliseconds, uint wakeMask);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileName(ref OpenFileName ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetSaveFileName(ref OpenFileName ofn);

        [StructLayout(LayoutKind.Sequential)]
        private struct Message
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintStruct
        {
            public IntPtr hdc;
            public bool erase;
            public Rect16 paint;
            public bool restore;
            public bool incUpdate;
            public int reserved0, reserved1, reserved2, reserved3, reserved4, reserved5, reserved6, reserved7;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect16
        {
            public int left, top, right, bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public uint size;
            public int width;
            public int height;
            public ushort planes;
            public ushort bitCount;
            public uint compression;
            public uint sizeImage;
            public int xPelsPerMeter;
            public int yPelsPerMeter;
            public uint clrUsed;
            public uint clrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public BitmapInfoHeader header;
            public uint colors;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SetCapture(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern int GetDoubleClickTime();

        [DllImport("user32.dll", EntryPoint = "PeekMessageW", CharSet = CharSet.Unicode)]
        private static extern bool PeekMessageW(out Message msg, IntPtr hwnd, uint min, uint max, uint remove);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref Message msg);

        [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
        private static extern IntPtr DispatchMessageW(ref Message msg);

        [StructLayout(LayoutKind.Sequential)]
        private struct TrackMouseEventInfo
        {
            public uint size;
            public uint flags;
            public IntPtr track;
            public uint hoverTime;
        }

        /// <summary>
        /// 原生 MINMAXINFO：五个 POINT（各两个 int，共 40 字节）。字段类型必须与系统结构同形——
        /// 若按 RECT（四个 int）声明，读取会越过系统缓冲区、写回会破坏其后的内存。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public NativePoint Reserved;
            public NativePoint MaxSize;
            public NativePoint MaxPosition;
            public NativePoint MinTrackSize;
            public NativePoint MaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern void PostQuitMessage(int code);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hwnd, ref PaintStruct ps);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct ps);

        [DllImport("gdi32.dll")]
        private static extern int StretchDIBits(IntPtr hdc, int xDest, int yDest, int wDest, int hDest,
            int xSrc, int ySrc, int wSrc, int hSrc, byte[] bits, ref BitmapInfo info, uint usage, uint rop);
    }

    /// <summary>文件对话框参数规范：两端用同一套标题、过滤器与建议文件名，差异只在系统控件外观。</summary>
    public readonly struct FileDialogSpec
    {
        public FileDialogSpec(string action, string suggestedPath)
        {
            var image = string.Equals(action, "openImage", StringComparison.OrdinalIgnoreCase);
            var pdf = string.Equals(action, "exportPdf", StringComparison.OrdinalIgnoreCase);
            IsOpen = image || string.Equals(action, "open", StringComparison.OrdinalIgnoreCase);
            var save = !IsOpen;
            Extension = pdf ? "pdf" : "pptx";
            FilterLabel = image ? "图片" : pdf ? "PDF 文档" : "PowerPoint 演示文稿";
            Title = image ? "插入图片" : pdf ? "导出为 PDF" : save ? "保存演示文稿" : "打开演示文稿";
            Filter = pdf ? "PDF 文档 (*.pdf)\0*.pdf\0所有文件 (*.*)\0*.*\0\0" : image
                ? "图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp)\0*.png;*.jpg;*.jpeg;*.gif;*.bmp\0所有文件 (*.*)\0*.*\0\0"
                : save ? "PowerPoint 演示文稿 (*.pptx)\0*.pptx\0所有文件 (*.*)\0*.*\0\0"
                : "演示文稿、放映文件与模板 (*.pptx;*.ppsx;*.potx)\0*.pptx;*.ppsx;*.potx\0所有文件 (*.*)\0*.*\0\0";
            SuggestedName = string.IsNullOrEmpty(suggestedPath) ? (save ? "未命名演示文稿." + Extension : null)
                : pdf ? Path.GetFileNameWithoutExtension(suggestedPath) + ".pdf" : Path.GetFileName(suggestedPath);
            var dir = string.IsNullOrEmpty(suggestedPath) ? null : Path.GetDirectoryName(suggestedPath);
            InitialDirectory = string.IsNullOrEmpty(dir) ? null : dir;
        }

        /// <summary>是否“打开”类对话框（打开文稿、插入图片）；否则为保存。</summary>
        public bool IsOpen { get; }

        public string Title { get; }

        public string Filter { get; }

        /// <summary>保存类对话框的默认扩展名（不带点）。</summary>
        public string Extension { get; }

        /// <summary>过滤器的显示名（Linux 对话框用）。</summary>
        public string FilterLabel { get; }

        public string SuggestedName { get; }

        public string InitialDirectory { get; }
    }
}
