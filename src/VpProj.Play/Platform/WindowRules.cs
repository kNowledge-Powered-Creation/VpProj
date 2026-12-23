using System;
using System.Collections.Generic;
using System.Globalization;

namespace VpProj.Play.Platform
{
    /// <summary>
    /// 演示者（双屏放映）的两个窗口。两端都按同一套规则判定“哪块屏放观众画面、哪块屏放讲者画面”，
    /// 只在“主屏”的系统约定上不同：
    /// Windows 把主屏（工作区原点有菜单与任务栏的那块）当讲者屏，macOS 把笔记本内置屏当讲者屏。
    /// </summary>
    public sealed class PresenterDisplays
    {
        public PresenterDisplays(ScreenInfo audience, ScreenInfo presenter, string reason)
        {
            Audience = audience;
            Presenter = presenter;
            Reason = reason;
        }

        /// <summary>观众看的屏幕；双屏时为空（只有一块屏时不启用讲者屏，讲者视图叠在观众画面里）。</summary>
        public ScreenInfo Audience { get; }

        public ScreenInfo Presenter { get; }

        /// <summary>判定依据（面向用户的一句话，用于讲者视图底部的提示）。</summary>
        public string Reason { get; }

        public bool TwoScreen => Audience != null && Presenter != null && Audience.Id != Presenter.Id;
    }

    /// <summary>
    /// 窗口与平台差异的唯一落点。放映模块内所有“按平台不同”的判定都必须经此，
    /// 其它代码（含界面层、编辑层、文件读写层）不得再按平台分支。
    /// 这里只放系统约定（主屏、菜单栏、翻页键、快捷键修饰键、标题栏按钮位置、文件对话框能力），
    /// 不放任何影响画面内容的取值：画面在两端必须逐像素一致。
    /// </summary>
    public static class WindowRules
    {
        /// <summary>窗口最小尺寸（设备无关像素），两端相同。</summary>
        public const int MinWidth = 1024;
        public const int MinHeight = 640;

        /// <summary>标题栏高度两端相同：放映模块自绘标题栏，不使用系统标题栏高度。</summary>
        public const int TitleBarHeight = 40;

        /// <summary>标题栏按钮是否在左侧：macOS 在左，Windows 在右。按钮尺寸与图标样式两端一致。</summary>
        public static bool TitleButtonsOnLeft(PlaybackPlatform platform) => platform == PlaybackPlatform.MacOS;

        /// <summary>菜单快捷键前缀：macOS 用 ⌘，Windows 用 Ctrl。</summary>
        public static string ModifierLabel(PlaybackPlatform platform) =>
            platform == PlaybackPlatform.MacOS ? "⌘" : "Ctrl";

        public static string ShortcutLabel(PlaybackPlatform platform, string key) => ModifierLabel(platform) + key;

        /// <summary>
        /// 系统主屏：Windows 约定为“工作区原点落在用户桌面左上角”（任务栏/菜单所在屏）；
        /// macOS 约定为当前获得焦点的屏幕，双屏放映时以笔记本内置屏为准。
        /// </summary>
        public static ScreenInfo PrimaryScreen(PlaybackPlatform platform, IReadOnlyList<ScreenInfo> screens)
        {
            if (screens == null || screens.Count == 0) throw new ArgumentException("屏幕表为空", nameof(screens));
            if (screens.Count == 1) return screens[0];
            switch (platform)
            {
                case PlaybackPlatform.MacOS:
                    foreach (var s in screens) if (s.Role == ScreenRole.BuiltIn) return s;
                    break;
                default:
                    foreach (var s in screens) if (s.Bounds.X == 0 && s.Bounds.Y == 0) return s;
                    break;
            }
            return screens[0];
        }

        /// <summary>
        /// 双屏放映的屏幕分配：观众屏为投影器/外接屏，讲者屏为主屏。
        /// 同一块屏（单屏演示）时不启用讲者屏，讲者视图叠在观众画面里。
        /// </summary>
        public static PresenterDisplays ResolvePresenterDisplays(PlaybackPlatform platform, IReadOnlyList<ScreenInfo> screens)
        {
            var primary = PrimaryScreen(platform, screens);
            ScreenInfo audience = null;
            foreach (var s in screens)
                if (!ReferenceEquals(s, primary) && s.Role == ScreenRole.Projector) { audience = s; break; }
            if (audience == null)
                foreach (var s in screens)
                    if (!ReferenceEquals(s, primary)) { audience = s; break; }
            if (audience == null) return new PresenterDisplays(null, primary, "仅检测到一块屏幕，讲者视图叠在放映画面内");
            return new PresenterDisplays(audience, primary, $"{audience.Name} 放映给观众，{primary.Name} 显示讲者视图");
        }

        /// <summary>下一次翻页键：两端一致（→ ↓ PageDown 空格 回车 N）；回车与 N 是 PowerPoint 既有习惯。</summary>
        public static bool IsNextKey(string key) =>
            key == "ArrowRight" || key == "ArrowDown" || key == "PageDown" || key == " " || key == "Enter" || key == "n" || key == "N";

        /// <summary>上一次翻页键：两端一致（← ↑ PageUp 退格 P）。</summary>
        public static bool IsPreviousKey(string key) =>
            key == "ArrowLeft" || key == "ArrowUp" || key == "PageUp" || key == "Back" || key == "p" || key == "P";

        /// <summary>
        /// 退出放映键：两端一致（Esc、Q）。Windows 上 Esc 是系统级取消键，macOS 上是系统级“取消”键，语义相同。
        /// </summary>
        public static bool IsExitKey(string key) => key == "Escape" || key == "q" || key == "Q";

        /// <summary>
        /// 黑屏键：Windows 放映时按 B（黑）/ W（白），macOS 上是句点（.）。两端都接受，避免换机器后按不出来。
        /// </summary>
        public static bool IsBlackScreenKey(string key) => key == "b" || key == "B" || key == ".";
        public static bool IsWhiteScreenKey(string key) => key == "w" || key == "W" || key == ",";

        /// <summary>系统文件对话框的能力差异说明（用于“打开/保存”时给用户的提示）。</summary>
        public static string FileDialogCaption(PlaybackPlatform platform) =>
            platform == PlaybackPlatform.MacOS ? "macOS" : platform == PlaybackPlatform.Linux ? "Linux" : "Windows";

        /// <summary>把设计单位换算成设备像素：两端都按系统界面缩放因子线性换算，不做平台特调。</summary>
        public static double ScaleFor(double interfaceScale)
        {
            if (interfaceScale <= 0) throw new ArgumentOutOfRangeException(nameof(interfaceScale), "界面缩放因子必须为正");
            return interfaceScale;
        }

        /// <summary>
        /// 数值格式化：放映模块内所有给用户看的数字统一用固定小数点格式，
        /// 避免跟着系统区域设置变成逗号小数（macOS 的“中文（简体）— 香港”等区域会这样）。
        /// </summary>
        public static string FormatNumber(double value, int decimals = 2) =>
            value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        public static string FormatDuration(long milliseconds)
        {
            if (milliseconds < 0) milliseconds = 0;
            var total = milliseconds / 1000;
            return (total / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}