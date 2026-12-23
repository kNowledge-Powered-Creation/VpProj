using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace VpProj.Play.Platform.Surfaces
{
    /// <summary>
    /// macOS 显示器枚举：CGGetActiveDisplayList 给出所有活动显示器，坐标统一换算到“主屏左上为原点、向下为正”
    /// （与放映模块的设备无关像素口径一致），内置屏标记为讲者屏、其余为演示屏。
    /// 轮询比对后向前抛出屏幕变化（投屏插拔、分辨率变化）。
    /// </summary>
    public sealed class MacScreenProvider : IScreenProvider, IDisposable
    {
        private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        private readonly int _pollMs;
        private readonly System.Threading.Timer _timer;
        private IReadOnlyList<ScreenInfo> _screens;
        private string _fingerprint = string.Empty;

        public MacScreenProvider(int pollMs = 2000)
        {
            _pollMs = Math.Max(200, pollMs);
            _screens = ReadDisplays();
            _fingerprint = Fingerprint(_screens);
            _timer = new System.Threading.Timer(_ => Poll(), null, _pollMs, _pollMs);
        }

        public IReadOnlyList<ScreenInfo> Screens => _screens;

        public event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;

        public void Refresh()
        {
            var screens = ReadDisplays();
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
            catch (Exception) { }
        }

        public void Dispose() => _timer?.Dispose();

        private static string Fingerprint(IReadOnlyList<ScreenInfo> screens)
        {
            var sb = new StringBuilder(128);
            foreach (var s in screens) sb.Append(s.Id).Append('|').Append(s.Role).Append('|').Append(s.Bounds).Append(';');
            return sb.ToString();
        }

        public static IReadOnlyList<ScreenInfo> ReadDisplays()
        {
            try
            {
                uint count = 0;
                if (CGGetActiveDisplayList(0, null, out count) != 0 || count == 0) return Fallback();
                var ids = new uint[count];
                if (CGGetActiveDisplayList(count, ids, out count) != 0) return Fallback();

                var main = CGMainDisplayID();
                var mainBounds = CGDisplayBounds(main);
                var result = new List<ScreenInfo>((int)count);
                for (var i = 0; i < count; i++)
                {
                    var id = ids[i];
                    var b = CGDisplayBounds(id);
                    var isMain = id == main;
                    // CoreGraphics 原点在左下、向外接屏延伸；换算为“主屏左上为原点、向下为正”。
                    var x = b.X - mainBounds.X;
                    var y = b.Y - mainBounds.Y;
                    var bounds = new RectD(x, y, b.Width, b.Height);
                    var role = isMain ? ScreenRole.BuiltIn : ScreenRole.Projector;
                    var name = isMain ? "内置屏" : "外接显示器 " + (i + 1);
                    result.Add(new ScreenInfo("mac-display-" + id, bounds, bounds, role, name));
                }
                return result.Count == 0 ? Fallback() : result;
            }
            catch (Exception)
            {
                return Fallback();
            }
        }

        private static IReadOnlyList<ScreenInfo> Fallback() =>
            new List<ScreenInfo> { new ScreenInfo("mac-display-main", new RectD(0, 0, 1440, 900), new RectD(0, 0, 1440, 900), ScreenRole.BuiltIn, "内置屏") };

        [StructLayout(LayoutKind.Sequential)]
        private struct CGRect
        {
            public double X;
            public double Y;
            public double Width;
            public double Height;
        }

        [DllImport(CoreGraphics)]
        private static extern int CGGetActiveDisplayList(uint maxDisplays, uint[] activeDisplays, out uint displayCount);

        [DllImport(CoreGraphics)]
        private static extern CGRect CGDisplayBounds(uint display);

        [DllImport(CoreGraphics)]
        private static extern uint CGMainDisplayID();
    }
}