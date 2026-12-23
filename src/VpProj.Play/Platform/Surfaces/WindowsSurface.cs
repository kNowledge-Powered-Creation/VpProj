using System;
using System.Runtime.InteropServices;

namespace VpProj.Play.Platform.Surfaces
{
    /// <summary>
    /// Windows 系统调用：全屏用窗口样式 + SetWindowPos（不进独占显示模式，切换更快、退出后可立即切回其它窗口）；
    /// 空闲时间用 GetLastInputInfo；提示音用 MessageBeep。三个调用都失败即可见原因，不做静默吞错。
    /// </summary>
    public sealed class WindowsSurface : INativeSurface
    {
        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;

        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_SYSMENU = 0x00080000L;
        private const long WS_MINIMIZEBOX = 0x00020000L;
        private const long WS_MAXIMIZEBOX = 0x00010000L;
        private const long WS_POPUP = 0x80000000L;
        private const long WS_VISIBLE = 0x10000000L;
        private const long WS_EX_APPWINDOW = 0x00040000L;
        private const long WS_EX_TOPMOST = 0x00000008L;

        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint MONITOR_DEFAULTTOPRIMARY = 1;

        private const uint MB_ICONASTERISK = 0x00000040;
        private const uint MB_ICONEXCLAMATION = 0x00000030;
        private const uint MB_ICONHAND = 0x00000010;

        private readonly IntPtr _window;
        private long _savedStyle;
        private bool _hasSavedStyle;
        private double _restoreX, _restoreY, _restoreW, _restoreH;

        public WindowsSurface(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) throw new ArgumentException("窗口句柄为空", nameof(hwnd));
            _window = hwnd;
        }

        public PlaybackPlatform Platform => PlaybackPlatform.Windows;

        public FullScreenKind FullScreenKind => FullScreenKind.FramelessWindow;

        public bool SetFullScreen(bool fullScreen, RectD screen, out string error)
        {
            error = null;
            if (fullScreen)
            {
                if (!_hasSavedStyle)
                {
                    _savedStyle = GetWindowLongPtr(_window, GWL_STYLE).ToInt64();
                    _hasSavedStyle = true;
                    if (GetWindowRect(_window, out var current))
                    {
                        _restoreX = current.Left; _restoreY = current.Top;
                        _restoreW = current.Right - current.Left; _restoreH = current.Bottom - current.Top;
                    }
                }
                // 去掉标题栏与边框、保留可见位：弹出式全屏窗口，位置与尺寸取目标屏幕。
                var style = (WS_POPUP | WS_VISIBLE) & ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
                SetWindowLongPtr(_window, GWL_STYLE, new IntPtr(style));
                var ex = GetWindowLongPtr(_window, GWL_EXSTYLE).ToInt64() | WS_EX_APPWINDOW | WS_EX_TOPMOST;
                SetWindowLongPtr(_window, GWL_EXSTYLE, new IntPtr(ex));
                if (!SetWindowPos(_window, IntPtr.Zero, (int)Math.Round(screen.X), (int)Math.Round(screen.Y),
                        (int)Math.Round(screen.W), (int)Math.Round(screen.H), SWP_FRAMECHANGED | SWP_SHOWWINDOW | SWP_NOZORDER))
                {
                    error = "设置全屏窗口位置失败（错误码 " + Marshal.GetLastWin32Error() + "）";
                    return false;
                }
                return true;
            }

            if (_hasSavedStyle)
            {
                SetWindowLongPtr(_window, GWL_STYLE, new IntPtr(_savedStyle));
                _hasSavedStyle = false;
            }
            var exStyle = GetWindowLongPtr(_window, GWL_EXSTYLE).ToInt64() & ~WS_EX_TOPMOST;
            SetWindowLongPtr(_window, GWL_EXSTYLE, new IntPtr(exStyle));
            if (!SetWindowPos(_window, IntPtr.Zero, (int)Math.Round(_restoreX), (int)Math.Round(_restoreY),
                    (int)Math.Round(_restoreW), (int)Math.Round(_restoreH), SWP_FRAMECHANGED | SWP_NOZORDER))
            {
                error = "恢复窗口位置失败（错误码 " + Marshal.GetLastWin32Error() + "）";
                return false;
            }
            return true;
        }

        public bool TryGetIdle(out long milliseconds)
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info))
            {
                milliseconds = 0;
                return false;
            }
            milliseconds = Environment.TickCount64 - info.dwTime;
            if (milliseconds < 0) milliseconds = 0;
            return true;
        }

        public bool PlayCue(string cue, out string error)
        {
            error = null;
            // 提示音与放映动作一一对应：开始/结束放映用系统提示音，翻页与计时用同一套声音，避免两端听感不同。
            uint kind;
            switch (cue)
            {
                case "presenter-start": kind = MB_ICONASTERISK; break;
                case "presenter-end": kind = MB_ICONHAND; break;
                case "slide-change": kind = MB_ICONEXCLAMATION; break;
                case "stopwatch": kind = MB_ICONASTERISK; break;
                default: error = "未登记的提示：" + cue; return false;
            }
            if (!MessageBeep(kind))
            {
                error = "系统提示音播放失败（错误码 " + Marshal.GetLastWin32Error() + "）";
                return false;
            }
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool MessageBeep(uint uType);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        /// <summary>主屏标识：工作区原点所在监视器（与放映模块“Windows 主屏 = 工作区原点”的约定一致）。</summary>
        public static IntPtr PrimaryMonitor() => MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
    }
}