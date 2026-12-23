using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Model;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Rendering;

namespace VpProj.Ui.Pages
{
    /// <summary>标题栏、快速访问工具栏、选项卡、功能区、后台视图（文件）、状态栏与弹出菜单。</summary>
    public sealed partial class EditorPage
    {
        private static readonly (string Id, string Title)[] Tabs =
        {
            ("file", "文件"), ("home", "开始"), ("insert", "插入"), ("design", "设计"),
            ("transitions", "切换"), ("slideshow", "幻灯片放映"), ("view", "视图"),
        };

        /// <summary>切换效果（基线 B-F18）：标识与界面名称。</summary>
        public static readonly (string Id, string Name)[] TransitionChoices =
        {
            ("", "无"), ("fade", "淡出"), ("push", "推入"), ("wipe", "擦除"), ("split", "分割"), ("cover", "覆盖"), ("zoom", "缩放"),
        };

        /// <summary>三套主题（基线 B-F13）：品牌紫 / 蓝 / 绿，各含主色、辅色、深色。</summary>
        public static readonly (string Name, string Accent1, string Accent2, string Accent3)[] ThemeChoices =
        {
            ("品牌紫", "9F67D2", "8752B7", "6F3F95"),
            ("蓝", "2563EB", "1D4ED8", "1E40AF"),
            ("绿", "16A34A", "15803D", "166534"),
        };

        private static readonly (SlideLayoutKind Kind, string Name)[] LayoutChoices =
        {
            (SlideLayoutKind.TitleLayout, "标题幻灯片"), (SlideLayoutKind.TitleAndContent, "标题和内容"),
            (SlideLayoutKind.TitleOnly, "仅标题"), (SlideLayoutKind.Blank, "空白"),
        };

        private bool Hover(string key) => Layer.IsHover(key);

        private static Argb C(string token) => Tokens.Parse(token);

        // ---------------------------------------------------------------- 标题栏（非系统标题栏时自绘）

        private void DrawTitleBar(Surface s)
        {
            s.Fill(_titleBar, C(Tokens.Surface));
            var x = _titleBar.X + Tokens.Space3;
            var left = Window.TitleButtonsOnLeft(_platform);
            if (left)
                foreach (var entry in IconCatalog.TitleBarButtons(_platform))
                {
                    var r = new Rect(x, _titleBar.Y + (_titleBar.H - IconButton.Size) / 2, IconButton.Size, IconButton.Size);
                    IconButton.Draw(s, r, entry.Icon, Hover(entry.Id), false, entry.ToolTip);
                    var id = entry.Id;
                    OnClick(r, id, () => OnTitleButton(id), entry.ToolTip);
                    x += IconButton.Size + Tokens.Space1;
                }
            var brand = new Rect(x + (left ? Tokens.Space2 : 0), _titleBar.Y + (_titleBar.H - 20) / 2, 20, 20);
            s.Fill(brand, C(Tokens.Brand), Tokens.RadiusTag);
            s.Label("VP", brand, TextStyle.Caption.WithColor(Argb.FromHex("#FFFFFF")), TextAlign.Center);
            s.Label(WindowTitle, new Rect(brand.Right + Tokens.Space2, _titleBar.Y, Math.Max(40, _titleBar.W - brand.Right - 140), _titleBar.H),
                TextStyle.Body.WithColor(C(Tokens.TextPrimary)));
            if (!left)
            {
                var bx = _titleBar.Right - Tokens.Space3;
                foreach (var entry in IconCatalog.TitleBarButtons(_platform))
                {
                    bx -= IconButton.Size;
                    var r = new Rect(bx, _titleBar.Y + (_titleBar.H - IconButton.Size) / 2, IconButton.Size, IconButton.Size);
                    IconButton.Draw(s, r, entry.Icon, Hover(entry.Id), false, entry.ToolTip);
                    var id = entry.Id;
                    OnClick(r, id, () => OnTitleButton(id), entry.ToolTip);
                    bx -= Tokens.Space1;
                }
            }
            s.Fill(new Rect(_titleBar.X, _titleBar.Bottom - 1, _titleBar.W, 1), C(Tokens.Divider));
        }

        private void OnTitleButton(string id)
        {
            if (id == "window.close") CloseRequested?.Invoke();
            else if (id == "window.minimize") MinimizeRequested?.Invoke();
            else if (id == "window.maximize") MaximizeRequested?.Invoke();
        }

        // ---------------------------------------------------------------- 快速访问工具栏 + 选项卡

        private bool CanUndo => _history == null || _history.UndoDepth > 0 || HasUncommittedTextEdit;
        private bool CanRedo => _history == null || _history.RedoDepth > 0;

        private void DrawTabBar(Surface s)
        {
            s.Fill(_tabBar, C(Tokens.Surface));
            Block(_tabBar, "tabbar");
            var x = _tabBar.X + Tokens.Space2;
            var cy = _tabBar.Y + (_tabBar.H - 26) / 2;

            // 快速访问工具栏：保存、撤销、恢复、从头放映（基线 B-P16 / B-P17）。
            x = QuickButton(s, x, cy, "save", "save", "保存 (Ctrl+S)", HasPendingEdits || string.IsNullOrEmpty(FilePath));
            x = QuickButton(s, x, cy, "undo", "undo-2", CanUndo ? "撤销" + LabelSuffix(_extras?.UndoLabel) + " (Ctrl+Z)" : "没有可撤销的操作", CanUndo);
            x = QuickButton(s, x, cy, "redo", "redo-2", CanRedo ? "恢复" + LabelSuffix(_extras?.RedoLabel) + " (Ctrl+Y)" : "没有可恢复的操作", CanRedo);
            x = QuickButton(s, x, cy, "presentStart", "play", "从头开始放映 (F5)", true, "qat:present");
            s.Fill(new Rect(x + 2, _tabBar.Y + 8, 1, _tabBar.H - 16), C(Tokens.Border));
            x += Tokens.Space2 + 1;

            var tabs = new List<(string Id, string Title)>(Tabs);
            if (_masterView) { tabs.Clear(); tabs.Add(("file", "文件")); tabs.Add(("master", "幻灯片母版")); }
            else if (_selection.Count > 0) tabs.Add(("format", "形状格式"));
            foreach (var (id, title) in tabs)
            {
                var style = TextStyle.Body;
                var w = TextMeasure.Width(title, style) + Tokens.Space5;
                var r = new Rect(x, _tabBar.Y + 3, w, _tabBar.H - 3);
                var key = "tab:" + id;
                var active = id == ActiveTab;
                if (id == "file")
                {
                    s.Fill(new Rect(r.X, r.Y + 2, r.W, r.H - 6), C(Hover(key) ? Tokens.ActionHover : Tokens.Action), Tokens.RadiusTag);
                    s.Label(title, new Rect(r.X, r.Y + 2, r.W, r.H - 6), style.WithColor(Argb.FromHex("#FFFFFF")), TextAlign.Center);
                }
                else
                {
                    if (Hover(key) && !active) s.Fill(new Rect(r.X, r.Y + 2, r.W, r.H - 6), C(Tokens.HoverNeutral), Tokens.RadiusTag);
                    var color = active ? C(Tokens.Action) : id == "format" ? C(Tokens.ActionHover) : C(Tokens.TextSecondary);
                    s.Label(title, r, (active ? TextStyle.Section.WithColor(color) : style.WithColor(color)), TextAlign.Center);
                    if (active) s.Fill(new Rect(r.X + 6, _tabBar.Bottom - 3, r.W - 12, 3), C(Tokens.Action), 1.5);
                }
                var tabId = id;
                OnClick(r, key, () => SelectTab(tabId));
                x += w + 2;
            }
            s.Fill(new Rect(_tabBar.X, _tabBar.Bottom - 1, _tabBar.W, 1), C(Tokens.Divider));
        }

        private static string LabelSuffix(string label) => string.IsNullOrEmpty(label) ? string.Empty : "：" + label;

        private double QuickButton(Surface s, double x, double y, string action, string icon, string tip, bool enabled, string key = null)
        {
            key ??= "qat:" + action;
            var r = new Rect(x, y, 28, 26);
            if (enabled && Hover(key)) s.Fill(r, C(_pressed == key ? Tokens.BrandBorder : Tokens.HoverNeutral), Tokens.RadiusTag);
            s.Icon(icon, new Rect(r.X + 6, r.Y + 5, 16, 16), C(enabled ? Tokens.TextSecondary : Tokens.Border), Tokens.IconStrokeCompact);
            // 禁用的按钮仍登记命中区：点了给出原因提示（基线 B-P17：栈空时按钮禁用并提示）。
            OnClick(r, key, () => RunAction(action), tip);
            return x + 30;
        }

        private void SelectTab(string id)
        {
            _popup = null;
            if (id == "file")
            {
                if (_textEdit != null) CommitTextEdit();
                _backstage = true;
                _backstagePage = "info";
            }
            else if (id != "master") _tab = id;
            BuildDirty = true;
        }

        // ---------------------------------------------------------------- 功能区

        private double _rx;                 // 功能区当前排布到的横坐标
        private double _groupStart;
        private double RibbonTop => _ribbon.Y + 4;
        private const double BigH = 66;
        private const double RowH = 22;

        private void DrawRibbon(Surface s)
        {
            s.Fill(_ribbon, C(Tokens.Surface));
            Block(_ribbon, "ribbon");
            s.ClipPush(_ribbon);
            _rx = _ribbon.X + Tokens.Space3;
            _groupStart = _rx;
            var tab = ActiveTab;
            if (tab == "format" && _selection.Count == 0) { _tab = "home"; tab = "home"; }
            switch (tab)
            {
                case "home": RibbonHome(s); break;
                case "insert": RibbonInsert(s); break;
                case "design": RibbonDesign(s); break;
                case "transitions": RibbonTransitions(s); break;
                case "slideshow": RibbonSlideShow(s); break;
                case "view": RibbonView(s); break;
                case "format": RibbonFormat(s); break;
                case "master": RibbonMaster(s); break;
            }
            s.ClipPop();
            s.Fill(new Rect(_ribbon.X, _ribbon.Bottom - 1, _ribbon.W, 1), C(Tokens.Border));
        }

        /// <summary>结束一个分组：在组底部写组名，右侧画分隔线。</summary>
        private void EndGroup(Surface s, string label)
        {
            var w = Math.Max(_rx - _groupStart, TextMeasure.Width(label, TextStyle.Caption) + 8);
            _rx = _groupStart + w;
            s.Label(label, new Rect(_groupStart, _ribbon.Bottom - 22, w, 18), TextStyle.Caption.WithColor(C(Tokens.TextCaption)), TextAlign.Center);
            s.Fill(new Rect(_rx + 5, _ribbon.Y + 8, 1, _ribbon.H - 18), C(Tokens.Divider));
            _rx += 11;
            _groupStart = _rx;
        }

        private void ButtonBack(Surface s, Rect r, string key, bool enabled, bool on)
        {
            if (on) { s.Fill(r, C(Tokens.BrandTint), Tokens.RadiusTag); s.Stroke(r, C(Tokens.BrandBorder), 1, Tokens.RadiusTag); }
            if (enabled && Hover(key)) s.Fill(r, C(_pressed == key ? Tokens.BrandBorder : on ? Tokens.BrandBorder : Tokens.HoverNeutral), Tokens.RadiusTag);
        }

        /// <summary>大按钮（图标在上、文字在下）。返回按钮矩形，横向游标前移。</summary>
        private Rect Big(Surface s, string key, string icon, string label, Action action, bool enabled = true, bool on = false,
            string tip = null, bool drop = false)
        {
            var style = TextStyle.Caption;
            var w = Math.Max(50, TextMeasure.Width(label, style) + 14);
            var r = new Rect(_rx, RibbonTop, w, BigH);
            ButtonBack(s, r, key, enabled, on);
            var color = C(enabled ? Tokens.TextPrimary : Tokens.TextPlaceholder);
            s.Icon(icon, new Rect(r.X + (w - 24) / 2, r.Y + 6, 24, 24), enabled ? C(Tokens.TextSecondary) : C(Tokens.Border), 1.6);
            s.Label(label, new Rect(r.X, r.Y + 34, w, 18), style.WithColor(color), TextAlign.Center);
            if (drop) s.Icon("chevron-down", new Rect(r.X + (w - 10) / 2, r.Y + 52, 10, 10), color, 1.4);
            OnClick(r, key, enabled ? action : () => { }, tip ?? label);
            _rx += w + 2;
            return r;
        }

        /// <summary>小按钮（一行：图标 + 文字）。</summary>
        private Rect Small(Surface s, double x, int row, string key, string icon, string label, Action action, bool enabled = true,
            bool on = false, string tip = null, bool drop = false, double width = 0)
        {
            var style = TextStyle.Caption;
            var tw = string.IsNullOrEmpty(label) ? 0 : TextMeasure.Width(label, style) + 4;
            var w = width > 0 ? width : 6 + 16 + tw + (drop ? 12 : 0) + 4;
            var r = new Rect(x, RibbonTop + row * RowH, w, RowH - 1);
            ButtonBack(s, r, key, enabled, on);
            var color = C(enabled ? Tokens.TextPrimary : Tokens.TextPlaceholder);
            if (icon != null) s.Icon(icon, new Rect(r.X + 5, r.Y + (r.H - 15) / 2, 15, 15), enabled ? C(Tokens.TextSecondary) : C(Tokens.Border), 1.5);
            if (tw > 0) s.Label(label, new Rect(r.X + 5 + (icon != null ? 19 : 0), r.Y, tw + 2, r.H), style.WithColor(color));
            if (drop) s.Icon("chevron-down", new Rect(r.Right - 13, r.Y + (r.H - 10) / 2, 10, 10), color, 1.4);
            OnClick(r, key, enabled ? action : () => { }, tip ?? label);
            return r;
        }

        /// <summary>文字图形按钮（B / I / U / A 这类用字母本身表意的按钮）。</summary>
        private Rect Glyph(Surface s, double x, int row, string key, string glyph, Action action, bool enabled, bool on, string tip,
            bool bold = false, bool italic = false, bool underline = false, string bar = null, double size = 13, double width = 24)
        {
            var r = new Rect(x, RibbonTop + row * RowH, width, RowH - 1);
            ButtonBack(s, r, key, enabled, on);
            var color = C(enabled ? Tokens.TextPrimary : Tokens.TextPlaceholder);
            var style = TextStyle.ForSlide(size, bold).WithColor(color);
            var tw = TextMeasure.Width(glyph, style);
            var gx = r.X + (r.W - tw) / 2;
            var top = r.Y + (r.H - size) / 2 - (bar != null ? 2 : 0);
            s.TextLine(glyph, gx, top - (style.LineHeight - 1) * size / 2, tw + 2, style, italic);
            if (underline) s.Fill(new Rect(gx, top + size + 0.5, tw, 1), color);
            if (bar != null) s.Fill(new Rect(r.X + 5, r.Bottom - 5, r.W - 10, 3), SlideRenderer.ParseColor(bar) ?? color);
            OnClick(r, key, enabled ? action : () => { }, tip);
            return r;
        }

        private bool HasSel => _selection.Count > 0;
        private bool HasTextTarget => _textEdit != null || SelectedObjects().Any(o => o.IsTextBearing);
        private bool CanPaste => _domain == Domain.Thumbs && _slideClip != null || _objectClip.Count > 0 || _slideClip != null
            || !string.IsNullOrEmpty(SystemClipboard.Text) || SystemClipboard.HasImage;

        private void RibbonHome(Surface s)
        {
            // 剪贴板
            Big(s, "paste", "clipboard", "粘贴", () => RunAction("paste"), true, false, "粘贴 (Ctrl+V)");
            var cx = _rx;
            var canCopy = HasSel || _textEdit != null || _domain == Domain.Thumbs;
            var a = Small(s, cx, 0, "cut", "scissors", "剪切", () => RunAction("cut"), canCopy, false, "剪切 (Ctrl+X)");
            var b = Small(s, cx, 1, "copy", "copy", "复制", () => RunAction("copy"), canCopy, false, "复制 (Ctrl+C)");
            var c = Small(s, cx, 2, "formatPainter", "paintbrush", "格式刷", () => RunAction("formatPainter"), HasSel || _painter != null, _painter != null,
                "格式刷：复制所选对象的格式，再单击另一个对象应用");
            _rx = Math.Max(a.Right, Math.Max(b.Right, c.Right)) + 2;
            EndGroup(s, "剪贴板");

            // 幻灯片
            Big(s, "newSlide", "slide-plus", "新建幻灯片", () => RunAction("newSlide"), true, false, "新建幻灯片 (Ctrl+M)：追加到末尾，版式为“标题和内容”");
            cx = _rx;
            a = Small(s, cx, 0, "layoutCombo", "layout-template", "版式", () => OpenLayoutMenu("layoutCombo"), true, _popup?.Id == "layoutCombo", "更改当前幻灯片的版式", true);
            b = Small(s, cx, 1, "duplicateSlide", "copy", "复制幻灯片", () => RunAction("duplicateSlide"), true, false, "复制当前幻灯片");
            c = Small(s, cx, 2, "deleteSlide", "trash-2", "删除幻灯片", () => RunAction("deleteSlide"), _editor.Deck.Slides.Count > 1, false,
                _editor.Deck.Slides.Count > 1 ? "删除当前幻灯片" : "演示文稿至少保留 1 张幻灯片");
            _rx = Math.Max(a.Right, Math.Max(b.Right, c.Right)) + 2;
            EndGroup(s, "幻灯片");

            // 字体
            var text = HasTextTarget;
            var fmt = CurrentFormat();
            cx = _rx;
            // 第一行：字体。显示当前文字的字体，点开是这台电脑上可用的字体表。
            var fontLabel = TextMeasure.Fit(string.IsNullOrEmpty(fmt.Font) ? "主题字体" : fmt.Font, TextStyle.Caption, 92);
            Small(s, cx, 0, "fontCombo", null, fontLabel, () => OpenFontMenu("fontCombo"), text, _popup?.Id == "fontCombo", "字体：改选中的文字；没有选中文字时改光标所在的整段", true, 122);
            var sizeRect = new Rect(cx, RibbonTop + RowH + 2, 46, RowH - 3);
            TextField(s, sizeRect, "fontSize", fmt.Size > 0 ? FormatNumber(fmt.Size) : string.Empty, v => ApplyFontSize(v), "字号", null, false, !text);
            _tips["field:fontSize"] = "字号（磅）：输入后按回车";
            var g1 = Glyph(s, sizeRect.Right + 4, 1, "format:grow", "A", () => RunAction("format:grow"), text, false, "增大字号 (Ctrl+])", false, false, false, null, 14);
            s.Icon("chevron-up", new Rect(g1.Right - 9, g1.Y + 2, 7, 7), C(text ? Tokens.TextSecondary : Tokens.Border), 1.4);
            var g2 = Glyph(s, g1.Right + 2, 1, "format:shrink", "A", () => RunAction("format:shrink"), text, false, "减小字号 (Ctrl+[)", false, false, false, null, 11);
            s.Icon("chevron-down", new Rect(g2.Right - 9, g2.Y + 2, 7, 7), C(text ? Tokens.TextSecondary : Tokens.Border), 1.4);
            var bx = cx;
            bx = Glyph(s, bx, 2, "format:bold", "B", () => RunAction("format:bold"), text, fmt.Bold, "加粗 (Ctrl+B)", true).Right + 2;
            bx = Glyph(s, bx, 2, "format:italic", "I", () => RunAction("format:italic"), text, fmt.Italic, "倾斜 (Ctrl+I)", false, true).Right + 2;
            bx = Glyph(s, bx, 2, "format:underline", "U", () => RunAction("format:underline"), text, fmt.Underline, "下划线 (Ctrl+U)", false, false, true).Right + 2;
            var sk = Glyph(s, bx, 2, "format:strike", "S", () => RunAction("format:strike"), text, fmt.Strike, "删除线");
            s.Fill(new Rect(sk.X + 6, sk.Y + sk.H / 2, sk.W - 12, 1), C(text ? Tokens.TextPrimary : Tokens.TextPlaceholder));
            bx = sk.Right + 2;
            var fc = Glyph(s, bx, 2, "fontColor", "A", () => OpenPalette("fontColor", "字体颜色", false, hex => ApplyTextColor(hex)), text, _popup?.Id == "fontColor",
                "字体颜色", true, false, false, fmt.Color ?? _editor.Deck.Theme.TextColor, 12, 28);
            _rx = Math.Max(Math.Max(g2.Right, fc.Right), cx + 122) + 2;
            EndGroup(s, "字体");

            // 段落
            cx = _rx;
            bx = Small(s, cx, 0, "format:bullet", "list", null, () => RunAction("format:bullet"), text, fmt.Bullet, "项目符号").Right + 2;
            bx = Small(s, bx, 0, "outdent", "outdent", null, () => RunAction("outdent"), text, false, "降低列表级别 (Shift+Tab)").Right + 2;
            var p3 = Small(s, bx, 0, "indent", "indent", null, () => RunAction("indent"), text, false, "提高列表级别 (Tab)，最多 5 级");
            bx = Small(s, cx, 1, "format:alignLeft", "align-left", null, () => RunAction("format:alignLeft"), text, text && fmt.Align == ParagraphAlignment.Left, "左对齐 (Ctrl+L)").Right + 2;
            bx = Small(s, bx, 1, "format:alignCenter", "align-center", null, () => RunAction("format:alignCenter"), text, text && fmt.Align == ParagraphAlignment.Center, "居中 (Ctrl+E)").Right + 2;
            Small(s, bx, 1, "format:alignRight", "align-right", null, () => RunAction("format:alignRight"), text, text && fmt.Align == ParagraphAlignment.Right, "右对齐 (Ctrl+R)");
            var ls = Small(s, cx, 2, "lineSpacing", "line-spacing", null, () => OpenLineSpacingMenu("lineSpacing"), text, _popup?.Id == "lineSpacing", "行距", true);
            _rx = Math.Max(p3.Right, ls.Right) + 2;
            EndGroup(s, "段落");

            // 绘图
            cx = _rx;
            bx = ToolButton(s, cx, 0, "insertText", "type", "文本框：在幻灯片上单击或拖动绘制");
            bx = ToolButton(s, bx, 0, "insertRect", "square", "矩形：在幻灯片上单击或拖动绘制");
            bx = ToolButton(s, bx, 0, "insertEllipse", "circle", "椭圆：在幻灯片上单击或拖动绘制");
            var tx = ToolButton(s, cx, 1, "insertLine", "slash", "直线：在幻灯片上拖动绘制");
            ToolButton(s, tx, 1, "insertArrow", "arrow-up-right", "箭头：在幻灯片上拖动绘制");
            cx = bx + 4;
            a = Small(s, cx, 0, "arrange", "layers", "排列", () => OpenArrangeMenu("arrange"), HasSel, _popup?.Id == "arrange", "排列：叠放次序、对齐与分布", true);
            b = Small(s, cx, 1, "fillColor", "paint-bucket", "形状填充", () => OpenPalette("fillColor", "形状填充", true, hex => ApplyFill(hex)), CanStyleShape, _popup?.Id == "fillColor", "形状填充", true);
            c = Small(s, cx, 2, "lineColor", "pen-line", "形状轮廓", () => OpenPalette("lineColor", "形状轮廓", true, hex => ApplyLine(hex)), CanStyleLine, _popup?.Id == "lineColor", "形状轮廓", true);
            _rx = Math.Max(a.Right, Math.Max(b.Right, c.Right)) + 2;
            EndGroup(s, "绘图");

            // 编辑
            cx = _rx;
            a = Small(s, cx, 0, "find", "search", "查找", () => RunAction("find"), true, _find.Open && !_find.Replace, "查找 (Ctrl+F)");
            b = Small(s, cx, 1, "replace", "replace", "替换", () => RunAction("replace"), true, _find.Open && _find.Replace, "替换 (Ctrl+H)");
            c = Small(s, cx, 2, "selectAll", "mouse-pointer", "全选", () => RunAction("selectAll"), true, false, "全选 (Ctrl+A)");
            _rx = Math.Max(a.Right, Math.Max(b.Right, c.Right)) + 2;
            EndGroup(s, "编辑");
        }

        private bool CanStyleShape => SelectedObjects().Any(o => (o.Kind == SlideObjectKind.Shape && !o.IsLine) || o.Kind == SlideObjectKind.TextBox || o.Kind == SlideObjectKind.Placeholder);
        private bool CanStyleLine => SelectedObjects().Any(o => o.Kind != SlideObjectKind.Picture || true);

        /// <summary>形状工具按钮：按下进入“待插入”状态（再次按下或 Esc 取消）。</summary>
        private double ToolButton(Surface s, double x, int row, string action, string icon, string tip)
        {
            var on = _insertTool != null && _insertTool.Action == action;
            return Small(s, x, row, action, icon, null, () => RunAction(action), true, on, tip).Right + 2;
        }

        private void RibbonInsert(Surface s)
        {
            Big(s, "newSlide", "slide-plus", "新建幻灯片", () => RunAction("newSlide"), true, false, "新建幻灯片 (Ctrl+M)");
            EndGroup(s, "幻灯片");
            Big(s, "insertPicture", "image", "图片", () => RunAction("insertPicture"), true, false, "从此设备插入图片（PNG / JPEG / GIF / BMP）");
            EndGroup(s, "图像");
            Big(s, "insertTable", "table", "表格", () => OpenTableGrid("insertTable"), true, _popup?.Id == "insertTable", "插入表格：移动鼠标选择行数与列数", true);
            EndGroup(s, "表格");
            foreach (var (action, icon, label) in new[] { ("insertRect", "square", "矩形"), ("insertEllipse", "circle", "椭圆"), ("insertLine", "slash", "直线"), ("insertArrow", "arrow-up-right", "箭头") })
            {
                var act = action;
                Big(s, act, icon, label, () => RunAction(act), true, _insertTool != null && _insertTool.Action == act, label + "：在幻灯片上单击或拖动绘制");
            }
            EndGroup(s, "形状");
            Big(s, "insertText", "type", "文本框", () => RunAction("insertText"), true, _insertTool != null && _insertTool.Action == "insertText", "文本框：在幻灯片上单击或拖动绘制");
            EndGroup(s, "文本");
        }

        private void RibbonDesign(Surface s)
        {
            var theme = _editor.Deck.Theme;
            for (var i = 0; i < ThemeChoices.Length; i++)
            {
                var t = ThemeChoices[i];
                var key = "theme:" + i;
                var r = new Rect(_rx, RibbonTop + 2, 84, BigH - 4);
                var active = string.Equals(theme.Accent1, t.Accent1, StringComparison.OrdinalIgnoreCase);
                s.Fill(r, C(Tokens.Surface), Tokens.RadiusTag);
                s.Stroke(r, active ? C(Tokens.Action) : C(Hover(key) ? Tokens.TextPlaceholder : Tokens.Border), active ? 2 : 1, Tokens.RadiusTag);
                // 主题小样：标题条 + 三个色块。
                s.Fill(new Rect(r.X + 8, r.Y + 8, r.W - 16, 5), Tokens.Parse(t.Accent1), 2);
                s.Fill(new Rect(r.X + 8, r.Y + 17, r.W - 30, 3), C(Tokens.Border), 1.5);
                for (var k = 0; k < 3; k++)
                    s.Fill(new Rect(r.X + 8 + k * 16, r.Y + 26, 13, 10), Tokens.Parse(k == 0 ? t.Accent1 : k == 1 ? t.Accent2 : t.Accent3), 2);
                s.Label(t.Name, new Rect(r.X, r.Bottom - 22, r.W, 18), TextStyle.Caption.WithColor(C(Tokens.TextPrimary)), TextAlign.Center);
                var index = i;
                OnClick(r, key, () => RunAction("theme:" + index), "应用“" + t.Name + "”主题：配色整体替换，引用旧主色的对象同步换色");
                _rx += r.W + 6;
            }
            EndGroup(s, "主题");

            var x = _rx;
            s.Label("主色", new Rect(x, RibbonTop, 30, RowH), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(x + 32, RibbonTop + 1, 84, RowH - 3), "accentInput", _accentText, v => _accentText = v, "#" + theme.Accent1, v => _accentText = v);
            s.Label("字体", new Rect(x, RibbonTop + RowH, 30, RowH), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(x + 32, RibbonTop + RowH + 1, 84, RowH - 3), "fontInput", _fontText, v => _fontText = v, theme.MajorFont, v => _fontText = v);
            var apply = Small(s, x + 32, 2, "applyTheme", "check", "应用", () => RunAction("applyTheme"), true, false, "应用自定义主色（#RRGGBB）与字体");
            _rx = Math.Max(apply.Right, x + 118) + 2;
            EndGroup(s, "自定义主题");

            Big(s, "slideSize", "rectangle-horizontal", "幻灯片大小", () => OpenSizeMenu("slideSize"), true, _popup?.Id == "slideSize",
                "幻灯片大小：标准 (4:3) / 宽屏 (16:9) / 自定义", true);
            EndGroup(s, "自定义");

            var canBg = _extras != null && CurrentSlide != null && !_masterView;
            Big(s, "slideBg", "paint-bucket", "背景颜色", () => OpenPalette("slideBg", "背景颜色", true, hex => ApplyBackground(hex, false)), canBg, _popup?.Id == "slideBg",
                "当前幻灯片的背景颜色；“恢复默认背景”回到版式 / 母版的背景", true);
            var bx = _rx;
            var b1 = Small(s, bx, 0, "slideBgImage", "image", "背景图片", () => RunAction("slideBgImage"), canBg, false, "用一张图片作当前幻灯片的背景（铺满整页）");
            var b2 = Small(s, bx, 1, "slideBgAll", "layers", "应用到全部", () => RunAction("slideBgAll"), canBg, false, "把当前幻灯片的背景应用到全部幻灯片");
            _rx = Math.Max(b1.Right, b2.Right) + 2;
            EndGroup(s, "背景");
        }

        private string _accentText = string.Empty;
        private string _fontText = string.Empty;

        private void RibbonTransitions(Surface s)
        {
            var current = CurrentSlide?.Transition ?? string.Empty;
            foreach (var (id, name) in TransitionChoices)
            {
                var key = "transOpt:" + (id.Length == 0 ? "none" : id);
                var tid = id;
                Big(s, key, TransitionIcon(id), name, () => RunAction("transition:" + (tid.Length == 0 ? "none" : tid)), true,
                    string.Equals(current, id, StringComparison.OrdinalIgnoreCase), id.Length == 0 ? "无切换效果" : "切换到此幻灯片时使用“" + name + "”");
            }
            EndGroup(s, "切换到此幻灯片");
            Big(s, "transitionAll", "copy", "应用到全部", () => RunAction("transitionAll"), true, false, "把当前幻灯片的切换效果应用到全部幻灯片");
            EndGroup(s, "应用范围");
        }

        private static string TransitionIcon(string id) => id switch
        {
            "" => "minus-circle",
            "fade" => "fade",
            "push" => "arrow-up",
            "wipe" => "arrow-right",
            "split" => "split",
            "cover" => "arrow-down",
            "zoom" => "maximize-2",
            _ => "play",
        };

        private void RibbonSlideShow(Surface s)
        {
            Big(s, "presentStart", "play", "从头开始", () => RunAction("presentStart"), true, false, "从第一张幻灯片开始放映 (F5)");
            Big(s, "presentCurrent", "presentation", "从当前幻灯片开始", () => RunAction("presentCurrent"), true, false, "从当前幻灯片开始放映 (Shift+F5)");
            EndGroup(s, "开始放映幻灯片");
            Big(s, "presentPresenter", "monitor", "演示者视图", () => RunAction("presentPresenter"), true, false, "演示者视图：单屏预览备注、计时与下一张 (Alt+F5)");
            EndGroup(s, "监视器");
            var hidden = CurrentSlide != null && CurrentSlide.Hidden;
            Big(s, "hideSlide", "minus-circle", hidden ? "取消隐藏" : "隐藏幻灯片", () => RunAction("hideSlide"), _extras != null && CurrentSlide != null, hidden,
                "隐藏当前幻灯片：编辑时照常显示，放映时跳过");
            EndGroup(s, "设置");
        }

        private void RibbonView(Surface s)
        {
            Big(s, "viewNormal", "layout-template", "普通", () => RunAction("masterClose"), true, !_masterView, "普通视图");
            Big(s, "master", "panels", "幻灯片母版", () => RunAction("master"), true, _masterView, "幻灯片母版：修改标题 / 正文字号与配色映射");
            EndGroup(s, "视图");
            Big(s, "notes", "sticky-note", "备注", () => RunAction("notes"), true, _showNotes, "显示 / 隐藏备注窗格");
            Big(s, "props", "panel-right", "属性面板", () => RunAction("props"), true, _showProps, "显示 / 隐藏属性面板（位置、尺寸、填充、描边）");
            EndGroup(s, "显示");
            Big(s, "zoomIn", "zoom-in", "放大", () => RunAction("zoomIn"), true, false, "放大 (Ctrl+滚轮向上)");
            Big(s, "zoomOut", "zoom-out", "缩小", () => RunAction("zoomOut"), true, false, "缩小 (Ctrl+滚轮向下)");
            Big(s, "zoom100", "search", "100%", () => RunAction("zoom100"), true, false, "按实际大小显示");
            Big(s, "zoomFit", "maximize", "适应窗口", () => RunAction("zoomFit"), true, _zoom <= 0, "使幻灯片适应当前窗口");
            EndGroup(s, "缩放");
        }

        private void RibbonFormat(Surface s)
        {
            Big(s, "fillColor", "paint-bucket", "形状填充", () => OpenPalette("fillColor", "形状填充", true, hex => ApplyFill(hex)), CanStyleShape, _popup?.Id == "fillColor", "形状填充", true);
            Big(s, "lineColor", "pen-line", "形状轮廓", () => OpenPalette("lineColor", "形状轮廓", true, hex => ApplyLine(hex)), CanStyleLine, _popup?.Id == "lineColor", "形状轮廓", true);
            Big(s, "lineWidth", "line-width", "粗细", () => OpenLineWidthMenu("lineWidth"), CanStyleLine, _popup?.Id == "lineWidth", "轮廓粗细", true);
            EndGroup(s, "形状样式");
            Big(s, "order:forward", "arrow-up", "上移一层", () => RunAction("order:forward"), HasSel);
            Big(s, "order:backward", "arrow-down", "下移一层", () => RunAction("order:backward"), HasSel);
            Big(s, "order:front", "chevrons-up", "置于顶层", () => RunAction("order:front"), HasSel);
            Big(s, "order:back", "chevrons-down", "置于底层", () => RunAction("order:back"), HasSel);
            Big(s, "alignMenu", "align-left", "对齐", () => OpenAlignMenu("alignMenu"), HasSel, _popup?.Id == "alignMenu", "对齐、分布与旋转", true);
            Big(s, "rotate:right", "rotate-cw", "旋转", () => RunAction("rotate:right"), HasSel, false, "向右旋转 90°（拖对象上方的圆形手柄可任意角度旋转）");
            EndGroup(s, "排列");
            var obj = PrimaryObject;
            var x = _rx;
            s.Label("高度", new Rect(x, RibbonTop + 4, 30, RowH), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(x + 32, RibbonTop + 5, 72, RowH - 3), "fmtH", obj == null ? string.Empty : Cm(obj.Bounds.Cy), v => ApplySize(null, v), "厘米", null, false, obj == null);
            s.Label("宽度", new Rect(x, RibbonTop + 4 + RowH + 4, 30, RowH), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(x + 32, RibbonTop + 5 + RowH + 4, 72, RowH - 3), "fmtW", obj == null ? string.Empty : Cm(obj.Bounds.Cx), v => ApplySize(v, null), "厘米", null, false, obj == null);
            _rx = x + 108;
            EndGroup(s, "大小");
            Big(s, "props", "panel-right", "属性面板", () => RunAction("props"), true, _showProps, "显示 / 隐藏属性面板");
            EndGroup(s, "更多");
        }

        private void RibbonMaster(Surface s)
        {
            var theme = _editor.Deck.Theme;
            var x = _rx;
            Stepper(s, x, 0, "标题字号", "master:title", theme.MasterTitleSizePt);
            Stepper(s, x, 1, "正文字号", "master:body", theme.MasterBodySizePt);
            _rx = x + 190;
            EndGroup(s, "母版文字样式");
            Big(s, "master:light", "sun", "浅色背景", () => RunAction("master:light"), true, !theme.DarkBackground, "配色映射：浅色背景、深色文字");
            Big(s, "master:dark", "moon", "深色背景", () => RunAction("master:dark"), true, theme.DarkBackground, "配色映射：深色背景、浅色文字");
            EndGroup(s, "配色映射");
            Big(s, "masterClose", "x", "关闭母版视图", () => RunAction("masterClose"), true, false, "返回普通视图");
            EndGroup(s, "关闭");
        }

        private void Stepper(Surface s, double x, int row, string label, string action, double value)
        {
            var y = RibbonTop + 4 + row * (RowH + 6);
            s.Label(label, new Rect(x, y, 58, RowH), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            var minus = new Rect(x + 60, y, 24, RowH - 1);
            ButtonBack(s, minus, action + "Down", true, false);
            s.Icon("minus", new Rect(minus.X + 5, minus.Y + 3, 14, 14), C(Tokens.TextSecondary), 1.5);
            OnClick(minus, action + "Down", () => RunAction(action + "Down"), "减小 2 磅");
            s.Label(FormatNumber(value) + " 磅", new Rect(minus.Right, y, 62, RowH), TextStyle.Body.WithColor(C(Tokens.TextPrimary)), TextAlign.Center);
            var plus = new Rect(minus.Right + 62, y, 24, RowH - 1);
            ButtonBack(s, plus, action + "Up", true, false);
            s.Icon("plus", new Rect(plus.X + 5, plus.Y + 3, 14, 14), C(Tokens.TextSecondary), 1.5);
            OnClick(plus, action + "Up", () => RunAction(action + "Up"), "增大 2 磅");
        }

        private static string FormatNumber(double v) =>
            Math.Abs(v - Math.Round(v)) < 0.005 ? ((int)Math.Round(v)).ToString() : v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        private static string Cm(long emu) => (emu / 360000.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " 厘米";

        // ---------------------------------------------------------------- 弹出菜单

        private sealed class MenuItem
        {
            public string Id, Label, Shortcut, Icon;
            public Action Run;
            public bool Enabled = true, Checked, Separator, Header;
        }

        private sealed class Popup
        {
            public string Id;
            public double X, Y;
            public double Width = 200;
            public List<MenuItem> Items = new List<MenuItem>();
            // 调色板
            public bool Palette;
            public string PaletteTitle;
            public bool AllowNone;
            public Action<string> Pick;
            /// <summary>插入表格的行列选择网格。</summary>
            public bool TableGrid;
        }

        private const int TableGridRows = 8, TableGridColumns = 10;

        private void OpenTableGrid(string id)
        {
            if (_popup != null && _popup.Id == id) { _popup = null; BuildDirty = true; return; }
            var anchor = TargetRect(id);
            _popup = new Popup { Id = id, X = anchor.X, Y = anchor.Bottom + 2, TableGrid = true, Width = 8 * 2 + TableGridColumns * 20 - 2 };
            BuildDirty = true;
        }

        /// <summary>行列选择网格：鼠标移到第 r 行第 c 列，左上角到它的方格高亮，标题显示“c × r 表格”，单击插入。</summary>
        private void DrawTableGrid(Surface s, Popup p)
        {
            const double cell = 18, gap = 2, pad = 8;
            var h = pad + 22 + TableGridRows * (cell + gap) + pad - gap;
            var x = Math.Max(_viewport.X + 4, Math.Min(_viewport.Right - p.Width - 4, p.X));
            var y = p.Y + h > _viewport.Bottom - 4 ? Math.Max(_viewport.Y + 4, _viewport.Bottom - 4 - h) : p.Y;
            var box = new Rect(x, y, p.Width, h);
            s.Shadow(box, Tokens.FloatingShadow, Tokens.RadiusInput);
            s.Fill(box, C(Tokens.Surface), Tokens.RadiusInput);
            s.Stroke(box, C(Tokens.Border), 1, Tokens.RadiusInput);
            Block(box, "popup:body");
            int hoverRow = -1, hoverColumn = -1;
            for (var r = 0; r < TableGridRows && hoverRow < 0; r++)
                for (var c = 0; c < TableGridColumns; c++)
                    if (Hover("tgrid:" + r + ":" + c)) { hoverRow = r; hoverColumn = c; break; }
            s.Label(hoverRow < 0 ? "插入表格" : (hoverColumn + 1) + " × " + (hoverRow + 1) + " 表格", new Rect(x + pad, y + pad, p.Width - pad * 2, 18),
                TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
            for (var r = 0; r < TableGridRows; r++)
                for (var c = 0; c < TableGridColumns; c++)
                {
                    // 命中区包含间隙：鼠标在方格之间移动时高亮不闪。
                    var rect = new Rect(x + pad + c * (cell + gap), y + pad + 22 + r * (cell + gap), cell, cell);
                    var on = r <= hoverRow && c <= hoverColumn;
                    s.Fill(rect, on ? Argb.WithAlpha(C(Tokens.Action), 0.25) : C(Tokens.Surface));
                    s.Stroke(rect, C(on ? Tokens.Action : Tokens.Border), 1);
                    int rows = r + 1, columns = c + 1;
                    OnClick(new Rect(rect.X, rect.Y, cell + gap, cell + gap), "tgrid:" + r + ":" + c, () => { _popup = null; BuildDirty = true; InsertTable(rows, columns); });
                }
        }

        private Popup _popup;

        private static MenuItem Item(string id, string label, Action run, string shortcut = null, bool enabled = true, bool check = false, string icon = null) =>
            new MenuItem { Id = id, Label = label, Run = run, Shortcut = shortcut, Enabled = enabled, Checked = check, Icon = icon };

        private static MenuItem Sep() => new MenuItem { Separator = true };

        private Rect TargetRect(string key)
        {
            for (var i = Layer.Targets.Count - 1; i >= 0; i--)
                if (Layer.Targets[i].Key == key) return Layer.Targets[i].Rect;
            return new Rect(_viewport.X + 100, _ribbon.Bottom - 20, 10, 10);
        }

        /// <summary>在某个按钮下方打开下拉菜单；同一按钮再点一次即收起。</summary>
        private void OpenMenu(string id, IEnumerable<MenuItem> items, double width = 200)
        {
            if (_popup != null && _popup.Id == id) { _popup = null; BuildDirty = true; return; }
            var anchor = TargetRect(id);
            _popup = new Popup { Id = id, X = anchor.X, Y = anchor.Bottom + 2, Width = width };
            _popup.Items.AddRange(items);
            BuildDirty = true;
        }

        /// <summary>在指针位置打开右键菜单。</summary>
        private void OpenContextMenu(string id, double x, double y, IEnumerable<MenuItem> items, double width = 220)
        {
            _popup = new Popup { Id = id, X = x, Y = y, Width = width };
            _popup.Items.AddRange(items);
            BuildDirty = true;
        }

        private void OpenPalette(string id, string title, bool allowNone, Action<string> pick)
        {
            if (_popup != null && _popup.Id == id) { _popup = null; BuildDirty = true; return; }
            var anchor = TargetRect(id);
            _popup = new Popup { Id = id, X = anchor.X, Y = anchor.Bottom + 2, Palette = true, PaletteTitle = title, AllowNone = allowNone, Pick = pick, Width = 212 };
            BuildDirty = true;
        }

        private static readonly string[] StandardColors =
        {
            "FFFFFF", "000000", "E7E6E6", "44546A", "4472C4", "ED7D31", "A5A5A5", "FFC000", "5B9BD5", "70AD47",
            "F2F2F2", "7F7F7F", "D0CECE", "D6DCE4", "D9E2F3", "FBE5D5", "EDEDED", "FFF2CC", "DEEBF6", "E2EFD9",
            "BFBFBF", "404040", "757070", "8496B0", "8EAADB", "F4B183", "C9C9C9", "FFD965", "9CC3E5", "A8D08D",
            "C00000", "FF0000", "FFC000", "FFFF00", "92D050", "00B050", "00B0F0", "0070C0", "002060", "7030A0",
        };

        private void DrawPopup(Surface s)
        {
            if (_popup == null) return;
            var p = _popup;
            // 透明底板盖住整个窗口：点菜单外任意位置只收起菜单，不触发下面的控件（与系统菜单一致）。
            Hit(_viewport, "popup:backdrop", e =>
            {
                if (e.Kind == InputEventKind.PointerDown) { _popup = null; BuildDirty = true; }
            });
            if (p.Palette) { DrawPalette(s, p); return; }
            if (p.TableGrid) { DrawTableGrid(s, p); return; }

            const double rowH = 28, sepH = 9, pad = 4;
            var h = pad * 2;
            foreach (var it in p.Items) h += it.Separator ? sepH : rowH;
            var x = Math.Max(_viewport.X + 4, Math.Min(_viewport.Right - p.Width - 4, p.X));
            var y = p.Y + h > _viewport.Bottom - 4 ? Math.Max(_viewport.Y + 4, _viewport.Bottom - 4 - h) : p.Y;
            var box = new Rect(x, y, p.Width, h);
            s.Shadow(box, Tokens.FloatingShadow, Tokens.RadiusInput);
            s.Fill(box, C(Tokens.Surface), Tokens.RadiusInput);
            s.Stroke(box, C(Tokens.Border), 1, Tokens.RadiusInput);
            Block(box, "popup:body");
            var cy = y + pad;
            foreach (var it in p.Items)
            {
                if (it.Separator)
                {
                    s.Fill(new Rect(x + 8, cy + sepH / 2, p.Width - 16, 1), C(Tokens.Divider));
                    cy += sepH;
                    continue;
                }
                var r = new Rect(x + pad, cy, p.Width - pad * 2, rowH);
                var key = it.Id != null && it.Id.StartsWith("layoutOpt:", StringComparison.Ordinal) ? it.Id : "menuitem:" + it.Id;
                if (it.Header)
                {
                    s.Label(it.Label, new Rect(r.X + 8, r.Y, r.W - 16, r.H), TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
                    cy += rowH;
                    continue;
                }
                if (it.Enabled && Hover(key)) s.Fill(r, C(Tokens.HoverNeutral), Tokens.RadiusTag);
                var color = C(it.Enabled ? Tokens.TextPrimary : Tokens.TextPlaceholder);
                if (it.Checked) s.Icon("check", new Rect(r.X + 6, r.Y + 7, 14, 14), C(Tokens.Action), 1.8);
                else if (it.Icon != null) s.Icon(it.Icon, new Rect(r.X + 6, r.Y + 7, 14, 14), it.Enabled ? C(Tokens.TextSecondary) : C(Tokens.Border), 1.5);
                var shortcutW = string.IsNullOrEmpty(it.Shortcut) ? 0 : TextMeasure.Width(it.Shortcut, TextStyle.Caption) + 8;
                s.Label(it.Label, new Rect(r.X + 28, r.Y, r.W - 36 - shortcutW, r.H), TextStyle.Body.WithColor(color));
                if (shortcutW > 0)
                    s.Label(it.Shortcut, new Rect(r.Right - shortcutW - 6, r.Y, shortcutW, r.H), TextStyle.Caption.WithColor(C(Tokens.TextPlaceholder)), TextAlign.Right);
                var item = it;
                OnClick(r, key, () =>
                {
                    if (!item.Enabled) return;
                    _popup = null;
                    BuildDirty = true;
                    item.Run?.Invoke();
                });
                cy += rowH;
            }
        }

        private void DrawPalette(Surface s, Popup p)
        {
            const double cell = 18, gap = 2, pad = 8;
            var rows = StandardColors.Length / 10;
            var theme = _editor.Deck.Theme;
            var h = pad + 20 + 22 + 6 + rows * (cell + gap) + (p.AllowNone ? 30 : 0) + pad;
            var x = Math.Max(_viewport.X + 4, Math.Min(_viewport.Right - p.Width - 4, p.X));
            var y = p.Y + h > _viewport.Bottom - 4 ? Math.Max(_viewport.Y + 4, _viewport.Bottom - 4 - h) : p.Y;
            var box = new Rect(x, y, p.Width, h);
            s.Shadow(box, Tokens.FloatingShadow, Tokens.RadiusInput);
            s.Fill(box, C(Tokens.Surface), Tokens.RadiusInput);
            s.Stroke(box, C(Tokens.Border), 1, Tokens.RadiusInput);
            Block(box, "popup:body");
            s.Label("主题颜色", new Rect(x + pad, y + pad, p.Width - pad * 2, 18), TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
            var cy = y + pad + 20;
            var themeColors = new[] { theme.BackgroundColor, theme.TextColor, theme.Accent1, theme.Accent2, theme.Accent3, Theme.TintOf(theme.Accent1), theme.Dk2, theme.Lt2 };
            for (var i = 0; i < themeColors.Length; i++)
                Swatch(s, new Rect(x + pad + i * (cell + gap), cy, cell, cell), themeColors[i], p, "t" + i);
            cy += 22 + 6;
            for (var i = 0; i < StandardColors.Length; i++)
                Swatch(s, new Rect(x + pad + (i % 10) * (cell + gap), cy + (i / 10) * (cell + gap), cell, cell), StandardColors[i], p, "s" + i);
            cy += rows * (cell + gap) + 4;
            if (p.AllowNone)
            {
                var r = new Rect(x + 4, cy, p.Width - 8, 26);
                var key = "swatch:none";
                if (Hover(key)) s.Fill(r, C(Tokens.HoverNeutral), Tokens.RadiusTag);
                s.Label(p.Id == "lineColor" ? "无轮廓" : p.Id == "slideBg" ? "恢复默认背景" : "无填充", new Rect(r.X + 8, r.Y, r.W - 16, r.H), TextStyle.Body.WithColor(C(Tokens.TextPrimary)));
                OnClick(r, key, () => { var pick = p.Pick; _popup = null; BuildDirty = true; pick?.Invoke(null); });
            }
        }

        private void Swatch(Surface s, Rect r, string hex, Popup p, string id)
        {
            var key = "swatch:" + id;
            s.Fill(r, Tokens.Parse(hex));
            s.Stroke(r, C(Hover(key) ? Tokens.Action : Tokens.Border), Hover(key) ? 2 : 1);
            var color = hex;
            OnClick(r, key, () => { var pick = p.Pick; _popup = null; BuildDirty = true; pick?.Invoke(color); }, "#" + hex);
        }

        private void OpenLayoutMenu(string anchorKey)
        {
            var current = CurrentSlide?.Layout;
            var items = new List<MenuItem>();
            for (var i = 0; i < LayoutChoices.Length; i++)
            {
                var index = i;
                items.Add(Item("layoutOpt:" + i, LayoutChoices[i].Name, () => RunAction("layout:" + index), null, true, current == LayoutChoices[i].Kind));
            }
            // 命中键沿用 layoutOpt:N（不带 menuitem 前缀也可点）：自检与自动化按这个键选版式。
            OpenMenu(anchorKey, items, 180);
        }

        private void OpenSizeMenu(string anchorKey)
        {
            var size = _editor.Deck.Size;
            var wide = size.Cx == 12192000 && size.Cy == 6858000;
            var std = size.Cx == 9144000 && size.Cy == 6858000;
            OpenMenu(anchorKey, new[]
            {
                Item("size:4x3", "标准 (4:3)", () => RunAction("size:4x3"), null, true, std),
                Item("size:16x9", "宽屏 (16:9)", () => RunAction("size:16x9"), null, true, wide),
                Sep(),
                Item("size:custom", "自定义幻灯片大小…", () => RunAction("size:custom"), null, true, !wide && !std),
            }, 210);
        }

        private void OpenArrangeMenu(string anchorKey)
        {
            var multi = _selection.Count > 1;
            OpenMenu(anchorKey, new[]
            {
                new MenuItem { Header = true, Label = "排列对象" },
                Item("order:front", "置于顶层", () => RunAction("order:front"), null, HasSel, false, "chevrons-up"),
                Item("order:back", "置于底层", () => RunAction("order:back"), null, HasSel, false, "chevrons-down"),
                Item("order:forward", "上移一层", () => RunAction("order:forward"), null, HasSel, false, "arrow-up"),
                Item("order:backward", "下移一层", () => RunAction("order:backward"), null, HasSel, false, "arrow-down"),
                Sep(),
                new MenuItem { Header = true, Label = "旋转" },
                Item("rotate:right", "向右旋转 90°", () => RunAction("rotate:right"), null, HasSel, false, "rotate-cw"),
                Item("rotate:left", "向左旋转 90°", () => RunAction("rotate:left"), null, HasSel, false, "rotate-ccw"),
                Sep(),
                new MenuItem { Header = true, Label = multi ? "对齐所选对象" : "对齐幻灯片" },
                Item("align:left", "左对齐", () => RunAction("align:left"), null, HasSel),
                Item("align:center", "水平居中", () => RunAction("align:center"), null, HasSel),
                Item("align:right", "右对齐", () => RunAction("align:right"), null, HasSel),
                Item("align:top", "顶端对齐", () => RunAction("align:top"), null, HasSel),
                Item("align:middle", "垂直居中", () => RunAction("align:middle"), null, HasSel),
                Item("align:bottom", "底端对齐", () => RunAction("align:bottom"), null, HasSel),
                Sep(),
                Item("distribute:h", "横向分布", () => RunAction("distribute:h"), null, _selection.Count >= 3),
                Item("distribute:v", "纵向分布", () => RunAction("distribute:v"), null, _selection.Count >= 3),
            }, 190);
        }

        private void OpenAlignMenu(string anchorKey)
        {
            OpenMenu(anchorKey, new[]
            {
                Item("align:left", "左对齐", () => RunAction("align:left")),
                Item("align:center", "水平居中", () => RunAction("align:center")),
                Item("align:right", "右对齐", () => RunAction("align:right")),
                Sep(),
                Item("align:top", "顶端对齐", () => RunAction("align:top")),
                Item("align:middle", "垂直居中", () => RunAction("align:middle")),
                Item("align:bottom", "底端对齐", () => RunAction("align:bottom")),
                Sep(),
                Item("distribute:h", "横向分布", () => RunAction("distribute:h"), null, _selection.Count >= 3),
                Item("distribute:v", "纵向分布", () => RunAction("distribute:v"), null, _selection.Count >= 3),
            }, 170);
        }

        private void OpenFontMenu(string anchorKey)
        {
            var current = CurrentFormat().Font;
            var items = new List<MenuItem> { Item("font:", "主题字体（默认）", () => RunAction("format:font:"), null, true, string.IsNullOrEmpty(current)), Sep() };
            foreach (var name in FontChoices(current))
            {
                var font = name;
                items.Add(Item("font:" + font, font, () => RunAction("format:font:" + font), null, true, string.Equals(font, current, StringComparison.OrdinalIgnoreCase)));
            }
            OpenMenu(anchorKey, items, 200);
        }

        private void OpenLineSpacingMenu(string anchorKey)
        {
            var current = CurrentFormat().LineSpacing;
            var items = new List<MenuItem>();
            foreach (var value in LineSpacings)
            {
                var v = value;
                var label = v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                items.Add(Item("spacing:" + label, label + " 倍", () => RunAction("format:spacing:" + label), null, true,
                    Math.Abs((current > 0 ? current : 1.0) - v) < 0.001));
            }
            OpenMenu(anchorKey, items, 130);
        }

        private void OpenLineWidthMenu(string anchorKey)
        {
            var current = PrimaryObject?.LineWidthEmu ?? 0;
            var items = new List<MenuItem>();
            foreach (var pt in new[] { 0.5, 0.75, 1, 1.5, 2.25, 3, 4.5, 6 })
            {
                var emu = (long)Math.Round(pt * 12700);
                items.Add(Item("lineWidth:" + emu, FormatNumber(pt) + " 磅", () => ApplyLineWidth(emu), null, true, current == emu));
            }
            OpenMenu(anchorKey, items, 130);
        }

        // ---------------------------------------------------------------- 后台视图（文件）

        private void DrawBackstage(Surface s)
        {
            var top = _titleBar.Bottom;
            var area = new Rect(_viewport.X, top, _viewport.W, _viewport.Bottom - top);
            s.Fill(area, C(Tokens.Surface));
            Block(area, "backstage");
            var nav = new Rect(area.X, area.Y, 176, area.H);
            s.Fill(nav, C(Tokens.Action));
            var y = nav.Y + Tokens.Space3;
            var back = new Rect(nav.X + 8, y, nav.W - 16, 36);
            if (Hover("backstage:back")) s.Fill(back, C(Tokens.ActionHover), Tokens.RadiusButton);
            s.Icon("arrow-left", new Rect(back.X + 10, back.Y + 9, 18, 18), Argb.FromHex("#FFFFFF"), 1.8);
            s.Label("返回", new Rect(back.X + 38, back.Y, back.W - 46, back.H), TextStyle.BodyLarge.WithColor(Argb.FromHex("#FFFFFF")));
            OnClick(back, "backstage:back", CloseBackstage, "返回文稿 (Esc)");
            y += 48;
            foreach (var (id, label, icon) in new[]
            {
                ("info", "信息", "info"), ("newDeck", "新建", "file-plus"), ("open", "打开", "folder-open"),
                ("save", "保存", "save"), ("saveas", "另存为", "save"), ("exportPdf", "导出为 PDF", "file-output"), ("print", "打印", "printer"), ("close", "关闭", "x"),
            })
            {
                var r = new Rect(nav.X + 8, y, nav.W - 16, 36);
                var key = "backstage:" + id;
                var active = id == "info" && _backstagePage == "info";
                if (active) s.Fill(r, C(Tokens.ActionHover), Tokens.RadiusButton);
                else if (Hover(key)) s.Fill(r, Argb.WithAlpha(Argb.FromHex("#FFFFFF"), 0.14), Tokens.RadiusButton);
                s.Icon(icon, new Rect(r.X + 10, r.Y + 9, 18, 18), Argb.FromHex("#FFFFFF"), 1.6);
                s.Label(label, new Rect(r.X + 38, r.Y, r.W - 46, r.H), TextStyle.BodyLarge.WithColor(Argb.FromHex("#FFFFFF")));
                var action = id;
                OnClick(r, key, () =>
                {
                    if (action == "info") { _backstagePage = "info"; BuildDirty = true; return; }
                    CommitField();
                    _backstage = false;
                    RunAction(action);
                });
                y += 40;
                if (id == "open" || id == "info" || id == "saveas" || id == "print") { s.Fill(new Rect(nav.X + 16, y + 2, nav.W - 32, 1), Argb.WithAlpha(Argb.FromHex("#FFFFFF"), 0.25)); y += 8; }
            }

            // 信息页：文档属性（基线 B-F15：只写标题与作者）。
            var cx = nav.Right + 48;
            var cy = area.Y + 36;
            s.Label("信息", new Rect(cx, cy, 300, 36), TextStyle.PageTitle.WithColor(C(Tokens.TextStrong)));
            cy += 52;
            s.Label(FileName, new Rect(cx, cy, 640, 24), TextStyle.Section.WithColor(C(Tokens.TextPrimary)));
            cy += 24;
            s.Label(string.IsNullOrEmpty(FilePath) ? "尚未保存到文件" : FilePath, new Rect(cx, cy, Math.Max(200, area.Right - cx - 48), 20),
                TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
            cy += 40;
            s.Label("属性", new Rect(cx, cy, 200, 22), TextStyle.Section.WithColor(C(Tokens.TextPrimary)));
            cy += 32;
            var deck = _editor.Deck;
            s.Label("标题", new Rect(cx, cy, 64, 30), TextStyle.Body.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(cx + 72, cy, 320, 30), "docTitle", deck.Title ?? string.Empty, v => ApplyDocProps(v, null), "添加标题");
            cy += 40;
            s.Label("作者", new Rect(cx, cy, 64, 30), TextStyle.Body.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(cx + 72, cy, 320, 30), "docAuthor", deck.Author ?? string.Empty, v => ApplyDocProps(null, v), "添加作者");
            cy += 48;
            s.Label("标题会同时显示在窗口标题栏；修改在输入后按回车或点击别处时生效。", new Rect(cx, cy, 560, 20), TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
            cy += 36;
            foreach (var (k, v) in new[]
            {
                ("幻灯片", deck.Slides.Count + " 张"),
                ("幻灯片大小", Cm(deck.Size.Cx).Replace(" 厘米", string.Empty) + " × " + Cm(deck.Size.Cy)),
                ("状态", HasPendingEdits ? "有未保存的更改" : "所有更改已保存"),
            })
            {
                s.Label(k, new Rect(cx, cy, 96, 24), TextStyle.Body.WithColor(C(Tokens.TextSecondary)));
                s.Label(v, new Rect(cx + 104, cy, 400, 24), TextStyle.Body.WithColor(C(Tokens.TextPrimary)));
                cy += 28;
            }
        }

        private void CloseBackstage()
        {
            CommitField();
            _backstage = false;
            BuildDirty = true;
        }

        // ---------------------------------------------------------------- 状态栏

        private void DrawStatusBar(Surface s)
        {
            s.Fill(_statusBar, C(Tokens.Workspace));
            Block(_statusBar, "statusbar");
            s.Fill(new Rect(_statusBar.X, _statusBar.Y, _statusBar.W, 1), C(Tokens.Border));
            var count = _editor.Deck.Slides.Count;
            var page = _masterView ? "幻灯片母版" : $"幻灯片 第 {_selectedSlideIndex + 1} 张，共 {count} 张";
            var style = TextStyle.Caption.WithColor(C(Tokens.TextSecondary));
            var pw = TextMeasure.Width(page, style) + Tokens.Space4;
            var pr = new Rect(_statusBar.X + Tokens.Space3, _statusBar.Y, pw, _statusBar.H);
            s.Label(page, pr, style);
            Hit(pr, "status:page", _ => { });

            // 右侧：备注、普通视图、放映、缩放。
            var x = _statusBar.Right - Tokens.Space3;
            var fit = new Rect(x - 24, _statusBar.Y + 3, 24, 22);
            StatusIcon(s, fit, "status:fit", "maximize", _zoom <= 0, () => RunAction("zoomFit"), "使幻灯片适应当前窗口");
            x = fit.X - 4;
            var pct = (int)Math.Round(EffectiveZoom * 100) + "%";
            var pctRect = new Rect(x - 44, _statusBar.Y, 44, _statusBar.H);
            if (Hover("status:zoom")) s.Fill(new Rect(pctRect.X, pctRect.Y + 3, pctRect.W, 22), C(Tokens.HoverNeutral), Tokens.RadiusTag);
            s.Label(pct, pctRect, style, TextAlign.Center);
            OnClick(pctRect, "status:zoom", () => RunAction("zoom100"), "缩放级别：单击切换到 100%");
            x = pctRect.X - 2;
            var plus = new Rect(x - 22, _statusBar.Y + 3, 22, 22);
            StatusIcon(s, plus, "status:zoomIn", "plus", false, () => RunAction("zoomIn"), "放大");
            var track = new Rect(plus.X - 104, _statusBar.Y + _statusBar.H / 2 - 1, 100, 2);
            s.Fill(track, C(Tokens.Border), 1);
            // 滑块：10%—400%，中点对应 100%（两段各按对数分布，与 PowerPoint 的手感一致）。
            var t = ZoomToSlider(EffectiveZoom);
            var knob = new Rect(track.X + t * track.W - 4, _statusBar.Y + _statusBar.H / 2 - 7, 8, 14);
            s.Fill(new Rect(track.X + track.W / 2 - 0.5, track.Y - 3, 1, 8), C(Tokens.TextPlaceholder));
            s.Fill(knob, C(Tokens.TextSecondary), 2);
            Hit(new Rect(track.X - 4, _statusBar.Y, track.W + 8, _statusBar.H), "status:slider", e =>
            {
                if (e.Kind == InputEventKind.PointerDown) _sliderDrag = true;
                if (e.Kind == InputEventKind.PointerUp) _sliderDrag = false;
                if (e.Kind == InputEventKind.PointerDown || (e.Kind == InputEventKind.PointerMove && _sliderDrag))
                {
                    SetZoom(SliderToZoom((e.X - track.X) / track.W));
                }
            });
            var minus = new Rect(track.X - 26, _statusBar.Y + 3, 22, 22);
            StatusIcon(s, minus, "status:zoomOut", "minus", false, () => RunAction("zoomOut"), "缩小");
            x = minus.X - 10;
            s.Fill(new Rect(x, _statusBar.Y + 7, 1, _statusBar.H - 14), C(Tokens.Border));
            x -= 6;
            var show = new Rect(x - 24, _statusBar.Y + 3, 24, 22);
            StatusIcon(s, show, "status:present", "presentation", false, () => RunAction("presentCurrent"), "从当前幻灯片开始放映 (Shift+F5)");
            var normal = new Rect(show.X - 26, _statusBar.Y + 3, 24, 22);
            StatusIcon(s, normal, "status:normal", "layout-template", !_masterView, () => RunAction("masterClose"), "普通视图");
            x = normal.X - 8;
            var nw = TextMeasure.Width("备注", style) + 30;
            var notes = new Rect(x - nw, _statusBar.Y + 3, nw, 22);
            if (_showNotes) s.Fill(notes, C(Tokens.BrandTint), Tokens.RadiusTag);
            else if (Hover("status:notes")) s.Fill(notes, C(Tokens.HoverNeutral), Tokens.RadiusTag);
            s.Icon("sticky-note", new Rect(notes.X + 5, notes.Y + 4, 14, 14), C(Tokens.TextSecondary), 1.5);
            s.Label("备注", new Rect(notes.X + 23, notes.Y, nw - 24, notes.H), style);
            OnClick(notes, "status:notes", () => RunAction("notes"), "显示 / 隐藏备注窗格");

            // 中间：最近一次操作的结果（失败用红色）。
            var msgX = pr.Right + Tokens.Space3;
            var msgW = Math.Max(0, notes.X - msgX - Tokens.Space3);
            var msg = IsBusy ? "正在处理…" : _insertTool != null ? "在幻灯片上单击或拖动以绘制" + _insertTool.Label + "；按 Esc 取消" : LastMessage;
            if (msgW > 40 && !string.IsNullOrEmpty(msg))
            {
                s.Label(msg, new Rect(msgX, _statusBar.Y, msgW, _statusBar.H),
                    TextStyle.Caption.WithColor(C(LastMessageOk || _insertTool != null ? Tokens.TextCaption : Tokens.StatusRed)));
                Hit(new Rect(msgX, _statusBar.Y, msgW, _statusBar.H), "status:message", _ => { });
            }
        }

        private bool _sliderDrag;

        private void StatusIcon(Surface s, Rect r, string key, string icon, bool on, Action action, string tip)
        {
            if (on) s.Fill(r, C(Tokens.BrandTint), Tokens.RadiusTag);
            else if (Hover(key)) s.Fill(r, C(Tokens.HoverNeutral), Tokens.RadiusTag);
            s.Icon(icon, new Rect(r.X + (r.W - 14) / 2, r.Y + (r.H - 14) / 2, 14, 14), C(Tokens.TextSecondary), 1.5);
            OnClick(r, key, action, tip);
        }

        private const double MinZoom = 0.1, MaxZoom = 4.0;

        private static double ZoomToSlider(double zoom)
        {
            zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            return zoom <= 1 ? 0.5 * Math.Log(zoom / MinZoom) / Math.Log(1 / MinZoom) : 0.5 + 0.5 * Math.Log(zoom) / Math.Log(MaxZoom);
        }

        private static double SliderToZoom(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return t <= 0.5 ? MinZoom * Math.Pow(1 / MinZoom, t / 0.5) : Math.Pow(MaxZoom, (t - 0.5) / 0.5);
        }

        private void SetZoom(double zoom)
        {
            // 以可视区中心为锚点缩放：放大后看到的仍是原来正中的那块内容。
            var old = EffectiveZoom;
            var cx = (_canvasArea.X + _canvasArea.W / 2 - _transform.OffsetX) / Math.Max(1e-9, _transform.Width);
            var cy = (_canvasArea.Y + _canvasArea.H / 2 - _transform.OffsetY) / Math.Max(1e-9, _transform.Height);
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, Math.Round(zoom * 100) / 100));
            if (Math.Abs(_zoom - old) < 1e-9) return;
            var size = _editor.Deck.Size;
            var w = size.Cx * _zoom * ActualScale;
            var h = size.Cy * _zoom * ActualScale;
            _scrollX = cx * w + CanvasMargin - _canvasArea.W / 2;
            _scrollY = cy * h + CanvasMargin - _canvasArea.H / 2;
            UpdateTransform();
            BuildDirty = true;
        }
    }
}
