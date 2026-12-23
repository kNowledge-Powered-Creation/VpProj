using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Model;
using VpProj.Edit.Session;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Rendering;

namespace VpProj.Ui.Pages
{
    /// <summary>
    /// 编辑器页面（普通视图）：快速访问工具栏 + 选项卡功能区、缩略图窗格、编辑画布、备注窗格、属性面板、状态栏。
    /// 布局与操作方式对齐 PowerPoint；页面只经 <see cref="ISlideEditor"/>（及其扩展指令）读模型与下指令，
    /// 不访问文件、包结构或编辑模块内部类型。
    /// 本类按职责拆成几个文件：本文件是状态、布局与对外入口；Ribbon / Thumbs / Canvas / Text / Panels / Commands 各管一块。
    /// </summary>
    public sealed partial class EditorPage : Page, SlideRenderer.IRenderableSlide
    {
        private readonly ISlideEditor _editor;
        private readonly ISlideEditorExtras _extras;
        private readonly IEditHistory _history;
        private readonly PlatformKind _platform;

        private Rect _viewport;
        private Rect _titleBar, _tabBar, _ribbon, _content, _thumbPane, _canvasArea, _notesPane, _rightPane, _statusBar;
        private CanvasTransform _transform;

        /// <summary>选中的对象（按选中先后；最后一个是主选对象，属性面板与手柄以它为准）。</summary>
        private readonly List<Guid> _selection = new List<Guid>(4);
        private int _selectedSlideIndex;

        /// <summary>键盘焦点域：决定 Delete、方向键、Ctrl+C/X/V 的含义（基线“键位分层”）。</summary>
        private enum Domain { Thumbs, Canvas }
        private Domain _domain = Domain.Canvas;

        private string _tab = "home";
        private bool _backstage;
        private string _backstagePage = "info";
        private bool _masterView;
        private bool _showNotes = true;
        private bool _showProps;

        public EditorPage(ISlideEditor editor, PlatformKind platform)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _extras = EditExtras.For(editor);
            _history = EditHistory.For(editor);
            _platform = platform;
        }

        public override string Title => "VP Proj";

        public ISlideEditor Editor => _editor;

        public IReadOnlyList<Slide> Slides => _editor.Deck.Slides;

        public int SelectedSlideIndex => _selectedSlideIndex;

        public Guid? SelectedSlideId =>
            _selectedSlideIndex >= 0 && _selectedSlideIndex < _editor.Deck.Slides.Count ? _editor.Deck.Slides[_selectedSlideIndex].Id : (Guid?)null;

        /// <summary>主选对象（多选时为最后选中的那个）。</summary>
        public Guid? SelectedObjectId => _selection.Count > 0 ? _selection[_selection.Count - 1] : (Guid?)null;

        public IReadOnlyList<Guid> SelectedObjectIds => _selection;

        public bool IsTextEditing => _textEdit != null;

        public bool HasTextSelection => _textEdit != null && _textEdit.HasSelection;

        /// <summary>文稿或编辑缓冲区里有尚未提交的更改：用于标题栏标记、保存按钮与关窗确认。</summary>
        public bool HasPendingEdits => _editor.Deck.HasUnsavedChanges || HasUncommittedTextEdit;

        protected override bool CapturesKeys => IsTextEditing || _field != null;

        /// <summary>系统标题栏已经显示了文件名与窗口按钮时（Windows），页面不再自绘一条标题栏。</summary>
        public bool UseSystemTitleBar { get; set; }

        /// <summary>当前选项卡（home / insert / design / transitions / slideshow / view / format / master）。</summary>
        public string ActiveTab => _masterView ? "master" : _tab;

        public bool BackstageOpen => _backstage;

        public bool MasterViewOpen => _masterView;

        /// <summary>窗口标题：“文稿标题 - VP Proj”（基线 B-R29：文档标题同步显示在窗口标题栏）；有未保存更改时带星号。</summary>
        public string WindowTitle
        {
            get
            {
                var title = _editor.Deck.Title;
                var name = string.IsNullOrWhiteSpace(title) || title == "演示文稿" ? FileName : title + "（" + FileName + "）";
                return (HasPendingEdits ? "*" : string.Empty) + name + " - VP Proj";
            }
        }

        /// <summary>功能区区域（设计单位）；自检用它核对按钮没有被挤出功能区。</summary>
        public Rect RibbonBounds => _ribbon;

        /// <summary>功能区内的命令按钮区域快照（命中键 + 区域），供自检核对布局。</summary>
        public IReadOnlyList<(string Key, Rect Rect)> RibbonTargets()
        {
            var list = new List<(string, Rect)>();
            foreach (var t in Layer.Targets)
                if (t.Rect.Y >= _ribbon.Y && t.Rect.Bottom <= _ribbon.Bottom + 0.5 && t.Rect.H > 0 && t.Key != "ribbon") list.Add((t.Key, t.Rect));
            return list;
        }

        /// <summary>状态栏/标题栏展示的当前文件名；由装配层在打开、另存后设置。</summary>
        public string FileName { get; set; } = "未命名演示文稿.pptx";

        public string FilePath { get; set; }

        public bool IsBusy { get; private set; }

        /// <summary>请求打开/保存：由装配层接系统文件对话框并完成 I/O；返回结果文本用于提示。</summary>
        public Func<string, string, string> FileIo { get; set; }

        /// <summary>系统文件对话框：动作与建议路径，返回选定路径与是否取消（插入图片等非文稿文件使用）。</summary>
        public Func<string, string, (string Path, bool Canceled)> FilePicker { get; set; }

        /// <summary>请求放映：参数为起始页序号，由装配层切换到放映页。</summary>
        public Action<int> PresentRequested { get; set; }

        /// <summary>请求以演讲者视图放映（Alt+F5 单屏预览）：未接入时退回普通放映。</summary>
        public Action<int> PresenterViewRequested { get; set; }

        /// <summary>标题栏与菜单的关闭请求：由装配层接住，走未保存确认后再关窗。</summary>
        public Action CloseRequested { get; set; }
        public Action MinimizeRequested { get; set; }
        public Action MaximizeRequested { get; set; }

        // ---------------------------------------------------------------- 当前页与渲染视图

        private Slide CurrentSlide =>
            _selectedSlideIndex >= 0 && _selectedSlideIndex < _editor.Deck.Slides.Count
                ? _editor.Deck.Slides[_selectedSlideIndex]
                : null;

        private SlideObject FindObject(Guid? id) =>
            id.HasValue ? CurrentSlide?.Objects.FirstOrDefault(o => o.Id == id.Value) : null;

        private SlideObject PrimaryObject => FindObject(SelectedObjectId);

        private List<SlideObject> SelectedObjects()
        {
            var slide = CurrentSlide;
            var list = new List<SlideObject>(_selection.Count);
            if (slide == null) return list;
            // 按页内叠放次序返回：复制、对齐、分布的结果不依赖点选顺序。
            foreach (var o in slide.Objects) if (_selection.Contains(o.Id)) list.Add(o);
            return list;
        }

        /// <summary>选中集里已不存在的对象（撤销、换页、删除之后）清掉。</summary>
        private void PruneSelection()
        {
            var slide = CurrentSlide;
            if (slide == null) { _selection.Clear(); return; }
            _selection.RemoveAll(id => slide.Objects.All(o => o.Id != id));
            if (_textEdit != null && slide.Objects.All(o => o.Id != _textEdit.ObjectId)) _textEdit = null;
        }

        public IReadOnlyList<SlideRenderer.RenderableObject> Objects
        {
            get
            {
                var slide = CurrentSlide;
                if (slide == null) return Array.Empty<SlideRenderer.RenderableObject>();
                var media = Media();
                var list = new List<SlideRenderer.RenderableObject>(slide.Objects.Count);
                foreach (var o in slide.Objects)
                {
                    var renderable = SlideRenderer.FromModel(o, media);
                    if (_textEdit != null && _textEdit.ObjectId == o.Id) renderable.Paragraphs = Array.Empty<TextParagraph>();
                    list.Add(renderable);
                }
                return list;
            }
        }

        /// <summary>空占位符的提示语（基线 B-R08）：只画在界面上，不写进文稿；按对象实际位置给出。</summary>
        public IReadOnlyList<SlideRenderer.PlaceholderHint> Placeholders
        {
            get
            {
                var slide = CurrentSlide;
                if (slide == null) return Array.Empty<SlideRenderer.PlaceholderHint>();
                var list = new List<SlideRenderer.PlaceholderHint>(2);
                foreach (var obj in slide.Objects)
                {
                    if (obj.Kind != SlideObjectKind.Placeholder || obj.PlainText.Length > 0) continue;
                    if (_textEdit != null && _textEdit.ObjectId == obj.Id) continue;
                    list.Add(new SlideRenderer.PlaceholderHint { Bounds = obj.Bounds, Text = SlideRenderer.HintText(obj.Placeholder), Placeholder = obj.Placeholder });
                }
                return list;
            }
        }

        public double Opacity => 1;
        public double OffsetYFraction => 0;

        /// <summary>当前图片部件（缩略图、放映页渲染图片对象时按名取字节）。</summary>
        public IReadOnlyDictionary<string, byte[]> Media() =>
            _editor is VpProj.Edit.Collaboration.ISessionMediaSource source
                ? new MediaLookup(source, MediaNames())
                : (IReadOnlyDictionary<string, byte[]>)new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private IReadOnlyList<string> MediaNames()
        {
            var names = new List<string>(4);
            foreach (var slide in _editor.Deck.Slides)
                foreach (var obj in slide.Objects)
                {
                    var name = obj.MediaPartName;
                    if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
                }
            return names;
        }

        /// <summary>按部件名取用的媒体视图：编辑模块只经媒体取用接口提供字节，不对外暴露整个部件表。</summary>
        private sealed class MediaLookup : IReadOnlyDictionary<string, byte[]>
        {
            private readonly VpProj.Edit.Collaboration.ISessionMediaSource _source;
            private readonly IReadOnlyList<string> _names;

            public MediaLookup(VpProj.Edit.Collaboration.ISessionMediaSource source, IReadOnlyList<string> names)
            {
                _source = source;
                _names = names;
            }

            public byte[] this[string key] => key != null && _source.TryGetMedia(key, out var bytes) ? bytes : null;
            public IEnumerable<string> Keys => _names;
            public IEnumerable<byte[]> Values
            {
                get
                {
                    foreach (var k in Keys)
                    {
                        var v = this[k];
                        if (v != null) yield return v;
                    }
                }
            }
            public int Count => _names.Count;
            public bool ContainsKey(string key) => key != null && _source.TryGetMedia(key, out _);
            public bool TryGetValue(string key, out byte[] value)
            {
                value = null;
                if (key == null || !_source.TryGetMedia(key, out var bytes)) return false;
                value = bytes;
                return true;
            }
            public IEnumerator<KeyValuePair<string, byte[]>> GetEnumerator()
            {
                foreach (var k in Keys)
                {
                    var v = this[k];
                    if (v != null) yield return new KeyValuePair<string, byte[]>(k, v);
                }
            }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        // ---------------------------------------------------------------- 布局

        private const double TabBarHeight = 34;
        private const double NotesHeight = 72;
        private const double PropsWidth = 264;
        private const double CanvasMargin = 24;
        /// <summary>100% 缩放时每 EMU 的像素数（96 像素 / 英寸）。</summary>
        private const double ActualScale = 96.0 / 914400.0;

        /// <summary>缩放比例（1 = 100%）；0 表示“适应窗口”。</summary>
        private double _zoom;
        private double _scrollX, _scrollY;
        private double _thumbScroll;

        public void Layout(Rect viewport)
        {
            _viewport = viewport;
            var y = viewport.Y;
            _titleBar = new Rect(viewport.X, y, viewport.W, UseSystemTitleBar ? 0 : Tokens.TitleBarHeight);
            y += _titleBar.H;
            _tabBar = new Rect(viewport.X, y, viewport.W, TabBarHeight);
            y += TabBarHeight;
            _ribbon = new Rect(viewport.X, y, viewport.W, Tokens.RibbonHeight);
            y += Tokens.RibbonHeight;
            _statusBar = new Rect(viewport.X, viewport.Bottom - Tokens.StatusBarHeight, viewport.W, Tokens.StatusBarHeight);
            _content = new Rect(viewport.X, y, viewport.W, Math.Max(0, _statusBar.Y - y));
            _thumbPane = new Rect(_content.X, _content.Y, Tokens.ThumbnailWidth, _content.H);
            var propsW = _showProps && !_masterView ? PropsWidth : 0;
            _rightPane = new Rect(_content.Right - propsW, _content.Y, propsW, _content.H);
            var notesH = _showNotes && !_masterView ? NotesHeight : 0;
            var centerX = _thumbPane.Right;
            var centerW = Math.Max(0, _rightPane.X - centerX);
            _notesPane = new Rect(centerX, _content.Bottom - notesH, centerW, notesH);
            _canvasArea = new Rect(centerX, _content.Y, centerW, Math.Max(0, _content.H - notesH));
            UpdateTransform();
        }

        /// <summary>“适应窗口”时的缩放比例（相对 100% 实际大小）。</summary>
        private double FitZoom()
        {
            var size = _editor.Deck.Size;
            var w = Math.Max(40, _canvasArea.W - CanvasMargin * 2);
            var h = Math.Max(40, _canvasArea.H - CanvasMargin * 2);
            return Math.Min(w / size.Cx, h / size.Cy) / ActualScale;
        }

        /// <summary>当前生效的缩放比例。</summary>
        public double EffectiveZoom => _zoom > 0 ? _zoom : FitZoom();

        private void UpdateTransform()
        {
            var size = _editor.Deck.Size;
            var scale = EffectiveZoom * ActualScale;
            var w = size.Cx * scale;
            var h = size.Cy * scale;
            // 页面比可视区小：居中；比可视区大：按滚动位置平移，四周各留一圈边距可滚到。
            var maxX = Math.Max(0, w + CanvasMargin * 2 - _canvasArea.W);
            var maxY = Math.Max(0, h + CanvasMargin * 2 - _canvasArea.H);
            _scrollX = Math.Max(0, Math.Min(maxX, _scrollX));
            _scrollY = Math.Max(0, Math.Min(maxY, _scrollY));
            var x = maxX > 0 ? _canvasArea.X + CanvasMargin - _scrollX : _canvasArea.X + (_canvasArea.W - w) / 2;
            var y = maxY > 0 ? _canvasArea.Y + CanvasMargin - _scrollY : _canvasArea.Y + (_canvasArea.H - h) / 2;
            _transform = new CanvasTransform(size, new Rect(x, y, w, h));
        }

        public CanvasTransform Transform => _transform;

        /// <summary>窗口尺寸变化：重排并重建命中区。</summary>
        public void Resize(Rect viewport)
        {
            Layout(viewport);
            Layer.Clear();
            BuildDirty = true;
        }

        // ---------------------------------------------------------------- 选择

        public void SelectSlide(int index)
        {
            if (_editor.Deck.Slides.Count == 0) return;
            // 切页会结束编辑：先把输入的文字写进文稿，否则刚打的内容会丢失。必须在切换当前页之前提交。
            if (_textEdit != null) CommitTextEdit();
            CommitField();
            var next = Math.Max(0, Math.Min(_editor.Deck.Slides.Count - 1, index));
            if (next != _selectedSlideIndex) { _scrollX = 0; _scrollY = 0; }
            _selectedSlideIndex = next;
            _selection.Clear();
            _textEdit = null;
            _preview.Clear();
            EnsureThumbVisible();
            BuildDirty = true;
        }

        /// <summary>焦点是否在缩略图域（点过缩略图且未再选中对象）：Delete 此时删整页（基线 B-D11）。</summary>
        public bool IsThumbFocused => _domain == Domain.Thumbs && _selection.Count == 0 && _textEdit == null;

        /// <summary>按焦点域选中一页：点缩略图即把焦点域切到缩略图（Delete 删整页），点画布则不是。</summary>
        private void SelectSlideFromThumbnail(int index)
        {
            SelectSlide(index);
            _domain = Domain.Thumbs;
            FocusKey = "thumb:" + _selectedSlideIndex;
        }

        public void SelectObject(Guid? objectId)
        {
            _selection.Clear();
            if (objectId.HasValue && FindObject(objectId) != null)
            {
                _selection.Add(objectId.Value);
                _domain = Domain.Canvas;
                FocusKey = "object:" + objectId.Value;
            }
            BuildDirty = true;
        }

        /// <summary>对象在画布上的矩形（设计单位）；供自检与自动化脚本构造事件。</summary>
        public Rect ObjectRect(Guid objectId)
        {
            var obj = FindObject(objectId);
            return obj == null ? default : _transform.Map(BoundsOf(obj));
        }

        // ---------------------------------------------------------------- 构建一帧

        private readonly Dictionary<string, string> _tips = new Dictionary<string, string>(64, StringComparer.Ordinal);
        private bool _built;

        public override void Build(Surface s, Rect viewport)
        {
            if (!_built || viewport.W != _viewport.W || viewport.H != _viewport.H) Layout(viewport);
            else Layout(_viewport);
            _built = true;
            PruneSelection();
            Layer.Clear();
            _tips.Clear();

            s.Fill(viewport, Tokens.Parse(Tokens.Workspace));
            if (_backstage)
            {
                if (!UseSystemTitleBar) DrawTitleBar(s);
                DrawBackstage(s);
            }
            else
            {
                DrawCanvas(s);
                DrawNotes(s);
                DrawThumbnails(s);
                DrawProps(s);
                DrawStatusBar(s);
                if (!UseSystemTitleBar) DrawTitleBar(s);
                DrawTabBar(s);
                DrawRibbon(s);
                DrawFindPanel(s);
            }
            DrawForm(s);
            DrawPopup(s);
            DrawTooltip(s);
            DrawToasts(s, viewport);
            DrawDialog(s, viewport);
            if (HasDialog) RegisterDialogTargets(viewport);
            UpdateCursor();
            BuildDirty = false;
        }

        protected override void RebuildTargets() => BuildDirty = true;

        // ---------------------------------------------------------------- 命中区登记（统一入口）

        /// <summary>
        /// 登记命中区。所有区域都经这里登记：在别处按下鼠标时，正在输入的文本框（查找、属性、备注）先提交，
        /// 与桌面软件“点别处即确认输入”的习惯一致。
        /// </summary>
        private HitTarget Hit(Rect rect, string key, Action<InputEvent> handler)
        {
            return Layer.Add(rect, key, e =>
            {
                if (e.Kind == InputEventKind.PointerDown)
                {
                    if (_field != null && key != "field:" + _field.Id) CommitField();
                    // 点过之后提示收起，指针移开再回来才会重新出现（与桌面软件一致）。
                    _tipMutedKey = key;
                    if (_tipShown) { _tipShown = false; BuildDirty = true; }
                }
                handler?.Invoke(e);
            }, Tokens.Parse(Tokens.ActionHover));
        }

        private string _pressed;

        /// <summary>“点击即执行”的区域：按下后在同一区域内抬起才执行一次（只是经过或按住移出都不执行）。</summary>
        private void OnClick(Rect rect, string key, Action action, string tip = null)
        {
            if (tip != null) _tips[key] = tip;
            Hit(rect, key, e =>
            {
                if (e.Button != 0) return;
                if (e.Kind == InputEventKind.PointerDown) { _pressed = key; BuildDirty = true; }
                else if (e.Kind == InputEventKind.PointerUp)
                {
                    var inside = _pressed == key && rect.Contains(e.X, e.Y);
                    _pressed = null;
                    BuildDirty = true;
                    if (inside) action?.Invoke();
                }
            });
        }

        /// <summary>只吞掉事件的区域（面板底板：不让点击穿到下面的画布）。</summary>
        private void Block(Rect rect, string key) => Hit(rect, key, _ => { });

        // ---------------------------------------------------------------- 提示与状态

        /// <summary>记录一次操作的结果文本（状态栏显示；失败时另出提示浮窗）。</summary>
        private void Note(string message, bool ok = true)
        {
            if (string.IsNullOrEmpty(message)) return;
            LastMessage = message;
            LastMessageOk = ok;
            if (!ok) Toast(message);
            BuildDirty = true;
        }

        /// <summary>条件不满足时的提示（基线 B-D12：能用但条件不满足 → 提示原因）。</summary>
        private void Hint(string message)
        {
            LastMessage = message;
            LastMessageOk = false;
            Toast(message);
            BuildDirty = true;
        }

        public string LastMessage { get; private set; } = string.Empty;
        public bool LastMessageOk { get; private set; } = true;

        /// <summary>由装配层登记一条面向用户的结果（例如启动时打开文件失败的原因）。</summary>
        public void NotifyMessage(string message, bool ok = true) => Note(message, ok);

        public void NotifyOpen(string title, string path, int slideCount)
        {
            FileName = DisplayNameOf(path);
            FilePath = path;
            if (!string.IsNullOrEmpty(title)) _editor.Deck.Title = title;
            ResetViewState();
            SelectSlide(0);
            Note($"已打开“{FileName}”，共 {slideCount} 张幻灯片");
            BuildDirty = true;
        }

        public void NotifySaved(string path, bool ok, string message)
        {
            if (ok) { FileName = DisplayNameOf(path); FilePath = path; }
            Note(message, ok);
            BuildDirty = true;
        }

        /// <summary>新建 / 打开之后把视图态复位：回到“开始”选项卡、普通视图、适应窗口，并清掉上一份文稿的临时状态。</summary>
        public void ResetViewState()
        {
            _backstage = false;
            _masterView = false;
            _tab = "home";
            _zoom = 0;
            _scrollX = _scrollY = _thumbScroll = 0;
            _popup = null;
            _form = null;
            _field = null;
            _insertTool = null;
            _painter = null;
            _slideClip = null;
            _find.Open = false;
            _find.Matches = Array.Empty<TextMatch>();
            _preview.Clear();
            _selection.Clear();
            _textEdit = null;
            _domain = Domain.Canvas;
            BuildDirty = true;
        }

        /// <summary>
        /// 新建文稿后的落点（基线 B-P01）：第 1 页的标题占位符获得焦点，可以直接打字。
        /// </summary>
        public void FocusTitlePlaceholder()
        {
            var slide = CurrentSlide;
            var title = slide?.Objects.FirstOrDefault(o => o.Kind == SlideObjectKind.Placeholder && o.Placeholder == PlaceholderCapability.Title);
            if (title == null) return;
            SelectObject(title.Id);
        }

        /// <summary>标题栏显示的文稿名：只取路径的文件名部分（/ 与 \ 一律视为分隔符）。</summary>
        private static string DisplayNameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "未命名演示文稿.pptx";
            var name = VpProj.Edit.Ooxml.FileNameRules.LeafName(path);
            return name.Length == 0 ? "未命名演示文稿.pptx" : name;
        }

        public void SetBusy(bool busy)
        {
            IsBusy = busy;
            BuildDirty = true;
        }

        // ---------------------------------------------------------------- 计时（光标闪烁、悬停提示）

        private double _clock;
        private double _caretEpoch;
        private bool _caretOn = true;
        private string _tipKey;
        private double _tipSince;
        private bool _tipShown;
        private string _tipMutedKey;

        /// <summary>每帧推进：文字光标闪烁（约半秒一次）与悬停提示的延时出现。只在状态确有变化时要求重绘。</summary>
        public void Advance(double milliseconds)
        {
            _clock += Math.Max(0, milliseconds);
            if (_textEdit != null || _field != null)
            {
                var on = ((int)((_clock - _caretEpoch) / 530) & 1) == 0;
                if (on != _caretOn) { _caretOn = on; BuildDirty = true; }
            }
            var hover = Layer.HoverKey;
            if (hover != _tipKey)
            {
                _tipKey = hover;
                _tipSince = _clock;
                if (hover != _tipMutedKey) _tipMutedKey = null;
                if (_tipShown) { _tipShown = false; BuildDirty = true; }
            }
            else if (!_tipShown && hover != null && hover != _tipMutedKey && _tips.ContainsKey(hover) && _clock - _tipSince > 650 && _popup == null && _drag.Mode == DragMode.None)
            {
                _tipShown = true;
                BuildDirty = true;
            }
        }

        /// <summary>有输入动作时让光标立刻亮起（打字、移动光标时不会正好撞上“灭”的半拍）。</summary>
        private void TouchCaret()
        {
            _caretEpoch = _clock;
            _caretOn = true;
        }

        private void DrawTooltip(Surface s)
        {
            if (!_tipShown || _tipKey == null || !_tips.TryGetValue(_tipKey, out var tip) || string.IsNullOrEmpty(tip)) return;
            HitTarget target = null;
            for (var i = Layer.Targets.Count - 1; i >= 0; i--)
                if (Layer.Targets[i].Key == _tipKey) { target = Layer.Targets[i]; break; }
            if (target == null) return;
            var style = TextStyle.Caption.WithColor(Argb.FromHex("#FFFFFF"));
            var w = TextMeasure.Width(tip, style) + Tokens.Space4;
            var x = Math.Max(_viewport.X + 4, Math.Min(_viewport.Right - w - 4, target.Rect.X + target.Rect.W / 2 - w / 2));
            var y = target.Rect.Bottom + 6;
            if (y + 24 > _viewport.Bottom) y = target.Rect.Y - 30;
            var r = new Rect(x, y, w, 24);
            s.Shadow(r, Tokens.FloatingShadow, Tokens.RadiusTag);
            s.Fill(r, Tokens.Parse(Tokens.DarkSurface), Tokens.RadiusTag);
            s.Label(tip, r, style, TextAlign.Center);
        }

        // ---------------------------------------------------------------- 指针形状

        private void UpdateCursor()
        {
            var key = Layer.HoverKey ?? string.Empty;
            string cursor = Cursors.Arrow;
            if (_drag.Mode == DragMode.Move) cursor = Cursors.Move;
            else if (_drag.Mode == DragMode.Resize) cursor = CursorForHandle(_drag.Handle);
            else if (_drag.Mode == DragMode.Insert || (_insertTool != null && (key == "canvas" || key.StartsWith("object:", StringComparison.Ordinal)))) cursor = Cursors.Cross;
            else if (key.StartsWith("resize:", StringComparison.Ordinal)) cursor = CursorForHandle(key.Substring(7));
            else if (key == "textedit" || key.StartsWith("field:", StringComparison.Ordinal)) cursor = Cursors.IBeam;
            else if (key.StartsWith("object:", StringComparison.Ordinal)) cursor = Cursors.Move;
            if (cursor != Cursor) Cursor = cursor;
        }

        private static string CursorForHandle(string handle) => handle switch
        {
            "nw" or "se" => Cursors.SizeNWSE,
            "ne" or "sw" => Cursors.SizeNESW,
            "n" or "s" => Cursors.SizeNS,
            "e" or "w" => Cursors.SizeWE,
            _ => Cursors.Cross,
        };

        /// <summary>指针移动后由基类回调：悬停变化要重画（按钮悬浮底色、指针形状）。</summary>
        protected override void OnPointerMoved(InputEvent e)
        {
            UpdateCursor();
        }

        public override Rect TextCaret
        {
            get
            {
                if (_textEdit == null) return default;
                var layout = EditLayout(out _);
                if (layout == null) return default;
                var c = layout.Caret(_textEdit.ParagraphIndex, _textEdit.Caret);
                return new Rect(c.X, c.Top, 2, c.Height);
            }
        }

        /// <summary>供系统层读取光标矩形，定位输入法候选窗。</summary>
        public Rect CaretRect => TextCaret;
    }
}
