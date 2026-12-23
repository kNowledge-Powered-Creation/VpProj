using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using VpProj.Play.Platform;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Shell;

namespace VpProj.Hosts
{
    /// <summary>
    /// Linux 桌面宿主：直接调用 libX11 建窗口、收键盘鼠标、把位图贴到窗口（Wayland 会话经 XWayland 运行）。
    /// 只依赖每个 Linux 桌面都带的 libX11；光标主题、多屏枚举、图片解码、系统文件对话框是可选增强，
    /// 对应的库或程序不存在时各自退回内置实现，不影响启动。
    /// 本文件是窗口与输入；剪贴板、光标、图片解码与文件对话框在同名的 Services / FileDialog 两个文件里。
    /// </summary>
    public sealed unsafe partial class LinuxDesktopHost : DesktopHost
    {
        private const string X11 = "libX11.so.6";

        // 事件类型
        private const int KeyPressEvent = 2, ButtonPressEvent = 4, ButtonReleaseEvent = 5, MotionNotifyEvent = 6,
            LeaveNotifyEvent = 8, FocusInEvent = 9, FocusOutEvent = 10, ExposeEvent = 12, ConfigureNotifyEvent = 22,
            PropertyNotifyEvent = 28, SelectionClearEvent = 29, SelectionRequestEvent = 30, SelectionNotifyEvent = 31,
            ClientMessageEvent = 33, MappingNotifyEvent = 34;

        // 事件掩码：按键、指针、进入离开、重绘、尺寸、焦点、属性变化
        private const long EventMask = (1L << 0) | (1L << 1) | (1L << 2) | (1L << 3) | (1L << 4) | (1L << 5) | (1L << 6)
                                       | (1L << 15) | (1L << 17) | (1L << 21) | (1L << 22);
        private const long SubstructureMask = (1L << 19) | (1L << 20);

        private const int ShiftMask = 1, ControlMask = 4, AltMask = 8;

        private IntPtr _display;
        private IntPtr _window;
        private IntPtr _root;
        private IntPtr _gc;
        private IntPtr _visual;
        private IntPtr _image;
        private IntPtr _xim, _xic;
        private int _screen;
        private int _depth;
        private int _imageWidth, _imageHeight;
        private int _width, _height;
        private int _screenWidth, _screenHeight;
        private double _scale = 1.0;
        private bool _displayTried;
        private bool _hasWindowManager;
        private bool _closed;
        private bool _needsPaint;
        private bool _needsBlit;
        private bool _inPaint;
        private bool _fullScreen;
        private bool _positionStyle;
        private int _savedX, _savedY, _savedW, _savedH;
        private byte[] _bgra;
        private int _frameWidth, _frameHeight;
        private long _lastInputTick = Environment.TickCount64;
        private readonly IntPtr _event = Marshal.AllocHGlobal(256);
        private readonly IntPtr _scratch = Marshal.AllocHGlobal(256);
        private HostMetrics _metrics = new HostMetrics(Window.MinWidth, Window.MinHeight, 1.0);
        private static XErrorHandler _errorHandler;   // 委托必须存活，否则回收后 Xlib 回调落空

        private IntPtr _wmProtocols, _wmDeleteWindow, _netWmPing, _netWmName, _netWmState, _netWmStateFullscreen,
            _netWmStateMaxVert, _netWmStateMaxHorz, _utf8String, _clipboardAtom, _targetsAtom, _textAtom,
            _textPlainUtf8Atom, _incrAtom, _clipProperty, _stringAtom, _atomAtom;

        public LinuxDesktopHost(string appName, string version) : base(appName, version)
        {
            // 放映请求全屏时由窗口层执行：多屏时先把窗口挪到目标屏，再向窗口管理器申请全屏。
            FullScreenSwitch = (fullScreen, target) =>
            {
                if (_window == IntPtr.Zero) return "窗口尚未建立";
                if (fullScreen && !_fullScreen && target.W > 0 && target.H > 0 && (target.X != 0 || target.Y != 0))
                    XMoveWindow(_display, _window, (int)target.X, (int)target.Y);
                SetFullScreen(fullScreen);
                return null;
            };
        }

        public override PlatformKind Platform => PlatformKind.Linux;

        public override IntPtr WindowHandle => _window;

        public override bool HasNativeWindow => _window != IntPtr.Zero;

        public override HostMetrics Metrics => _metrics;

        /// <summary>有窗口管理器时由它画标题栏与窗口按钮；没有窗口管理器（裸 X 服务器）时页面自绘标题栏。</summary>
        public override bool UsesSystemTitleBar => EnsureDisplay() && _hasWindowManager;

        /// <summary>没能建立窗口时的原因（给启动程序打印，告诉用户缺什么）。</summary>
        public string StartupDiagnostic { get; private set; }

        // ---------------------------------------------------------------- 连接与建窗

        private bool EnsureDisplay()
        {
            if (_display != IntPtr.Zero) return true;
            if (_displayTried) return false;
            _displayTried = true;
            if (!OperatingSystem.IsLinux()) { StartupDiagnostic = "当前系统不是 Linux"; return false; }
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                StartupDiagnostic = "没有图形会话（环境变量 DISPLAY 为空）：请在桌面环境的终端里启动，或先设置 DISPLAY";
                return false;
            }
            if (!NativeLibrary.TryLoad(X11, out _))
            {
                StartupDiagnostic = "找不到 libX11.so.6：请安装 X11 客户端库（Debian/Ubuntu：sudo apt install libx11-6；Fedora：sudo dnf install libX11）";
                return false;
            }
            try
            {
                // 输入法（XIM）按进程的字符集环境工作：先把 C 运行库的字符集设成用户环境，取不到就用通用 UTF-8。
                if (setlocale(0 /*LC_CTYPE*/, "") == IntPtr.Zero || XSupportsLocale() == 0)
                    if (setlocale(0, "C.UTF-8") == IntPtr.Zero) setlocale(0, "en_US.UTF-8");
                XSetLocaleModifiers("");
                _display = XOpenDisplay(IntPtr.Zero);
            }
            catch (DllNotFoundException ex) { StartupDiagnostic = "加载 X11 库失败：" + ex.Message; return false; }
            catch (EntryPointNotFoundException ex) { StartupDiagnostic = "X11 库不完整：" + ex.Message; return false; }
            if (_display == IntPtr.Zero)
            {
                StartupDiagnostic = "连不上图形会话 " + Environment.GetEnvironmentVariable("DISPLAY") + "：请确认桌面已登录且当前用户有权访问";
                return false;
            }
            // 单次 X 请求出错（例如回复剪贴板时对方窗口已关）不应让整个程序退出：只记下来。
            _errorHandler = (_, __) => 0;
            XSetErrorHandler(_errorHandler);
            _screen = XDefaultScreen(_display);
            _root = XRootWindow(_display, _screen);
            _visual = XDefaultVisual(_display, _screen);
            _depth = XDefaultDepth(_display, _screen);
            _screenWidth = XDisplayWidth(_display, _screen);
            _screenHeight = XDisplayHeight(_display, _screen);

            _wmProtocols = Atom("WM_PROTOCOLS");
            _wmDeleteWindow = Atom("WM_DELETE_WINDOW");
            _netWmPing = Atom("_NET_WM_PING");
            _netWmName = Atom("_NET_WM_NAME");
            _netWmState = Atom("_NET_WM_STATE");
            _netWmStateFullscreen = Atom("_NET_WM_STATE_FULLSCREEN");
            _netWmStateMaxVert = Atom("_NET_WM_STATE_MAXIMIZED_VERT");
            _netWmStateMaxHorz = Atom("_NET_WM_STATE_MAXIMIZED_HORZ");
            _utf8String = Atom("UTF8_STRING");
            _clipboardAtom = Atom("CLIPBOARD");
            _targetsAtom = Atom("TARGETS");
            _textAtom = Atom("TEXT");
            _textPlainUtf8Atom = Atom("text/plain;charset=utf-8");
            _incrAtom = Atom("INCR");
            _clipProperty = Atom("VP_PROJ_CLIPBOARD");
            _stringAtom = new IntPtr(31);   // XA_STRING
            _atomAtom = new IntPtr(4);      // XA_ATOM
            _hasWindowManager = HasProperty(_root, Atom("_NET_SUPPORTING_WM_CHECK"));
            _scale = DetectScale();
            PlaybackHosts.LinuxScreens = ReadScreens;
            PlaybackHosts.LinuxIdle = () => Environment.TickCount64 - _lastInputTick;
            return true;
        }

        private IntPtr Atom(string name) => XInternAtom(_display, name, 0);

        private bool HasProperty(IntPtr window, IntPtr property)
        {
            if (XGetWindowProperty(_display, window, property, IntPtr.Zero, new IntPtr(1), 0, IntPtr.Zero,
                    out _, out _, out var items, out _, out var data) != 0) return false;
            if (data != IntPtr.Zero) XFree(data);
            return items != IntPtr.Zero;
        }

        /// <summary>
        /// 界面缩放：环境变量 VP_SCALE 优先（用户手动指定），其次桌面写进 X 资源的 Xft.dpi（GNOME / KDE / Xfce 的
        /// “缩放”设置都落在这里），再次 GDK_SCALE；都没有时按 1.0，不猜。
        /// </summary>
        private double DetectScale()
        {
            double value;
            var forced = Environment.GetEnvironmentVariable("VP_SCALE");
            if (!string.IsNullOrEmpty(forced) && double.TryParse(forced, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0.5 && value <= 4) return value;
            try
            {
                var dpi = Marshal.PtrToStringAnsi(XGetDefault(_display, "Xft", "dpi"));
                if (!string.IsNullOrEmpty(dpi) && double.TryParse(dpi, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 48 && value <= 480)
                    return Math.Max(1.0, Math.Round(value / 96.0 * 4) / 4);
            }
            catch (EntryPointNotFoundException) { }
            var gdk = Environment.GetEnvironmentVariable("GDK_SCALE");
            if (!string.IsNullOrEmpty(gdk) && double.TryParse(gdk, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 1 && value <= 4) return value;
            return 1.0;
        }

        /// <summary>屏幕表：有 Xinerama 时逐块给出（多屏放映用），否则整个 X 屏幕算一块。</summary>
        private IReadOnlyList<ScreenInfo> ReadScreens()
        {
            var list = new List<ScreenInfo>(2);
            if (_display == IntPtr.Zero) return list;
            try
            {
                if (NativeLibrary.TryLoad("libXinerama.so.1", out _) && XineramaIsActive(_display) != 0)
                {
                    var data = XineramaQueryScreens(_display, out var count);
                    if (data != IntPtr.Zero)
                    {
                        for (var i = 0; i < count && i < 8; i++)
                        {
                            var p = IntPtr.Add(data, i * 12);
                            var r = new RectD(Marshal.ReadInt16(p, 4), Marshal.ReadInt16(p, 6),
                                Math.Max((short)1, Marshal.ReadInt16(p, 8)), Math.Max((short)1, Marshal.ReadInt16(p, 10)));
                            var primary = r.X == 0 && r.Y == 0;
                            list.Add(new ScreenInfo("screen-" + i, r, r, primary ? ScreenRole.BuiltIn : ScreenRole.Projector,
                                primary ? "主屏" : "屏幕 " + (i + 1)));
                        }
                        XFree(data);
                    }
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            if (list.Count == 0)
            {
                var all = new RectD(0, 0, Math.Max(1, _screenWidth), Math.Max(1, _screenHeight));
                list.Add(new ScreenInfo("primary", all, all, ScreenRole.BuiltIn, "主屏"));
            }
            return list;
        }

        public override bool CreateAndShow(HostMetrics metrics)
        {
            if (_window != IntPtr.Zero) return true;
            if (!EnsureDisplay()) return false;
            if (_depth != 24 && _depth != 32)
            {
                StartupDiagnostic = "图形会话的颜色深度为 " + _depth + " 位：本程序需要 24 位真彩色";
                return false;
            }
            // 初始尺寸：设计尺寸 × 缩放，但不超过屏幕（有窗口管理器时给标题栏和面板留出余量）。
            var maxW = _hasWindowManager ? _screenWidth - 16 : _screenWidth;
            var maxH = _hasWindowManager ? _screenHeight - 72 : _screenHeight;
            _width = Math.Max(320, Math.Min((int)Math.Round(metrics.Width * _scale), maxW));
            _height = Math.Max(240, Math.Min((int)Math.Round(metrics.Height * _scale), maxH));
            var x = Math.Max(0, (_screenWidth - _width) / 2);
            var y = Math.Max(0, (_screenHeight - _height) / 3);
            _window = XCreateSimpleWindow(_display, _root, x, y, (uint)_width, (uint)_height, 0, UIntPtr.Zero, new UIntPtr(0xFFFFFF));
            if (_window == IntPtr.Zero) { StartupDiagnostic = "X 服务器拒绝建立窗口"; return false; }
            // 不设背景：尺寸变化时由本程序整帧贴图，系统先擦一遍只会闪白。
            XSetWindowBackgroundPixmap(_display, _window, IntPtr.Zero);
            XSelectInput(_display, _window, new IntPtr(EventMask));

            var protocols = stackalloc IntPtr[2];
            protocols[0] = _wmDeleteWindow; protocols[1] = _netWmPing;
            XSetWMProtocols(_display, _window, protocols, 2);

            // 窗口类名（任务栏分组、窗口规则都认它）与进程号。
            var cls = Encoding.UTF8.GetBytes("vp-proj\0VP Proj\0");
            XChangeProperty(_display, _window, new IntPtr(67) /*WM_CLASS*/, _stringAtom, 8, 0, cls, cls.Length);
            var pid = new[] { (long)Environment.ProcessId };
            XChangeProperty(_display, _window, Atom("_NET_WM_PID"), new IntPtr(6) /*CARDINAL*/, 32, 0, pid, 1);

            // 最小尺寸与初始位置。最小尺寸给得比设计下限小：窗口缩到设计下限以下时界面按比例缩小（见 MetricsForClient），
            // 这样半屏平铺、小屏幕都放得下，而不是被窗口管理器卡住。
            var hints = stackalloc byte[80];
            new Span<byte>(hints, 80).Clear();
            *(long*)hints = (1L << 4) /*PMinSize*/ | (1L << 2) /*PPosition*/;
            *(int*)(hints + 8) = x; *(int*)(hints + 12) = y;
            *(int*)(hints + 24) = Math.Min(640, _width);
            *(int*)(hints + 28) = Math.Min(400, _height);
            XSetWMNormalHints(_display, _window, (IntPtr)hints);

            _gc = XCreateGC(_display, _window, IntPtr.Zero, IntPtr.Zero);
            _metrics = MetricsForClient(_width, _height);
            SetTitleCore(AppName);
            SetWindowIcon();
            OpenInputMethod();
            InstallSystemServices();
            XMapWindow(_display, _window);
            XFlush(_display);
            _needsPaint = true;
            return true;
        }

        /// <summary>
        /// 把窗口像素尺寸换算成设计单位。窗口比“最小设计尺寸 × 桌面缩放”还小时（小屏幕配高缩放），
        /// 把本窗口的缩放降到刚好放下最小设计尺寸：界面整体变小，但不会有一部分被裁到窗口外面。
        /// </summary>
        private HostMetrics MetricsForClient(int clientWidth, int clientHeight)
        {
            var scale = _scale <= 0 ? 1.0 : _scale;
            scale = Math.Min(scale, Math.Min(clientWidth / (double)Window.MinWidth, clientHeight / (double)Window.MinHeight));
            scale = Math.Max(0.5, scale);
            return new HostMetrics(Math.Max(Window.MinWidth, clientWidth / scale),
                Math.Max(Window.MinHeight, clientHeight / scale), scale);
        }

        /// <summary>当前生效的缩放（设备像素 ÷ 设计单位）：指针坐标、输入法位置都按它换算。</summary>
        private double Scale => _metrics.InterfaceScale <= 0 ? 1.0 : _metrics.InterfaceScale;

        /// <summary>
        /// 输入法：先要“跟随光标”的组字方式（候选窗贴着文字光标），输入法不支持就退到“输入法自己找地方显示”。
        /// 没有输入法服务时 Xlib 自带的本地输入法仍能把按键转成 UTF-8 文字（含死键与组合键）。
        /// </summary>
        private void OpenInputMethod()
        {
            try
            {
                _xim = XOpenIM(_display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (_xim == IntPtr.Zero)
                {
                    // 用户环境指定的输入法服务没在运行：退回 Xlib 本地输入法。
                    XSetLocaleModifiers("@im=none");
                    _xim = XOpenIM(_display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
                if (_xim == IntPtr.Zero) return;
                var spot = stackalloc short[2];
                spot[0] = 0; spot[1] = 0;
                var list = XVaCreateNestedList(0, "spotLocation", (IntPtr)spot, IntPtr.Zero);
                if (list != IntPtr.Zero)
                {
                    _xic = XCreateIC(_xim, "inputStyle", new IntPtr(0x0004 | 0x0400), "clientWindow", _window,
                        "focusWindow", _window, "preeditAttributes", list, IntPtr.Zero);
                    XFree(list);
                    _positionStyle = _xic != IntPtr.Zero;
                }
                if (_xic == IntPtr.Zero)
                    _xic = XCreateIC(_xim, "inputStyle", new IntPtr(0x0008 | 0x0400), "clientWindow", _window,
                        "focusWindow", _window, IntPtr.Zero);
                if (_xic != IntPtr.Zero) XSetICFocus(_xic);
            }
            catch (EntryPointNotFoundException) { _xic = IntPtr.Zero; }
        }

        // ---------------------------------------------------------------- 窗口操作

        private string _title;

        public override void SetTitle(string title)
        {
            if (_window == IntPtr.Zero) return;
            if (string.Equals(title, _title, StringComparison.Ordinal)) return;
            SetTitleCore(title ?? AppName);
        }

        private void SetTitleCore(string title)
        {
            _title = title;
            var utf8 = Encoding.UTF8.GetBytes(title);
            XChangeProperty(_display, _window, _netWmName, _utf8String, 8, 0, utf8, utf8.Length);
            XChangeProperty(_display, _window, Atom("_NET_WM_ICON_NAME"), _utf8String, 8, 0, utf8, utf8.Length);
            // 老式窗口管理器只认 WM_NAME（Latin-1）：非 Latin-1 字符换成问号，至少英文部分可读。
            var latin = new byte[title.Length];
            for (var i = 0; i < title.Length; i++) latin[i] = title[i] < 256 ? (byte)title[i] : (byte)'?';
            XChangeProperty(_display, _window, new IntPtr(39) /*WM_NAME*/, _stringAtom, 8, 0, latin, latin.Length);
        }

        /// <summary>窗口图标（任务栏、切换器里显示）：品牌色圆角方块加 “VP” 字样，用本程序自己的绘制管线画出来。</summary>
        private void SetWindowIcon()
        {
            try
            {
                var data = new List<long>();
                foreach (var size in new[] { 32, 64 })
                {
                    var surface = new Surface();
                    var k = size / 32.0;
                    surface.Fill(new Rect(0, 0, 32, 32), Tokens.Parse(Tokens.Brand));
                    surface.Label("VP", new Rect(0, 0, 32, 32), TextStyle.PageTitle.WithColor(Tokens.Parse(Tokens.Surface)), TextAlign.Center);
                    var raster = new Rasterizer(size, size, k);
                    raster.Render(surface);
                    var px = raster.Pixels;
                    data.Add(size); data.Add(size);
                    var radius = size * 0.22;
                    for (var y = 0; y < size; y++)
                        for (var x = 0; x < size; x++)
                        {
                            // 圆角之外透明：到最近圆心的距离超过半径的角上像素不画。
                            var cx = x + 0.5 < radius ? radius : x + 0.5 > size - radius ? size - radius : x + 0.5;
                            var cy = y + 0.5 < radius ? radius : y + 0.5 > size - radius ? size - radius : y + 0.5;
                            var dx = x + 0.5 - cx; var dy = y + 0.5 - cy;
                            var inside = dx * dx + dy * dy <= radius * radius;
                            var i = (y * size + x) * 4;
                            data.Add(inside ? (long)(0xFF000000u | (uint)(px[i + 2] << 16) | (uint)(px[i + 1] << 8) | px[i]) : 0L);
                        }
                }
                var array = data.ToArray();
                XChangeProperty(_display, _window, Atom("_NET_WM_ICON"), new IntPtr(6) /*CARDINAL*/, 32, 0, array, array.Length);
            }
            catch (Exception) { /* 图标只是装饰：画不出来不影响建窗 */ }
        }

        public override void SetFullScreen(bool fullScreen)
        {
            if (_window == IntPtr.Zero || fullScreen == _fullScreen) return;
            if (_hasWindowManager)
            {
                SendWmState(fullScreen ? 1 : 0, _netWmStateFullscreen, IntPtr.Zero);
            }
            else if (fullScreen)
            {
                // 没有窗口管理器：自己铺满屏幕，退出时还原。
                XGetGeometry(_display, _window, out _, out _savedX, out _savedY, out var w, out var h, out _, out _);
                _savedW = (int)w; _savedH = (int)h;
                XMoveResizeWindow(_display, _window, 0, 0, (uint)_screenWidth, (uint)_screenHeight);
                XRaiseWindow(_display, _window);
            }
            else if (_savedW > 0 && _savedH > 0)
            {
                XMoveResizeWindow(_display, _window, _savedX, _savedY, (uint)_savedW, (uint)_savedH);
            }
            _fullScreen = fullScreen;
            XFlush(_display);
        }

        /// <summary>向窗口管理器申请改窗口状态（EWMH）：action 0 取消、1 设置、2 切换。</summary>
        private void SendWmState(int action, IntPtr first, IntPtr second)
        {
            var e = (long*)_scratch;
            new Span<byte>((void*)_scratch, 192).Clear();
            *(int*)_scratch = ClientMessageEvent;
            e[2] = 1;                       // send_event
            e[3] = (long)_display;
            e[4] = (long)_window;
            e[5] = (long)_netWmState;
            *(int*)((byte*)_scratch + 48) = 32;
            e[7] = action; e[8] = (long)first; e[9] = (long)second; e[10] = 1 /*来自普通应用*/;
            XSendEvent(_display, _root, 0, new IntPtr(SubstructureMask), _scratch);
        }

        public override void Invalidate()
        {
            if (_window == IntPtr.Zero) return;
            _needsPaint = true;
        }

        public override void Minimize()
        {
            if (_window == IntPtr.Zero) return;
            XIconifyWindow(_display, _window, _screen);
            XFlush(_display);
        }

        public override void ToggleMaximize()
        {
            if (_window == IntPtr.Zero || !_hasWindowManager) return;
            SendWmState(2, _netWmStateMaxVert, _netWmStateMaxHorz);
            XFlush(_display);
        }

        public Rect CaretPosition { get; private set; }

        public override void PositionCandidateWindow(Rect caret)
        {
            if (caret.X == CaretPosition.X && caret.Y == CaretPosition.Y && caret.H == CaretPosition.H) return;
            CaretPosition = caret;
            if (_xic == IntPtr.Zero || !_positionStyle || caret.H <= 0) return;
            try
            {
                var spot = stackalloc short[2];
                spot[0] = (short)Math.Max(0, Math.Min(short.MaxValue, Math.Round(caret.X * Scale)));
                spot[1] = (short)Math.Max(0, Math.Min(short.MaxValue, Math.Round((caret.Y + caret.H) * Scale)));
                var list = XVaCreateNestedList(0, "spotLocation", (IntPtr)spot, IntPtr.Zero);
                if (list == IntPtr.Zero) return;
                XSetICValues(_xic, "preeditAttributes", list, IntPtr.Zero);
                XFree(list);
            }
            catch (EntryPointNotFoundException) { }
        }

        public override void Close()
        {
            if (_display == IntPtr.Zero) { _closed = true; return; }
            if (_window != IntPtr.Zero)
            {
                if (_xic != IntPtr.Zero) { XDestroyIC(_xic); _xic = IntPtr.Zero; }
                if (_xim != IntPtr.Zero) { XCloseIM(_xim); _xim = IntPtr.Zero; }
                DropImage();
                if (_gc != IntPtr.Zero) { XFreeGC(_display, _gc); _gc = IntPtr.Zero; }
                XDestroyWindow(_display, _window);
                _window = IntPtr.Zero;
            }
            XCloseDisplay(_display);
            _display = IntPtr.Zero;
            _closed = true;
        }

        // ---------------------------------------------------------------- 消息泵与绘制

        /// <summary>
        /// 消息泵：先把已到的事件处理完，页面失效就画一帧并贴到窗口，然后在 X 连接上等新事件（最多等给定毫秒）。
        /// 等待用 poll 阻塞而不是空转：空闲时不占 CPU。
        /// </summary>
        public override HostPulse PumpMessages(int milliseconds)
        {
            if (_window == IntPtr.Zero) return _closed ? HostPulse.Closed : HostPulse.Idle;
            DrainEvents();
            if (_closed) return HostPulse.Closed;
            if (_needsPaint || _needsBlit) Paint();
            ApplyCursor();
            if (milliseconds > 0 && XPending(_display) == 0) WaitForEvents(milliseconds);
            return _closed ? HostPulse.Closed : HostPulse.Idle;
        }

        private void DrainEvents()
        {
            while (_window != IntPtr.Zero && XPending(_display) > 0)
            {
                XNextEvent(_display, _event);
                // 输入法先过目每个事件：被它吃掉的按键（正在组字）不再交给页面。
                if (XFilterEvent(_event, IntPtr.Zero) != 0) continue;
                HandleEvent();
            }
            FlushMotion();
        }

        private void WaitForEvents(int milliseconds)
        {
            var fd = new PollFd { Fd = XConnectionNumber(_display), Events = 1 /*POLLIN*/ };
            poll(ref fd, 1, milliseconds);
        }

        private readonly FrameCompositor _compositor = new FrameCompositor
        {
            Incremental = Environment.GetEnvironmentVariable("VP_FULL_REDRAW") != "1",
        };

        private static readonly string PerfLog = InitPerfLog();

        private static string InitPerfLog()
        {
            var path = Environment.GetEnvironmentVariable("VP_PERF_LOG");
            if (!string.IsNullOrEmpty(path)) Rasterizer.Profile = true;
            return string.IsNullOrEmpty(path) ? null : path;
        }

        private void Paint()
        {
            if (_inPaint) return;
            _inPaint = true;
            try
            {
                if (_needsPaint && FrameSource != null)
                {
                    _needsPaint = false;
                    try
                    {
                        var sw = PerfLog == null ? null : System.Diagnostics.Stopwatch.StartNew();
                        var frame = FrameSource();
                        var buildMs = sw?.Elapsed.TotalMilliseconds ?? 0;
                        sw?.Restart();
                        RenderFrame(frame, _metrics, null);
                        if (PerfLog != null)
                        {
                            try { File.AppendAllText(PerfLog, $"build={buildMs:F1} raster={sw.Elapsed.TotalMilliseconds:F1} cmds={frame.Commands.Count} size={_frameWidth}x{_frameHeight} mode={_compositor.LastMode} px={_compositor.LastPixels}\n"); }
                            catch (IOException) { }
                        }
                        LastRenderError = null;
                    }
                    catch (Exception ex)
                    {
                        // 单帧异常不终止消息循环（窗口保持上一帧），但必须留痕：否则界面会无声停更。
                        LastRenderError = ex.GetType().Name + ": " + ex.Message;
                    }
                }
                _needsPaint = false;
                if (_needsBlit) Blit(null);
            }
            finally { _inPaint = false; }
        }

        public override string RenderFrame(Surface surface, HostMetrics metrics, string outPath)
        {
            // 保留上一帧，只重画变化的区域；尺寸或缩放变化时自动整帧重画。
            var scale = metrics.InterfaceScale <= 0 ? 1.0 : metrics.InterfaceScale;
            var raster = _compositor.Render(surface,
                (int)Math.Max(1, Math.Round(metrics.Width * scale)), (int)Math.Max(1, Math.Round(metrics.Height * scale)), scale);
            var sizeChanged = !ReferenceEquals(_bgra, raster.Pixels);
            _bgra = raster.Pixels;
            _frameWidth = raster.Width;
            _frameHeight = raster.Height;
            if (_window != IntPtr.Zero)
            {
                if (sizeChanged || _needsBlit || _compositor.LastRegions == null) Blit(null);
                else Blit(_compositor.LastRegions);
            }
            if (string.IsNullOrEmpty(outPath)) return null;
            File.WriteAllBytes(outPath, raster.ToPng());
            return Path.GetFullPath(outPath);
        }

        /// <summary>把当前帧贴到窗口：regions 为空表示整帧，否则只贴这些矩形（悬浮、打字时每帧只传几千像素）。</summary>
        private void Blit(IReadOnlyList<(int X0, int Y0, int X1, int Y1)> regions)
        {
            _needsBlit = false;
            if (_window == IntPtr.Zero || _bgra == null || _frameWidth <= 0 || _frameHeight <= 0) return;
            if (_image == IntPtr.Zero || _imageWidth != _frameWidth || _imageHeight != _frameHeight)
            {
                DropImage();
                _image = XCreateImage(_display, _visual, (uint)_depth, 2 /*ZPixmap*/, 0, IntPtr.Zero,
                    (uint)_frameWidth, (uint)_frameHeight, 32, _frameWidth * 4);
                if (_image == IntPtr.Zero) return;
                _imageWidth = _frameWidth; _imageHeight = _frameHeight;
            }
            fixed (byte* pixels = _bgra)
            {
                // 位图结构里的数据指针只在本次调用期间指向托管数组（已固定）；XPutImage 返回前已把像素写进请求。
                Marshal.WriteIntPtr(_image, 16, (IntPtr)pixels);
                if (regions == null)
                    XPutImage(_display, _window, _gc, _image, 0, 0, 0, 0, (uint)_frameWidth, (uint)_frameHeight);
                else
                    foreach (var r in regions)
                    {
                        var w = Math.Min(r.X1, _frameWidth) - r.X0; var h = Math.Min(r.Y1, _frameHeight) - r.Y0;
                        if (w > 0 && h > 0) XPutImage(_display, _window, _gc, _image, r.X0, r.Y0, r.X0, r.Y0, (uint)w, (uint)h);
                    }
                Marshal.WriteIntPtr(_image, 16, IntPtr.Zero);
            }
            XFlush(_display);
        }

        private void DropImage()
        {
            if (_image == IntPtr.Zero) return;
            Marshal.WriteIntPtr(_image, 16, IntPtr.Zero);   // 像素归托管数组所有，这里只释放结构本身
            XFree(_image);
            _image = IntPtr.Zero;
        }

        // ---------------------------------------------------------------- 事件

        private int EventInt(int offset) => Marshal.ReadInt32(_event, offset);

        private IntPtr EventPtr(int offset) => Marshal.ReadIntPtr(_event, offset);

        private void HandleEvent()
        {
            var type = EventInt(0);
            if (type != MotionNotifyEvent) FlushMotion();
            switch (type)
            {
                case ExposeEvent:
                    if (EventInt(56) == 0) _needsBlit = true;
                    break;
                case ConfigureNotifyEvent:
                {
                    var w = EventInt(56); var h = EventInt(60);
                    if (w > 0 && h > 0 && (w != _width || h != _height))
                    {
                        _width = w; _height = h;
                        _metrics = MetricsForClient(w, h);
                        _needsPaint = true;
                    }
                    break;
                }
                case ClientMessageEvent:
                    if (EventPtr(40) != _wmProtocols) break;
                    if (EventPtr(56) == _wmDeleteWindow)
                    {
                        if (_modalDepth > 0) { _modalCloseRequested = true; break; }
                        if (CloseQuery == null || CloseQuery()) Close();
                    }
                    else if (EventPtr(56) == _netWmPing)
                    {
                        // 窗口管理器探活：原样回给根窗口，否则会被判成“无响应”。
                        Marshal.WriteIntPtr(_event, 32, _root);
                        XSendEvent(_display, _root, 0, new IntPtr(SubstructureMask), _event);
                    }
                    break;
                case KeyPressEvent:
                    _lastInputTick = Environment.TickCount64;
                    HandleKey();
                    break;
                case ButtonPressEvent:
                case ButtonReleaseEvent:
                    _lastInputTick = Environment.TickCount64;
                    HandleButton(type == ButtonPressEvent);
                    break;
                case MotionNotifyEvent:
                    _lastInputTick = Environment.TickCount64;
                    _motionPending = true;
                    _motionX = EventInt(64); _motionY = EventInt(68); _motionState = EventInt(80);
                    break;
                case LeaveNotifyEvent:
                    // 按住鼠标拖出窗口时系统也会发“离开”（抓取引起）：只有真的移出去才告诉页面。
                    if (EventInt(80) == 0 && _buttonsDown == 0)
                    {
                        _lastMoveX = _lastMoveY = int.MinValue;
                        Send(new InputEvent { Kind = InputEventKind.PointerLeave });
                    }
                    break;
                case FocusInEvent:
                    if (_xic != IntPtr.Zero) XSetICFocus(_xic);
                    break;
                case FocusOutEvent:
                    if (EventInt(40) == 1 /*NotifyGrab*/ || EventInt(40) == 2 /*NotifyUngrab*/) break;
                    if (_xic != IntPtr.Zero) XUnsetICFocus(_xic);
                    _buttonsDown = 0;
                    Send(new InputEvent { Kind = InputEventKind.PointerLeave });
                    break;
                case SelectionRequestEvent:
                    AnswerSelectionRequest();
                    break;
                case SelectionClearEvent:
                    if (EventPtr(40) == _clipboardAtom) _ownsClipboard = false;
                    break;
                case MappingNotifyEvent:
                    XRefreshKeyboardMapping(_event);
                    break;
            }
        }

        private void Send(InputEvent e)
        {
            if (_modalInput != null) { _modalInput(e); return; }
            InputSink?.Invoke(e);
        }

        private bool _motionPending;
        private int _motionX, _motionY, _motionState;
        private int _lastMoveX = int.MinValue, _lastMoveY = int.MinValue;
        private int _buttonsDown;
        private long _lastClickTime;
        private double _lastClickX, _lastClickY;

        /// <summary>连续的指针移动只把最后一个位置交给页面：鼠标回报率远高于帧率，逐个处理只会让界面落后于手。</summary>
        private void FlushMotion()
        {
            if (!_motionPending) return;
            _motionPending = false;
            if (_motionX == _lastMoveX && _motionY == _lastMoveY && _buttonsDown == 0) return;
            _lastMoveX = _motionX; _lastMoveY = _motionY;
            Send(WithModifiers(InputEvent.Move(_motionX / Scale, _motionY / Scale), _motionState));
        }

        private static InputEvent WithModifiers(InputEvent e, int state)
        {
            e.Time = Environment.TickCount64;
            e.PrimaryModifier = (state & ControlMask) != 0;
            e.Shift = (state & ShiftMask) != 0;
            e.Alt = (state & AltMask) != 0;
            return e;
        }

        private void HandleButton(bool press)
        {
            var x = EventInt(64) / Scale; var y = EventInt(68) / Scale;
            var state = EventInt(80);
            var button = EventInt(84);
            switch (button)
            {
                case 1:
                    if (press)
                    {
                        var down = WithModifiers(InputEvent.Down(x, y), state);
                        // 双击：两次按下间隔不超过 400 毫秒（X 服务器时间戳），且落点基本没动。
                        var time = (long)Marshal.ReadInt64(_event, 56);
                        down.IsDoubleClick = _lastClickTime > 0 && time - _lastClickTime <= 400
                            && Math.Abs(x - _lastClickX) <= 4 && Math.Abs(y - _lastClickY) <= 4;
                        _lastClickTime = down.IsDoubleClick ? 0 : time;
                        _lastClickX = x; _lastClickY = y;
                        _buttonsDown |= 1;
                        Send(down);
                    }
                    else
                    {
                        _buttonsDown &= ~1;
                        Send(WithModifiers(InputEvent.Up(x, y), state));
                    }
                    break;
                case 3:
                    if (press) { _buttonsDown |= 2; Send(WithModifiers(InputEvent.RightDown(x, y), state)); }
                    else { _buttonsDown &= ~2; Send(WithModifiers(InputEvent.RightUp(x, y), state)); }
                    break;
                case 4:
                case 5:
                    // 滚轮在 X11 里是 4 / 5 号键：一格与 Windows 的一格（120 × 3）取同一数值，滚动手感一致。
                    if (press) Send(WithModifiers(InputEvent.Scroll(x, y, button == 4 ? 360.0 : -360.0), state));
                    break;
            }
        }

        private byte[] _keyBuffer = new byte[128];

        /// <summary>系统键 → 交互语义键：与 Windows 宿主同一张表（页面只看到语义键）。</summary>
        private void HandleKey()
        {
            var state = EventInt(80);
            var keycode = EventInt(84);
            var ctrl = (state & ControlMask) != 0;
            var shift = (state & ShiftMask) != 0;
            var alt = (state & AltMask) != 0;

            IntPtr keysym; int length; var hasText = false; var hasKeysym = false;
            if (_xic != IntPtr.Zero)
            {
                length = Xutf8LookupString(_xic, _event, _keyBuffer, _keyBuffer.Length, out keysym, out var status);
                if (status == -1 /*XBufferOverflow*/)
                {
                    _keyBuffer = new byte[length + 16];
                    length = Xutf8LookupString(_xic, _event, _keyBuffer, _keyBuffer.Length, out keysym, out status);
                }
                hasText = status == 2 /*XLookupChars*/ || status == 4 /*XLookupBoth*/;
                hasKeysym = status == 3 /*XLookupKeySym*/ || status == 4;
            }
            else
            {
                length = XLookupString(_event, _keyBuffer, _keyBuffer.Length, out keysym, IntPtr.Zero);
                hasText = length > 0; hasKeysym = keysym != IntPtr.Zero;
            }
            var text = !hasText || length <= 0 ? null
                : _xic != IntPtr.Zero ? Encoding.UTF8.GetString(_keyBuffer, 0, length) : Encoding.Latin1.GetString(_keyBuffer, 0, length);

            // 输入法上屏：它把整段文字当作一次“键码为 0 的按键”送来，原样交给页面。
            if (keycode == 0) { EmitText(text); return; }

            var sym = hasKeysym ? keysym.ToInt64() : 0;
            string name = null;
            switch (sym)
            {
                case 0xFF1B: name = "Escape"; break;
                case 0xFF0D: case 0xFF8D: name = "Enter"; break;
                case 0xFF08: name = "Backspace"; break;
                case 0xFFFF: case 0xFF9F: name = "Delete"; break;
                case 0xFF09: name = "Tab"; break;
                case 0xFE20: name = "Tab"; shift = true; break;
                case 0xFF51: case 0xFF96: name = "ArrowLeft"; break;
                case 0xFF52: case 0xFF97: name = "ArrowUp"; break;
                case 0xFF53: case 0xFF98: name = "ArrowRight"; break;
                case 0xFF54: case 0xFF99: name = "ArrowDown"; break;
                case 0xFF50: case 0xFF95: name = "Home"; break;
                case 0xFF57: case 0xFF9C: name = "End"; break;
                case 0xFF55: case 0xFF9A: name = "PageUp"; break;
                case 0xFF56: case 0xFF9B: name = "PageDown"; break;
            }
            if (name == null && sym >= 0xFFBE && sym <= 0xFFC9) name = "F" + (sym - 0xFFBE + 1);
            // 没有窗口管理器替我们处理 Alt+F4 时，自己按“关窗”处理（同样先走未保存确认）。
            if (name == "F4" && alt && !ctrl)
            {
                if (_modalDepth > 0) { _modalCloseRequested = true; return; }
                if (CloseQuery == null || CloseQuery()) Close();
                return;
            }
            if (name != null) { Emit(name, ctrl && !alt, shift, alt && !ctrl); return; }

            if (ctrl && !alt)
            {
                // Ctrl 组合键：按“不带 Shift 的键面”取字母、数字与少数符号（字号 ]、[，缩放 =、-、0）。
                var plain = XLookupKeysym(_event, 0).ToInt64();
                if (plain >= 'A' && plain <= 'Z') plain += 32;
                if (plain >= 'a' && plain <= 'z' || plain >= '0' && plain <= '9') { Emit(((char)plain).ToString(), true, shift); return; }
                if (plain >= 0xFFB0 && plain <= 0xFFB9) { Emit(((char)('0' + (plain - 0xFFB0))).ToString(), true, shift); return; }
                switch (plain)
                {
                    case ']': case '[': case '=': case '-': case '.': case ',': Emit(((char)plain).ToString(), true, shift); return;
                    case 0xFFAB: Emit("=", true, shift); return;   // 小键盘 +
                    case 0xFFAD: Emit("-", true, shift); return;   // 小键盘 -
                }
                return;
            }
            // 只按着 Alt 的字母不是文字输入（与 Windows 相同：Alt+字母不上屏）。
            if (alt) return;
            EmitText(text);
        }

        /// <summary>把一段文字逐个字符交给页面（基本平面之外的字符按一对代理项整体交出），控制字符丢弃。</summary>
        private void EmitText(string text)
        {
            if (string.IsNullOrEmpty(text) || (InputSink == null && _modalInput == null)) return;
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (char.IsControl(ch)) continue;
                var piece = char.IsHighSurrogate(ch) && i + 1 < text.Length ? text.Substring(i++, 2) : ch.ToString();
                var e = InputEvent.KeyPress(piece);
                e.Time = Environment.TickCount64;
                Send(e);
            }
        }

        private void Emit(string key, bool primary = false, bool shift = false, bool alt = false)
        {
            var e = InputEvent.KeyPress(key, primary, shift);
            e.Alt = alt;
            e.Time = Environment.TickCount64;
            Send(e);
        }

        // ---------------------------------------------------------------- libX11 / libc

        private delegate int XErrorHandler(IntPtr display, IntPtr errorEvent);

        [StructLayout(LayoutKind.Sequential)]
        private struct PollFd { public int Fd; public short Events; public short Revents; }

        [DllImport("libc", SetLastError = true)] private static extern int poll(ref PollFd fds, uint count, int timeout);
        [DllImport("libc")] private static extern IntPtr setlocale(int category, string locale);

        [DllImport(X11)] private static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport(X11)] private static extern int XCloseDisplay(IntPtr display);
        [DllImport(X11)] private static extern int XSupportsLocale();
        [DllImport(X11)] private static extern IntPtr XSetLocaleModifiers(string modifiers);
        [DllImport(X11)] private static extern IntPtr XSetErrorHandler(XErrorHandler handler);
        [DllImport(X11)] private static extern int XDefaultScreen(IntPtr display);
        [DllImport(X11)] private static extern IntPtr XRootWindow(IntPtr display, int screen);
        [DllImport(X11)] private static extern IntPtr XDefaultVisual(IntPtr display, int screen);
        [DllImport(X11)] private static extern int XDefaultDepth(IntPtr display, int screen);
        [DllImport(X11)] private static extern int XDisplayWidth(IntPtr display, int screen);
        [DllImport(X11)] private static extern int XDisplayHeight(IntPtr display, int screen);
        [DllImport(X11)] private static extern int XConnectionNumber(IntPtr display);
        [DllImport(X11)] private static extern IntPtr XInternAtom(IntPtr display, string name, int onlyIfExists);
        [DllImport(X11)] private static extern IntPtr XGetDefault(IntPtr display, string program, string option);
        [DllImport(X11)] private static extern IntPtr XCreateSimpleWindow(IntPtr display, IntPtr parent, int x, int y,
            uint width, uint height, uint borderWidth, UIntPtr border, UIntPtr background);
        [DllImport(X11)] private static extern int XSetWindowBackgroundPixmap(IntPtr display, IntPtr window, IntPtr pixmap);
        [DllImport(X11)] private static extern int XSelectInput(IntPtr display, IntPtr window, IntPtr mask);
        [DllImport(X11)] private static extern int XSetWMProtocols(IntPtr display, IntPtr window, IntPtr* protocols, int count);
        [DllImport(X11)] private static extern void XSetWMNormalHints(IntPtr display, IntPtr window, IntPtr hints);
        [DllImport(X11)] private static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type,
            int format, int mode, byte[] data, int count);
        [DllImport(X11)] private static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type,
            int format, int mode, long[] data, int count);
        [DllImport(X11)] private static extern int XGetWindowProperty(IntPtr display, IntPtr window, IntPtr property,
            IntPtr offset, IntPtr length, int delete, IntPtr requestType, out IntPtr actualType, out int actualFormat,
            out IntPtr itemCount, out IntPtr bytesAfter, out IntPtr data);
        [DllImport(X11)] private static extern int XDeleteProperty(IntPtr display, IntPtr window, IntPtr property);
        [DllImport(X11)] private static extern int XFree(IntPtr data);
        [DllImport(X11)] private static extern IntPtr XCreateGC(IntPtr display, IntPtr drawable, IntPtr mask, IntPtr values);
        [DllImport(X11)] private static extern int XFreeGC(IntPtr display, IntPtr gc);
        [DllImport(X11)] private static extern int XMapWindow(IntPtr display, IntPtr window);
        [DllImport(X11)] private static extern int XDestroyWindow(IntPtr display, IntPtr window);
        [DllImport(X11)] private static extern int XMoveWindow(IntPtr display, IntPtr window, int x, int y);
        [DllImport(X11)] private static extern int XMoveResizeWindow(IntPtr display, IntPtr window, int x, int y, uint width, uint height);
        [DllImport(X11)] private static extern int XRaiseWindow(IntPtr display, IntPtr window);
        [DllImport(X11)] private static extern int XIconifyWindow(IntPtr display, IntPtr window, int screen);
        [DllImport(X11)] private static extern int XSetInputFocus(IntPtr display, IntPtr window, int revertTo, IntPtr time);
        [DllImport(X11)] private static extern int XGetGeometry(IntPtr display, IntPtr drawable, out IntPtr root, out int x, out int y,
            out uint width, out uint height, out uint border, out uint depth);
        [DllImport(X11)] private static extern int XFlush(IntPtr display);
        [DllImport(X11)] private static extern int XPending(IntPtr display);
        [DllImport(X11)] private static extern int XNextEvent(IntPtr display, IntPtr e);
        [DllImport(X11)] private static extern int XFilterEvent(IntPtr e, IntPtr window);
        [DllImport(X11)] private static extern int XSendEvent(IntPtr display, IntPtr window, int propagate, IntPtr mask, IntPtr e);
        [DllImport(X11)] private static extern int XCheckTypedWindowEvent(IntPtr display, IntPtr window, int type, IntPtr e);
        [DllImport(X11)] private static extern int XRefreshKeyboardMapping(IntPtr e);
        [DllImport(X11)] private static extern IntPtr XLookupKeysym(IntPtr keyEvent, int index);
        [DllImport(X11)] private static extern int XLookupString(IntPtr keyEvent, byte[] buffer, int size, out IntPtr keysym, IntPtr compose);
        [DllImport(X11)] private static extern int Xutf8LookupString(IntPtr ic, IntPtr keyEvent, byte[] buffer, int size,
            out IntPtr keysym, out int status);
        [DllImport(X11)] private static extern IntPtr XOpenIM(IntPtr display, IntPtr db, IntPtr name, IntPtr cls);
        [DllImport(X11)] private static extern int XCloseIM(IntPtr im);
        [DllImport(X11)] private static extern IntPtr XCreateIC(IntPtr im, string n1, IntPtr v1, string n2, IntPtr v2,
            string n3, IntPtr v3, IntPtr end);
        [DllImport(X11)] private static extern IntPtr XCreateIC(IntPtr im, string n1, IntPtr v1, string n2, IntPtr v2,
            string n3, IntPtr v3, string n4, IntPtr v4, IntPtr end);
        [DllImport(X11)] private static extern void XDestroyIC(IntPtr ic);
        [DllImport(X11)] private static extern void XSetICFocus(IntPtr ic);
        [DllImport(X11)] private static extern void XUnsetICFocus(IntPtr ic);
        [DllImport(X11)] private static extern IntPtr XSetICValues(IntPtr ic, string name, IntPtr value, IntPtr end);
        [DllImport(X11)] private static extern IntPtr XVaCreateNestedList(int unused, string name, IntPtr value, IntPtr end);
        [DllImport(X11)] private static extern IntPtr XCreateImage(IntPtr display, IntPtr visual, uint depth, int format, int offset,
            IntPtr data, uint width, uint height, int bitmapPad, int bytesPerLine);
        [DllImport(X11)] private static extern int XPutImage(IntPtr display, IntPtr drawable, IntPtr gc, IntPtr image,
            int srcX, int srcY, int destX, int destY, uint width, uint height);

        [DllImport("libXinerama.so.1")] private static extern int XineramaIsActive(IntPtr display);
        [DllImport("libXinerama.so.1")] private static extern IntPtr XineramaQueryScreens(IntPtr display, out int count);
    }
}
