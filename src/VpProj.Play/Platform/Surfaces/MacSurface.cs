using System;
using System.Runtime.InteropServices;
using System.Text;

namespace VpProj.Play.Platform.Surfaces
{
    /// <summary>
    /// macOS 系统调用：全屏走 NSWindow 的原生全屏（toggleFullScreen:），空闲时间用
    /// CGEventSourceSecondsSinceLastEventType，提示音用 NSSound 的系统声音名。
    /// 主屏按 CGMainDisplayID 识别（即内置屏），与放映模块“macOS 主屏 = 内置屏”的约定同源。
    /// </summary>
    public sealed class MacSurface : INativeSurface
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";
        private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";

        private const uint CG_ANY_INPUT_EVENT_TYPE = 0xFFFFFFFF;

        private readonly IntPtr _nsWindow;

        public MacSurface(IntPtr nsWindow)
        {
            if (nsWindow == IntPtr.Zero) throw new ArgumentException("窗口指针为空", nameof(nsWindow));
            _nsWindow = nsWindow;
        }

        public PlaybackPlatform Platform => PlaybackPlatform.MacOS;

        public FullScreenKind FullScreenKind => FullScreenKind.NativeFullScreen;

        public bool SetFullScreen(bool fullScreen, RectD screen, out string error)
        {
            error = null;
            if (screen.IsEmpty)
            {
                error = "目标屏幕区域为空";
                return false;
            }
            try
            {
                var fullScreenMask = 1UL << 14; // NSWindowStyleMaskFullScreen
                var isFull = (ReadStyleMask(_nsWindow) & fullScreenMask) != 0;
                if (isFull == fullScreen) return true;
                objc_msgSend(_nsWindow, Selector("toggleFullScreen:"), IntPtr.Zero);
                return true;
            }
            catch (Exception ex)
            {
                error = "切换全屏失败：" + ex.Message;
                return false;
            }
        }

        public bool TryGetIdle(out long milliseconds)
        {
            try
            {
                var seconds = CGEventSourceSecondsSinceLastEventType(0, CG_ANY_INPUT_EVENT_TYPE);
                milliseconds = seconds <= 0 ? 0 : (long)(seconds * 1000.0);
                return true;
            }
            catch (Exception)
            {
                milliseconds = 0;
                return false;
            }
        }

        public bool PlayCue(string cue, out string error)
        {
            error = null;
            string soundName;
            switch (cue)
            {
                case "presenter-start": soundName = "Glass"; break;
                case "presenter-end": soundName = "Basso"; break;
                case "slide-change": soundName = "Tink"; break;
                case "stopwatch": soundName = "Pop"; break;
                default: error = "未登记的提示：" + cue; return false;
            }
            try
            {
                var cls = objc_getClass("NSSound");
                if (cls == IntPtr.Zero) { error = "系统声音服务不可用"; return false; }
                var name = NSString(soundName);
                var sound = objc_msgSend_IntPtr(cls, Selector("soundNamed:"), name);
                if (sound == IntPtr.Zero) { error = "系统声音缺失：" + soundName; return false; }
                objc_msgSend_bool(sound, Selector("play"));
                return true;
            }
            catch (Exception ex)
            {
                error = "播放提示音失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>内置屏（主屏）的显示标识：讲者屏所在的屏。</summary>
        public static uint MainDisplayId() => CGMainDisplayID();

        private static IntPtr NSString(string value)
        {
            var cls = objc_getClass("NSString");
            if (cls == IntPtr.Zero) throw new InvalidOperationException("NSString 不可用");
            var utf8 = Encoding.UTF8.GetBytes(value + "\0");
            var handle = GCHandle.Alloc(utf8, GCHandleType.Pinned);
            try
            {
                return objc_msgSend_IntPtr(cls, Selector("stringWithUTF8String:"), handle.AddrOfPinnedObject());
            }
            finally
            {
                handle.Free();
            }
        }

        private static IntPtr Selector(string name)
        {
            var sel = sel_registerName(name);
            if (sel == IntPtr.Zero) throw new InvalidOperationException("选择器不存在：" + name);
            return sel;
        }

        [DllImport(ObjC)]
        private static extern IntPtr objc_getClass(string name);

        [DllImport(ObjC)]
        private static extern IntPtr sel_registerName(string name);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr IntPtr_objc_msgSend(IntPtr receiver, IntPtr selector);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern void objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern bool objc_msgSend_bool(IntPtr receiver, IntPtr selector);

        [DllImport(CoreGraphics)]
        private static extern uint CGMainDisplayID();

        [DllImport(CoreGraphics)]
        private static extern double CGEventSourceSecondsSinceLastEventType(int stateId, uint eventType);

        [DllImport(AppKit)]
        private static extern int NSApplicationLoad();

        /// <summary>
        /// 读取 NSWindow.styleMask（NSUInteger 结构返还）。x86_64 上结构返还必须走 objc_msgSend_stret，
        /// 否则会读到错误的寄存器；arm64 走普通 objc_msgSend。两端都按 ABI 取正确的入口。
        /// </summary>
        private static ulong ReadStyleMask(IntPtr window)
        {
            var selector = Selector("styleMask");
            if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            {
                ulong mask;
                objc_msgSend_stret(out mask, window, selector);
                return mask;
            }
            return (ulong)IntPtr_objc_msgSend(window, selector).ToInt64();
        }

        [DllImport(ObjC, EntryPoint = "objc_msgSend_stret")]
        private static extern void objc_msgSend_stret(out ulong value, IntPtr receiver, IntPtr selector);
    }
}