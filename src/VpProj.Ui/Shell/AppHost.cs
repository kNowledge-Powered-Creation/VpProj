using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VpProj.Edit;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Hosts;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Pages;

namespace VpProj.Ui.Shell
{
    /// <summary>
    /// 应用装配：把文件读写模块（<see cref="IPresentationStore"/>）与编辑能力（<see cref="ISlideEditor"/>）接到界面上。
    /// 页面只拿到公共接口；文件对话框、窗口生命周期由系统层（Windows / macOS 窗口）经这里回调。
    /// </summary>
    public sealed class AppHost
    {
        private readonly IPresentationStore _store;
        private readonly ISlideEditor _editor;
        private readonly PlatformKind _platform;
        private PlayerPage _player;
        private int _playerReturnIndex;

        public AppHost(IPresentationStore store, PlatformKind platform)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _platform = platform;
            _editor = SlideEditorFactory.Create(store);
            Editor = new EditorPage(_editor, platform);
            Editor.PresentRequested = StartPresenting;
            Editor.PresenterViewRequested = index => StartPresenting(index, true);
            Editor.FileIo = HandleFileIo;
            Editor.FilePicker = (action, suggested) => FileDialog != null
                ? FileDialog(action, suggested)
                : (null, true);
            if (_editor is ISessionMediaSource mediaSource)
                PptxPresentationStore.AttachSession(store, mediaSource);
        }

        public EditorPage Editor { get; }

        public PlayerPage Player => _player;

        public Page Current => (Page)_player ?? Editor;

        public PlatformKind Platform => _platform;

        public bool InPresentation => _player != null;

        /// <summary>当前窗口目标（系统层按页面类别切换窗口模式：编辑窗口 / 全屏放映）。</summary>
        public WindowMode WindowMode => _player != null ? WindowMode.FullScreen : WindowMode.Windowed;

        /// <summary>系统文件对话框：参数为动作与建议路径，返回面向用户的结果文本。</summary>
        public Func<string, string, (string Path, bool Canceled)> FileDialog { get; set; }


        /// <summary>最近一次保存/打开使用的路径（用于“保存”直接写回）。</summary>
        public string LastPath { get; private set; }

        /// <summary>当前是否有未保存更改，供窗口关闭确认。</summary>
        // 含编辑中尚未提交的文字：输入到一半直接关窗也要提示，否则内容丢失而无任何提示。
        public bool HasUnsavedChanges => Editor.HasPendingEdits;

        /// <summary>新建空白文稿：以“标题幻灯片”版式创建 1 页（等同 PowerPoint 新建）。</summary>
        public void NewDeck()
        {
            BeginSession();
            Editor.SelectSlide(0);
            Editor.FileName = "未命名演示文稿.pptx";
            LastPath = null;
            Editor.FilePath = null;
            Editor.ResetViewState();
            Editor.SelectSlide(0);
            // 新建后的落点（基线 B-P01）：标题占位符获得焦点，可以直接打字。
            Editor.FocusTitlePlaceholder();
            Editor.NotifyMessage("已新建演示文稿", true);
        }

        /// <summary>
        /// 清空当前会话，进入新文稿。编辑模块要求“至少保留一页”，因此不能删到空：
        /// 多于 1 页时删到只剩 1 页；一页都没有时先建 1 页。随后清空页内对象并换成标题页版式，
        /// 得到与“新建文稿”一致的一页空白稿（全部经公共接口完成，撤销栈与页序号由编辑模块维护）。
        /// </summary>
        private void BeginSession()
        {
            while (_editor.Deck.Slides.Count > 1) _editor.DeleteSlide(_editor.Deck.Slides[_editor.Deck.Slides.Count - 1].Id);
            if (_editor.Deck.Slides.Count == 0) _editor.AddSlide(null, SlideLayoutKind.TitleLayout);

            var keep = _editor.Deck.Slides[0];
            foreach (var obj in keep.Objects.ToArray()) _editor.DeleteObject(keep.Id, obj.Id);
            _editor.ApplyLayout(keep.Id, SlideLayoutKind.TitleLayout);
            // 占位符留空：“单击此处添加标题”只由界面层按空占位符绘制（基线 B-R08：提示语不写入文件）。
            // 此前把提示语当成正文写进模型，结果保存出的 .pptx 里带着这句提示，
            // 打开文稿的用户还会看到提示语与真实标题叠在一起。
            _editor.Deck.Title = "演示文稿";
            _editor.Deck.SavedRevision = _editor.Deck.Revision;
        }

        private string HandleFileIo(string action, string suggestedPath)
        {
            if (action == "open") return OpenWithUnsavedConfirm();
            if (action == "newDeck") return NewDeckWithUnsavedConfirm();
            if (action == "exportPdf") return ExportPdfFromDialog();
            if (action == "print") return Print();
            return SaveFromDialog(action == "saveas", suggestedPath ?? LastPath);
        }

        /// <summary>新建文稿：有未保存的更改时先确认（与打开一致）；返回 null 表示正在等用户回答。</summary>
        public string NewDeckWithUnsavedConfirm()
        {
            if (!HasUnsavedChanges || Editor.HasDialog) { NewDeck(); Editor.BuildDirty = true; return "已新建演示文稿"; }
            Editor.DialogClosed = id =>
            {
                Editor.DialogClosed = null;
                var proceed = id == "discard";
                if (id == "save")
                {
                    var msg = SaveFromDialog(false, LastPath);
                    Editor.NotifySaved(LastPath ?? string.Empty, !msg.StartsWith("保存失败"), msg);
                    proceed = !msg.StartsWith("保存失败") && !msg.StartsWith("已取消保存");
                }
                if (proceed) { NewDeck(); Editor.BuildDirty = true; Editor.NotifyMessage("已新建演示文稿", true); }
            };
            ShowDiscardDialog("新建演示文稿");
            return null;
        }

        private void ShowDiscardDialog(string title)
        {
            var dialog = new Dialog(title, PlatformHints.UnsavedPrompt);
            dialog.DimBackdrop = true;
            dialog.Actions.Add(("取消", ButtonVariant.Secondary, "cancel"));
            dialog.Actions.Add(("不保存", ButtonVariant.Danger, "discard"));
            dialog.Actions.Add(("保存", ButtonVariant.Primary, "save"));
            Editor.ShowDialogPublic(dialog);
            Editor.BuildDirty = true;
        }

        public string OpenFromDialog()
        {
            if (FileDialog == null) return "未接入系统文件对话框";
            var (path, canceled) = FileDialog("open", LastPath);
            if (canceled || string.IsNullOrEmpty(path)) return "已取消打开";
            return Open(path);
        }

        /// <summary>
        /// 打开其他文稿前，如有未保存的更改先确认（与 PowerPoint 一致），否则当前内容会直接丢掉。
        /// 对话框是逐帧驱动的，不能在原调用里等待：这里只负责弹框，用户作答后由回调继续打开。
        /// “保存”后用户取消了保存或保存失败时，不继续打开。
        /// </summary>
        public string OpenWithUnsavedConfirm()
        {
            if (!HasUnsavedChanges || Editor.HasDialog) return OpenFromDialog();
            Editor.DialogClosed = id =>
            {
                Editor.DialogClosed = null;
                var proceed = false;
                if (id == "discard") proceed = true;
                else if (id == "save")
                {
                    var msg = SaveFromDialog(false, LastPath);
                    Editor.NotifySaved(LastPath ?? string.Empty, !msg.StartsWith("保存失败"), msg);
                    proceed = !msg.StartsWith("保存失败") && !msg.StartsWith("已取消保存");
                }
                if (proceed) Editor.NotifyMessage(OpenFromDialog() ?? string.Empty, true);
            };
            ShowDiscardDialog("打开其他文稿");
            return null;
        }

        public string Open(string path)
        {
            Editor.SetBusy(true);
            try
            {
                var result = _editor.Open(path);
                if (!result.Ok) return result.Message;
                // 模板（.potx）：得到一份基于它的未命名新文稿，保存时另起文件名，不覆盖模板本身。
                var template = VpProj.Edit.Ooxml.FileNameRules.IsTemplateFile(path);
                LastPath = template ? null : path;
                Editor.NotifyOpen(result.Title, template ? "未命名演示文稿.pptx" : path, result.SlideCount);
                if (template) Editor.FilePath = null;
                Editor.SelectSlide(0);
                return template ? "已基于模板新建演示文稿，共 " + result.SlideCount + " 页" : result.Message;
            }
            finally
            {
                Editor.SetBusy(false);
            }
        }

        /// <summary>把文件交给系统打印或打开（由桌面宿主接入）；返回 "printed" / "opened" / null。</summary>
        public Func<string, bool, string> HandOver { get; set; }

        public string ExportPdfFromDialog()
        {
            if (FileDialog == null) return "未接入系统文件对话框";
            var picked = FileDialog("exportPdf", LastPath ?? Editor.FileName);
            if (picked.Canceled || string.IsNullOrEmpty(picked.Path)) return "已取消导出";
            return ExportPdf(picked.Path);
        }

        /// <summary>导出 PDF：每页一幅渲染图，页面尺寸与幻灯片一致；隐藏的幻灯片也导出（与 PowerPoint 的默认一致）。</summary>
        public string ExportPdf(string path)
        {
            Editor.FlushTextEdit();
            Editor.SetBusy(true);
            try
            {
                Rendering.PdfExporter.WriteFile(path, _editor.Deck, Editor.Media());
                var message = "已导出 PDF（" + _editor.Deck.Slides.Count + " 页）：" + System.IO.Path.GetFileName(path);
                Editor.NotifyMessage(message, true);
                return message;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException
                || ex is ArgumentException || ex is NotSupportedException)
            {
                var message = "导出失败：" + ex.Message;
                Editor.NotifyMessage(message, false);
                return message;
            }
            finally
            {
                Editor.SetBusy(false);
            }
        }

        /// <summary>
        /// 打印：先把文稿导出成临时 PDF，再交给系统——系统能直接打印就送去打印，否则用默认的 PDF 查看器打开，由用户在那里打印。
        /// </summary>
        public string Print()
        {
            if (HandOver == null) return "打印失败：当前环境未接入系统打印";
            var name = System.IO.Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(Editor.FileName) ? "演示文稿" : Editor.FileName);
            foreach (var bad in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "VpProj-print");
            string path;
            try
            {
                System.IO.Directory.CreateDirectory(directory);
                path = System.IO.Path.Combine(directory, name + ".pdf");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                return "打印失败：" + ex.Message;
            }
            var exported = ExportPdf(path);
            if (exported.StartsWith("导出失败", StringComparison.Ordinal)) return exported.Replace("导出失败", "打印失败");
            var done = HandOver(path, true);
            var message = done == "printed" ? "已发送到默认打印机（" + _editor.Deck.Slides.Count + " 页）"
                : done == "opened" ? "已在 PDF 查看器中打开，请在其中选择打印机并打印"
                : "打印失败：系统没有可用的打印或 PDF 查看程序；可改用“导出为 PDF”";
            Editor.NotifyMessage(message, done != null);
            return message;
        }

        public string SaveFromDialog(bool saveAs, string suggestedPath)
        {
            if (FileDialog == null && !saveAs && string.IsNullOrEmpty(suggestedPath)) return "未接入系统文件对话框";
            var path = suggestedPath;
            if (saveAs || string.IsNullOrEmpty(path))
            {
                if (FileDialog == null) return "未接入系统文件对话框";
                var picked = FileDialog("save", suggestedPath);
                if (picked.Canceled || string.IsNullOrEmpty(picked.Path)) return "已取消保存";
                path = picked.Path;
            }
            return Save(path);
        }

        public string Save(string path)
        {
            // 先把正在编辑的文字写进文稿：否则输入到一半按保存，刚输入的内容不会存入文件，状态栏却显示“已保存”。
            Editor.FlushTextEdit();
            Editor.SetBusy(true);
            try
            {
                var result = _editor.Save(path);
                if (result.Ok) LastPath = path;
                Editor.NotifySaved(path, result.Ok, result.Message);
                return result.Message;
            }
            finally
            {
                Editor.SetBusy(false);
            }
        }

        /// <summary>开始放映：投影当前文稿为放映视图（投影即快照，之后编辑不再影响本次放映）。</summary>
        public void StartPresenting(int startIndex) => StartPresenting(startIndex, false);

        /// <summary>设备像素与设计单位之比：由窗口层给出，放映的切换动画按它生成离屏画面。</summary>
        public double PixelScale { get; set; } = 1;

        /// <param name="presenterPreview">true = 演示者视图单屏预览（Alt+F5）。</param>
        public void StartPresenting(int startIndex, bool presenterPreview)
        {
            if (_editor.Deck.Slides.Count == 0) return;
            var deck = _editor.Deck;
            startIndex = Math.Max(0, Math.Min(startIndex, deck.Slides.Count - 1));
            // 隐藏的幻灯片不放映。例外：从当前页开始放映而当前页正好是隐藏页时，这一页照常放（与 PowerPoint 一致）。
            var shown = new List<int>(deck.Slides.Count);
            for (var i = 0; i < deck.Slides.Count; i++)
                if (!deck.Slides[i].Hidden || (i == startIndex && startIndex > 0)) shown.Add(i);
            if (shown.Count == 0)
            {
                Editor.NotifyMessage("所有幻灯片都已隐藏，没有可放映的内容", false);
                return;
            }
            // 起始页自己被跳过时（从头放映而第一张是隐藏页）：从它后面第一张要放的页开始。
            var startAt = shown.FindIndex(i => i >= startIndex);
            if (startAt < 0) startAt = 0;
            _shownSlides = shown.ToArray();
            var view = DeckPresenter.Project(deck, _shownSlides);
            var media = Editor.Media();
            _playerReturnIndex = startIndex;
            _player = new PlayerPage(view, media, _platform, startAt, ClockSource, HostFactory);
            // 幻灯片内容用编辑画布的同一个绘制函数：放映所得即编辑所见（图片、形状、文字格式、主题背景）。
            var map = _shownSlides;
            _player.SlidePainter = (surface, transform, index) =>
            {
                if (index >= 0 && index < map.Length && map[index] < deck.Slides.Count)
                    VpProj.Ui.Rendering.SlideRenderer.PaintSlide(surface, transform, deck.Slides[map[index]], deck.Theme, media, null);
            };
            _player.PresenterPreview = presenterPreview;
            _player.PixelScale = PixelScale;
            _player.Layout(new Rect(0, 0, Window.MinWidth, Window.MinHeight));
            // 放映模块负责全屏与屏幕分配：装配层只把结果交回窗口。
            // 调度器沿用放映页已经建好的那一个会话：页面显示与计时推进读的是同一份状态，
            // 否则页面与调度器各推一份，翻页、切换与退出判定会各说各话。
            _runner = new ShowRunner(view, _player.Host, ClockSource == null ? SystemPlaybackClock.Instance : ClockSource.Clock);
            _runner.StartWith(_player.Session, HostFactory == null ? DefaultScreens() : HostFactory.Screens.Screens);
            // 放映期间跟随系统屏幕变化（投屏插拔、分辨率变化）：窗口方案由放映模块重算，界面只重绘。
            _watchScreens = HostFactory?.Screens ?? PlaybackHosts.ScreensFor(_platform);
            _watchScreens.ScreensChanged += OnPresentingScreensChanged;
            _player.UpdateWindowPlan(_runner.Plan);
        }

        /// <summary>本次放映的第几页对应文稿里的第几张（隐藏页被跳过后两者不再相同）。</summary>
        private int[] _shownSlides = new int[0];

        private ShowRunner _runner;
        private IScreenProvider _watchScreens;

        /// <summary>投屏插拔：放映模块重算窗口方案，放映页按新方案重绘（讲者屏可能从画面内叠层切到独立屏）。</summary>
        private void OnPresentingScreensChanged(IReadOnlyList<ScreenInfo> screens)
        {
            if (_runner == null || _player == null) return;
            var plan = _runner.HandleScreensChanged(screens);
            _player.UpdateWindowPlan(plan);
        }

        /// <summary>
        /// 接入本机窗口：外壳创建窗口后调用，把窗口句柄交给放映宿主，全屏、空闲自动收起控制条与提示音才真正生效。
        /// 返回 false 表示尚未接入，放映可继续但不会进入全屏。
        /// </summary>
        public bool AttachWindow(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return false;
            var factory = PlaybackHosts.Create(_platform);
            if (!PlaybackHosts.Bind(factory.Host, _platform, handle)) return false;
            // 窗口层（桌面宿主）同时接上全屏执行处：放映请求全屏时由它切换窗口外观，否则只会停在全屏方案算出的矩形里。
            if (factory.Host is DesktopHostWindow window && WindowSwitch != null) window.WindowSwitch = WindowSwitch;
            HostFactory = factory;
            Editor.BuildDirty = true;
            return true;
        }

        /// <summary>窗口层的全屏执行处：应用外壳在接入窗口之前填入（返回 null 表示已执行，否则为失败原因）。</summary>
        public Func<bool, RectD, string> WindowSwitch { get; set; }

        /// <summary>放映计时来源：为空时用系统单调时钟（自动化走查可换成手动时钟）。</summary>
        public IClockSource ClockSource { get; set; }

        /// <summary>平台宿主：为空时按当前平台取默认宿主（Windows / macOS 各自实现）。</summary>
        public IPlaybackHostFactory HostFactory { get; set; }

        private IReadOnlyList<ScreenInfo> DefaultScreens() =>
            PlaybackHosts.Create(_platform).Screens.Screens;

        /// <summary>替换屏幕表（双屏/投屏配置由系统上报，自动化走查与外壳都可据此设定）。</summary>
        public void SetScreenTable(IReadOnlyList<ScreenInfo> screens)
        {
            if (screens == null || screens.Count == 0) throw new ArgumentException("没有可用屏幕", nameof(screens));
            HostFactory = PlaybackHosts.Create(_platform, new FixedScreenProvider(System.Linq.Enumerable.ToArray(screens)));
        }

        /// <summary>最近一次放映的调度对象（全屏方案、屏幕表）。</summary>
        public ShowRunner Runner => _runner;

        /// <summary>退出放映，返回编辑页并停留在放映结束时的那一页。</summary>
        public void StopPresenting()
        {
            if (_player == null) return;
            // 退出后编辑视图停在放映结束的那一页（基线 B-R15）。
            var at = Math.Max(0, Math.Min(_player.Index, _shownSlides.Length - 1));
            _playerReturnIndex = Math.Max(0, Math.Min(_shownSlides.Length == 0 ? 0 : _shownSlides[at], _editor.Deck.Slides.Count - 1));
            _runner?.Stop();
            _runner = null;
            _player = null;
            if (_watchScreens != null) { _watchScreens.ScreensChanged -= OnPresentingScreensChanged; _watchScreens = null; }
            Editor.SelectSlide(_playerReturnIndex);
        }

        /// <summary>
        /// 关窗前的确认：有未保存更改时弹出确认对话框；本次不关（返回 false），等用户作答。
        /// 每次请求都按当前文稿状态重新判定：之前一次“允许关闭”的结论只对那一次有效，
        /// 否则之后新改的内容会失去未保存确认。确认框打开期间重复请求不会叠出第二个框。
        /// </summary>
        public bool RequestClose()
        {
            if (Editor.HasDialog) return false;
            CloseConfirmed = false;
            if (!HasUnsavedChanges) { CloseConfirmed = true; return true; }
            var dialog = new Dialog("保存更改", PlatformHints.UnsavedPrompt);
            dialog.DimBackdrop = true;
            dialog.Actions.Add(("取消", ButtonVariant.Secondary, "cancel"));
            dialog.Actions.Add(("不保存", ButtonVariant.Danger, "discard"));
            dialog.Actions.Add(("保存", ButtonVariant.Primary, "save"));
            Editor.DialogClosed = id =>
            {
                switch (id)
                {
                    case "save":
                        var msg = SaveFromDialog(false, LastPath);
                        Editor.NotifySaved(LastPath ?? string.Empty, !msg.StartsWith("保存失败"), msg);
                        if (!msg.StartsWith("保存失败")) CloseConfirmed = true;
                        break;
                    case "discard": CloseConfirmed = true; break;
                }
                Editor.DialogClosed = null;
                // 用户已作答：把结果交给窗口层，由窗口层决定关窗还是取消本次关闭。
                CloseResolved?.Invoke(CloseConfirmed);
            };
            Editor.ShowDialogPublic(dialog);
            Editor.BuildDirty = true;
            return false;
        }

        /// <summary>关窗确认有了结论（true = 可以关）：由窗口层接住并执行真正的关闭。</summary>
        public Action<bool> CloseResolved { get; set; }

        /// <summary>最近一次关窗确认的结论（每次请求重新判定，不跨请求沿用）。</summary>
        public bool CloseConfirmed { get; private set; }

        /// <summary>由系统窗口每帧调用：推进提示与动画计时。</summary>
        public void Tick(double milliseconds)
        {
            Editor.Tick();
            Editor.Advance(milliseconds);
            if (_player != null)
            {
                // 注入的时钟（自动化走查）由上层推进：一帧过去多少毫秒，放映计时就前进多少，与真实窗口一致。
                if (ClockSource is ManualClockSource manual) manual.Advance((long)Math.Round(milliseconds));
                // 切换进度由放映模块按经过时间推进：上层只传“过了多久”，不按帧数估算。
                _player.AdvanceAnimation(milliseconds);
                _runner?.Tick();
                if (_player.ExitRequested) StopPresenting();
            }
        }

        /// <summary>路由输入事件到当前页面。</summary>
        public bool Dispatch(InputEvent e) => Current.Handle(e);

        /// <summary>渲染当前页面到绘制面（系统层再交给窗口呈现）。</summary>
        public void Render(Surface s, Rect viewport)
        {
            s.Clear();
            Current.Build(s, viewport);
        }
    }

    public enum WindowMode
    {
        Windowed = 1,
        FullScreen = 2,
        Minimized = 3,
    }
}