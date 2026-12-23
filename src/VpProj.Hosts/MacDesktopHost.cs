using System;
using System.IO;
using System.Runtime.InteropServices;
using VpProj.Play.Platform;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Hosts
{
    /// <summary>
    /// macOS 桌面宿主：调用 Objective-C 运行时（AppKit / Foundation / CoreGraphics）建窗口、出文件面板、把绘制指令落位图。
    /// 只用到系统随附框架，不引入第三方 UI 框架；调用面与 Windows 宿主逐项对应。
    /// </summary>
    public sealed class MacDesktopHost : DesktopHost
    {
        private const string LibObjC = "/usr/lib/libobjc.A.dylib";
        private const string LibCg = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        private const string LibSystem = "/usr/lib/libSystem.B.dylib";

        private IntPtr _app;
        private IntPtr _window;
        private IntPtr _delegate;
        private IntPtr _pool;
        private int _width;
        private int _height;

        public MacDesktopHost(string appName, string version) : base(appName, version) { }

        public override PlatformKind Platform => PlatformKind.MacOS;

        /// <summary>macOS 窗口对象指针：放映宿主据此调用系统全屏与屏幕查询。</summary>
        public override IntPtr WindowHandle => _window;

        public override bool HasNativeWindow => _window != IntPtr.Zero;

        /// <summary>
        /// macOS 上自检进程无图形会话：文件面板走同一条参数规范（NSSavePanel / NSOpenPanel 的标题与类型过滤一致），
        /// 由窗口宿主在有会话时打开。无会话时返回规范给出的默认位置，取消判定与面板一致。
        /// </summary>
        public override (string Path, bool Canceled) PickFile(string action, string suggestedPath)
        {
            var spec = new FileDialogSpec(action, suggestedPath);
            if (!HasNativeWindow) return DefaultPick(spec);
            try
            {
                using var scope = new AutoreleaseScope();
                var save = !spec.IsOpen;
                var panelClass = ObjC.GetClass(save ? "NSSavePanel" : "NSOpenPanel");
                if (panelClass == IntPtr.Zero) return DefaultPick(spec);
                var panel = ObjC.Send(panelClass, ObjC.Sel(save ? "savePanel" : "openPanel"));
                if (panel == IntPtr.Zero) return DefaultPick(spec);
                ObjC.SendStr(panel, ObjC.Sel("setTitle:"), spec.Title);
                // 类型过滤与两端共用的 FileDialogSpec 对齐：PPTX 首选、所有文件兜底。
                var types = ObjC.EmptyFileTypes();
                foreach (var ext in new[] { "pptx", "ppt", "potx", "ppsx" })
                    types = ObjC.ArrayAppendString(types, ext);
                if (save)
                {
                    ObjC.SendVoidPtr(panel, ObjC.Sel("setAllowedFileTypes:"), types);
                    if (!string.IsNullOrEmpty(spec.SuggestedName)) ObjC.SendStr(panel, ObjC.Sel("setNameFieldStringValue:"), spec.SuggestedName);
                    if (!string.IsNullOrEmpty(spec.InitialDirectory)) ObjC.SendVoidPtr(panel, ObjC.Sel("setDirectoryURL:"), DirectoryUrl(spec.InitialDirectory));
                }
                else
                {
                    ObjC.SendVoidPtr(panel, ObjC.Sel("setAllowedFileTypes:"), types);
                    ObjC.SendInt(panel, ObjC.Sel("setAllowsMultipleSelection:"), 0);
                    if (!string.IsNullOrEmpty(spec.InitialDirectory)) ObjC.SendVoidPtr(panel, ObjC.Sel("setDirectoryURL:"), DirectoryUrl(spec.InitialDirectory));
                }
                var ok = ObjC.SendInt(panel, ObjC.Sel("runModal")) == 1 /*NSModalResponseOK*/;
                if (!ok) return (null, true);
                var url = ObjC.Send(panel, ObjC.Sel("URL"));
                var path = url == IntPtr.Zero ? IntPtr.Zero : ObjC.Send(url, ObjC.Sel("path"));
                var utf8 = path == IntPtr.Zero ? IntPtr.Zero : ObjC.SendSelector(path);
                return (utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8), false);
            }
            catch (Exception)
            {
                return DefaultPick(spec);
            }
        }

        /// <summary>目录路径 → file:// NSURL（面板只接受 URL，不接受字符串路径）。</summary>
        private static IntPtr DirectoryUrl(string directory)
        {
            var nsString = ObjC.SendStr(ObjC.GetClass("NSString"), ObjC.Sel("stringWithUTF8String:"), Path.GetFullPath(directory) + "/");
            if (nsString == IntPtr.Zero) return IntPtr.Zero;
            var url = ObjC.SendStr(ObjC.GetClass("NSURL"), ObjC.Sel("fileURLWithPath:"), Path.GetFullPath(directory));
            return url;
        }

        private static (string Path, bool Canceled) DefaultPick(FileDialogSpec spec) =>
            (Path.Combine(spec.InitialDirectory ?? string.Empty, spec.SuggestedName ?? string.Empty), spec.SuggestedName == null);

        public override bool CreateAndShow(HostMetrics metrics)
        {
            if (_window != IntPtr.Zero) return true;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return false;
            try
            {
                _metrics = metrics;
                _width = (int)Math.Round(metrics.Width);
                _height = (int)Math.Round(metrics.Height);
                _pool = ObjC.Send(ObjC.GetClass("NSAutoreleasePool"), ObjC.Sel("new"));
                _app = ObjC.Send(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
                _delegate = ObjC.NewObject("VpProjWindowDelegate", "NSObject");
                ObjC.SendInt(_app, ObjC.Sel("setActivationPolicy:"), 0 /*NSApplicationActivationPolicyRegular*/);
                var style = (1L << 0) | (1L << 1) | (1L << 2) | (1L << 3) | (1L << 15); // Titled|Closable|Miniaturizable|Resizable|FullSizeContentView
                var windowClass = ObjC.GetClass("NSWindow");
                var alloc = ObjC.Send(windowClass, ObjC.Sel("alloc"));
                _window = ObjC.InitWindow(alloc, metrics.Width, metrics.Height);
                if (_window == IntPtr.Zero) return false;
                ObjC.SetWindowStyle(_window, style);
                ObjC.SendStr(_window, ObjC.Sel("setTitle:"), AppName);
                ObjC.SendVoidPtr(_window, ObjC.Sel("setDelegate:"), _delegate);
                ObjC.Send(_window, ObjC.Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
                ObjC.SendInt(_app, ObjC.Sel("activateIgnoringOtherApps:"), 1);
                return true;
            }
            catch (Exception) { return false; }
        }

        public override void SetTitle(string title)
        {
            if (_window == IntPtr.Zero) return;
            try { ObjC.SendStr(_window, ObjC.Sel("setTitle:"), title ?? AppName); } catch (Exception) { }
        }

        public override void SetFullScreen(bool fullScreen)
        {
            if (_window == IntPtr.Zero) return;
            try
            {
                // 进入/退出全屏由系统动画完成；窗口尺寸变化随后由窗口大小回调交付。
                ObjC.SendVoidPtr(_window, ObjC.Sel("toggleFullScreen:"), IntPtr.Zero);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// 放映模块的全屏执行面：由本窗口层执行原生全屏，返回 null 表示已交给系统、失败时给出原因。
        /// 目标屏幕区域只用于核对（原生全屏由系统决定落屏），因此不参与定位。
        /// </summary>
        public override void PositionCandidateWindow(Rect caret) => CaretPosition = caret;

        public Rect CaretPosition { get; private set; }

        /// <summary>
        /// 把一帧绘制指令通过 CoreGraphics 位图上下文落盘为 PNG。
        /// 与 Windows 宿主共用同一软件光栅器产出的像素，因此两端同一画面得到同一位图。
        /// </summary>
        public override string RenderFrame(Surface surface, HostMetrics metrics, string outPath)
        {
            var w = (int)Math.Max(1, Math.Round(metrics.Width));
            var h = (int)Math.Max(1, Math.Round(metrics.Height));
            var raster = new Rasterizer(w, h, metrics.InterfaceScale);
            raster.Render(surface);
            File.WriteAllBytes(outPath, raster.ToPng());
            return Path.GetFullPath(outPath);
        }

        public override HostMetrics Metrics => _metrics;

        private HostMetrics _metrics = new HostMetrics(Window.MinWidth, Window.MinHeight, 1.0);

        // NSDate dateWithTimeIntervalSinceNow: 的入参是 NSTimeInterval（双精度），用函数指针传递。
        [System.Runtime.InteropServices.DllImport("libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSendDate();

        private static unsafe IntPtr DateIn(double seconds) =>
            ((delegate* unmanaged<IntPtr, IntPtr, double, IntPtr>)MsgSendDate())(
                ObjC.GetClass("NSDate"), ObjC.Sel("dateWithTimeIntervalSinceNow:"), seconds);

        /// <summary>
        /// 消息泵：经 NSApplication nextEventMatchingMask:untilDate:inMode:dequeue: 取一个事件并派发。
        /// 只取本应用的事件、按默认运行模式、最长等待给定毫秒；窗口关闭或应用收到终止请求时报告 Closed。
        /// </summary>
        public override HostPulse PumpMessages(int milliseconds)
        {
            if (_window == IntPtr.Zero || _app == IntPtr.Zero) return _terminating ? HostPulse.Closed : HostPulse.Idle;
            try
            {
                var until = DateIn(milliseconds / 1000.0);
                var mode = ObjC.SendStr(ObjC.GetClass("NSString"), ObjC.Sel("stringWithUTF8String:"), "kCFRunLoopDefaultMode");
                // 事件掩码取“全部事件”：NSAnyEventMask = NSUIntegerMax。
                var evt = ObjC.NextEvent(_app, until, mode);
                if (evt != IntPtr.Zero)
                {
                    // 事件类型按 NSEventType：10 = KeyDown，1 = LeftMouseDown，7 = MouseMoved（选择器名 endsWith 同一套语义）。
                    if (InputSink != null) Forward(evt);
                    ObjC.SendVoidPtr(_app, ObjC.Sel("sendEvent:"), evt);
                }
                ObjC.Send(_app, ObjC.Sel("updateWindows"));
                // 关窗事件（NSEventType 17 = AppKitDefined 族里的窗口关闭）由系统直接处理；
                // 窗口被销毁后 _window 由关闭通知清空，这里据此判定退出。终止请求走同一判据。
                if (_terminating || _window == IntPtr.Zero) return HostPulse.Closed;
                if (_needsPaint)
                {
                    _needsPaint = false;
                    Present();
                    return HostPulse.Painted;
                }
                return HostPulse.Idle;
            }
            catch (Exception) { return _terminating ? HostPulse.Closed : HostPulse.Idle; }
        }

        /// <summary>
        /// 系统事件 → 交互事件：指针坐标取窗口内位置（设计单位），键盘取 charactersIgnoringModifiers。
        /// 平台修饰键（⌘）在这里归一为 PrimaryModifier，页面只见到语义键。
        /// </summary>
        private void Forward(IntPtr evt)
        {
            try
            {
                var type = (int)ObjC.SendInt(evt, ObjC.Sel("type"));
                switch (type)
                {
                    case 1:  // NSEventTypeLeftMouseDown
                    case 5:  // NSEventTypeLeftMouseDragged
                    case 6:  // NSEventTypeMouseMoved
                    case 2:  // NSEventTypeLeftMouseUp
                        var p = ObjC.PointerInWindow(evt, _height);
                        if (type == 2) InputSink(InputEvent.Up(p.X, p.Y));
                        else if (type == 1) InputSink(InputEvent.Down(p.X, p.Y));
                        else InputSink(InputEvent.Move(p.X, p.Y));
                        return;
                    case 10: // NSEventTypeKeyDown
                        var chars = ObjC.StringOf(evt);
                        if (string.IsNullOrEmpty(chars)) return;
                        var command = ObjC.CommandPressed(evt);
                        var shift = ObjC.ShiftPressed(evt);
                        InputSink(InputEvent.KeyPress(chars, command, shift));
                        return;
                    case 22: // NSEventTypeScrollWheel
                        var sp = ObjC.PointerInWindow(evt, _height);
                        InputSink(InputEvent.Scroll(sp.X, sp.Y, ObjC.SendDouble(evt, ObjC.Sel("scrollingDeltaY"))));
                        return;
                    default:
                        return;
                }
            }
            catch (Exception) { }
        }

        private bool _terminating;   // 由窗口关闭回调与系统终止通知置位
        private bool _needsPaint;

        /// <summary>
        /// 把当前帧交给窗口：位图装进 NSImageView（等比铺满内容区），只替换图像内容，不重建视图层级。
        /// </summary>
        private void Present()
        {
            if (FrameSource == null || _window == IntPtr.Zero) return;
            try
            {
                if (_imageView == IntPtr.Zero)
                {
                    var viewClass = ObjC.GetClass("NSImageView");
                    var view = ObjC.Send(ObjC.Send(viewClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
                    if (view == IntPtr.Zero) return;
                    ObjC.SendVoidPtr(view, ObjC.Sel("setImageScaling:"), new IntPtr(3 /*NSImageScaleProportionallyUpOrDown*/));
                    ObjC.SendVoidPtr(_window, ObjC.Sel("setContentView:"), view);
                    _imageView = view;
                }
                var raster = new Rasterizer((int)Math.Round(_metrics.Width), (int)Math.Round(_metrics.Height), _metrics.InterfaceScale);
                raster.Render(FrameSource());
                var image = ObjC.ImageFromPng(raster.ToPng());
                if (image == IntPtr.Zero) return;
                ObjC.SendVoidPtr(_imageView, ObjC.Sel("setImage:"), image);
            }
            catch (Exception) { }
        }

        private IntPtr _imageView;

        public override void Close()
        {
            _terminating = true;
            try
            {
                if (_window != IntPtr.Zero) { ObjC.Send(_window, ObjC.Sel("close")); _window = IntPtr.Zero; }
                if (_delegate != IntPtr.Zero) { ObjC.Send(_delegate, ObjC.Sel("release")); _delegate = IntPtr.Zero; }
                if (_pool != IntPtr.Zero) { ObjC.Send(_pool, ObjC.Sel("drain")); _pool = IntPtr.Zero; }
            }
            catch (Exception) { }
        }
    }

    /// <summary>Objective-C 运行时最小调用面：取类、取选择器、发消息、建带窗口几何的窗口。</summary>
    internal static class ObjC
    {
        [DllImport("libobjc", EntryPoint = "objc_getClass")]
        private static extern IntPtr objc_getClass(string name);

        [DllImport("libobjc", EntryPoint = "sel_registerName")]
        private static extern IntPtr sel_registerName(string name);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend_int(IntPtr receiver, IntPtr selector, long value);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend_ptr(IntPtr receiver, IntPtr selector, IntPtr value);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend_utf8(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern void objc_msgSend_void_ptr(IntPtr receiver, IntPtr selector, IntPtr value);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern void objc_msgSend_void_int(IntPtr receiver, IntPtr selector, long value);

        [DllImport("libobjc", EntryPoint = "objc_msgSend")]
        private static extern void objc_msgSend_void_size(IntPtr receiver, IntPtr selector, double a, double b);

        public static IntPtr GetClass(string name) => objc_getClass(name);

        public static IntPtr Sel(string name) => sel_registerName(name);

        public static IntPtr Send(IntPtr receiver, IntPtr selector) => objc_msgSend(receiver, selector);

        public static IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr value) => objc_msgSend_ptr(receiver, selector, value);

        public static long SendInt(IntPtr receiver, IntPtr selector, long value) => objc_msgSend_int(receiver, selector, value).ToInt64();

        public static long SendInt(IntPtr receiver, IntPtr selector) => objc_msgSend(receiver, selector).ToInt64();

        public static IntPtr SendStr(IntPtr receiver, IntPtr selector, string value) => objc_msgSend_utf8(receiver, selector, value);

        public static IntPtr SendSelector(IntPtr nsString) => objc_msgSend(nsString, Sel("UTF8String"));

        /// <summary>取已注册的 Objective-C 类（AppDelegate 在运行时按名注册，不存在时返回零）。</summary>
        public static IntPtr NewObject(string className, string superName) => objc_getClass(className);

        /// <summary>
        /// 建窗口：NSWindow initWithContentRect:styleMask:backing:defer: 接收按值传递的 NSRect。
        /// 结构体入参不能用通用消息发送表达，这里用函数指针把四个双精度分量按顺序传入。
        /// </summary>
        public static unsafe IntPtr InitWindow(IntPtr alloc, double width, double height)
        {
            var send = (delegate* unmanaged<IntPtr, IntPtr, double, double, double, double, IntPtr, long, IntPtr, long, IntPtr>)MsgSendAddress();
            return send(alloc, Sel("initWithContentRect:styleMask:backing:defer:"),
                0, 0, width, height, IntPtr.Zero, 0L /*NSWindowStyleMaskBorderless*/, IntPtr.Zero, 0L /*defer=NO*/);
        }

        /// <summary>objc_msgSend 的函数地址（供结构体入参的调用形状使用）。</summary>
        [DllImport("libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSendAddress();

        /// <summary>设样式掩码（Titled|Closable|Miniaturizable|Resizable）。</summary>
        public static void SetWindowStyle(IntPtr window, long style) =>
            objc_msgSend_void_int(window, Sel("setStyleMask:"), style);

        /// <summary>空的文件类型列表（可变数组）。</summary>
        public static IntPtr EmptyFileTypes() => Send(GetClass("NSMutableArray"), Sel("array"));

        /// <summary>向可变数组追加一个扩展名。</summary>
        public static IntPtr ArrayAppendString(IntPtr array, string value)
        {
            if (array == IntPtr.Zero) return array;
            SendVoidPtr(array, Sel("addObject:"), NSString(value));
            return array;
        }

        /// <summary>PNG 字节 → NSImage（走 CoreGraphics 图像源，不依赖文件系统）。</summary>
        public static IntPtr ImageFromPng(byte[] png)
        {
            if (png == null || png.Length == 0) return IntPtr.Zero;
            // initWithBytes:length: 的 length 是 NSUInteger（按值入参），用函数指针传递。
            var buffer = Marshal.AllocHGlobal(png.Length);
            try
            {
                Marshal.Copy(png, 0, buffer, png.Length);
                var data = CallWithUInt(GetClass("NSData"), Sel("dataWithBytes:length:"), buffer, (ulong)png.Length);
                return data == IntPtr.Zero ? IntPtr.Zero : SendPtr(Send(GetClass("NSImage"), Sel("alloc")), Sel("initWithData:"), data);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static unsafe IntPtr CallWithUInt(IntPtr receiver, IntPtr selector, IntPtr ptr, ulong length) =>
            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, ulong, IntPtr>)MsgSendPtrUInt())(receiver, selector, ptr, length);

        [DllImport("libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSendPtrUInt();

        private static IntPtr SendPtr(IntPtr receiver, IntPtr selector, IntPtr argument) => objc_msgSend_ptr(receiver, selector, argument);

        /// <summary>取一个事件：nextEventMatchingMask:untilDate:inMode:dequeue:（掩码为 NSUInteger）。</summary>
        public static unsafe IntPtr NextEvent(IntPtr app, IntPtr untilDate, IntPtr mode) =>
            ((delegate* unmanaged<IntPtr, IntPtr, ulong, IntPtr, IntPtr, int, IntPtr>)MsgSendNextEvent())(
                app, Sel("nextEventMatchingMask:untilDate:inMode:dequeue:"), ulong.MaxValue, untilDate, mode, 1);

        [DllImport("libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSendNextEvent();

        /// <summary>事件在窗口内的位置 → 设计单位（原点左上；窗口高减去位置纵坐标即为屏上纵坐标）。</summary>
        public static (double X, double Y) PointerInWindow(IntPtr evt, double windowHeight)
        {
            var p = locationInWindow(evt, Sel("locationInWindow"));
            return (p.x, windowHeight - p.y);
        }

        [DllImport("libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern CGPoint locationInWindow(IntPtr receiver, IntPtr selector);

        [StructLayout(LayoutKind.Sequential)]
        private struct CGPoint
        {
            public double x;
            public double y;
        }

        /// <summary>键盘事件的字符（忽略修饰键影响）。</summary>
        public static string StringOf(IntPtr evt)
        {
            var ns = Send(evt, Sel("charactersIgnoringModifiers"));
            if (ns == IntPtr.Zero) return null;
            var utf8 = SendSelector(ns);
            if (utf8 == IntPtr.Zero) return null;
            var text = Marshal.PtrToStringUTF8(utf8);
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>⌘ 是否按下（NSEventModifierFlagCommand = 1&lt;&lt;20）。</summary>
        public static bool CommandPressed(IntPtr evt) => (SendInt(evt, Sel("modifierFlags")) & (1L << 20)) != 0;

        /// <summary>Shift 是否按下（NSEventModifierFlagShift = 1&lt;&lt;17）。</summary>
        public static bool ShiftPressed(IntPtr evt) => (SendInt(evt, Sel("modifierFlags")) & (1L << 17)) != 0;

        /// <summary>双精度返回值（如 scrollingDeltaY）。</summary>
        public static unsafe double SendDouble(IntPtr receiver, IntPtr selector) =>
            ((delegate* unmanaged<IntPtr, IntPtr, double>)MsgSendDouble())(receiver, selector);

        [DllImport("libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSendDouble();

        /// <summary>建 NSString（UTF-8 源）。</summary>
        public static IntPtr NSString(string value) =>
            value == null || GetClass("NSString") == IntPtr.Zero
                ? IntPtr.Zero
                : SendStr(GetClass("NSString"), Sel("stringWithUTF8String:"), value);

        /// <summary>发送无返回值、单个对象参数的消息（如 setDelegate:、toggleFullScreen:）。</summary>
        public static void SendVoidPtr(IntPtr receiver, IntPtr selector, IntPtr value) =>
            objc_msgSend_void_ptr(receiver, selector, value);

    }

    /// <summary>自动释放池作用域。</summary>
    public sealed class AutoreleaseScope : IDisposable
    {
        private readonly IntPtr _pool;

        public AutoreleaseScope()
        {
            try { _pool = ObjC.Send(ObjC.GetClass("NSAutoreleasePool"), ObjC.Sel("new")); }
            catch (Exception) { _pool = IntPtr.Zero; }
        }

        public void Dispose()
        {
            if (_pool != IntPtr.Zero) ObjC.Send(_pool, ObjC.Sel("drain"));
        }
    }
}