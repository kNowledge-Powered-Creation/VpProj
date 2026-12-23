using System;

namespace VpProj.Play.Platform.Surfaces
{
    /// <summary>
    /// 应用外壳交给放映模块的原生窗口句柄。结构按字段名逐项对应 SDK 结构，
    /// 由外壳在创建窗口后填入；放映模块不自行创建窗口，只驱动外壳给的这一个。
    /// </summary>
    public sealed class NativeWindowHandle
    {
        public NativeWindowHandle(PlaybackPlatform platform, IntPtr mainHandle, IntPtr deviceContext)
        {
            if (mainHandle == IntPtr.Zero) throw new ArgumentException("窗口句柄为空", nameof(mainHandle));
            Platform = platform;
            MainHandle = mainHandle;
            DeviceContext = deviceContext;
        }

        public PlaybackPlatform Platform { get; }

        /// <summary>Windows：HWND；macOS：NSWindow 对象指针。</summary>
        public IntPtr MainHandle { get; }

        /// <summary>Windows：HDC；macOS：CGDirectDisplayID 为 0 时由主屏推断，故此处不用于 macOS。</summary>
        public IntPtr DeviceContext { get; }
    }

    public enum FullScreenKind
    {
        /// <summary>由放映模块改变窗口样式与位置（不进系统独占全屏）。</summary>
        FramelessWindow = 1,
        /// <summary>交给系统窗口管理器的原生全屏。</summary>
        NativeFullScreen = 2,
    }

    /// <summary>
    /// 系统调用面：把“进入全屏、退出全屏、空闲计时、播放提示音”落到操作系统。
    /// 两端各一份实现，放映模块的高层逻辑只认这个接口。调用返回失败由实现方给出面向用户的原因，
    /// 上层据此降级（例如不播放提示音），不允许静默假装成功。
    /// </summary>
    public interface INativeSurface
    {
        PlaybackPlatform Platform { get; }

        /// <summary>该实现的窗口进入全屏的方式；两端各自不同，上层只用于展示与核对。</summary>
        FullScreenKind FullScreenKind { get; }

        /// <summary>进入/退出全屏。目标屏幕的显示区域（设备无关像素，主屏原点为 0,0）用于定位。</summary>
        /// <param name="fullScreen">true 进入全屏，false 恢复窗口。</param>
        /// <param name="screen">全屏所在屏幕的完整显示区域。</param>
        /// <param name="error">失败原因（成功为 null）。</param>
        bool SetFullScreen(bool fullScreen, RectD screen, out string error);

        /// <summary>系统空闲毫秒数。</summary>
        bool TryGetIdle(out long milliseconds);

        /// <summary>按提示名播放系统声音。</summary>
        bool PlayCue(string cue, out string error);
    }

    /// <summary>
    /// 交付版宿主：不驱动具体窗口，全屏与空闲都如实报告“未接入”。
    /// 由外壳在窗口创建后调用 <c>Bind</c> 换成本机实现；未接入时放映仍可用（窗口停在全屏方案算出的位置上），
    /// 但空闲自动收起控制条与提示音不生效——这与“假装成功”不同，调用方拿到的是明确的失败原因。
    /// </summary>
    public sealed class UnboundSurface : INativeSurface
    {
        public static UnboundSurface Instance { get; } = new UnboundSurface();

        private UnboundSurface() { }

        public PlaybackPlatform Platform => PlaybackPlatform.Other;

        public FullScreenKind FullScreenKind => FullScreenKind.FramelessWindow;

        public bool SetFullScreen(bool fullScreen, RectD screen, out string error)
        {
            error = "宿主窗口未接入：应用外壳尚未把窗口句柄交给放映模块";
            return false;
        }

        public bool TryGetIdle(out long milliseconds)
        {
            // 未接入时不谎报“用户正在操作”，上层按“控制条保持显示”处理。
            milliseconds = 0;
            return false;
        }

        public bool PlayCue(string cue, out string error)
        {
            error = "宿主窗口未接入：无法播放系统提示音";
            return false;
        }
    }
}