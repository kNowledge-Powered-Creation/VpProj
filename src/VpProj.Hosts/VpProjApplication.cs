using System;
using System.Collections.Generic;
using System.IO;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Model;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Play.Platform.Hosts;
using VpProj.Ui.Pages;
using VpProj.Ui.Shell;

namespace VpProj.Hosts
{
    /// <summary>
    /// 应用外壳：把系统窗口、文件读写模块、编辑会话与界面层接到一起，形成一份可安装启动的桌面程序。
    /// 平台差异只在选择 <see cref="DesktopHost"/> 一处出现；此后页面、绘制、文件读写、放映都不再分平台。
    /// </summary>
    public class VpProjApplication
    {
        public VpProjApplication(DesktopHost host)
        {
            Desktop = host ?? throw new ArgumentNullException(nameof(host));
            Host = new AppHost(PptxPresentationStore.Default, host.Platform)
            {
                FileDialog = (action, suggested) => host.PickFile(action, suggested),
                HandOver = (file, print) => host.HandOver(file, print),
            };
        }

        public DesktopHost Desktop { get; }

        public AppHost Host { get; }

        /// <summary>
        /// 启动顺序：接上帧来源与输入 → 备好文稿 → 建窗口 → 接入放映宿主 → 呈现首帧。
        /// 文稿先于窗口备好：建窗会立刻触发一次 WM_PAINT，此刻页面必须已有内容，
        /// 否则窗口会先画出一帧“空文稿”，再靠后续重绘纠正。
        /// </summary>
        public bool Start(HostMetrics metrics, string path = null)
        {
            // 窗口重绘时由宿主回调这里取一帧；编辑页、放映页、对话框都走同一条页面渲染管线。
            Desktop.FrameSource = BuildFrame;
            // 窗口输入（指针、键盘、滚轮、输入法）由宿主交给这里，再路由到当前页面（编辑页或放映页）。
            Desktop.InputSink = Dispatch;
            // 关窗确认：有未保存更改时先弹“保存 / 不保存 / 取消”，用户未确认就不关窗。
            Desktop.CloseQuery = ConfirmClose;
            // 指针形状跟着页面走（文字区 I 形、手柄双向箭头、待插入十字…）。
            Desktop.CursorSource = () => Host.Current.Cursor;
            // 系统标题栏已经有标题与窗口按钮（Windows）：页面不再自绘一条，避免两条标题栏叠在一起。
            Host.Editor.UseSystemTitleBar = Desktop.UsesSystemTitleBar;
            Host.CloseResolved = confirmed => { if (confirmed) Desktop.Close(); };

            if (!string.IsNullOrEmpty(path))
            {
                var message = Host.Open(path);
                // 打开失败时页面仍是新建文稿：把原因写进状态栏与提示浮窗，而不是静默留在空白稿上。
                if (!string.IsNullOrEmpty(message)) Host.Editor.NotifyMessage(message, !message.StartsWith("文件无法打开"));
            }
            else Host.NewDeck();

            var shown = ShowDesktopWindow(metrics);
            // 窗口建好后把窗口句柄交给放映模块：全屏、空闲自动收起控制条与提示音依赖这一步。
            // 没有图形窗口（自检进程、无桌面会话）时为空操作，放映仍在当前窗口内正常进行。
            if (shown) AttachToDesktop();

            // 应用自绘标题栏的三个按钮：关闭走同一套未保存确认（确认后由 CloseResolved 关窗），
            // 最小化/最大化交给窗口层。
            Host.Editor.CloseRequested = () => { if (ConfirmClose()) Desktop.Close(); };
            Host.Editor.MinimizeRequested = Desktop.Minimize;
            Host.Editor.MaximizeRequested = Desktop.ToggleMaximize;

            SyncTitle();
            Desktop.Invalidate();
            return shown;
        }

        /// <summary>
        /// 建窗后的接入：先把窗口层的全屏执行处交给装配层，再把窗口句柄交给放映宿主。
        /// 两步缺一：只有句柄而没接执行处，放映只会停在全屏方案算出的矩形里。
        /// </summary>
        protected virtual void AttachToDesktop()
        {
            Host.WindowSwitch = Desktop.FullScreenSwitch;
            Host.AttachWindow(Desktop.WindowHandle);
        }

        /// <summary>建窗并立即呈现一帧；返回本次是否建立了系统窗口。</summary>

        protected virtual bool ShowDesktopWindow(HostMetrics metrics) => Desktop.CreateAndShow(metrics);

        /// <summary>关窗确认：返回 false 表示本次不关（弹出了未保存确认，等用户作答）。</summary>
        private bool ConfirmClose() => Host.RequestClose();

        /// <summary>窗口标题：编辑态显示文件名，放映态加“放映”前缀。</summary>
        private void SyncTitle()
        {
            // 编辑态：“[*]文稿标题（文件名） - VP Proj”（基线 B-R29：文档标题同步到窗口标题栏；有未保存更改带星号）。
            Desktop.SetTitle(Host.InPresentation ? "放映 — " + Host.Editor.FileName : Host.Editor.WindowTitle);
            // 输入法候选窗跟着文字光标走。
            var caret = Host.Current.TextCaret;
            if (caret.H > 0) Desktop.PositionCandidateWindow(caret);
        }

        /// <summary>
        /// 呈现一帧：页面内容有变化（输入、计时、放映翻页、对话框）时标记窗口失效，
        /// 窗口在 WM_PAINT 里经 <see cref="BuildFrame"/> 取当前页重画。页面未变化时不重画，空闲即零开销。
        /// </summary>
        public void Present()
        {
            SyncTitle();
            if (Host.Current.BuildDirty) Desktop.Invalidate();
        }

        /// <summary>主窗口每次重绘：把整帧绘制指令交给系统窗口呈现（离屏核对与无桌面环境用）。</summary>
        public void RenderFrame(HostMetrics metrics)
        {
            var surface = new Surface();
            Host.Render(surface, new Rect(0, 0, metrics.Width, metrics.Height));
            Desktop.RenderFrame(surface, metrics, null);
            SyncTitle();
        }

        public void Dispatch(InputEvent e)
        {
            LastInput = e;
            Host.Dispatch(e);
            // 输入可能改变页面状态（选中、弹窗、翻页）；页面自己登记了“需要重绘”，这里只负责转给窗口。
            if (Host.Current.BuildDirty) Desktop.Invalidate();
        }

        /// <summary>最近一次交给页面的输入事件（供核对与走查记录）。</summary>
        public InputEvent LastInput { get; private set; }

        /// <summary>按当前窗口尺寸铺满一帧的绘制面。</summary>
        private Surface BuildFrame()
        {
            var surface = new Surface();
            var metrics = Desktop.Metrics;
            Host.PixelScale = metrics.InterfaceScale <= 0 ? 1 : metrics.InterfaceScale;
            Host.Render(surface, new Rect(0, 0, metrics.Width, metrics.Height));
            return surface;
        }

        public void Tick(double milliseconds)
        {
            Host.Tick(milliseconds);
            SyncTitle();
            if (Host.Current.BuildDirty) Desktop.Invalidate();
        }

        /// <summary>把当前帧落成图片：留出“同一份场景在两端得到同一位图”的核对依据。</summary>
        public string CaptureFrame(HostMetrics metrics, string outDir, string name)
        {
            Directory.CreateDirectory(outDir);
            var surface = new Surface();
            Host.Render(surface, new Rect(0, 0, metrics.Width, metrics.Height));
            return Desktop.RenderFrame(surface, metrics, Path.Combine(outDir, name + ".png"));
        }

        public void Shutdown() => Desktop.Close();
    }

    /// <summary>启动参数：文件路径、自检输出目录；未知参数原样忽略，不产生平台差异行为。</summary>
    public static class StartupArguments
    {
        public static (string Path, string WorkDir) Parse(string[] args)
        {
            string path = null;
            string work = "runtime-out";
            if (args == null) return (null, work);
            foreach (var raw in args)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (raw.StartsWith("--work=", StringComparison.Ordinal)) work = raw.Substring("--work=".Length);
                else if (raw.StartsWith("--", StringComparison.Ordinal)) continue;
                else if (path == null) path = raw;
            }
            return (path, work);
        }
    }
}
