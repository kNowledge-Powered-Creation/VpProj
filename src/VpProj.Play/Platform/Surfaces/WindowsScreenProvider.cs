using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VpProj.Play.Platform.Surfaces
{
    /// <summary>
    /// Windows 显示器枚举：EnumDisplayMonitors + GetMonitorInfo 给出每块屏的完整区域、工作区与主屏标记；
    /// 主屏即“工作区原点在 (0,0)”的那块，与放映模块的双屏分配约定同源。轮询比对后向前抛出屏幕变化。
    /// </summary>
    public sealed class WindowsScreenProvider : IScreenProvider, IDisposable
    {
        private readonly int _pollMs;
        private readonly System.Threading.Timer _timer;
        private IReadOnlyList<ScreenInfo> _screens;
        private string _fingerprint = string.Empty;

        public WindowsScreenProvider(int pollMs = 2000)
        {
            _pollMs = Math.Max(200, pollMs);
            _screens = ReadMonitors();
            _fingerprint = Fingerprint(_screens);
            _timer = new System.Threading.Timer(_ => Poll(), null, _pollMs, _pollMs);
        }

        public IReadOnlyList<ScreenInfo> Screens => _screens;

        public event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;

        /// <summary>立即重新枚举（外壳收到系统显示变更消息时可直接调用，不必等轮询）。</summary>
        public void Refresh()
        {
            var screens = ReadMonitors();
            var print = Fingerprint(screens);
            if (print == _fingerprint) return;
            _fingerprint = print;
            _screens = screens;
            ScreensChanged?.Invoke(screens);
        }

        private void Poll()
        {
            try { Refresh(); }
            catch (ObjectDisposedException) { }
            catch (Exception) { /* 枚举失败不改变已有屏幕表，下个周期再试。 */ }
        }

        public void Dispose()
        {
            _timer?.Dispose();
        }

        private static string Fingerprint(IReadOnlyList<ScreenInfo> screens)
        {
            var sb = new System.Text.StringBuilder(128);
            foreach (var s in screens) sb.Append(s.Id).Append('|').Append(s.Role).Append('|').Append(s.Bounds).Append(';');
            return sb.ToString();
        }

        /// <summary>枚举全部监视器。第一块为系统主屏（工作区原点在 0,0）。</summary>
        public static IReadOnlyList<ScreenInfo> ReadMonitors()
        {
            try
            {
                return EnumerateMonitors();
            }
            catch (Exception)
            {
                // 枚举不可用（服务中断、非交互会话）：退回单屏默认值，放映照常可用，不把异常抛给界面。
                return new List<ScreenInfo>
                {
                    new ScreenInfo("windows-monitor-0", new RectD(0, 0, 1280, 720), new RectD(0, 0, 1280, 720), ScreenRole.BuiltIn, "主屏"),
                };
            }
        }

        private static IReadOnlyList<ScreenInfo> EnumerateMonitors()
        {
            var found = new List<(ScreenInfo Info, bool Primary)>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    var bounds = new RectD(info.rcMonitor.Left, info.rcMonitor.Top,
                        info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top);
                    var work = new RectD(info.rcWork.Left, info.rcWork.Top,
                        info.rcWork.Right - info.rcWork.Left, info.rcWork.Bottom - info.rcWork.Top);
                    var primary = (info.dwFlags & 1) != 0;
                    // 角色按 Windows 约定判定：主屏为讲者屏，其它屏为演示（观众）屏。
                    var role = primary ? ScreenRole.BuiltIn : ScreenRole.Projector;
                    found.Add((new ScreenInfo("windows-monitor-" + found.Count, bounds, work, role, PrimaryName(found.Count, primary)), primary));
                }
                return true;
            }, IntPtr.Zero);

            var result = new List<ScreenInfo>(found.Count);
            foreach (var item in found) result.Add(item.Info);
            if (result.Count == 0)
                result.Add(new ScreenInfo("windows-monitor-0", new RectD(0, 0, 1280, 720), new RectD(0, 0, 1280, 720), ScreenRole.BuiltIn, "主屏"));
            return result;
        }

        private static string PrimaryName(int index, bool primary) => primary ? "主屏" : "显示器 " + (index + 1);

        private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    }
}