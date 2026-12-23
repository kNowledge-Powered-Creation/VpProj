using System;

namespace VpProj.Play.Platform.Surfaces
{
    /// <summary>
    /// Linux（X11）系统调用面。窗口归应用外壳所有：全屏由外壳的窗口层执行（经宿主的 WindowSwitch），
    /// 这里不直接碰窗口；空闲时间由外壳按“本窗口最近一次输入”给出。系统提示音未接入，如实返回失败原因。
    /// </summary>
    public sealed class LinuxSurface : INativeSurface
    {
        private readonly Func<long> _idle;

        public LinuxSurface(IntPtr window, Func<long> idleMilliseconds = null)
        {
            if (window == IntPtr.Zero) throw new ArgumentException("窗口标识为空", nameof(window));
            Window = window;
            _idle = idleMilliseconds;
        }

        /// <summary>X11 窗口标识（XID）。</summary>
        public IntPtr Window { get; }

        public PlaybackPlatform Platform => PlaybackPlatform.Linux;

        public FullScreenKind FullScreenKind => FullScreenKind.NativeFullScreen;

        public bool SetFullScreen(bool fullScreen, RectD screen, out string error)
        {
            error = "Linux 全屏由应用外壳的窗口层执行：外壳尚未接入窗口切换";
            return false;
        }

        public bool TryGetIdle(out long milliseconds)
        {
            milliseconds = 0;
            if (_idle == null) return false;
            milliseconds = Math.Max(0, _idle());
            return true;
        }

        public bool PlayCue(string cue, out string error)
        {
            error = "Linux 桌面未接入系统提示音（不影响放映）";
            return false;
        }
    }
}
