using System;
using System.Collections.Generic;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Hosts;
using VpProj.Play.Platform.Surfaces;
using VpProj.Ui.Design;
using VpProj.Ui.Pages;

namespace VpProj.Ui.Shell
{
    /// <summary>
    /// 平台宿主装配：把界面层的平台取值翻译成放映模块的取值，并给出该平台的宿主窗口。
    /// 界面层只在装配这一刻接触平台；放映页内不再出现平台分支。
    /// </summary>
    public static class PlaybackHosts
    {
        public static PlaybackPlatform ToPlayback(PlatformKind platform) => platform switch
        {
            PlatformKind.Windows => PlaybackPlatform.Windows,
            PlatformKind.MacOS => PlaybackPlatform.MacOS,
            PlatformKind.Linux => PlaybackPlatform.Linux,
            _ => PlaybackPlatform.Other,
        };

        /// <summary>
        /// 桌面宿主：屏幕表取自系统（Windows 枚举监视器、macOS 枚举活动显示器），投屏插拔后自动上报；
        /// 只有无法枚举的平台才退回单屏默认值，放映模块本身不猜测屏幕数量。
        /// </summary>
        public static IPlaybackHostFactory Create(PlatformKind platform) => Create(platform, null);

        /// <summary>取本平台的屏幕表：优先用调用方给定的屏幕表，否则枚举系统。</summary>
        public static IScreenProvider ScreensFor(PlatformKind platform)
        {
            switch (ToPlayback(platform))
            {
                case PlaybackPlatform.Windows:
                    return new WindowsScreenProvider();
                case PlaybackPlatform.MacOS:
                    return new MacScreenProvider();
                case PlaybackPlatform.Linux:
                {
                    // Linux 的屏幕表由窗口层给出（它持有 X11 连接）；尚未建窗时按单屏默认值。
                    var screens = LinuxScreens?.Invoke();
                    if (screens != null && screens.Count > 0) return new FixedScreenProvider(System.Linq.Enumerable.ToArray(screens));
                    return new FixedScreenProvider(new ScreenInfo("primary", new RectD(0, 0, 1280, 720),
                        new RectD(0, 0, 1280, 720), ScreenRole.BuiltIn, "主屏"));
                }
                default:
                    return new FixedScreenProvider(new ScreenInfo("primary", new RectD(0, 0, 1280, 720),
                        new RectD(0, 0, 1280, 720), ScreenRole.BuiltIn, "主屏"));
            }
        }

        /// <summary>Linux 屏幕表来源：窗口层连上 X11 后填入（每块屏的完整区域，设备像素）。</summary>
        public static Func<IReadOnlyList<ScreenInfo>> LinuxScreens { get; set; }

        /// <summary>Linux 空闲时间来源：窗口层按“本窗口最近一次输入距今毫秒数”给出。</summary>
        public static Func<long> LinuxIdle { get; set; }

        public static IPlaybackHostFactory Create(PlatformKind platform, IScreenProvider screens)
        {
            var provider = screens ?? ScreensFor(platform);
            var playback = ToPlayback(platform);
            IHostWindow host;
            switch (playback)
            {
                case PlaybackPlatform.MacOS:
                    host = new MacHostWindow(provider);
                    break;
                case PlaybackPlatform.Windows:
                    host = new WindowsHostWindow(provider);
                    break;
                case PlaybackPlatform.Linux:
                    host = new LinuxHostWindow(provider);
                    break;
                default:
                    host = new PortableHostWindow(provider);
                    break;
            }
            return new Factory(host, provider);
        }

        /// <summary>
        /// 接入本机窗口：外壳创建窗口后调用，把放映宿主换成本机系统调用（全屏、空闲计时、提示音）。
        /// 返回 false 表示该平台尚未接入窗口句柄，放映仍可用但不进入全屏。
        /// </summary>
        public static bool Bind(IHostWindow host, PlatformKind platform, IntPtr handle)
        {
            if (host is WindowsHostWindow windows && ToPlayback(platform) == PlaybackPlatform.Windows && handle != IntPtr.Zero)
            {
                windows.Bind(new WindowsSurface(handle));
                return true;
            }
            if (host is MacHostWindow mac && ToPlayback(platform) == PlaybackPlatform.MacOS && handle != IntPtr.Zero)
            {
                mac.Bind(new MacSurface(handle));
                return true;
            }
            if (host is LinuxHostWindow linux && ToPlayback(platform) == PlaybackPlatform.Linux && handle != IntPtr.Zero)
            {
                linux.Bind(new LinuxSurface(handle, LinuxIdle));
                return true;
            }
            return false;
        }

        private sealed class Factory : IPlaybackHostFactory
        {
            public Factory(IHostWindow host, IScreenProvider screens)
            {
                Host = host;
                Screens = screens;
            }

            public IHostWindow Host { get; }

            public IScreenProvider Screens { get; }
        }

        /// <summary>非上述两平台时的宿主：能力与两端相同（全部走通用路径），仅不提供系统全屏独占等平台专属优化。</summary>
        private sealed class PortableHostWindow : DesktopHostWindow
        {
            public PortableHostWindow(IScreenProvider screens) : base(screens) { }

            public override PlaybackPlatform Platform => PlaybackPlatform.Other;

            public override RectD ClientArea => WindowRules.PrimaryScreen(Platform, Screens).WorkArea;

            public override int ExclusiveSwitchMode => 0;

            protected override bool EnterFullScreen(ScreenInfo target) => false;

            protected override void LeaveFullScreen() { }

            protected override long GetIdleMilliseconds() => 0;
        }
    }

    /// <summary>放映计时来源：让界面层在自动化走查时不依赖系统时钟。</summary>
    public sealed class ManualClockSource : IClockSource
    {
        private readonly ManualPlaybackClock _clock;

        public ManualClockSource(ManualPlaybackClock clock) => _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        public IPlaybackClock Clock => _clock;

        public void Advance(long milliseconds) => _clock.Step(milliseconds);
    }

    /// <summary>系统时钟来源（默认）。</summary>
    public sealed class SystemClockSource : IClockSource
    {
        public static SystemClockSource Instance { get; } = new SystemClockSource();

        public IPlaybackClock Clock => SystemPlaybackClock.Instance;
    }
}