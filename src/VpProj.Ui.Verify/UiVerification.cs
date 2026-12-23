using System;
using VpProj.Play.Render;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Pages;
using VpProj.Ui.Rendering;
using VpProj.Ui.Shell;
using VpProj.Edit.Session;
using VpProj.Play;
using VpProj.Play.Platform;

namespace VpProj.Ui.Verify
{
    /// <summary>
    /// 界面自检：设计令牌、组件规范、页面走查、双平台一致性与端到端流程。
    /// 自检只经公共接口与绘制指令流断言，不读内部实现细节，因此可以作为后续维护的回归基线。
    /// </summary>
    public static class UiVerification
    {
        private static int _pass;
        private static int _fail;
        private static readonly List<string> Failures = new List<string>();
        private static readonly List<string> Lines = new List<string>();
        private static string _outDir;

        public static int Run(string outDir) => Run(outDir, takeSnapshots: true);

        /// <summary>
        /// 执行自检。<paramref name="takeSnapshots"/> 为 true 时同时写出走查截图（只影响副作用，不参与断言，
        /// main 入口先出图再跑自检，保证截图与断言互不干扰）。
        /// </summary>
        public static int Run(string outDir, bool takeSnapshots)
        {
            _outDir = outDir;
            Directory.CreateDirectory(outDir);
            RunGroup("设计令牌", CheckTokens);
            RunGroup("组件规范", CheckComponents);
            RunGroup("页面走查", CheckPages);
            RunGroup("双平台一致", CheckPlatforms);
            RunGroup("端到端流程", CheckEndToEnd);

            var summary = $"自检结果：{_pass}/{_pass + _fail} 通过";
            Lines.Add(summary);
            File.WriteAllText(Path.Combine(outDir, "UI_SELFTEST.txt"), summary + Environment.NewLine + string.Join(Environment.NewLine, Lines));
            Console.WriteLine(summary);
            foreach (var f in Failures) Console.WriteLine("FAIL: " + f);
            return _fail == 0 ? 0 : 1;
        }

        private static void RunGroup(string name, Action body)
        {
            Lines.Add("");
            Lines.Add("== " + name);
            try
            {
                body();
            }
            catch (Exception ex)
            {
                Fail(name + " 执行中断：" + ex.Message, ex.ToString());
            }
        }

        private static void Check(string name, bool ok, string detail = null)
        {
            if (ok) { _pass++; Lines.Add("  PASS " + name); }
            else
            {
                _fail++;
                var line = name + (string.IsNullOrEmpty(detail) ? string.Empty : " — " + detail);
                Failures.Add(line);
                Lines.Add("  FAIL " + line);
            }
        }

        private static void Fail(string name, string detail = null) => Check(name, false, detail);

        // ------------------------------------------------------------------ 设计令牌

        private static void CheckTokens()
        {
            Check("品牌主色 #9F67D2", Tokens.Brand == "#9F67D2");
            Check("操作紫 #8752B7 与悬浮 #6F3F95", Tokens.Action == "#8752B7" && Tokens.ActionHover == "#6F3F95");
            Check("浅紫背景 #F6F0FA / 弱化背景 #FAF8FC / 浅紫描边 #EBDDF4",
                Tokens.BrandTint == "#F6F0FA" && Tokens.BrandFaint == "#FAF8FC" && Tokens.BrandBorder == "#EBDDF4");
            Check("强调渐变端点与描边", Tokens.AccentGradientFrom == "#EBDFFF" && Tokens.AccentGradientTo == "#CBF2FB"
                && Tokens.AccentGradientBorderFrom == "#BA6DFF" && Tokens.AccentGradientBorderTo == "#4ED0FF"
                && Tokens.AccentGradientText == "#6927B9" && Math.Abs(Tokens.AccentGradientAlpha - 0.30) < 1e-9);
            Check("状态色 蓝/紫/绿/橙/红", Tokens.StatusBlue == "#2563EB" && Tokens.StatusPurple == "#B94EDB"
                && Tokens.StatusGreen == "#16A34A" && Tokens.StatusOrange == "#F59E0B" && Tokens.StatusRed == "#EF4444");
            Check("正文 13—14 / 说明 12 / 弹窗标题 16 / 页面标题 20", Tokens.FontBody >= 11 && Tokens.FontBody == 13
                && Tokens.FontBodyLarge == 14 && Tokens.FontCaption == 12 && Tokens.FontDialogTitle == 16 && Tokens.FontPageTitle == 20);
            Check("间距基准 4px 且各档为整数倍", Tokens.SpaceBase == 4
                && new[] { Tokens.Space1, Tokens.Space2, Tokens.Space3, Tokens.Space4, Tokens.Space5, Tokens.Space6 }.All(s => s % Tokens.SpaceBase == 0));
            Check("常规按钮 32—36、紧凑 28—30、间隔 8",
                Tokens.ButtonHeight == 32 && Tokens.ButtonHeightTall == 36
                && Tokens.ButtonHeightCompact == 28 && Tokens.ButtonHeightCompactMax == 30 && Tokens.ButtonGap == 8);
            Check("圆角：输入/按钮 6、卡片 8—12、弹窗 12—14、标签 4—6",
                Tokens.RadiusInput == 6 && Tokens.RadiusButton == 6
                && Tokens.RadiusCard >= 8 && Tokens.RadiusCardMax == 12
                && Tokens.RadiusDialog >= 12 && Tokens.RadiusDialog <= 14
                && Tokens.RadiusTag == 4 && Tokens.RadiusTagMax == 6);
            Check("卡片阴影 0/1/3/0 黑 6%", Tokens.CardShadow.OffsetX == 0 && Tokens.CardShadow.OffsetY == 1
                && Tokens.CardShadow.Blur == 3 && Math.Abs(Tokens.CardShadow.Opacity - 0.06) < 0.005);
            Check("浮层阴影 0/4/20 黑 8%", Tokens.FloatingShadow.OffsetX == 0 && Tokens.FloatingShadow.OffsetY == 4
                && Tokens.FloatingShadow.Blur == 20 && Math.Abs(Tokens.FloatingShadow.Opacity - 0.08) < 0.005);
            Check("大窗口阴影 0/12/40 黑 10%", Tokens.WindowShadow.OffsetY == 12 && Tokens.WindowShadow.Blur == 40
                && Math.Abs(Tokens.WindowShadow.Opacity - 0.10) < 0.005);
            Check("动效 120—180ms", Tokens.MotionFast == 120 && Tokens.MotionSlow == 180 && Tokens.MotionStandard >= Tokens.MotionFast);
            Check("图标线宽 1.5—2px", Tokens.IconStroke >= 1.5 && Tokens.IconStroke <= 2 && Tokens.IconStrokeCompact >= 1.5);
            Check("正文对比度 ≥ 4.5:1", Tokens.Contrast(Tokens.Parse(Tokens.TextPrimary), Argb.FromHex("#FFFFFF")) >= 4.5,
                "实测 " + Tokens.Contrast(Tokens.Parse(Tokens.TextPrimary), Argb.FromHex("#FFFFFF")).ToString("0.00", CultureInfo.InvariantCulture));
            Check("主按钮白字对比度 ≥ 4.5:1", Tokens.Contrast(Argb.FromHex("#FFFFFF"), Tokens.Parse(Tokens.Action)) >= 4.5,
                "实测 " + Tokens.Contrast(Argb.FromHex("#FFFFFF"), Tokens.Parse(Tokens.Action)).ToString("0.00", CultureInfo.InvariantCulture));
            Check("说明文字对比度 ≥ 4.5:1", Tokens.Contrast(Tokens.Parse(Tokens.TextCaption), Argb.FromHex("#FFFFFF")) >= 4.5);
            Check("占位文字对比度 ≥ 3:1（仅承载非关键信息）", Tokens.Contrast(Tokens.Parse(Tokens.TextPlaceholder), Argb.FromHex("#FFFFFF")) >= 3.0);
            Check("微软雅黑/黑体/Noto Sans SC 字体回退链完整", Typography.ChainFor(PlatformKind.Windows).Contains("Microsoft YaHei")
                && Typography.ChainFor(PlatformKind.MacOS).Contains("PingFang SC")
                && Typography.ChainFor(PlatformKind.Windows).First() == Tokens.FontFamily
                && !Typography.ChainFor(PlatformKind.MacOS).Any(f => f.Contains("Mincho") || f.Contains("Gothic")));
            Check("色值解析与非法输入拒绝", Argb.FromHex("#9F67D2").ToHex() == "#9F67D2" && Throws<FormatException>(() => Tokens.Parse("ZZZZZZ")));
        }

        private static bool Throws<T>(Action a) where T : Exception
        {
            try { a(); return false; }
            catch (T) { return true; }
            catch { return false; }
        }

        // ------------------------------------------------------------------ 组件规范

        private static void CheckComponents()
        {
            var surface = new Surface();
            var states = new[] { ControlState.Default, ControlState.Hover, ControlState.Pressed, ControlState.Disabled, ControlState.Loading, ControlState.Error };

            // 按钮：各状态绘制区域一致
            foreach (var variant in new[] { ButtonVariant.Primary, ButtonVariant.Secondary, ButtonVariant.Ghost, ButtonVariant.Danger, ButtonVariant.Contrast, ButtonVariant.Outline })
            {
                var btn = new Button(new ButtonOptions { Text = "确定", Icon = "check", Variant = variant });
                var rect = new Rect(0, 0, btn.PreferredWidth, btn.Height);
                var widths = new List<double>();
                foreach (var st in states)
                {
                    surface.Clear();
                    btn.SetState(st);
                    btn.Draw(surface, rect);
                    var fills = surface.Commands.Where(c => c.Kind == CommandKind.Fill || c.Kind == CommandKind.Stroke).ToList();
                    widths.Add(fills.Count == 0 ? 0 : fills.Max(c => c.Rect.W));
                }
                Check($"按钮 {variant} 六种状态几何不变", widths.Distinct().Count() == 1, "宽度集 " + string.Join(",", widths));
            }

            Check("按钮高度 32/36/28", new Button(new ButtonOptions { Text = "A" }).Height == 32
                && new Button(new ButtonOptions { Text = "A", Size = ButtonSize.Tall }).Height == 36
                && new Button(new ButtonOptions { Text = "A", Size = ButtonSize.Compact }).Height == 28);
            Check("纯图标按钮必须给出悬浮提示", Throws<ArgumentException>(() => new Button(new ButtonOptions { Icon = "plus" })));
            surface.Clear();
            var dash = new Button(new ButtonOptions { Text = "主操作", Variant = ButtonVariant.Primary });
            dash.Draw(surface, new Rect(0, 0, dash.PreferredWidth, dash.Height));
            Check("主按钮紫底（#8752B7）", surface.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill == Tokens.Parse(Tokens.Action)));

            // 分段切换：选中态只有白底 + 1px 描边
            surface.Clear();
            var segRect = new Rect(0, 0, 240, Segmented.Height);
            Segmented.Draw(surface, segRect, new[] { "编辑", "放映" }, 1, -1);
            var segFill = surface.Commands.Where(c => c.Kind == CommandKind.Fill).ToList();
            Check("分段控件浅灰底容器 + 选中白底", segFill.Count >= 2 && segFill[0].Fill == Tokens.Parse(Tokens.HoverNeutralAlt) && segFill[1].Fill == Argb.FromHex("#FFFFFF"));
            var segStroke = surface.Commands.Where(c => c.Kind == CommandKind.Stroke).ToList();
            Check("分段选中项 1px #E6E6E6 描边、无外围焦点光环", segStroke.Count == 1 && segStroke[0].Stroke == Tokens.Parse(Tokens.Border) && Math.Abs(segStroke[0].StrokeWidth - 1) < 1e-9);

            // 勾选框：选中为紫底白勾
            surface.Clear();
            Checkbox.Draw(surface, new Rect(0, 0, 200, 32), "启用动画", true, true, false);
            var checkFill = surface.Commands.FirstOrDefault(c => c.Kind == CommandKind.Fill);
            var checkIcon = surface.Commands.Where(c => c.Kind == CommandKind.Path && c.Stroke == Argb.WithAlpha(Argb.FromHex("#FFFFFF"), 1)).ToList();
            Check("勾选框紫底 + 白色勾", checkFill != null && checkFill.Fill == Tokens.Parse(Tokens.Action) && checkIcon.Count >= 1,
                "填充 " + (checkFill?.Fill.ToCss() ?? "无") + "；白勾段 " + checkIcon.Count);

            // 输入框错误态：红描边 + 占位提示
            surface.Clear();
            var tb = new TextBox { Placeholder = "请输入主色", Error = true };
            tb.Draw(surface, new Rect(0, 0, 200, 32), false, false);
            Check("输入框错误态 1px 红描边", surface.Commands.Any(c => c.Kind == CommandKind.Stroke && c.Stroke == Tokens.Parse(Tokens.StatusRed)));

            // 状态标签必须有文字且浅底
            surface.Clear();
            StatusTag.Draw(surface, new Rect(0, 0, 80, 20), "已完成", StatusKind.Done);
            Check("状态标签浅底深字 + 文字不依赖颜色", surface.Commands.Any(c => c.Kind == CommandKind.Text && c.Text == "已完成")
                && surface.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill != Tokens.Parse(Tokens.StatusGreen)));
            Check("状态标签空文字被拒绝", Throws<ArgumentException>(() => StatusTag.Draw(surface, new Rect(0, 0, 80, 20), "", StatusKind.Done)));

            // 弹窗：按钮右对齐、间距 8px、操作栏固定
            var dialog = new Dialog("保存更改", PlatformHints.UnsavedPrompt);
            dialog.Actions.Add(("取消", ButtonVariant.Secondary, "cancel"));
            dialog.Actions.Add(("保存", ButtonVariant.Primary, "save"));
            var viewport = new Rect(0, 0, 1024, 640);
            var rects = dialog.ActionRects(viewport);
            Check("弹窗按钮右对齐且间隔 8px", rects.Count == 2
                && Math.Abs(rects[1].Rect.Right - (dialog.Layout(viewport).Right - Tokens.Space6)) < 0.01
                && Math.Abs(rects[0].Rect.Right + Tokens.ButtonGap - rects[1].Rect.X) < 0.01);
            surface.Clear();
            dialog.Draw(surface, viewport);
            Check("普通确认弹窗不带黑色蒙版", dialog.DimBackdrop == false);
            var dimmed = new Dialog("确认", "阻断操作");
            dimmed.DimBackdrop = true;
            surface.Clear();
            dimmed.Draw(surface, viewport);
            Check("阻断型确认弹窗带半透明蒙版", surface.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill.A < 255 && c.Rect.W == viewport.W));

            // 提示浮窗
            surface.Clear();
            Toast.Draw(surface, new Rect(0, 0, 300, 40), "已保存");
            Check("提示浮窗深灰底白字", surface.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill == Tokens.Parse(Tokens.DarkSurface))
                && surface.Commands.Any(c => c.Kind == CommandKind.Text && c.Fill == Argb.FromHex("#FFFFFF")));

            // 图标
            Check("Lucide 图标集非空且视框 24", Icons.Names.Count >= 30 && Math.Abs(Icons.ViewBox - 24) < 1e-9);
            surface.Clear();
            surface.Icon("plus", new Rect(0, 0, 18, 18), Tokens.Parse(Tokens.TextCaption));
            var iconPaths = surface.Commands.Where(c => c.Kind == CommandKind.Path).ToList();
            Check("图标按 24 视框缩放绘制", iconPaths.Count >= 2
                && iconPaths.All(c => c.Stroke == Tokens.Parse(Tokens.TextCaption) && c.Points.All(p => p.X >= -0.01 && p.X <= 18.01)));
            Check("未收录图标直接报错", Throws<ArgumentException>(() => Icons.Paths("no-such-icon")));

            // 导航与图标按钮
            surface.Clear();
            IconButton.Draw(surface, new Rect(0, 0, 28, 28), "undo-2", true, false, "撤销");
            Check("图标按钮悬浮底色为中性浅灰", surface.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill == Tokens.Parse(Tokens.HoverNeutral)));

            // 图标操作登记表：每个纯图标按钮都有图标、无障碍名称与悬浮提示，尺寸在规范区间
            var catalogOk = IconCatalog.All.All(e => Icons.Has(e.Icon) && !string.IsNullOrEmpty(e.AccessibleName)
                && !string.IsNullOrEmpty(e.ToolTip) && IconCatalog.IsValidSize(e.Size));
            Check("图标操作登记表完整（图标/无障碍名称/提示/尺寸 14—20px）", catalogOk,
                string.Join(",", IconCatalog.All.Where(e => !Icons.Has(e.Icon) || !IconCatalog.IsValidSize(e.Size)).Select(e => e.Id)));
            Check("图标尺寸只允许 14/16/18/20", IconCatalog.All.All(e => e.Size == 14 || e.Size == 16 || e.Size == 18 || e.Size == 20));

            // 文本截断不溢出
            var longName = new string('演', 80);
            Check("长文本按容器截断", TextMeasure.Width(TextMeasure.Fit(longName, TextStyle.Body, 120), TextStyle.Body) <= 120);
            Check("正文按宽度折行", TextMeasure.Wrap("明亮的界面需要一致的间距与字号", TextStyle.Body, 80).Count > 1);
        }

        // ------------------------------------------------------------------ 页面走查

        private static void CheckPages()
        {
            var host = NewHost(PlatformKind.Windows);
            // 放映相关断言走可控时钟：翻页间隔保护与切换动画按“经过时间”判定，
            // 与真实时钟的毫秒抖动无关，结果可重复。
            host.ClockSource = new ManualClockSource(new VpProj.Play.Platform.ManualPlaybackClock());
            host.NewDeck();
            var page = host.Editor;
            var viewport = new Rect(0, 0, 1280, 800);
            var surface = new Surface();
            page.Build(surface, viewport);

            Check("编辑页有标题栏/菜单/功能区/缩略图/画布/设置窗格/状态栏", page.ClickableKeys().Any(k => k.StartsWith("tab:"))
                && page.ClickableKeys().Any(k => k.StartsWith("thumb:"))
                && page.ClickableKeys().Any(k => k == "canvas")
                && page.ClickableKeys().Any(k => k == "newSlide")
                && page.ClickableKeys().Any(k => k.StartsWith("status:")));
            Check("编辑页登记命中区 ≥ 20", page.ClickableKeys().Count >= 20, "实际 " + page.ClickableKeys().Count);

            var overlaps = FindTextOverlaps(surface);
            Check("编辑页文字无重叠（标签/控件/按钮文案互不覆盖）", overlaps.Count == 0,
                string.Join(" | ", overlaps.Take(3)));
            host.RequestClose();
            var dialogSurface = new Surface();
            page.Build(dialogSurface, viewport);
            Check("确认弹窗文字无重叠", FindTextOverlaps(dialogSurface).Count == 0, string.Join(" | ", FindTextOverlaps(dialogSurface).Take(2)));
            page.CloseDialogById("cancel");
            page.Build(new Surface(), viewport);

            // 滑块命中区不超出页面
            Check("所有命中区在视口内", page.Targets.All(t => t.Rect.X >= -1 && t.Rect.Y >= -1
                && t.Rect.Right <= viewport.W + 1 && t.Rect.Bottom <= viewport.H + 1),
                string.Join(",", page.Targets.Where(t => t.Rect.Bottom > viewport.H + 1 || t.Rect.Right > viewport.W + 1).Select(t => t.Key)));

            // 标题栏按钮位置随平台
            var mac = NewHost(PlatformKind.MacOS);
            mac.NewDeck();
            var macSurface = new Surface();
            mac.Editor.Build(macSurface, viewport);
            var winClose = page.Targets.FirstOrDefault(t => t.Key == "window.close");
            var macClose = mac.Editor.Targets.FirstOrDefault(t => t.Key == "window.close");
            Check("Windows 关闭按钮在右、macOS 在左", winClose != null && macClose != null
                && winClose.Rect.X > viewport.W / 2 && macClose.Rect.X < viewport.W / 2);

            // 新建页 + 缩略图选中
            Check("新建文稿含 1 页", page.Slides.Count == 1);
            page.Click("newSlide");
            page.Build(new Surface(), viewport);
            Check("新增幻灯片后缩略图 2 页且选中新页", page.Slides.Count == 2 && page.SelectedSlideIndex == 1);

            // 插入文本框并输入
            page.RunAction("insertText");
            Check("点「文本框」后进入待插入状态，尚未插入对象", page.PendingInsert == "insertText" && page.Slides[1].Objects.All(o => o.Kind != SlideObjectKind.TextBox));
            page.Build(new Surface(), viewport);
            var at = page.SlidePoint(0.3, 0.75);
            page.ClickCanvasAt(at.X, at.Y);
            page.Build(new Surface(), viewport);
            Check("插入文本框后对象选中", page.PendingInsert == null && page.SelectedObjectId.HasValue
                && page.Slides[1].Objects.Any(o => o.Id == page.SelectedObjectId.Value && o.Kind == SlideObjectKind.TextBox));
            page.ClickObject(page.SelectedObjectId.Value);
            page.Build(new Surface(), viewport);
            page.TypeText("VP Proj 演示");
            page.CommitTextForTest();
            page.Build(new Surface(), viewport);
            var obj = page.Slides[1].Objects.LastOrDefault();
            Check("文本经公共接口写入对象", obj != null && obj.PlainText == "VP Proj 演示", obj?.PlainText);

            // 缩放手柄：拖右下角一次提交，尺寸变大且左上原点不变
            page.SelectObject(obj.Id);
            page.Build(new Surface(), viewport);
            var beforeResize = page.Slides[1].Objects.First(o => o.Id == obj.Id).Bounds;
            Check("选中对象后登记八个缩放手柄（四角 + 四边）", page.ClickableKeys().Count(k => k.StartsWith("resize:")) == 8,
                string.Join(",", page.ClickableKeys().Where(k => k.StartsWith("resize:"))));
            page.DragHandle("resize:se", 60, 40, 500);
            page.Build(new Surface(), viewport);
            var afterResize = page.Slides[1].Objects.First(o => o.Id == obj.Id).Bounds;
            Check("拖动手柄改变对象尺寸", afterResize.Cx > beforeResize.Cx && afterResize.Cy > beforeResize.Cy
                && afterResize.X == beforeResize.X && afterResize.Y == beforeResize.Y,
                beforeResize + " → " + afterResize);
            page.RunAction("undo");
            page.Build(new Surface(), viewport);
            Check("撤销恢复原尺寸", page.Slides[1].Objects.First(o => o.Id == obj.Id).Bounds.Equals(beforeResize));

            // 插入图片：按像素尺寸识别并等比放进版心
            var pngPath = Path.Combine(_outDir, "insert-image.png");
            WriteTestPng(pngPath, 64, 48);
            host.FileDialog = (action, suggested) => (pngPath, false);
            var objectsBeforeImage = page.Slides[1].Objects.Count;
            page.InsertPictureFromFile();
            page.Build(new Surface(), viewport);
            var picture = page.Slides[1].Objects.LastOrDefault();
            Check("插入图片生成图片对象", page.Slides[1].Objects.Count == objectsBeforeImage + 1
                && picture != null && picture.Kind == SlideObjectKind.Picture, picture?.MediaPartName);
            Check("图片按版心等比缩放", picture != null && picture.PixelCx == 64 && picture.PixelCy == 48
                && Math.Abs((double)picture.Bounds.Cx / picture.Bounds.Cy - 64.0 / 48) < 0.01,
                picture == null ? "无" : picture.Bounds.ToString());

            // 双击进入文本编辑（单击只选中）。图片盖在文本框上面时点到的是图片（最上层优先），先把图片置于底层。
            page.SelectObject(picture.Id);
            page.RunAction("order:back");
            page.Build(new Surface(), viewport);
            page.SelectObject(null);
            Check("单击/双击语义：双击进入文本编辑", page.DoubleClickObject(obj.Id, 1000) && page.IsTextEditing);
            page.CommitTextEditing();
            page.Build(new Surface(), viewport);
            Check("文本编辑提交后退出编辑态", !page.IsTextEditing);

            // 输入法组合串（中文整串上屏）
            page.DoubleClickObject(obj.Id, 2000);
            page.CommitComposition("演示");
            page.CommitTextEditing();
            page.Build(new Surface(), viewport);
            Check("输入法组合串整串写入",
                page.Slides[1].Objects.Any(o => o.Id == obj.Id && o.PlainText.Contains("演示")),
                page.Slides[1].Objects.First(o => o.Id == obj.Id).PlainText);

            // 拖动对象：位移一次提交
            page.SelectObject(obj.Id);
            var before = page.Slides[1].Objects.First(o => o.Id == obj.Id).Bounds;
            page.DragSelectedObject(40, 20, 3000);
            page.Build(new Surface(), viewport);
            var after = page.Slides[1].Objects.First(o => o.Id == obj.Id).Bounds;
            Check("拖动对象写入新的位置", after.X != before.X || after.Y != before.Y,
                before + " → " + after);

            // 撤销回到空文本
            page.RunAction("undo");
            page.Build(new Surface(), viewport);
            Check("撤销后文本回退", page.Slides[1].Objects.Last().PlainText != "VP Proj 演示");

            // 版式与切换
            page.RunAction("transition:fade");
            page.Build(new Surface(), viewport);
            Check("设置切换效果经公共接口生效", page.Slides[1].Transition == "fade");

            page.Click("layoutCombo");
            page.Build(new Surface(), viewport);
            Check("版式下拉展开后有 4 个选项", page.ClickableKeys().Count(k => k.StartsWith("layoutOpt:")) == 4);
            page.Click("layoutOpt:3");
            page.Build(new Surface(), viewport);
            Check("切换到空白版式", page.Slides[1].Layout == SlideLayoutKind.Blank);

            // 主题：非法色值被拒
            page.Click("applyTheme");
            page.Click("accentInput");
            page.Build(new Surface(), viewport);
            page.ReplaceTextOnFocus("ZZZZZZ");
            page.RunAction("applyTheme");
            page.Build(new Surface(), viewport);
            Check("非法主题色不改变主题", page.Slides.Count > 0 && page.Editor.Deck.Theme.Accent1 == "9F67D2");

            // 页面布局：窄屏时设置窗格与缩略图仍不重叠
            var narrow = new Rect(0, 0, 1024, 700);
            page.Build(new Surface(), narrow);
            Check("1024×700 下命中区仍在视口内", page.Targets.All(t => t.Rect.Right <= narrow.W + 1 && t.Rect.Bottom <= narrow.H + 1));


            // 放映：新建一份 2 页文稿（页数、切换、选中页都是已知值），再验证翻页语义
            host.NewDeck();
            page.Build(new Surface(), viewport);
            page.Click("newSlide");
            page.Build(new Surface(), viewport);
            // 给第 2 页设淡出：翻过去要能看到切换动画，与 PowerPoint 默认“无切换”相区分。
            page.RunAction("transition:fade");
            page.Build(new Surface(), viewport);
            page.SelectSlide(0);
            page.Build(new Surface(), viewport);
            host.StartPresenting(0);
            var player = host.Player;
            Check("放映页启动并校验契约", player != null && player.Index == 0 && player.SlideCount == 2);
            player.Build(new Surface(), viewport);
            // 每次操作后推进一帧：翻页间隔保护与切换动画都按“经过时间”判定。
            var fwd0 = player.Next();
            host.Tick(ShowSession.TransitionDurationMs);
            var clickForward = fwd0 && player.Index == 1;
            var back0 = player.Previous();
            host.Tick(ShowSession.TransitionDurationMs);
            var clickBack = back0 && player.Index == 0;
            Check("放映页右键翻页、左键回退", clickForward && clickBack);
            var anim = new Surface();
            player.GoTo(0);
            host.Tick(ShowSession.NavigationGuardMs);
            player.Next();
            player.Build(anim, viewport);
            Check("前进一页后进入过渡动画", player.Animating && player.Index == 1);
            player.Build(anim, viewport);
            Check("动画进行中重复绘制仍停留在过渡帧", player.Animating);
            host.Tick(ShowSession.TransitionDurationMs);
            Check("过渡计时走完后动画结束", !player.Animating);
            player.Build(anim, viewport);
            Check("过渡结束后停在当前页", player.Index == 1);
            player.SkipAnimation();
            var playerSurface = new Surface();
            player.Build(playerSurface, viewport);

            var playerOverlaps = FindTextOverlaps(playerSurface).ToList();
            Check("放映页文字无重叠（演讲者视图与页码）", playerOverlaps.Count == 0, string.Join(" | ", playerOverlaps.Take(2)));
            // 放映快捷键：翻页键、首末页、演讲者视图与控制条开关。
            // 规则：上一次翻页后推进一帧再按键（间隔保护按经过时间判定），断言后再推进一帧结束动画。
            player.GoTo(0);
            player.SkipAnimation();
            host.Tick(ShowSession.NavigationGuardMs);
            var h1 = player.Handle(InputEvent.KeyPress("ArrowRight"));
            Check("→ 键翻到下一页", player.Index == 1);
            host.Tick(ShowSession.TransitionDurationMs);
            player.Handle(InputEvent.KeyPress("ArrowLeft"));
            Check("← 键翻回上一页", player.Index == 0);
            host.Tick(ShowSession.TransitionDurationMs);
            player.Handle(InputEvent.KeyPress("End"));
            Check("End 跳到末页", player.Index == player.SlideCount - 1);
            host.Tick(ShowSession.TransitionDurationMs);
            player.Handle(InputEvent.KeyPress("Home"));
            Check("Home 跳到首页", player.Index == 0);
            player.SkipAnimation();
            // 观众画面只有幻灯片：没有页码、备注等演讲者信息；S / Q 不在键位内，按了不退出也不改变画面。
            var audienceLines = CountPresenterLines(playerSurface);
            player.Handle(InputEvent.KeyPress("s"));
            player.Handle(InputEvent.KeyPress("q"));
            var afterS = new Surface();
            player.Build(afterS, viewport);
            Check("观众画面不带演讲者信息，S / Q 键不改变画面也不退出",
                audienceLines == 0 && CountPresenterLines(afterS) == 0 && !player.ExitRequested && player.Index == 0,
                "行数=" + audienceLines + "/" + CountPresenterLines(afterS));
            // N / P 与 PowerPoint 一致：下一张 / 上一张。
            host.Tick(ShowSession.NavigationGuardMs);
            player.Handle(InputEvent.KeyPress("n"));
            var nOk = player.Index == 1;
            host.Tick(ShowSession.TransitionDurationMs);
            player.Handle(InputEvent.KeyPress("p"));
            Check("N 键下一张、P 键上一张", nOk && player.Index == 0, "index=" + player.Index);
            host.Tick(ShowSession.TransitionDurationMs);
            player.SkipAnimation();
            // 控制条：平时隐藏，鼠标移动时出现。
            var controlsOff = new Surface();
            player.Build(controlsOff, viewport);
            player.Handle(InputEvent.Move(640, 400));
            player.Handle(InputEvent.Move(660, 420));
            var controlsOn = new Surface();
            player.Build(controlsOn, viewport);
            Check("移动鼠标后出现播放控制条", player.ClickableKeys().Any(k => k.StartsWith("controls:")),
                string.Join(",", player.ClickableKeys()));
            player.Handle(InputEvent.KeyPress("Escape"));
            Check("Esc 退出放映请求", player.ExitRequested);
            host.StopPresenting();
            Check("退出放映回到编辑页", !host.InPresentation && host.Current == host.Editor);
            Check("退出放映后窗口恢复窗口模式", host.WindowMode == WindowMode.Windowed);
            Check("退出放映后回到放映起点页", page.SelectedSlideIndex == 0);
            // 放映期间进入全屏模式，且投影是快照：放映中编辑不会改变投影
            var revisionBeforePresent = host.Editor.Editor.Deck.Revision;
            host.StartPresenting(1);
            Check("放映时切换到全屏模式", host.WindowMode == WindowMode.FullScreen && host.Player.Index == 1);
            var viewRevision = host.Player.Deck.Revision;
            host.Editor.RunAction("newSlide");
            Check("放映期间编辑不影响本次放映视图", host.Player.Deck.Revision == viewRevision
                && host.Player.Deck.Slides.Count == 2 && host.Editor.Editor.Deck.Revision != revisionBeforePresent);
            host.StopPresenting();
            Check("停止放映后回到播放起点页", page.SelectedSlideIndex == 1);



            // 装配层的页面切换与快捷键路由：同一事件分发给当前页面
            host.StartPresenting(0);
            Check("装配层按页面分发事件", host.Dispatch(InputEvent.KeyPress("ArrowRight")) && host.Player.Index == 1);
            host.StopPresenting();
            // 退出放映后编辑页停在放映结束的那一页（第 2 页），PageDown 再往后一页。
            var landed = host.Editor.SelectedSlideIndex;
            Check("关闭放映后事件回到编辑页", landed == 1 && host.Dispatch(InputEvent.KeyPress("PageDown"))
                && host.Editor.SelectedSlideIndex == Math.Min(2, host.Editor.Slides.Count - 1),
                "landed=" + landed + " now=" + host.Editor.SelectedSlideIndex);

            // 未保存关闭确认
            host.RequestClose();
            Check("有未保存更改时弹确认框", host.Editor.HasDialog);
            host.Editor.CloseDialogById("discard");
            Check("放弃保存后允许关闭", host.CloseConfirmed);

            CheckOpenConfirmsUnsavedChanges();
            CheckNewDeckConfirmsUnsavedChanges();
            CheckSelectAllInTextBox();
            CheckPasteClipboardImage();
            CheckHiddenSlidesAndBackground();
            CheckRotationAndFreeform();
            CheckPdfExportAndPrint();
            CheckChartDrawing();
            CheckTableEditing();
            CheckTextRunFormatting();
            CheckHoverDoesNotTriggerButtons();
            CheckDragBeyondObjectCommits();
            CheckSaveCancelKeepsText();
            CheckCanvasClickKeepsTypedText();
            CheckSwitchSlideKeepsTypedText();
            CheckFormatAppliesToSelectAll();
        }

        /// <summary>编辑文字时点别的缩略图切页：编辑结束，刚输入的内容必须留在原来那一页。</summary>
        private static void CheckSwitchSlideKeepsTypedText()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800));
            page.Click("newSlide");
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            page.SelectSlide(0);
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("切页之前输入的标题");
            page.SelectSlide(1);
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            var text = string.Concat(ObjectParagraphs(page, title).Select(p => p.Text));
            Check("切到其他页后上一页保留了编辑中的文字", page.SelectedSlideIndex == 1 && text == "切页之前输入的标题", "text=" + text);
        }

        /// <summary>Ctrl+A 全选后按加粗：选中的每一段都要变粗，而不只是光标所在段。</summary>
        private static void CheckFormatAppliesToSelectAll()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800));
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("第一段");
            page.Handle(InputEvent.KeyPress("Enter", false, false));
            page.TypeText("第二段");
            page.Handle(InputEvent.KeyPress("a", true, false));
            page.Handle(InputEvent.KeyPress("b", true, false));
            page.CommitTextEditing();
            var paras = ObjectParagraphs(page, title).ToList();
            Check("全选后加粗作用于所有选中段落", paras.Count == 2 && paras.All(p => p.Bold), paras.Count + " paras, bold=" + string.Join(",", paras.Select(p => p.Bold)));
        }

        /// <summary>未命名文稿编辑文字时按 Ctrl+S 会先弹“另存为”：取消后正在编辑的文字必须还在文稿里，且仍是未保存状态。</summary>
        private static void CheckSaveCancelKeepsText()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800), out var host);
            host.FileDialog = (kind, suggested) => ("", true);
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("取消保存也不能丢的标题");
            page.Handle(InputEvent.KeyPress("s", true));
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            var text = string.Concat(ObjectParagraphs(page, title).Select(p => p.Text));
            Check("另存为取消后文稿里仍有编辑中的文字", text == "取消保存也不能丢的标题", "text=" + text);
            Check("另存为取消后仍处于文字编辑状态", page.IsTextEditing);
            Check("另存为取消后仍标记为有未保存更改", page.HasPendingEdits);
            page.CommitTextEditing();
            Check("提交编辑后文稿文字不变", string.Concat(ObjectParagraphs(page, title).Select(p => p.Text)) == "取消保存也不能丢的标题");
        }

        /// <summary>编辑文字时点击画布空白处：结束编辑，但刚输入的内容必须保留在文稿里。</summary>
        private static void CheckCanvasClickKeepsTypedText()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800));
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("点空白之前输入的标题");
            var canvas = page.Targets.First(t => t.Key == "canvas").Rect;
            page.Handle(InputEvent.Down(canvas.X + 8, canvas.Bottom - 8));
            page.Handle(InputEvent.Up(canvas.X + 8, canvas.Bottom - 8));
            var text = string.Concat(ObjectParagraphs(page, title).Select(p => p.Text));
            Check("点画布空白处后已结束编辑且文字保留", !page.IsTextEditing && text == "点空白之前输入的标题", "text=" + text);
        }

        /// <summary>鼠标只是经过功能区按钮时不得执行命令：此前命中区对 PointerMove 也调用回调，掠过「矩形」就会插入形状。</summary>
        private static void CheckHoverDoesNotTriggerButtons()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800));
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            var rect = page.RibbonTargets().First(t => t.Key == "insertRect").Rect;
            var before = page.Slides[0].Objects.Count;
            var cx = rect.X + rect.W / 2; var cy = rect.Y + rect.H / 2;
            page.Handle(InputEvent.Move(cx, cy));
            page.Handle(InputEvent.Move(cx + 1, cy));
            Check("鼠标经过功能区按钮不执行命令", page.PendingInsert == null && page.Slides[0].Objects.Count == before, "pending=" + page.PendingInsert);
            page.Handle(InputEvent.Down(cx, cy));
            page.Handle(InputEvent.Up(cx, cy));
            Check("点击功能区按钮执行一次命令", page.PendingInsert == "insertRect" && page.Slides[0].Objects.Count == before, "pending=" + page.PendingInsert);
            page.Handle(InputEvent.KeyPress("Escape"));
            Check("Esc 取消待插入状态", page.PendingInsert == null, "pending=" + page.PendingInsert);
            page.Handle(InputEvent.Down(cx, cy));
            page.Handle(InputEvent.Up(cx - rect.W * 3, cy + 200));
            Check("按下后移出按钮再抬起不执行命令", page.PendingInsert == null && page.Slides[0].Objects.Count == before, "pending=" + page.PendingInsert);
        }

        /// <summary>拖动对象时指针移出对象范围后抬起，拖动仍要提交：此前抬起事件按光标位置重新命中，落到别的区域，拖动丢失。</summary>
        private static void CheckDragBeyondObjectCommits()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800));
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            var r = page.RibbonTargets().First(t => t.Key == "insertRect").Rect;
            page.Handle(InputEvent.Down(r.X + r.W / 2, r.Y + r.H / 2));
            page.Handle(InputEvent.Up(r.X + r.W / 2, r.Y + r.H / 2));
            var spot = page.SlidePoint(0.05, 0.05);
            page.ClickCanvasAt(spot.X, spot.Y);
            var shape = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Shape);
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));   // 插入后重建命中层，新对象才有命中区
            var box = page.ObjectRect(shape.Id);
            var x0 = box.X + box.W / 2; var y0 = box.Y + box.H / 2;
            var x1 = box.Right + box.W; var y1 = box.Bottom + box.H;
            page.Handle(InputEvent.Down(x0, y0));
            page.Handle(InputEvent.Move(x1, y1));
            page.Handle(InputEvent.Up(x1, y1));
            var moved = page.ObjectRect(shape.Id);
            Check("拖出对象范围后抬起仍提交拖动", Math.Abs(moved.X - box.X) > box.W / 2 && Math.Abs(moved.Y - box.Y) > box.H / 2,
                "dx=" + (moved.X - box.X).ToString("0") + " dy=" + (moved.Y - box.Y).ToString("0"));
        }

        /// <summary>新建文稿：有未保存更改时先确认；取消保留内容，选“不保存”后变成一页空白标题稿。</summary>
        private static void CheckNewDeckConfirmsUnsavedChanges()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800), out var host);
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("会被丢弃的标题");
            page.CommitTextForTest();
            page.RunAction("newSlide");

            page.Handle(InputEvent.KeyPress("n", true));
            Check("有未保存更改时新建先弹确认框", page.HasDialog, "dialog=" + page.HasDialog);
            // 鼠标经过对话框按钮不得触发：掠过“不保存”就把文稿丢掉是最危险的误操作。
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            var discard = page.Targets.First(t => t.Key == "dialog:discard").Rect;
            page.Handle(InputEvent.Move(discard.X + discard.W / 2, discard.Y + discard.H / 2));
            page.Handle(InputEvent.Move(discard.X + discard.W / 2 + 1, discard.Y + discard.H / 2));
            Check("鼠标经过“不保存”按钮不关闭对话框", page.HasDialog && page.Slides.Count == 2);
            page.CloseDialogById("cancel");
            Check("选“取消”后内容和页数都不变", !page.HasDialog && page.Slides.Count == 2
                && ObjectParagraphs(page, title)[0].Text == "会被丢弃的标题", "slides=" + page.Slides.Count);

            page.Handle(InputEvent.KeyPress("n", true));
            Check("再次新建仍先确认", page.HasDialog);
            page.CloseDialogById("discard");
            Check("选“不保存”后变成一页空白标题稿", !page.HasDialog && page.Slides.Count == 1
                && page.Slides[0].Objects.All(o => o.Paragraphs.Count == 0 || o.Paragraphs.All(p => string.IsNullOrEmpty(p.Text)))
                && !host.HasUnsavedChanges, "slides=" + page.Slides.Count);
            page.Handle(InputEvent.KeyPress("m", true));
            Check("Ctrl+M 仍是新建幻灯片", page.Slides.Count == 2, "slides=" + page.Slides.Count);
        }

        /// <summary>编辑文字时 Ctrl+A 全选当前文本框：输入会替换选中内容，退格会清空。</summary>
        /// <summary>粘贴系统剪贴板里的图片：PNG 原样插入，位图转成 PNG 插入；没有图片也没有文字时才提示没有可粘贴的内容。</summary>
        private static void CheckPasteClipboardImage()
        {
            var oldProbe = SystemClipboard.ImageProbe; var oldReader = SystemClipboard.ImageReader;
            var oldTextReader = SystemClipboard.Reader; var oldDecoder = SlideImages.SystemDecoder;
            try
            {
                var pixels = new byte[6 * 4 * 4];
                for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 30; pixels[i + 1] = 120; pixels[i + 2] = 220; pixels[i + 3] = 255; }
                var png = PngEncoder.Encode(new ImageBitmap(6, 4, pixels));
                Check("PNG 编码结果能被本软件的解码器读回（尺寸与像素一致）",
                    png != null && SlideImages.Get(png) is ImageBitmap back && back.Width == 6 && back.Height == 4
                    && back.Bgra[0] == 30 && back.Bgra[1] == 120 && back.Bgra[2] == 220 && back.Bgra[3] == 255, png == null ? "null" : png.Length.ToString());

                var page = NewDeckPage(new Rect(0, 0, 1280, 800));
                SystemClipboard.Reader = () => string.Empty;
                byte[] clip = null;
                SystemClipboard.ImageProbe = () => clip != null;
                SystemClipboard.ImageReader = () => clip;

                var before = page.Slides[0].Objects.Count;
                page.Handle(InputEvent.KeyPress("v", true));
                Check("剪贴板里既没有文字也没有图片时粘贴不改动页面", page.Slides[0].Objects.Count == before);

                clip = png;
                page.Handle(InputEvent.KeyPress("v", true));
                var pic = page.Slides[0].Objects.LastOrDefault();
                Check("剪贴板里是 PNG 图片时 Ctrl+V 插入一张图片并选中",
                    page.Slides[0].Objects.Count == before + 1 && pic != null && pic.Kind == SlideObjectKind.Picture
                    && pic.PixelCx == 6 && pic.PixelCy == 4 && pic.MediaPartName != null && pic.MediaPartName.EndsWith(".png", StringComparison.OrdinalIgnoreCase),
                    pic == null ? "无" : pic.Kind + " " + pic.MediaPartName);
                Check("粘贴的图片字节就是剪贴板里的那一份", pic != null && page.Media().TryGetValue(pic.MediaPartName, out var stored) && stored.SequenceEqual(png));

                // 位图（截图工具给的格式）：2×2、24 位、自下而上。存进文稿前转成 PNG。
                var bmp = new byte[54 + 16];
                bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
                BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2); BitConverter.GetBytes(54).CopyTo(bmp, 10);
                BitConverter.GetBytes(40).CopyTo(bmp, 14); BitConverter.GetBytes(2).CopyTo(bmp, 18); BitConverter.GetBytes(2).CopyTo(bmp, 22);
                bmp[26] = 1; bmp[28] = 24;
                SlideImages.SystemDecoder = bytes => bytes.Length > 2 && bytes[0] == 'B' ? new ImageBitmap(2, 2, new byte[] { 1, 2, 3, 0, 4, 5, 6, 0, 7, 8, 9, 0, 10, 11, 12, 0 }) : null;
                clip = bmp;
                page.Handle(InputEvent.KeyPress("v", true));
                var pic2 = page.Slides[0].Objects.LastOrDefault();
                byte[] stored2 = null;
                Check("剪贴板里是位图时转成 PNG 插入（没有透明度信息的位图按不透明处理）",
                    page.Slides[0].Objects.Count == before + 2 && pic2 != null && pic2.Kind == SlideObjectKind.Picture
                    && pic2.MediaPartName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && pic2.PixelCx == 2 && pic2.PixelCy == 2
                    && page.Media().TryGetValue(pic2.MediaPartName, out stored2) && SlideImages.Get(stored2) is ImageBitmap decoded
                    && decoded.Bgra[0] == 1 && decoded.Bgra[3] == 255 && decoded.Bgra[12] == 10,
                    pic2 == null ? "无" : pic2.MediaPartName);

                // 正在编辑文字时粘贴图片：结束文字编辑，图片贴到页面上。
                var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
                page.BeginTextEdit(title);   // 铺满画布的图片盖住了标题，直接进入它的文字编辑
                page.TypeText("标题");
                clip = png;
                page.Handle(InputEvent.KeyPress("v", true));
                Check("编辑文字时粘贴图片：文字保留、退出文字编辑、多出一张图片",
                    !page.IsTextEditing && page.Slides[0].Objects.Count == before + 3
                    && page.Slides[0].Objects.First(o => o.Id == title).PlainText == "标题",
                    "editing=" + page.IsTextEditing + " count=" + page.Slides[0].Objects.Count + " text=[" + page.Slides[0].Objects.First(o => o.Id == title).PlainText + "]");

                // 剪贴板里有文字时以文字为准（例如表格软件复制单元格会同时给文字和图片）。
                SystemClipboard.Reader = () => "外部文字";
                page.Handle(InputEvent.KeyPress("Escape"));
                page.Handle(InputEvent.KeyPress("Escape"));
                var count = page.Slides[0].Objects.Count;
                page.Handle(InputEvent.KeyPress("v", true));
                Check("剪贴板里同时有文字和图片时贴文字", page.Slides[0].Objects.Count(o => o.Kind == SlideObjectKind.Picture) == 3
                    && page.Slides[0].Objects.Any(o => o.PlainText.Contains("外部文字")), "count " + count + "→" + page.Slides[0].Objects.Count);
            }
            finally
            {
                SystemClipboard.ImageProbe = oldProbe; SystemClipboard.ImageReader = oldReader;
                SystemClipboard.Reader = oldTextReader; SlideImages.SystemDecoder = oldDecoder;
            }
        }

        /// <summary>隐藏页放映时跳过、退出后回到对应的那一张；背景颜色命令改变页面底色并可撤销。</summary>
        private static void CheckTextRunFormatting()
        {
            var viewport = new Rect(0, 0, 1280, 800);
            var page = NewDeckPage(viewport);
            var id = page.Slides[0].Objects.Last(o => o.IsTextBearing).Id;
            TextParagraph P(int i) => page.Slides[0].Objects.First(o => o.Id == id).Paragraphs[i];
            string Sig(TextParagraph p) => string.Concat(TextRuns.Resolve(p).Select(f => ((f.Bold ? 1 : 0) | (f.Italic ? 2 : 0) | (f.Underline ? 4 : 0) | (f.Strike ? 8 : 0)).ToString("x")));

            page.Build(new Surface(), viewport);
            Check("功能区：字体框、删除线、行距三个入口都在", page.ClickableKeys().Contains("fontCombo") && page.ClickableKeys().Contains("format:strike")
                && page.ClickableKeys().Contains("lineSpacing"), string.Join(",", page.ClickableKeys().Where(k => k.StartsWith("format:"))));

            page.BeginTextEdit(id);
            page.TypeText("Hello World");
            page.SetCaret(0, 0); page.SetCaret(0, 5, true);
            page.RunAction("format:strike");
            Check("选中文字：只给选中的“Hello”加删除线，其余字不变，选区还在", Sig(P(0)) == "88888000000" && page.IsTextEditing && page.CaretPosition == (0, 5), Sig(P(0)));
            page.RunAction("format:italic");
            Check("选中文字：再点倾斜，仍只作用于选中的字", Sig(P(0)) == "aaaaa000000", Sig(P(0)));
            page.RunAction("format:italic");
            Check("选中文字：再点一次取消倾斜（按下态取选区第一个字）", Sig(P(0)) == "88888000000", Sig(P(0)));
            page.RunAction("format:grow");
            var sizes = TextRuns.Resolve(P(0));
            Check("选中文字：增大字号只改选中的字", sizes[0].SizePt > 0 && sizes[4].SizePt == sizes[0].SizePt && sizes[5].SizePt == 0, sizes[0].SizePt + "/" + sizes[5].SizePt);
            page.RunAction("format:font:没有装的字体");
            Check("选中文字：设字体只改选中的字；这台电脑没装时照样记下并提示用默认字体显示",
                TextRuns.Resolve(P(0))[0].Font == "没有装的字体" && TextRuns.Resolve(P(0))[5].Font == null && page.LastMessage.Contains("没有装"), page.LastMessage);

            // 画出来：一行切成两小段，小字号的那段往下挪到同一条基线；删除线画在“Hello”上。
            var surface = new Surface();
            page.Build(surface, viewport);
            var hello = surface.Commands.FirstOrDefault(c => c.Kind == CommandKind.Text && c.Text == "Hello");
            var world = surface.Commands.FirstOrDefault(c => c.Kind == CommandKind.Text && c.Text == " World");
            Check("混排绘制：大字与小字各画一段，小字下移对齐基线", hello != null && world != null && hello.Style.Size > world.Style.Size && world.Rect.Y > hello.Rect.Y
                && Math.Abs((hello.Rect.Y + hello.Style.Size * 0.88) - (world.Rect.Y + world.Style.Size * 0.88)) < hello.Style.Size * 0.25,
                hello == null || world == null ? "缺" : hello.Rect.Y.ToString("0.#") + "/" + world.Rect.Y.ToString("0.#"));
            var strikeBar = hello == null ? null : surface.Commands.FirstOrDefault(c => c.Kind == CommandKind.Fill && c.Rect.H <= Math.Max(1.01, hello.Style.Size * 0.07)
                && Math.Abs(c.Rect.X - hello.Rect.X) < 0.01 && c.Rect.Y > hello.Rect.Y + hello.Style.Size * 0.3 && c.Rect.Y < hello.Rect.Y + hello.Style.Size * 0.95 && c.Rect.W > hello.Style.Size);
            Check("混排绘制：删除线画在字的中部，只盖住“Hello”", strikeBar != null && world != null && strikeBar.Rect.Right <= world.Rect.X + 0.5, strikeBar == null ? "无" : strikeBar.Rect.W.ToString("0.#"));

            // 在带格式的字中间键入、回车拆段、退格并段。
            page.SetCaret(0, 3);
            page.TypeText("XY");
            Check("选中文字：在删除线的字中间键入，新字也带删除线", P(0).Text == "HelXYlo World" && Sig(P(0)) == "8888888000000", Sig(P(0)));
            page.SetCaret(0, 5);
            page.Handle(InputEvent.KeyPress("Enter"));
            Check("选中文字：回车拆成两段，各带自己的格式", P(0).Text == "HelXY" && P(1).Text == "lo World" && Sig(P(0)) == "88888" && Sig(P(1)) == "88000000", Sig(P(0)) + "/" + Sig(P(1)));
            page.Handle(InputEvent.KeyPress("Backspace"));
            Check("选中文字：退格并回一段，格式原样", P(0).Text == "HelXYlo World" && Sig(P(0)) == "8888888000000", Sig(P(0)));

            // 行距：作用于光标所在段；行高按倍数放大。
            page.SetCaret(0, 13);
            page.Handle(InputEvent.KeyPress("Enter"));
            page.TypeText("第二段");
            var s1 = new Surface(); page.Build(s1, viewport);
            double TopOf(Surface s, string text) => s.Commands.First(c => c.Kind == CommandKind.Text && c.Text == text).Rect.Y;
            var gapBefore = TopOf(s1, "第二段") - TopOf(s1, " World");
            page.RunAction("format:spacing:2");
            var s2 = new Surface(); page.Build(s2, viewport);
            var gapAfter = TopOf(s2, "第二段") - TopOf(s2, " World");
            Check("行距：设为 2 倍只改光标所在段，这一段的行高翻倍", P(1).LineSpacing == 2 && P(0).LineSpacing == 0 && gapAfter > gapBefore + 4, gapBefore.ToString("0.#") + " → " + gapAfter.ToString("0.#"));
            page.Click("lineSpacing");
            page.Build(new Surface(), viewport);
            Check("行距：下拉菜单列出 6 档倍数", page.ClickableKeys().Count(k => k.Contains("spacing:")) == 6, string.Join(",", page.ClickableKeys().Where(k => k.Contains("spacing:"))));
            page.Handle(InputEvent.KeyPress("Escape"));

            // 不在编辑：对整个对象设格式，原有的局部格式保留。
            page.CommitTextEditing();
            page.RunAction("format:bold");
            Check("对象级：选中对象点加粗，所有字都加粗，局部的删除线还在", Sig(P(0)) == "9999999111111" && Sig(P(1)) == "111", Sig(P(0)) + "/" + Sig(P(1)));
            page.RunAction("undo");
            Check("撤销：回到加粗之前", Sig(P(0)) == "8888888000000", Sig(P(0)));

            // 字体：系统里装着的 TrueType 字体能按名字取到，画出来的字宽用的是它自己的度量。
            page.Click("fontCombo");
            page.Build(new Surface(), viewport);
            Check("字体：下拉菜单第一项是“主题字体”", page.ClickableKeys().Any(k => k.EndsWith("font:")), string.Join(",", page.ClickableKeys().Where(k => k.Contains("font:"))));
            page.Handle(InputEvent.KeyPress("Escape"));
            if (FontBook.IsInstalled("Arial"))
            {
                page.RunAction("format:font:Arial");
                var s3 = new Surface(); page.Build(s3, viewport);
                var arial = s3.Commands.FirstOrDefault(c => c.Kind == CommandKind.Text && c.Text == "HelXYlo");
                Check("字体：设为 Arial 后画字指令带上字体名，字宽按 Arial 的度量（与默认字体不同）",
                    arial != null && arial.Style.Family == "Arial" && FontBook.Find("Arial") != null
                    && Math.Abs(TextMeasure.Width("HelXYlo", arial.Style) - TextMeasure.Width("HelXYlo", arial.Style.WithFamily(null))) > 0.01
                    && P(0).Font == "Arial", arial == null ? "无" : arial.Style.Family);
                var img1 = new Rasterizer(1280, 800, 1); img1.Render(s3);
                var s4 = new Surface(); page.RunAction("format:font:"); page.Build(s4, viewport);
                var img2 = new Rasterizer(1280, 800, 1); img2.Render(s4);
                Check("字体：换回主题字体后画面确实变了（两种字体的字形不同）", !img1.ToPng().SequenceEqual(img2.ToPng()) && P(0).Font == null, "画面相同");
            }
            else Check("字体：本机没有 Arial，跳过按名取字体的检查（没装的字体用默认字体显示）", FontBook.Find("Arial") == null);
            if (FontBook.IsInstalled("SimSun"))
                Check("字体：中文名与英文名都能找到同一个字体（宋体 / SimSun）", FontBook.IsInstalled("宋体") && FontBook.Find("宋体") != null && FontBook.Find("宋体").Has('字'));
        }

        private static void CheckTableEditing()
        {
            var viewport = new Rect(0, 0, 1280, 800);
            var page = NewDeckPage(viewport);
            page.RunAction("insertTable");
            page.Build(new Surface(), viewport);
            Check("插入表格：点“表格”弹出行列选择网格（8 行 10 列）", page.ClickableKeys().Count(k => k.StartsWith("tgrid:")) == 80, page.ClickableKeys().Count(k => k.StartsWith("tgrid:")).ToString());
            page.Click("tgrid:1:2");
            page.Build(new Surface(), viewport);
            var id = page.SelectedObjectId ?? Guid.Empty;
            SlideObject Table() => page.Slides[0].Objects.FirstOrDefault(o => o.Id == id);
            Check("插入表格：在网格里点第 2 行第 3 列，插入 2 行 3 列的表格并选中", Table() != null && Table().Kind == SlideObjectKind.Table
                && Table().Table.Rows.Count == 2 && Table().Table.ColumnWidths.Count == 3 && !page.ClickableKeys().Any(k => k.StartsWith("tgrid:")), page.LastMessage);

            // 双击单元格进入编辑；Tab 换格；最后一格 Tab 加一行。
            var c01 = page.TableCellRect(id, 0, 1);
            var down = InputEvent.Down(c01.X + c01.W / 2, c01.Y + c01.H / 2); down.IsDoubleClick = true;
            page.Handle(down);
            page.Handle(InputEvent.Up(c01.X + c01.W / 2, c01.Y + c01.H / 2));
            Check("表格：双击单元格进入该格的文字编辑", page.IsTextEditing && page.EditingCell == (0, 1), page.EditingCell.ToString());
            page.TypeText("地区");
            page.Handle(InputEvent.KeyPress("Tab"));
            Check("表格：Tab 移到下一格，上一格的文字已写入", page.EditingCell == (0, 2) && Table().Table.Rows[0].Cells[1].Paragraphs.Count == 1
                && Table().Table.Rows[0].Cells[1].Paragraphs[0].Text == "地区", page.EditingCell.ToString());
            page.TypeText("销量");
            var shiftTab = InputEvent.KeyPress("Tab"); shiftTab.Shift = true;
            page.Handle(shiftTab); page.Handle(shiftTab);
            Check("表格：Shift+Tab 往回移", page.EditingCell == (0, 0), page.EditingCell.ToString());
            page.TypeText("季度");
            for (var i = 0; i < 5; i++) page.Handle(InputEvent.KeyPress("Tab"));
            Check("表格：跨行换格到最后一格", page.EditingCell == (1, 2), page.EditingCell.ToString());
            var cyBefore = Table().Bounds.Cy;
            page.TypeText("末尾");
            page.Handle(InputEvent.KeyPress("Tab"));
            Check("表格：在最后一格按 Tab 自动加一行并进入新行第一格，表格框长高", page.EditingCell == (2, 0) && Table().Table.Rows.Count == 3 && Table().Bounds.Cy > cyBefore
                && Table().Table.Rows[1].Cells[2].Paragraphs[0].Text == "末尾", page.EditingCell + " " + Table().Table.Rows.Count);
            page.Handle(InputEvent.KeyPress("Escape"));
            Check("表格：Esc 退出单元格编辑回到表格选中态", !page.IsTextEditing && page.SelectedObjectId == id);

            // 画出来：标题行主题色底、白字加粗；正文格深色字。
            var surface = new Surface();
            page.Build(surface, viewport);
            var headerText = surface.Commands.FirstOrDefault(c => c.Kind == CommandKind.Text && c.Text == "季度");
            var bodyText = surface.Commands.FirstOrDefault(c => c.Kind == CommandKind.Text && c.Text == "末尾");
            Check("表格绘制：标题行白字加粗，正文行常规深色字", headerText != null && bodyText != null && headerText.Fill.Equals(Tokens.Parse("FFFFFF"))
                && headerText.Style.Weight >= Tokens.WeightSemibold && !bodyText.Fill.Equals(Tokens.Parse("FFFFFF")) && bodyText.Style.Weight < Tokens.WeightSemibold);
            var c00 = page.TableCellRect(id, 0, 0); var c22 = page.TableCellRect(id, 2, 2); var frame = page.ObjectRect(id);
            Check("表格绘制：单元格铺满表格框（左上格贴左上角，右下格贴右下角）", Math.Abs(c00.X - frame.X) < 0.01 && Math.Abs(c00.Y - frame.Y) < 0.01
                && Math.Abs(c22.Right - frame.Right) < 0.5 && Math.Abs(c22.Bottom - frame.Bottom) < 1.5, c22.Bottom + " vs " + frame.Bottom);

            // 多行文字把行撑高：提交后表格框跟着长高，单元格仍铺满表格框。
            page.BeginCellEdit(id, 1, 0);
            page.TypeText("第一行");
            page.Handle(InputEvent.KeyPress("Enter")); page.TypeText("第二行");
            page.Handle(InputEvent.KeyPress("Enter")); page.TypeText("第三行");
            var cyTyped = Table().Bounds.Cy;
            page.CommitTextEditing();
            page.Build(new Surface(), viewport);
            var grown = page.TableCellRect(id, 1, 0); var frame2 = page.ObjectRect(id); var last = page.TableCellRect(id, 2, 0);
            Check("表格：单元格里三段文字把行撑高，表格框一起长高且仍与单元格对齐", Table().Table.Rows[1].Cells[0].Paragraphs.Count == 3 && Table().Bounds.Cy > cyBefore
                && grown.H > c00.H * 1.8 && Math.Abs(last.Bottom - frame2.Bottom) < 1.5, grown.H.ToString("0.#") + " / " + c00.H.ToString("0.#") + " 底 " + last.Bottom.ToString("0.#") + " vs " + frame2.Bottom.ToString("0.#") + " cy " + cyTyped);
            page.RunAction("undo");
            Check("表格：撤销一步回到撑高之前的文字", Table().Table.Rows[1].Cells[0].Paragraphs.Count < 3, Table().Table.Rows[1].Cells[0].Paragraphs.Count.ToString());
            page.RunAction("redo");

            // 右键菜单：以右键所在单元格为参照增删行列。
            page.Build(new Surface(), viewport);
            var c11 = page.TableCellRect(id, 1, 1);
            page.RightClickCanvasAt(c11.X + c11.W / 2, c11.Y + c11.H / 2);
            page.Build(new Surface(), viewport);
            var keys = page.ClickableKeys();
            Check("表格右键菜单：有增删行列各项，没有“旋转”", keys.Contains("menuitem:table:rowAbove") && keys.Contains("menuitem:table:colRight") && keys.Contains("menuitem:table:rowDelete")
                && keys.Contains("menuitem:table:colDelete") && !keys.Contains("menuitem:rotate:right"), string.Join(",", keys.Where(k => k.StartsWith("menuitem:"))));
            page.Click("menuitem:table:colLeft");
            Check("表格右键菜单：在左侧插入列——原第 2 列的内容右移一列", Table().Table.ColumnWidths.Count == 4 && Table().Table.Rows[0].Cells[2].Paragraphs.Count == 1
                && Table().Table.Rows[0].Cells[2].Paragraphs[0].Text == "地区" && Table().Table.Rows[0].Cells[1].Paragraphs.Count == 0, page.LastMessage);
            page.Build(new Surface(), viewport);
            var c20 = page.TableCellRect(id, 2, 0);
            page.RightClickCanvasAt(c20.X + c20.W / 2, c20.Y + c20.H / 2);
            page.Build(new Surface(), viewport);
            page.Click("menuitem:table:rowDelete");
            Check("表格右键菜单：删除行", Table().Table.Rows.Count == 2 && page.LastMessage == "已删除一行", page.LastMessage);

            // 选中表格直接打字：从第一格开始（原内容被替换）。
            page.SelectObject(id);
            page.TypeText("新");
            Check("表格：选中后直接打字进入第一格并替换原文字", page.IsTextEditing && page.EditingCell == (0, 0) && page.EditingParagraphs.Count == 1 && page.EditingParagraphs[0].Text == "新",
                page.EditingCell.ToString());
            page.CommitTextEditing();

            // 拖动、缩放、复制、删除走普通对象的通道；旋转命令对表格不起作用。
            var before = Table().Bounds;
            page.SelectObject(id);
            page.Build(new Surface(), viewport);
            page.DragSelectedObject(40, 30, 9000);
            Check("表格：整体拖动", Table().Bounds.X > before.X && Table().Bounds.Y > before.Y && Table().Bounds.Cx == before.Cx, Table().Bounds.X + "," + Table().Bounds.Y);
            page.RunAction("rotate:right");
            Check("表格：旋转命令不作用于表格", Table().RotationDeg == 0);
            page.RunAction("duplicate");
            Check("表格：复制一份后页上有两张表，副本带着文字", page.Slides[0].Objects.Count(o => o.Kind == SlideObjectKind.Table) == 2
                && page.Slides[0].Objects.Last(o => o.Kind == SlideObjectKind.Table).Table.Rows[0].Cells[0].Paragraphs[0].Text == "新");
            page.RunAction("delete");
            Check("表格：Delete 删除所选表格", page.Slides[0].Objects.Count(o => o.Kind == SlideObjectKind.Table) == 1);

            // 局部重画：单元格里打字时画面与整帧重画一致。
            page.BeginCellEdit(id, 1, 1);
            var compositor = new FrameCompositor();
            string diff = "无差异";
            foreach (var ch in new[] { "数", "据", "1" })
            {
                page.TypeText(ch);
                var frameSurface = new Surface();
                page.Build(frameSurface, viewport);
                var incremental = compositor.Render(frameSurface, 1600, 1000, 1.25);
                var full = new Rasterizer(1600, 1000, 1.25);
                full.Render(frameSurface);
                var d = FirstPixelDiff(incremental.Pixels, full.Pixels, 1600);
                if (d != "无差异") diff = d;
            }
            Check("表格：单元格里打字时局部重画与整帧重画逐像素一致", diff == "无差异", diff);
            page.CommitTextEditing();
        }

        private static void CheckChartDrawing()
        {
            ChartVisual Make(ChartKind kind, bool stacked = false)
            {
                var chart = new ChartVisual { Kind = kind, Title = "销售额", HasLegend = true, Stacked = stacked };
                chart.Categories.AddRange(new[] { "一季度", "二季度", "三季度" });
                var a = new ChartSeries { Name = "华东", Color = "C00000" }; a.Values.AddRange(new double?[] { 10, 30, 20 });
                var b = new ChartSeries { Name = "华南", Color = "4472C4" }; b.Values.AddRange(new double?[] { 20, null, 40 });
                foreach (var c in new[] { "C00000", "4472C4", "70AD47" }) a.PointColors.Add(c);
                chart.Series.Add(a); chart.Series.Add(b);
                return chart;
            }
            var box = new Rect(100, 100, 600, 400);
            const double scale = 1.0 / 9525;   // 1 设计单位 = 1 像素（96 DPI）
            Surface Draw(ChartVisual chart) { var s = new Surface(); ChartRenderer.Draw(s, box, chart, scale); return s; }
            var red = Tokens.Parse("C00000"); var blue = Tokens.Parse("4472C4");
            bool Inside(Rect r) => r.X >= box.X - 0.01 && r.Right <= box.Right + 0.01 && r.Y >= box.Y - 0.01 && r.Bottom <= box.Bottom + 0.01;

            var column = Draw(Make(ChartKind.Column));
            var redBars = column.Commands.Where(c => c.Kind == CommandKind.Fill && c.Fill.Equals(red) && c.Rect.H > 20).OrderBy(c => c.Rect.X).ToList();
            var blueBars = column.Commands.Where(c => c.Kind == CommandKind.Fill && c.Fill.Equals(blue) && c.Rect.H > 20).OrderBy(c => c.Rect.X).ToList();
            Check("图表绘制：柱形图每个有值的点一根柱子（缺值不画），柱高与数值成正比、底边对齐",
                redBars.Count == 3 && blueBars.Count == 2 && Math.Abs(redBars[1].Rect.H / redBars[0].Rect.H - 3) < 0.01 && Math.Abs(blueBars[1].Rect.H / redBars[0].Rect.H - 4) < 0.01
                && redBars.All(c => Math.Abs(c.Rect.Bottom - redBars[0].Rect.Bottom) < 0.01) && redBars[0].Rect.X < blueBars[0].Rect.X && blueBars[0].Rect.X < redBars[1].Rect.X,
                redBars.Count + "/" + blueBars.Count);
            var texts = column.Commands.Where(c => c.Kind == CommandKind.Text).Select(c => c.Text).ToList();
            Check("图表绘制：有标题、三个分类标签、数值刻度（0 到 40）、图例里两个系列名",
                texts.Contains("销售额") && texts.Contains("一季度") && texts.Contains("三季度") && texts.Contains("0") && texts.Contains("40") && texts.Contains("华东") && texts.Contains("华南"),
                string.Join("|", texts));
            Check("图表绘制：所有图形都落在图表框内", column.Commands.Where(c => c.Kind == CommandKind.Fill).All(c => Inside(c.Rect)));

            var stackedCol = Draw(Make(ChartKind.Column, true));
            var sr = stackedCol.Commands.Where(c => c.Kind == CommandKind.Fill && c.Fill.Equals(red) && c.Rect.H > 20).OrderBy(c => c.Rect.X).ToList();
            var sb = stackedCol.Commands.Where(c => c.Kind == CommandKind.Fill && c.Fill.Equals(blue) && c.Rect.H > 20).OrderBy(c => c.Rect.X).ToList();
            Check("图表绘制：堆积柱形图第二个系列叠在第一个上面", sr.Count == 3 && sb.Count == 2 && Math.Abs(sb[0].Rect.Bottom - sr[0].Rect.Y) < 0.01 && Math.Abs(sb[0].Rect.X - sr[0].Rect.X) < 0.01);

            var barChart = Draw(Make(ChartKind.Bar));
            var hb = barChart.Commands.Where(c => c.Kind == CommandKind.Fill && c.Fill.Equals(red) && c.Rect.W > 20 && c.Rect.H > 3).ToList();
            Check("图表绘制：条形图的条横着画，左边对齐", hb.Count == 3 && hb.All(c => Math.Abs(c.Rect.X - hb[0].Rect.X) < 0.01) && hb.Max(c => c.Rect.W) / hb.Min(c => c.Rect.W) > 2.9);

            var line = Draw(Make(ChartKind.Line));
            var paths = line.Commands.Where(c => c.Kind == CommandKind.Path && (c.Stroke.Equals(red) || c.Stroke.Equals(blue))).ToList();
            Check("图表绘制：折线图一个系列一条折线，缺值处断开（第二个系列画不成线，只留数据点）",
                paths.Count == 1 && paths[0].Points.Count == 3 && paths[0].Points[1].Y < paths[0].Points[0].Y
                && line.Commands.Count(c => c.Kind == CommandKind.Ellipse && c.Fill.Equals(blue)) == 2, paths.Count.ToString());

            var pie = Draw(Make(ChartKind.Pie));
            var slices = pie.Commands.Where(c => c.Kind == CommandKind.Polygon).ToList();
            Check("图表绘制：饼图三个扇区各用自己的颜色，都从圆心出发", slices.Count == 3 && slices[0].Fill.Equals(red) && slices[1].Fill.Equals(blue)
                && slices.All(c => c.Points[c.Points.Count - 1] == slices[0].Points[slices[0].Points.Count - 1]), slices.Count.ToString());
            Check("图表绘制：饼图图例列的是分类名", pie.Commands.Any(c => c.Kind == CommandKind.Text && c.Text == "二季度") && !pie.Commands.Any(c => c.Kind == CommandKind.Text && c.Text == "华南"));
            var ring = Draw(Make(ChartKind.Doughnut));
            Check("图表绘制：圆环图的扇区不经过圆心", ring.Commands.Where(c => c.Kind == CommandKind.Polygon).All(c => c.Points.All(p => Math.Abs(p.X - 400) + Math.Abs(p.Y - 300) > 30)));

            // 缩略图大小：不画字，只画图形，不出错。
            var tiny = new Surface();
            ChartRenderer.Draw(tiny, new Rect(0, 0, 50, 36), Make(ChartKind.Column), scale / 12);
            Check("图表绘制：缩略图里只画图形不画字", !tiny.Commands.Any(c => c.Kind == CommandKind.Text) && tiny.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill.Equals(red)));
            Check("图表绘制：刻度间隔取 1 / 2 / 5 的整数次幂倍数", ChartRenderer.NiceStep(7.3) == 10 && ChartRenderer.NiceStep(0.03) == 0.05 && ChartRenderer.NiceStep(180) == 200 && ChartRenderer.NiceStep(0) == 1);
            var empty = new ChartVisual { Kind = ChartKind.Column };
            empty.Series.Add(new ChartSeries { Name = "空" });
            var emptySurface = Draw(empty);
            Check("图表绘制：没有分类的图表不出错", emptySurface.Commands.Count == 0, emptySurface.Commands.Count.ToString());
        }

        private static void CheckPdfExportAndPrint()
        {
            var viewport = new Rect(0, 0, 1280, 800);
            var page = NewDeckPage(viewport, out var host);
            page.RunAction("newSlide"); page.RunAction("newSlide");
            var extras = EditExtras.For(host.Editor.Editor);
            extras.SetSlideBackground(new SlideBackgroundRequest { SlideId = page.Slides[0].Id, Color = "1F4E79" });
            extras.SetSlideHidden(page.Slides[1].Id, true);
            var file = Path.Combine(Path.GetTempPath(), "vp-export-" + Guid.NewGuid().ToString("N") + ".pdf");
            string asked = null;
            host.FileDialog = (action, suggested) => { asked = action + "|" + suggested; return (file, false); };
            try
            {
                page.RunAction("exportPdf");
                var bytes = File.Exists(file) ? File.ReadAllBytes(file) : new byte[0];
                var text = System.Text.Encoding.Latin1.GetString(bytes);
                Check("导出 PDF：文件菜单命令经保存对话框写出文件，提示里有页数", asked != null && asked.StartsWith("exportPdf|") && bytes.Length > 1000
                    && page.LastMessage != null && page.LastMessage.Contains("已导出 PDF（3 页）"), asked + " / " + page.LastMessage);
                var pages = System.Text.RegularExpressions.Regex.Matches(text, "/Type /Page ").Count;
                Check("导出 PDF：文件头、页数（含隐藏页共 3 页）、页面尺寸 960×540 点", text.StartsWith("%PDF-1.4") && pages == 3
                    && text.Contains("/MediaBox [0 0 960 540]") && text.Contains("/Count 3") && text.TrimEnd().EndsWith("%%EOF"), "页数 " + pages);
                // 交叉引用表：每个对象的偏移处确实是“n 0 obj”。
                var xrefAt = int.Parse(System.Text.RegularExpressions.Regex.Match(text, @"startxref\n(\d+)\n").Groups[1].Value);
                var rows = System.Text.RegularExpressions.Regex.Matches(text.Substring(xrefAt), @"(\d{10}) 00000 n ");
                var xrefOk = rows.Count == 12;
                for (var n = 0; n < rows.Count && xrefOk; n++)
                {
                    var at = int.Parse(rows[n].Groups[1].Value);
                    xrefOk = text.Substring(at, Math.Min(16, text.Length - at)).StartsWith((n + 1) + " 0 obj\n");
                }
                Check("导出 PDF：交叉引用表里 12 个对象的偏移都指向对应对象", xrefOk, "行数 " + rows.Count);
                // 第一页的图像：解压后是 1920×1080 的 RGB，左上角是该页设的背景色。
                var head = System.Text.RegularExpressions.Regex.Match(text, @"/Width (\d+) /Height (\d+) /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length (\d+) >>\nstream\n");
                int w = int.Parse(head.Groups[1].Value), h = int.Parse(head.Groups[2].Value), len = int.Parse(head.Groups[3].Value);
                byte[] rgb;
                using (var packed = new MemoryStream(bytes, head.Index + head.Length, len))
                using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionMode.Decompress))
                using (var plain = new MemoryStream()) { z.CopyTo(plain); rgb = plain.ToArray(); }
                Check("导出 PDF：页面图像 1920×1080，解压后大小吻合，底色是该页的背景色",
                    w == 1920 && h == 1080 && rgb.Length == w * h * 3 && rgb[0] == 0x1F && rgb[1] == 0x4E && rgb[2] == 0x79,
                    w + "x" + h + " " + rgb.Length + " " + (rgb.Length > 2 ? rgb[0] + "," + rgb[1] + "," + rgb[2] : ""));

                host.FileDialog = (action, suggested) => (null, true);
                page.RunAction("exportPdf");
                Check("导出 PDF：取消对话框时提示已取消，不报错", page.LastMessage == "已取消导出", page.LastMessage);
                var blocked = host.ExportPdf(Path.Combine(Path.GetTempPath(), "vp-no-such-dir-" + Guid.NewGuid().ToString("N"), "a.pdf"));
                Check("导出 PDF：写不进去时给出失败说明而不是抛异常", blocked.StartsWith("导出失败"), blocked);

                string handed = null;
                host.HandOver = (path, print) => { handed = path + "|" + print + "|" + File.Exists(path); return "opened"; };
                page.Handle(InputEvent.KeyPress("p", true));
                Check("打印：Ctrl+P 先生成临时 PDF 再交给系统；系统不能直接打印时提示在查看器里打印",
                    handed != null && handed.EndsWith(".pdf|True|True") && page.LastMessage.Contains("PDF 查看器"), handed + " / " + page.LastMessage);
                host.HandOver = (path, print) => "printed";
                page.RunAction("print");
                Check("打印：系统接收后提示已发送到打印机", page.LastMessage.Contains("已发送到默认打印机（3 页）"), page.LastMessage);
                host.HandOver = (path, print) => null;
                page.RunAction("print");
                Check("打印：系统没有可用程序时给出失败说明", page.LastMessage.StartsWith("打印失败") && !page.LastMessageOk, page.LastMessage);
            }
            finally
            {
                if (File.Exists(file)) File.Delete(file);
            }
        }

        private static void CheckRotationAndFreeform()
        {
            // 绘图层：旋转组把内容整体转过去。
            var red = Argb.FromHex("#FF0000");
            var surface = new Surface();
            surface.BeginRotate(new Rect(100, 100, 200, 40), 200, 120, 90);
            surface.Fill(new Rect(100, 100, 200, 40), red);
            surface.EndRotate();
            var raster = new Rasterizer(400, 300, 1);
            raster.Render(surface);
            bool IsRed(int x, int y) { var i = (y * 400 + x) * 4; return raster.Pixels[i] < 8 && raster.Pixels[i + 1] < 8 && raster.Pixels[i + 2] > 247; }
            bool IsWhite(int x, int y) { var i = (y * 400 + x) * 4; return raster.Pixels[i] > 247 && raster.Pixels[i + 1] > 247 && raster.Pixels[i + 2] > 247; }
            Check("旋转绘制：横条转 90° 后成了竖条（原来的两端变白，上下两端变红）",
                surface.Commands.Count == 1 && surface.Commands[0].Kind == CommandKind.Rotated
                && IsRed(200, 30) && IsRed(200, 210) && IsRed(200, 120) && IsWhite(120, 120) && IsWhite(280, 120) && IsWhite(200, 10) && IsWhite(170, 120),
                "指令数 " + surface.Commands.Count);

            // 文字跟着转：横排一行字转 90° 后，墨迹的高度大于宽度。
            var textSurface = new Surface();
            textSurface.BeginRotate(new Rect(60, 130, 280, 40), 200, 150, 90);
            textSurface.TextLine("旋转的文字 Rotated", 60, 130, 280, TextStyle.Body.WithColor(Argb.FromHex("#000000")), false);
            textSurface.EndRotate();
            var textRaster = new Rasterizer(400, 300, 1);
            textRaster.Render(textSurface);
            int minX = 400, maxX = -1, minY = 300, maxY = -1;
            for (var y = 0; y < 300; y++)
                for (var x = 0; x < 400; x++)
                    if (textRaster.Pixels[(y * 400 + x) * 4] < 128) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
            Check("旋转绘制：文字转 90° 后墨迹竖着排", maxX >= 0 && maxY - minY > (maxX - minX) * 3, (maxX - minX) + "x" + (maxY - minY));

            // 局部重画与整帧重画逐像素一致（缩放 125%，旋转 30°，内容含文字与图片）。
            Surface Scene(bool hover)
            {
                var sc = new Surface();
                sc.Fill(new Rect(0, 0, 400, 300), Argb.FromHex("#F3F3F3"));
                if (hover) sc.Fill(new Rect(150, 90, 60, 50), Argb.FromHex("#CCE4F7"));
                sc.BeginRotate(new Rect(100, 100, 200, 80), 200, 140, 30);
                sc.Fill(new Rect(100, 100, 200, 80), Argb.FromHex("#70AD47"), 6);
                sc.TextLine("局部重画 partial", 110, 120, 180, TextStyle.Body.WithColor(Argb.FromHex("#FFFFFF")), false);
                sc.EndRotate();
                return sc;
            }
            var before = Scene(false); var after = Scene(true);
            var compositor = new FrameCompositor();
            compositor.Render(before, 500, 375, 1.25);
            var incremental = compositor.Render(after, 500, 375, 1.25);
            var full = new Rasterizer(500, 375, 1.25);
            full.Render(after);
            Check("旋转绘制：局部重画与整帧重画逐像素一致", compositor.LastMode == "partial" && FirstPixelDiff(incremental.Pixels, full.Pixels, 500) == "无差异",
                compositor.LastMode + " " + FirstPixelDiff(incremental.Pixels, full.Pixels, 500));

            // 编辑器：旋转命令、旋转手柄、旋转后的缩放。
            var viewport = new Rect(0, 0, 1280, 800);
            var page = NewDeckPage(viewport);
            page.PlaceWithTool("insertRect", 0.5, 0.6);
            page.Build(new Surface(), viewport);
            var id = page.SelectedObjectId ?? Guid.Empty;
            SlideObject Obj() => page.Slides[0].Objects.First(o => o.Id == id);
            page.RunAction("rotate:right");
            Check("旋转：“向右旋转 90°”把所选形状转到 90°", Obj().RotationDeg == 90, Obj().RotationDeg.ToString());
            page.RunAction("rotate:left"); page.RunAction("rotate:left");
            Check("旋转：再向左转两次到 270°（角度归一到 0—360）", Obj().RotationDeg == 270, Obj().RotationDeg.ToString());
            page.RunAction("undo"); page.RunAction("undo"); page.RunAction("undo");
            Check("旋转：撤销三步回到 0°", Obj().RotationDeg == 0, Obj().RotationDeg.ToString());
            page.Build(new Surface(), viewport);
            var box = page.ObjectRect(id);
            var reach = box.H / 2 + 22;
            var dragged = page.DragHandle("rotate", reach, reach, 5000);
            Check("旋转手柄：把手柄从正上方拖到正右方，对象转到 90°", dragged && Obj().RotationDeg == 90, dragged + " " + Obj().RotationDeg);
            var painted = new Surface();
            page.Build(painted, viewport);
            Check("旋转手柄：转过的形状画成斜放的多边形，选中框跟着转",
                painted.Commands.Any(c => c.Kind == CommandKind.Polygon && c.Points.Count == 4 && Math.Abs(c.Points[0].X - (box.X + box.W / 2 + box.H / 2)) < 1.5));
            // 90° 时“右边”的手柄在画面下方：往下拖 30 像素，宽度变大，对边（画面上方那条边）不动。
            var b0 = Obj().Bounds;
            var topBefore = box.Y + box.H / 2 - box.W / 2;
            page.DragHandle("resize:e", 0, 30, 6000);
            page.Build(new Surface(), viewport);
            var b1 = Obj().Bounds; var box1 = page.ObjectRect(id);
            var topAfter = box1.Y + box1.H / 2 - box1.W / 2;
            Check("旋转后缩放：沿对象自己的方向拉宽，高度不变，对边在画面上不动",
                b1.Cx > b0.Cx && b1.Cy == b0.Cy && Math.Abs(topAfter - topBefore) < 1 && Math.Abs(box1.W - box.W - 30) < 1,
                b0.Cx + "→" + b1.Cx + " 上边 " + topBefore.ToString("0.#") + "→" + topAfter.ToString("0.#"));
            // 点在转过之后的范围内能选中；点在原来（未旋转）的范围、转过之后已经空出来的地方选不中。
            page.ClickCanvasAt(box1.X + box1.W / 2, box1.Y + box1.H / 2 + box1.W / 2 - 6);
            var hitInside = page.SelectedObjectId == id;
            page.ClickCanvasAt(box1.X + 4, box1.Y + box1.H / 2);
            Check("旋转后命中：按转过之后的范围判定", hitInside && page.SelectedObjectId != id && box1.W > box1.H + 40, hitInside + " " + (page.SelectedObjectId == id));

            // 自由路径：轮廓画成多边形。
            var freeform = new Surface();
            var outline = new ShapeOutline(new[] { new OutlinePath(new[] { (0.0, 1.0), (0.5, 0.0), (1.0, 1.0), (0.5, 0.6) }, true, true, true) });
            SlideRenderer.DrawObject(freeform, new Rect(100, 50, 200, 100), new SlideRenderer.RenderableObject
            {
                Kind = SlideObjectKind.Shape, Geometry = ShapeGeometry.Rectangle, FillColor = "ED7D31", LineColor = "000000", LineWidthEmu = 12700, CustomOutline = outline,
            }, new CanvasTransform(new SlideSize(12192000, 6858000), new Rect(0, 0, 1280, 720)), false, false);
            Check("自由路径：按轮廓画成多边形填充加闭合描边，不再画成矩形",
                freeform.Commands.Any(c => c.Kind == CommandKind.Polygon && c.Points.Count == 4 && c.Points[1] == (200.0, 50.0) && c.Points[3] == (200.0, 110.0))
                && freeform.Commands.Any(c => c.Kind == CommandKind.Path && c.Closed) && !freeform.Commands.Any(c => c.Kind == CommandKind.Fill));
        }

        private static void CheckHiddenSlidesAndBackground()
        {
            var viewport = new Rect(0, 0, 1280, 800);
            var page = NewDeckPage(viewport, out var host);
            page.RunAction("newSlide"); page.RunAction("newSlide"); page.RunAction("newSlide");
            Check("隐藏页：准备 4 张幻灯片", page.Slides.Count == 4, page.Slides.Count.ToString());
            page.SelectSlide(1);
            page.RunAction("hideSlide");
            Check("隐藏页：命令把当前页标为隐藏，其余不变", page.Slides[1].Hidden && !page.Slides[0].Hidden && !page.Slides[2].Hidden);
            host.StartPresenting(0);
            Check("隐藏页：从头放映只有 3 页", host.Player != null && host.Player.SlideCount == 3, host.Player == null ? "未放映" : host.Player.SlideCount.ToString());
            host.Player.GoTo(1);
            host.StopPresenting();
            host.Editor.Build(new Surface(), viewport);
            Check("隐藏页：在放映的第 2 页退出，编辑视图停在第 3 张（跳过了隐藏的第 2 张）", host.Editor.SelectedSlideIndex == 2, host.Editor.SelectedSlideIndex.ToString());
            host.StartPresenting(1);
            Check("隐藏页：从隐藏页开始放映时这一页照常放（共 4 页，从第 2 页起）", host.Player != null && host.Player.SlideCount == 4 && host.Player.Index == 1,
                host.Player == null ? "未放映" : host.Player.SlideCount + "@" + host.Player.Index);
            host.StopPresenting();
            page = host.Editor;
            page.SelectSlide(1);
            page.RunAction("hideSlide");
            Check("隐藏页：再执行一次取消隐藏", !page.Slides[1].Hidden);
            page.RunAction("undo");
            Check("隐藏页：撤销后回到隐藏", page.Slides[1].Hidden);
            for (var i = 0; i < 4; i++) { page.SelectSlide(i); if (!page.Slides[i].Hidden) page.RunAction("hideSlide"); }
            host.StartPresenting(0);
            Check("隐藏页：全部隐藏时从头放映不进入放映", host.Player == null);

            // 背景颜色：画一遍页面，底色指令换成所设的颜色。
            page.SelectSlide(2);
            var extras = EditExtras.For(host.Editor.Editor);
            var set = extras.SetSlideBackground(new SlideBackgroundRequest { SlideId = page.Slides[2].Id, Color = "1F4E79" });
            var surface = new Surface();
            SlideRenderer.PaintSlide(surface, new CanvasTransform(new SlideSize(12192000, 6858000), new Rect(0, 0, 1280, 720)), page.Slides[2], new Theme(), page.Media());
            Check("背景：设了颜色的页画出该底色", set.Ok && surface.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill.Equals(Tokens.Parse("1F4E79")) && c.Rect.W >= 1279),
                set.Message);
            page.RunAction("slideBgAll");
            Check("背景：应用到全部后每页都有该背景", page.Slides.All(s => s.Backdrop != null && s.Backdrop.Color == "1F4E79"));
            page.RunAction("undo");
            Check("背景：撤销后只有原来那一页有背景", page.Slides.Count(s => s.Backdrop != null && s.Backdrop.Color == "1F4E79") == 1);
        }

        private static void CheckSelectAllInTextBox()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800));
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("第一段");
            page.Handle(InputEvent.KeyPress("Enter"));
            page.TypeText("第二段");
            page.Handle(InputEvent.KeyPress("a", true));
            Check("Ctrl+A 后光标移到最后一段末尾并选中全部文字", page.IsTextEditing && page.HasTextSelection, "editing=" + page.IsTextEditing + " sel=" + page.HasTextSelection);
            page.TypeText("替换");
            Check("全选后输入替换全部内容", string.Concat(page.EditingParagraphs.Select(p => p.Text)) == "替换", Describe(page.EditingParagraphs));
            page.Handle(InputEvent.KeyPress("a", true));
            page.Handle(InputEvent.KeyPress("Backspace"));
            Check("全选后退格清空", page.EditingParagraphs.Count == 1 && string.IsNullOrEmpty(page.EditingParagraphs[0].Text), Describe(page.EditingParagraphs));
            page.TypeText("新");
            page.Handle(InputEvent.KeyPress("a", true));
            page.Handle(InputEvent.KeyPress("ArrowLeft"));
            Check("方向键取消选区、不删文字", !page.HasTextSelection && page.EditingParagraphs[0].Text == "新");

            // 方向键移动光标：左右按字符，Home/End 到行首行尾；在光标处输入。
            page.Handle(InputEvent.KeyPress("Home"));
            page.TypeText("首");
            page.Handle(InputEvent.KeyPress("End"));
            page.TypeText("尾");
            Check("Home 到行首、End 到行尾", page.EditingParagraphs[0].Text == "首新尾", page.EditingParagraphs[0].Text);
            page.Handle(InputEvent.KeyPress("ArrowLeft"));
            page.Handle(InputEvent.KeyPress("Delete"));
            Check("← 再 Delete 删掉光标后的字", page.EditingParagraphs[0].Text == "首新", page.EditingParagraphs[0].Text);
            page.Handle(InputEvent.KeyPress("Enter"));
            page.TypeText("二三四");
            // ↑ 按光标的水平位置落到上一行：第二段更宽，段末的光标落到上一段末尾。
            page.Handle(InputEvent.KeyPress("ArrowUp"));
            page.TypeText("接");
            Check("按 ↑ 回到上一段（按水平位置落在段末）", string.Concat(page.EditingParagraphs.Select(p => p.Text)) == "首新接二三四", Describe(page.EditingParagraphs));
        }

        /// <summary>有未保存更改时打开其他文稿先确认；选“取消”既不弹文件对话框也不丢内容，选“不保存”才继续打开。</summary>
        private static void CheckOpenConfirmsUnsavedChanges()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800), out var host);
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            var editing = page.DoubleClickObject(title, 1000);
            page.TypeText("未保存的标题");
            Check("双击后进入编辑并输入文字", editing && page.IsTextEditing && string.Concat(page.EditingParagraphs.Select(p => p.Text)) == "未保存的标题",
                "editing=" + editing + " now=" + page.IsTextEditing + " text=" + string.Concat(page.EditingParagraphs.Select(p => p.Text)));
            page.CommitTextForTest();

            // 文件对话框返回“取消”：只需确认它有没有被弹出，不真的打开文件。
            var picked = 0;
            host.FileDialog = (action, suggested) => { picked++; return (string.Empty, true); };

            Check("输入后文稿有未保存更改", host.HasUnsavedChanges, "text=" + page.Slides[0].Objects.First(o => o.Id == title).Paragraphs[0].Text);
            page.Handle(InputEvent.KeyPress("o", true));
            Check("有未保存更改时打开先弹确认框", page.HasDialog && picked == 0, "dialog=" + page.HasDialog + " picked=" + picked);
            page.CloseDialogById("cancel");
            Check("选“取消”后不弹文件对话框，内容仍在", picked == 0 && !page.HasDialog
                && page.Slides[0].Objects.First(o => o.Id == title).Paragraphs[0].Text == "未保存的标题", "picked=" + picked);

            page.Handle(InputEvent.KeyPress("o", true));
            Check("再次打开仍先确认", page.HasDialog);
            page.CloseDialogById("discard");
            Check("选“不保存”后继续打开", picked == 1 && !page.HasDialog, "picked=" + picked);
        }

        // ------------------------------------------------------------------ 双平台一致

        private static void CheckPlatforms()
        {
            var a = NewHost(PlatformKind.Windows);
            var b = NewHost(PlatformKind.MacOS);
            a.NewDeck();
            b.NewDeck();
            foreach (var h in new[] { a, b })
            {
                h.Editor.Build(new Surface(), new Rect(0, 0, 1280, 800));
                h.Editor.PlaceWithTool("insertText", 0.3, 0.8);
                h.Editor.Build(new Surface(), new Rect(0, 0, 1280, 800));
                var id = h.Editor.SelectedObjectId.Value;
                h.Editor.ClickObject(id);
                h.Editor.TypeText("双平台一致");
                h.Editor.CommitTextForTest();
            }
            var viewport = new Rect(0, 0, 1280, 800);
            var sa = new Surface();
            var sb = new Surface();
            a.Editor.Build(sa, viewport);
            b.Editor.Build(sb, viewport);

            // macOS 的窗口按钮在左、Windows 在右：这是规范要求保留的平台习惯差异。
            // 除标题栏（按钮位置与随之位移的品牌标记）外，两端的绘制指令必须逐条一致。
            // 状态栏的平台名是平台信息本身，不属于视觉规则差异：比对时按同一占位处理
            var platformTag = new Func<string, string>(k => k.Replace("Windows", "PLATFORM").Replace("macOS", "PLATFORM"));
            var bodyA = StripTitleBar(sa.Commands, 40).Select(c => platformTag(StripPosition(c.StableKey()))).ToList();
            var bodyB = StripTitleBar(sb.Commands, 40).Select(c => platformTag(StripPosition(c.StableKey()))).ToList();
            Check("标题栏之外两端指令条数一致", bodyA.Count == bodyB.Count, bodyA.Count + " vs " + bodyB.Count);
            Check("除标题栏与状态栏平台名外两端绘制指令逐条一致（形状/色值/文本/线宽）",
                bodyA.SequenceEqual(bodyB), "首差位置 " + FirstIndexDiff(bodyA, bodyB));

            var winTitleRects = pageTargets(a.Editor, new[] { "window.close", "window.minimize", "window.maximize" });
            var macTitleRects = pageTargets(b.Editor, new[] { "window.close", "window.minimize", "window.maximize" });
            Check("窗口按钮图标与尺寸在两端一致", winTitleRects.Count == 3 && macTitleRects.Count == 3
                && winTitleRects.Zip(macTitleRects, (p, q) => Math.Abs(p.W - q.W) < 1e-9 && Math.Abs(p.H - q.H) < 1e-9).All(x => x));

            var ra = new Rasterizer(640, 400, 0.5);
            var rb = new Rasterizer(640, 400, 0.5);
            ra.Render(sa);
            rb.Render(sb);
            var sim = Rasterizer.Similarity(ra.Pixels, rb.Pixels);
            // 像素比对同样只取标题栏与状态栏之间的区域：两端的差异只允许在标题栏与状态栏出现
            var contentRegion = new Rect(0, 40, 1280, 732);
            var strip = new Rasterizer(640, 366, 0.5);
            var stripB = new Rasterizer(640, 366, 0.5);
            strip.RenderRegion(sa, contentRegion);
            stripB.RenderRegion(sb, contentRegion);
            var simBody = Rasterizer.Similarity(strip.Pixels, stripB.Pixels);
            Check("全量像素一致（≥ 99.5%，差异仅来自标题栏按钮位置）", sim >= 0.995, sim.ToString("0.000000", CultureInfo.InvariantCulture));

            Check("标题栏与状态栏之外两端像素一致（≥ 99.5%）", simBody >= 0.995, simBody.ToString("0.000000", CultureInfo.InvariantCulture) + " " + FirstPixelDiff(strip.Pixels, stripB.Pixels, 640));

            // 差异只允许出现在平台特有提示
            Check("标题栏按钮顺序差异有明确来源", Window.TitleButtonsOnLeft(PlatformKind.MacOS) && !Window.TitleButtonsOnLeft(PlatformKind.Windows));
            Check("快捷键修饰键差异有明确来源", Window.ShortcutLabel(PlatformKind.MacOS, "S") == "⌘S" && Window.ShortcutLabel(PlatformKind.Windows, "S") == "CtrlS");

            // 放映页双端一致
            a.StartPresenting(0);
            b.StartPresenting(0);
            var pa = new Surface();
            var pb = new Surface();
            a.Player.Build(pa, viewport);
            b.Player.Build(pb, viewport);
            Check("放映页两端绘制指令一致", pa.Commands.Select(c => c.StableKey()).SequenceEqual(pb.Commands.Select(c => c.StableKey())));

            // 讲者屏：双屏时当前页/下一页缩略必须画出真实内容（而不是空白框），两端逐条一致。
            var dualScreens = new List<ScreenInfo>
            {
                new ScreenInfo("builtin", new RectD(0, 0, 1440, 900), new RectD(0, 0, 1440, 860), ScreenRole.BuiltIn, "内置屏"),
                new ScreenInfo("projector", new RectD(1440, 0, 1920, 1080), new RectD(1440, 0, 1920, 1040), ScreenRole.Projector, "投影器"),
            };
            foreach (var h in new[] { a, b })
            {
                h.SetScreenTable(dualScreens);
                h.StopPresenting();
                h.StartPresenting(0);
            }
            var presenterA = new Surface();
            a.Player.Build(new Surface(), viewport);
            a.Player.BuildPresenter(presenterA, viewport);
            var presenterB = new Surface();
            b.Player.Build(new Surface(), viewport);
            b.Player.BuildPresenter(presenterB, viewport);
            Check("双屏时讲者画面独立成屏（不在观众窗口内叠层）", a.Player.WindowPlan.SeparatePresenterScreen && a.Player.PresenterPlan != null);
            // 缩略按等比缩放画进缩略框：标题区文字字号随缩略比例变小，按“小字号文字条数”判定内容已画出。
            var thumbTexts = presenterA.Commands.Count(c => c.Kind == CommandKind.Text && c.Style.Size < 14);
            var thumbPicture = presenterA.Commands.Any(c => c.Kind == CommandKind.Fill && c.Fill == Argb.FromHex("#FFFFFF")
                && c.Rect.W > 100 && c.Rect.H > 60);
            Check("双屏讲者屏画当前页与下一页缩略（含页内文字）", thumbPicture && thumbTexts >= 2,
                "缩略纸面=" + thumbPicture + " 缩略文字=" + thumbTexts);
            Check("讲者屏两端绘制指令一致", presenterA.Commands.Select(c => c.StableKey()).SequenceEqual(presenterB.Commands.Select(c => c.StableKey())));
            a.StopPresenting();
            b.StopPresenting();
            var pra = new Rasterizer(640, 360, 0.5);
            var prb = new Rasterizer(640, 360, 0.5);
            pra.Render(pa);
            prb.Render(pb);
            Check("放映页两端像素一致", Rasterizer.Similarity(pra.Pixels, prb.Pixels) >= 0.999999);

            CheckScaledRendering();
            CheckIncrementalRendering();
        }

        /// <summary>
        /// 非 1.0 缩放下的整帧渲染：系统缩放不为 1 时窗口按设备像素出图。
        /// 此前裁剪把“设备像素矩形”直接与“设计单位裁剪区”求交，缩放为 1 时数值相同、看不出问题，
        /// 一旦系统缩放为 125%，画面在设计宽高处被整片裁掉——右侧窗格与底部状态栏全部消失。
        /// 全部自检原本都只用 1.0，这类缺陷因此漏网；这里按 1.25 实跑一遍整帧并核对四角都被画到。
        /// </summary>
        private static void CheckScaledRendering()
        {
            var host = NewHost(PlatformKind.Windows);
            host.NewDeck();
            var page = host.Editor;
            var viewport = new Rect(0, 0, 1280, 800);
            var surface = new Surface();
            page.Build(surface, viewport);

            const double scale = 1.25;
            var w = (int)Math.Round(viewport.W * scale);
            var h = (int)Math.Round(viewport.H * scale);
            var raster = new Rasterizer(w, h, scale);
            raster.Render(surface);
            var px = raster.Pixels;

            // 画布右侧工作区（设计 x≥1024）与状态栏（设计 y≥772）都在裁剪边界之外：
            // 这两处的底色必须真的画到了设备像素里，而不是停在设计宽高。
            bool TaskPanePainted = Painted(px, w, (int)(1225 * scale), (int)(400 * scale));
            bool StatusBarPainted = Painted(px, w, (int)(640 * scale), (int)(786 * scale));
            Check("缩放 1.25 时画布右侧工作区画到设备像素", TaskPanePainted, "x=" + (int)(1225 * scale) + " y=" + (int)(400 * scale));
            Check("缩放 1.25 时底部状态栏画到设备像素", StatusBarPainted, "x=" + (int)(640 * scale) + " y=" + (int)(786 * scale));

            // 右下角区域不得是一整片未渲染的纯白（裁剪缺陷的特征：停在设计宽高、其余留白）。
            var rightEdge = (int)(1270 * scale);
            var bottomEdge = (int)(790 * scale);
            bool CornerPainted = Painted(px, w, rightEdge, bottomEdge);
            Check("缩放 1.25 时右下角已渲染（未被设计宽高裁掉）", CornerPainted, "x=" + rightEdge + " y=" + bottomEdge);

            // 与 1.0 渲染同一份指令流：缩放只改变像素密度，不改变画面覆盖范围。
            var unit = new Rasterizer((int)viewport.W, (int)viewport.H, 1.0);
            unit.Render(surface);
            var coverScaled = Coverage(px, w, h);
            var coverUnit = Coverage(unit.Pixels, (int)viewport.W, (int)viewport.H);
            Check("缩放前后画面覆盖率一致（±2%）",
                Math.Abs(coverScaled - coverUnit) < 0.02,
                "scaled=" + coverScaled.ToString("0.0000", CultureInfo.InvariantCulture)
                + " unit=" + coverUnit.ToString("0.0000", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// 窗口层只重画变化区域：每一步操作后的画面必须与整帧重画逐像素相同，且小改动确实走了局部重画。
        /// </summary>
        private static void CheckIncrementalRendering()
        {
            var viewport = new Rect(0, 0, 1280, 800);
            var page = NewDeckPage(viewport);
            const double scale = 1.25;
            const int w = 1600, h = 1000;
            var compositor = new FrameCompositor();
            var modes = new List<string>();
            string firstDiff = null;
            void Frame(string label)
            {
                var surface = new Surface();
                page.Build(surface, viewport);
                var incremental = compositor.Render(surface, w, h, scale);
                var full = new Rasterizer(w, h, scale);
                full.Render(surface);
                var diff = FirstPixelDiff(incremental.Pixels, full.Pixels, w);
                if (diff != "无差异" && firstDiff == null) firstDiff = label + "：" + diff;
                modes.Add(label + "=" + compositor.LastMode);
            }

            Frame("首帧");
            Frame("无变化");
            var button = page.RibbonTargets().First(t => t.Key == "insertRect").Rect;
            page.Handle(InputEvent.Move(button.X + button.W / 2, button.Y + button.H / 2));
            Frame("悬浮");
            page.Handle(InputEvent.Move(640, 500));
            Frame("移开");
            page.TypeText("局部重画");
            Frame("打字");
            page.Handle(InputEvent.KeyPress("Enter"));
            page.TypeText("第二行 ABC");
            page.Handle(InputEvent.KeyPress("b", true));
            Frame("换行加粗");
            page.CommitTextForTest();
            page.PlaceWithTool("insertEllipse", 0.7, 0.7);
            Frame("插入椭圆");
            page.PlaceWithTool("insertArrow", 0.2, 0.8);
            Frame("插入箭头");
            page.Click("layoutCombo");
            Frame("展开菜单");
            page.Handle(InputEvent.KeyPress("Escape"));
            Frame("收起菜单");
            page.RunAction("newSlide");
            Frame("新建幻灯片");
            page.Handle(InputEvent.KeyPress("f", true));
            Frame("查找面板");

            Check("局部重画与整帧重画逐像素一致（12 步操作）", firstDiff == null, firstDiff);
            Check("画面没有变化时不重画", modes[1] == "无变化=none", modes[1]);
            Check("悬浮、打字等小改动只重画变化区域", modes.Count(x => x.EndsWith("=partial")) >= 6, string.Join(" ", modes));
        }

        /// <summary>该设备像素是否被画过（不是光栅器的初始纯白）。</summary>
        private static bool Painted(byte[] px, int width, int x, int y)
        {
            if (x < 0 || y < 0 || x >= width) return false;
            var i = (y * width + x) * 4;
            if (i + 3 >= px.Length) return false;
            return !(px[i] == 0xFF && px[i + 1] == 0xFF && px[i + 2] == 0xFF);
        }

        /// <summary>非纯白像素占比：用来比对不同缩放下画面覆盖范围是否一致。</summary>
        private static double Coverage(byte[] px, int width, int height)
        {
            long painted = 0;
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    if (!(px[i] == 0xFF && px[i + 1] == 0xFF && px[i + 2] == 0xFF)) painted++;
                }
            return painted / (double)(width * height);
        }

        // ------------------------------------------------------------------ 端到端

        private static void CheckEndToEnd()
        {
            var dir = Path.Combine(_outDir, "e2e");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "e2e-deck.pptx");
            if (File.Exists(file)) File.Delete(file);

            var host = NewHost(PlatformKind.Windows);
            host.NewDeck();
            var page = host.Editor;
            var viewport = new Rect(0, 0, 1280, 800);
            page.Build(new Surface(), viewport);

            // 第 1 页：标题与副标题
            SetPlaceholderText(page, PlaceholderCapability.Title, new[] { new TextParagraph("VP Proj 演示文稿", 1, false) });
            SetPlaceholderText(page, PlaceholderCapability.SubTitle, new[] { new TextParagraph("界面组件与页面层", 1, false) });

            // 第 2 页：正文与形状
            page.Click("newSlide");
            page.Build(new Surface(), viewport);
            SetPlaceholderText(page, PlaceholderCapability.Title, new[] { new TextParagraph("组件与页面", 1, false) });
            SetPlaceholderText(page, PlaceholderCapability.Body, new[]
            {
                new TextParagraph("品牌紫 #9F67D2", 1, true),
                new TextParagraph("4px 间距基准", 2, true),
                new TextParagraph("Lucide 线性图标", 2, true),
            });
            page.PlaceWithTool("insertRect", 0.7, 0.6);
            // 插入图片：写入一张真实 PNG，经接口带入图片部件后保存
            var coverPath = Path.Combine(dir, "cover.png");
            WriteTestPng(coverPath, 96, 54);
            host.FileDialog = (action, suggested) => (coverPath, false);
            page.InsertPictureFromFile();
            page.Build(new Surface(), viewport);
            Check("插入图片并可保存", page.Slides[1].Objects.Any(o => o.Kind == SlideObjectKind.Picture),
                page.LastMessage);
            var picturePart = page.Slides[1].Objects.FirstOrDefault(o => o.Kind == SlideObjectKind.Picture)?.MediaPartName;
            Check("界面层能取到图片字节（用于保存与放映渲染）", picturePart != null && page.Media().ContainsKey(picturePart), picturePart);
            var savedRevision = page.Editor.Deck.Revision;
            Check("编辑后文稿有未保存更改", page.Editor.Deck.HasUnsavedChanges);

            // 保存
            var saveMsg = host.Save(file);
            Check("保存生成 .pptx 文件", File.Exists(file) && new FileInfo(file).Length > 0, saveMsg);
            using (var pkg = System.IO.Compression.ZipFile.OpenRead(file))
            {
                var mediaEntry = pkg.Entries.FirstOrDefault(x => x.FullName.StartsWith("ppt/media/", StringComparison.Ordinal));
                Check("图片部件写入 .pptx 包", mediaEntry != null && mediaEntry.Length > 0, mediaEntry?.FullName);
            }
            using (var pkg = System.IO.Compression.ZipFile.OpenRead(file))
            {
                var mediaEntry = pkg.Entries.FirstOrDefault(x => x.FullName.StartsWith("ppt/media/", StringComparison.Ordinal));
                Check("图片部件写入 .pptx 包", mediaEntry != null && mediaEntry.Length > 0, mediaEntry?.FullName);
            }
            Check("保存后不再提示未保存", !page.Editor.Deck.HasUnsavedChanges);

            // 打开失败：路径不存在时给出可读提示，且当前文稿不被破坏
            var missingMsg = host.Open(Path.Combine(dir, "not-exists.pptx"));
            Check("打开不存在的文件给出失败提示", missingMsg.StartsWith("文件无法打开"), missingMsg);
            Check("打开失败后当前文稿保留", page.Slides.Count == 2 && page.Editor.Deck.Slides[0].Objects.Any(o => o.PlainText == "VP Proj 演示文稿"));

            // 重新打开
            var openMsg = host.Open(file);
            Check("重新打开成功且页数一致", openMsg.StartsWith("已打开") && page.Slides.Count == 2, openMsg);
            Check("打开后标题保留", page.Slides[0].Objects.Any(o => o.PlainText == "VP Proj 演示文稿"));
            Check("打开后正文段落保留", page.Slides[1].Objects.Any(o => o.PlainText.Contains("品牌紫 #9F67D2")));
            var reopenedPicture = page.Slides[1].Objects.FirstOrDefault(o => o.Kind == SlideObjectKind.Picture);
            Check("打开后图片对象恢复", reopenedPicture != null && !string.IsNullOrEmpty(reopenedPicture.MediaPartName), reopenedPicture?.MediaPartName);
            Check("打开后图片字节可渲染", reopenedPicture != null && page.Media().ContainsKey(reopenedPicture.MediaPartName));


            // 放映
            host.StartPresenting(0);
            var player = host.Player;
            player.Build(new Surface(), viewport);
            var raster = RenderPage(player, 960, 540);
            SaveShot(raster, Path.Combine(dir, "slide1.png"));
            player.Next();
            player.SkipAnimation();
            player.Build(new Surface(), viewport);
            var raster2 = RenderPage(player, 960, 540);
            SaveShot(raster2, Path.Combine(dir, "slide2.png"));
            Check("放映第 1 页有内容像素", CountNonWhite(raster) > 2000, CountNonWhite(raster).ToString());
            Check("放映第 2 页有内容像素", CountNonWhite(raster2) > 2000, CountNonWhite(raster2).ToString());
            Check("换页后画面不同", Rasterizer.Similarity(raster.Pixels, raster2.Pixels) < 0.999);

            // 放映视图与编辑模型一致
            var view = DeckPresenter.Project(page.Editor.Deck);
            Check("投影契约自检通过", DeckPresenter.VerifyContract(view) == null);
            Check("投影版本号与编辑模型一致", view.Revision == page.Editor.Deck.Revision);

            CheckParagraphFormat(dir, viewport);
            CheckRibbonLayout(viewport);
        }

        /// <summary>
        /// 功能区布局：所有命令按钮都必须完整落在功能区里、按钮足够宽（标签不被挤成一字一行），
        /// 并且同一行内不互相重叠。此前「字体」组多一个按钮就被挤成三行、标签竖排，而自检全绿。
        /// </summary>
        private static void CheckRibbonLayout(Rect viewport)
        {
            var host = NewHost(PlatformKind.Windows);
            host.NewDeck();
            var page = host.Editor;
            page.Build(new Surface(), viewport);
            var ribbon = page.RibbonBounds;
            // 命中键与动作同名（如 format:bold、insertText、saveas）；排除菜单项与窗口按钮
            var buttons = page.RibbonTargets().Select(t => (t.Key, t.Rect)).ToList();
            Check("功能区有命令按钮可核对", buttons.Count >= 20, buttons.Count.ToString());
            var outside = buttons.Where(b => b.Rect.X < ribbon.X - 0.01 || b.Rect.Right > ribbon.Right + 0.01
                || b.Rect.Y < ribbon.Y - 0.01 || b.Rect.Bottom > ribbon.Bottom + 0.01).Select(b => b.Key + "@" + b.Rect).ToList();
            Check("功能区按钮全部落在功能区内（没有溢出或被裁掉）", outside.Count == 0, string.Join(" ; ", outside));
            // 功能区与 PowerPoint 一样混排大按钮、带字小按钮与纯图标按钮：只要求每个按钮都够点（宽 ≥ 22、高 ≥ 18）。
            var narrow = buttons.Where(b => b.Rect.W < 22 || b.Rect.H < 18).Select(b => b.Key + " " + b.Rect.W.ToString("0") + "x" + b.Rect.H.ToString("0")).ToList();
            Check("功能区按钮都够点（宽 ≥ 22、高 ≥ 18）", narrow.Count == 0, string.Join(" ; ", narrow));
            var overlaps = new List<string>();
            for (var i = 0; i < buttons.Count; i++)
                for (var j = i + 1; j < buttons.Count; j++)
                {
                    var a = buttons[i].Rect; var b = buttons[j].Rect;
                    if (a.X < b.Right - 0.5 && b.X < a.Right - 0.5 && a.Y < b.Bottom - 0.5 && b.Y < a.Bottom - 0.5)
                        overlaps.Add(buttons[i].Key + "×" + buttons[j].Key);
                }
            Check("功能区按钮互不重叠", overlaps.Count == 0, string.Join(" ; ", overlaps));
        }

        /// <summary>段落格式（加粗 / 对齐 / 字号）走界面层：每个场景独立建稿，互不牵连。</summary>
        private static void CheckParagraphFormat(string dir, Rect viewport)
        {
            CheckFormatOnSelectedObject(dir, viewport);
            CheckFormatWhileEditing(viewport);
            CheckEnterKeepsParagraphFormat(viewport);
            CheckReclickKeepsTypedText(viewport);
            CheckOverflowParagraphsVisible(dir, viewport);
            CheckBoldThickensStrokes(viewport);
            CheckMixedRunsLayout();
            CheckPresetShapeOutlines();
            CheckPlaceholderTypingHasNoBullet(viewport);
            CheckSaveKeepsEditing();
            CheckFormatInShowAndFile(dir, viewport);
        }

        /// <summary>空占位符里输入（含回车换段）不得带项目符号；此前占位符以“带圆点”起始，并写进了 .pptx。</summary>
        private static void CheckPlaceholderTypingHasNoBullet(Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("标题");
            page.Handle(InputEvent.KeyPress("Enter"));
            page.TypeText("第二行");
            page.CommitTextForTest();
            var paras = ObjectParagraphs(page, title);
            Check("标题里输入的段落不带项目符号", paras.Count == 2 && paras.All(p => !p.Bullet), Describe(paras));

            // 正文占位符相反：默认带项目符号（与 PowerPoint 一致），标题、副标题没有。
            var content = NewDeckPage(viewport);
            content.RunAction("newSlide");
            var slide = content.Slides.First(s => s.Objects.Any(o => o.Placeholder == PlaceholderCapability.Body));
            var body = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Body).Id;
            content.DoubleClickObject(body, 1000);
            content.TypeText("正文要点");
            content.CommitTextForTest();
            var bodyParas = ObjectParagraphs(content, body);
            Check("正文占位符里输入的段落默认带项目符号", bodyParas.Count == 1 && bodyParas[0].Bullet, Describe(bodyParas));
        }

        /// <summary>保存时把输入中的文字写进文稿，但不结束编辑（与 PowerPoint 一致）。</summary>
        private static void CheckSaveKeepsEditing()
        {
            var page = NewDeckPage(new Rect(0, 0, 1280, 800), out var host);
            var file = Path.Combine(Path.GetTempPath(), "vp-save-while-editing-" + Guid.NewGuid().ToString("N") + ".pptx");
            try
            {
                var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
                page.DoubleClickObject(title, 1000);
                page.TypeText("保存时仍在编辑");
                host.Save(file);
                var committed = ObjectParagraphs(page, title);
                Check("保存后输入中的文字已写进文稿", committed.Count == 1 && committed[0].Text == "保存时仍在编辑", Describe(committed));
                Check("保存后仍处于文字编辑状态", page.IsTextEditing);
                page.TypeText("二");
                page.CommitTextForTest();
                Check("保存后可以继续输入", ObjectParagraphs(page, title)[0].Text == "保存时仍在编辑二");
            }
            finally
            {
                page.CommitTextForTest();
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        /// <summary>
        /// 占位符里放不下的段落必须继续向下显示（编辑中与提交后都是），而不是画到边界就停。
        /// 此前超出占位符边界的段落一律不画：在标题框里回车后输入的第二段在画布上看不见，像是输入丢失。
        /// </summary>
        private static void CheckOverflowParagraphsVisible(string dir, Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var title = page.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.IsTextBearing).Id;
            page.DoubleClickObject(title, 1000);
            page.TypeText("第一段");
            var box = page.ObjectRect(title);
            // 对照：只有一段时，标题框底边之下应当没有墨迹。
            var single = InkBelow(page, viewport, box);
            // 标题框容得下两行；连续回车输入到第四段，超出的段落落在框底之下，不得被裁掉。
            foreach (var extra in new[] { "第二段", "第三段", "第四段" })
            {
                page.Handle(InputEvent.KeyPress("Enter"));
                page.TypeText(extra);
            }
            // 第二段位于第一段正下方：取标题框底边之下、第二段文字所在的那一行，数一数落在其中的墨迹像素。
            var editing = InkBelow(page, viewport, box);
            SaveShot(RenderPage(page, (int)viewport.W, (int)viewport.H, 2), Path.Combine(dir, "sc-overflow-editing.png"));
            page.CommitTextForTest();
            var committed = InkBelow(page, viewport, box);
            SaveShot(RenderPage(page, (int)viewport.W, (int)viewport.H, 2), Path.Combine(dir, "sc-overflow-committed.png"));
            Check("标题框里回车输入、超出框高的段落在编辑中可见", editing > 50, "ink=" + editing);
            Check("提交后超出框高的段落仍可见", committed > 50, "ink=" + committed);
            Check("只有一段时标题框下方没有墨迹（对照）", single < 5, "ink=" + single);
        }

        /// <summary>标题框底边以下、宽度范围内的墨迹像素数（2 倍采样）。</summary>
        private static int InkBelow(Page page, Rect viewport, Rect box)
        {
            const double scale = 2;
            var r = RenderPage(page, (int)viewport.W, (int)viewport.H, scale);
            var w = (int)Math.Round(viewport.W * scale);
            var px = r.Pixels;
            var ink = 0;
            var x0 = (int)(box.X * scale); var x1 = (int)(box.Right * scale);
            // 标题框下方紧挨着副标题占位符的边框线，从框底往下 0.08 个框高开始取样，避开这条线。
            var y0 = (int)((box.Bottom + box.H * 0.08) * scale);
            var y1 = (int)((box.Bottom + box.H * 0.75) * scale);
            for (var y = y0; y < y1 && y * w * 4 + 4 <= px.Length; y++)
                for (var x = x0; x < x1; x++)
                {
                    var i = (y * w + x) * 4;
                    if (px[i] < 100 && px[i + 1] < 100 && px[i + 2] < 100) ink++;
                }
            return ink;
        }

        /// <summary>
        /// 加粗必须真的加粗笔画。此前粗体只把字宽放大 3%，画出来的笔画与常规字重一模一样，
        /// 按了 Ctrl+B 肉眼看不出任何变化。
        /// </summary>
        /// <summary>段内混排：画出来的小段、光标位置、点击定位三者一致；用户改过的属性整段统一。</summary>
        private static void CheckMixedRunsLayout()
        {
            const string text = "Hello World link";
            TextParagraph Make() => new TextParagraph(text)
            {
                RunFormat = new TextRunFormat(text, new[]
                {
                    new TextSpan(0, 6, true, false, false, "FF0000"),
                    new TextSpan(6, 5, false, true, true, null),
                    new TextSpan(11, 5, false, false, false, null),
                }, false, false, false, null),
            };
            var box = new Rect(0, 0, 900, 200);
            var p = Make();
            var layout = SlideTextLayout.Build(box, SlideObjectKind.TextBox, PlaceholderCapability.None, new[] { p }, new Theme(), 1.0 / 9525);
            var line = layout.Lines[0];
            var segs = line.Segments;
            Check("混排：一行按格式切成三小段", layout.Lines.Count == 1 && segs != null && segs.Count == 3
                && segs[0].Length == 6 && segs[1].Start == 6 && segs[2].Start == 11, segs == null ? "无" : segs.Count.ToString());
            if (segs == null || segs.Count != 3) return;
            Check("混排：各小段各用自己的字重 / 颜色 / 斜体 / 下划线",
                segs[0].Style.Weight == Tokens.WeightSemibold && segs[0].Style.Color.Equals(Tokens.Parse("FF0000")) && !segs[0].Italic
                && segs[1].Style.Weight == Tokens.WeightRegular && segs[1].Italic && segs[1].Underline
                && !segs[2].Italic && !segs[2].Underline && !segs[2].Style.Color.Equals(Tokens.Parse("FF0000")));

            var surface = new Surface();
            SlideRenderer.DrawLayout(surface, layout);
            var texts = surface.Commands.Where(c => c.Kind == CommandKind.Text).ToList();
            var bars = surface.Commands.Where(c => c.Kind != CommandKind.Text).ToList();
            Check("混排：画成三条文字指令，文字拼起来是原文", texts.Count == 3 && string.Concat(texts.Select(c => c.Text)) == text
                && texts[1].Italic && !texts[0].Italic, texts.Count.ToString());
            Check("混排：每小段的起点等于光标在该处的位置", texts.Count == 3
                && Math.Abs(texts[1].Rect.X - layout.Caret(0, 6).X) < 0.01 && Math.Abs(texts[2].Rect.X - layout.Caret(0, 11).X) < 0.01
                && texts[1].Rect.X > texts[0].Rect.X && texts[2].Rect.X > texts[1].Rect.X);
            Check("混排：只有带下划线的那一小段画了下划线", bars.Count == 1 && Math.Abs(bars[0].Rect.X - texts[1].Rect.X) < 0.01
                && Math.Abs(bars[0].Rect.Right - texts[2].Rect.X) < 0.01, bars.Count.ToString());
            var roundTrip = true;
            for (var i = 0; i <= text.Length; i++)
                roundTrip &= SlideTextLayout.OffsetAt(line, layout.Caret(0, i).X + 0.01) == i;
            Check("混排：点在每个光标位置上都落回同一个字符下标", roundTrip);

            var plain = SlideTextLayout.Build(box, SlideObjectKind.TextBox, PlaceholderCapability.None, new[] { new TextParagraph(text) }, new Theme(), 1.0 / 9525);
            Check("混排：加粗的小段比常规字略宽，整行宽度随之变化", line.WidthTo(6) > plain.Lines[0].WidthTo(6)
                && Math.Abs((line.Width - line.WidthTo(6)) - (plain.Lines[0].Width - plain.Lines[0].WidthTo(6))) < 0.01);

            // 用户把整段设成加粗、换了颜色：这两项整段统一，没动过的斜体 / 下划线仍按各段原样。
            var edited = Make();
            edited.Bold = true; edited.Color = "0000FF";
            var el = SlideTextLayout.Build(box, SlideObjectKind.TextBox, PlaceholderCapability.None, new[] { edited }, new Theme(), 1.0 / 9525).Lines[0];
            Check("混排：整段改过的属性统一显示，没改的属性仍按各段原样", el.Segments != null
                && el.Segments.All(g => g.Style.Weight == Tokens.WeightSemibold && g.Style.Color.Equals(Tokens.Parse("0000FF")))
                && el.Segments.Any(g => g.Italic) && el.Segments.Any(g => !g.Italic));

            // 改字：在 Hello 后面键入，新字沿用前一段的格式（加粗红字）。
            var typed = Make();
            typed.Text = "Hello Big World link";
            var tl = SlideTextLayout.Build(box, SlideObjectKind.TextBox, PlaceholderCapability.None, new[] { typed }, new Theme(), 1.0 / 9525).Lines[0];
            Check("混排：键入的新字沿用光标前那一段的格式", tl.Segments != null && tl.Segments.Count == 3 && tl.Segments[0].Length == 10
                && tl.Segments[0].Style.Weight == Tokens.WeightSemibold, tl.Segments == null ? "无" : tl.Segments[0].Length.ToString());

            // 窄框折行：各行长度之和等于原文长度，小段不跨行。
            var narrow = SlideTextLayout.Build(new Rect(0, 0, 150, 400), SlideObjectKind.TextBox, PlaceholderCapability.None, new[] { Make() }, new Theme(), 1.0 / 9525);
            Check("混排：折行后各行长度之和等于原文，每行的小段正好铺满该行", narrow.Lines.Count > 1
                && narrow.Lines.Sum(l => l.Length) == text.Length
                && narrow.Lines.All(l => l.Segments != null && l.Segments.Sum(g => g.Length) == l.Length), narrow.Lines.Count.ToString());
        }

        /// <summary>预设形状与旋转：轮廓点位正确，画成“多边形填充 + 闭合描边”，普通矩形仍走原来的矩形指令。</summary>
        private static void CheckPresetShapeOutlines()
        {
            var box = new Rect(100, 50, 200, 100);
            var tri = PresetShapes.Outline("triangle", box);
            Check("预设形状：三角形的三个顶点在上中、右下、左下", tri != null && tri.Count == 3
                && tri[0] == (200.0, 50.0) && tri[1] == (300.0, 150.0) && tri[2] == (100.0, 150.0));
            var arrow = PresetShapes.Outline("rightArrow", box);
            Check("预设形状：块箭头 7 个点，箭尖在右侧中点", arrow != null && arrow.Count == 7 && arrow[3] == (300.0, 100.0));
            var round = PresetShapes.Outline("roundRect", box);
            Check("预设形状：圆角矩形的点都在框内，四角被切掉", round != null && round.Count >= 16
                && round.All(p => p.X >= 100 - 0.001 && p.X <= 300 + 0.001 && p.Y >= 50 - 0.001 && p.Y <= 150 + 0.001)
                && !round.Any(p => Math.Abs(p.X - 100) < 0.5 && Math.Abs(p.Y - 50) < 0.5));
            Check("预设形状：不认识的形状名返回空（按矩形画）", PresetShapes.Outline("cloudCallout", box) == null && PresetShapes.Outline(null, box) == null);
            var rect = PresetShapes.Rectangle(box);
            PresetShapes.Rotate(rect, box, 90);
            Check("旋转：矩形绕中心顺时针转 90° 后左上角到了右上方", Math.Abs(rect[0].X - 250) < 0.001 && Math.Abs(rect[0].Y - 0) < 0.001
                && Math.Abs(rect[2].X - 150) < 0.001 && Math.Abs(rect[2].Y - 200) < 0.001, rect[0].X + "," + rect[0].Y);

            Surface Draw(string preset, double rotation)
            {
                var surface = new Surface();
                SlideRenderer.DrawObject(surface, box, new SlideRenderer.RenderableObject
                {
                    Kind = SlideObjectKind.Shape, Geometry = ShapeGeometry.Rectangle, FillColor = "70AD47", LineColor = "000000", LineWidthEmu = 12700,
                    PresetShape = preset, RotationDeg = rotation,
                }, new CanvasTransform(new SlideSize(12192000, 6858000), new Rect(0, 0, 1280, 720)), false, false);
                return surface;
            }
            var plain = Draw(null, 0);
            var triangle = Draw("triangle", 0);
            var turned = Draw(null, 30);
            Check("预设形状：三角形画成多边形填充加闭合描边，普通矩形仍是矩形指令",
                triangle.Commands.Any(c => c.Kind == CommandKind.Polygon && c.Points.Count == 3)
                && triangle.Commands.Any(c => c.Kind == CommandKind.Path && c.Closed)
                && !plain.Commands.Any(c => c.Kind == CommandKind.Polygon) && plain.Commands.Any(c => c.Kind == CommandKind.Fill));
            Check("旋转：转过的矩形画成四点多边形", turned.Commands.Any(c => c.Kind == CommandKind.Polygon && c.Points.Count == 4
                && Math.Abs(c.Points[0].Y - c.Points[1].Y) > 1));
        }

        private static void CheckBoldThickensStrokes(Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var sub = SeedSubtitle(page, "加粗测试");
            page.ClickObject(sub);
            var regular = InkOf(page, viewport, sub);
            page.Handle(InputEvent.KeyPress("b", true));
            var bold = InkOf(page, viewport, sub);
            Check("加粗后笔画更粗（墨迹像素增加）", bold > regular * 1.15,
                "regular=" + regular + " bold=" + bold);
            page.Handle(InputEvent.KeyPress("b", true));
            Check("取消加粗后恢复原样", InkOf(page, viewport, sub) == regular, "regular=" + regular + " now=" + InkOf(page, viewport, sub));
        }

        /// <summary>
        /// 对象范围内的墨迹量（2 倍采样）：每个像素按“离白有多远”累加。
        /// 加粗是向外扩一圈、边缘像素只是变灰，按“深色像素个数”数不出来，所以要按暗度累计。
        /// </summary>
        private static long InkOf(EditorPage page, Rect viewport, Guid objectId)
        {
            const double scale = 2;
            var box = page.ObjectRect(objectId);
            var r = RenderPage(page, (int)viewport.W, (int)viewport.H, scale);
            var w = (int)Math.Round(viewport.W * scale);
            var px = r.Pixels;
            long ink = 0;
            var x0 = (int)(box.X * scale); var x1 = (int)(box.Right * scale);
            var y0 = (int)((box.Y + box.H * 0.25) * scale); var y1 = (int)((box.Bottom - box.H * 0.25) * scale);
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var i = (y * w + x) * 4;
                    if (i + 2 >= px.Length) continue;
                    ink += (255 - px[i]) + (255 - px[i + 1]) + (255 - px[i + 2]);
                }
            return ink;
        }

        /// <summary>场景 1：只选中对象时，格式快捷键作用于该对象的全部段落，每按一次是一步撤销。</summary>
        private static void CheckFormatOnSelectedObject(string dir, Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var body = SeedSubtitle(page, "第一段", "第二段");
            var baseline = RenderPage(page, 1280, 800);

            var handled = new[] { "b", "e", "]" }.Select(k => page.Handle(InputEvent.KeyPress(k, true))).ToList();
            Check("Ctrl+B / Ctrl+E / Ctrl+] 被编辑页接住", handled.All(h => h), string.Join(",", handled));

            var paras = ObjectParagraphs(page, body);
            Check("Ctrl+B 给所选对象全部段落加粗", paras.Count == 2 && paras.All(p => p.Bold), Describe(paras));
            Check("Ctrl+E 段落居中", paras.All(p => p.Alignment == ParagraphAlignment.Center), Describe(paras));
            Check("Ctrl+] 字号升到下一档（副标题默认 32pt → 36pt）", paras.All(p => p.SizePt == 36), Describe(paras));

            var after = RenderPage(page, 1280, 800);
            var sim = Rasterizer.Similarity(baseline.Pixels, after.Pixels);
            Check("格式改变后画布画面变化", sim < 0.9999, sim.ToString("0.000000", CultureInfo.InvariantCulture));
            SaveShot(after, Path.Combine(dir, "format-bold-center.png"));

            page.Handle(InputEvent.KeyPress("b", true));
            Check("再按 Ctrl+B 取消加粗", ObjectParagraphs(page, body).All(p => !p.Bold), Describe(ObjectParagraphs(page, body)));

            var undoAll = Enumerable.Range(0, 4).All(_ => page.Editor.Undo().Ok);
            paras = ObjectParagraphs(page, body);
            Check("格式改动可逐步撤销（4 步）后回到无格式", undoAll && paras.Count == 2
                && paras.All(p => !p.Bold && p.SizePt == 0 && p.Alignment == ParagraphAlignment.Left), Describe(paras));
        }

        /// <summary>场景 2：正在编辑文字时，格式快捷键只作用于光标所在段。</summary>
        private static void CheckFormatWhileEditing(Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var body = SeedSubtitle(page, "第一段", "第二段");
            // 双击进入文字编辑（与 PowerPoint 一致），光标落在最后一段
            page.DoubleClickObject(body, 1000);
            Check("双击进入文字编辑", page.IsTextEditing, "editing=" + page.IsTextEditing);

            // 光标默认在最后一段（第二段）
            page.Handle(InputEvent.KeyPress("]", true));
            page.Handle(InputEvent.KeyPress("b", true));
            page.CommitTextForTest();

            var paras = ObjectParagraphs(page, body);
            Check("编辑态下 Ctrl+] / Ctrl+B 只改光标所在段",
                paras.Count == 2 && paras[0].SizePt == 0 && !paras[0].Bold && paras[1].SizePt == 36 && paras[1].Bold, Describe(paras));
        }

        /// <summary>
        /// 编辑中再次点击同一个文本框（双击、点一下挪光标）不能丢掉正在输入的文字。
        /// 此前只有点到别的对象才提交编辑，同一对象会用旧内容重新开始编辑，刚输入的文字因此消失。
        /// </summary>
        private static void CheckReclickKeepsTypedText(Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var sub = SeedSubtitle(page, "");
            page.ClickObject(sub);
            page.Handle(InputEvent.KeyPress("Enter"));
            page.TypeText("一二三四");
            Check("点击前正在编辑", page.IsTextEditing);
            // 同一对象上再按一次鼠标（两次按下间隔 40ms，即双击）
            page.DoubleClickObject(sub, 1000);
            Check("双击后仍在编辑且已输入的文字保留",
                page.IsTextEditing && string.Join("", page.EditingParagraphs.Select(p => p.Text)).Contains("一二三四"),
                string.Join("|", page.EditingParagraphs.Select(p => p.Text)));
            page.TypeText("五六");
            page.CommitTextForTest();
            var saved = string.Join("", ObjectParagraphs(page, sub).Select(p => p.Text));
            // 双击会把光标挪到点击处（与 PowerPoint 一致），后输入的字插在光标位置：只要求两次输入的字都还在。
            Check("提交后前后两次输入都在", "一二三四五六".All(ch => saved.IndexOf(ch) >= 0) && saved.Length == 6, saved);
        }

        /// <summary>回车新建的段落沿用当前段落的级别与格式（与 PowerPoint 一致）；Tab 才降级。</summary>
        private static void CheckEnterKeepsParagraphFormat(Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var body = SeedSubtitle(page, "第一段");
            page.DoubleClickObject(body, 1000);
            page.Handle(InputEvent.KeyPress("b", true));
            page.Handle(InputEvent.KeyPress("e", true));
            page.Handle(InputEvent.KeyPress("]", true));
            Check("回车前的段落带格式", page.EditingParagraphs[0].Bold && page.EditingParagraphs[0].SizePt == 36);

            page.Handle(InputEvent.KeyPress("Enter"));
            var editing = page.EditingParagraphs;
            Check("回车新建的段落与上一段同级、同格式",
                editing.Count == 2 && editing[1].Level == editing[0].Level && editing[1].Bold
                && editing[1].SizePt == 36 && editing[1].Alignment == ParagraphAlignment.Center, Describe(editing));

            page.Handle(InputEvent.KeyPress("Tab"));
            Check("Tab 仍然把当前段降一级", page.EditingParagraphs[1].Level == 2, Describe(page.EditingParagraphs));
            page.CommitTextForTest();
            var saved = ObjectParagraphs(page, body);
            Check("提交后两段都保留格式", saved.Count == 2 && saved.All(p => p.Bold && p.SizePt == 36), Describe(saved));
        }

        /// <summary>场景 3：放映画面命令与保存后的文件都带上段落格式。</summary>
        private static void CheckFormatInShowAndFile(string dir, Rect viewport)
        {
            var page = NewDeckPage(viewport);
            var body = SeedSubtitle(page, "居中加粗");
            page.ClickObject(body);
            page.Handle(InputEvent.KeyPress("b", true));
            page.Handle(InputEvent.KeyPress("e", true));

            var ops = ShowRenderer.SlideOps(DeckPresenter.Project(page.Editor.Deck).Slides[0],
                new ShowRenderer.StageTransform(SlideDeck.DefaultSlideCx, SlideDeck.DefaultSlideCy, new RectD(0, 0, 960, 540)));
            var textOps = ops.Where(o => o.Kind == ShowOpKind.Text).ToList();
            Check("放映文字命令带加粗与居中", textOps.Any(o => o.Bold && o.Alignment == TextAlignment.Center), textOps.Count.ToString());

            // 第二页用四个文本框分别覆盖加粗、居中、字号、右对齐，供 PowerPoint 读回核对。
            page.RunAction("newSlide");
            var boxIndex = 0;
            foreach (var (text, keys) in new[] { ("右对齐", new[] { "r" }), ("放大字号", new[] { "]", "]" }), ("缩小字号", new[] { "[", "[" }), ("加粗", new[] { "b" }) })
            {
                page.Build(new Surface(), viewport);
                page.PlaceWithTool("insertText", 0.1, 0.1 + 0.2 * boxIndex++);
                page.Build(new Surface(), viewport);
                page.TypeText(text);
                page.CommitTextForTest();
                page.ClickObject(page.SelectedObjectId.Value);
                foreach (var k in keys) page.Handle(InputEvent.KeyPress(k, true));
            }

            var file = Path.Combine(dir, "format-deck.pptx");
            page.Editor.Save(file);
            var reopened = new SlideEditorSession(new PptxPresentationStore());
            reopened.Open(file);
            var saved = reopened.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.SubTitle).Paragraphs;
            Check("保存后重开：加粗与居中都在", saved.Count == 1 && saved[0].Bold && saved[0].Alignment == ParagraphAlignment.Center, Describe(saved));
            var boxes = reopened.Deck.Slides[1].Objects.Where(o => o.Paragraphs.Count > 0).ToDictionary(o => o.Paragraphs[0].Text, o => o.Paragraphs[0]);
            Check("保存后重开：右对齐 / 放大 / 缩小 / 加粗四项都在",
                boxes["右对齐"].Alignment == ParagraphAlignment.Right && boxes["放大字号"].SizePt == 24 && boxes["缩小字号"].SizePt == 14 && boxes["加粗"].Bold,
                string.Join(" | ", boxes.Select(kv => kv.Key + ":" + kv.Value.Bold + "/" + kv.Value.SizePt + "/" + kv.Value.Alignment)));
        }

        private static EditorPage NewDeckPage(Rect viewport) => NewDeckPage(viewport, out _);

        /// <summary>新建一份空白文稿并完成首次布局；同时给出装配层，供需要设置文件对话框的检查使用。</summary>
        private static EditorPage NewDeckPage(Rect viewport, out AppHost host)
        {
            host = NewHost(PlatformKind.Windows);
            host.NewDeck();
            var page = host.Editor;
            page.Build(new Surface(), viewport);
            return page;
        }

        /// <summary>给副标题占位符写入若干段文字；返回该对象 id。不点击：由各场景自己决定单击选中还是双击编辑。</summary>
        private static Guid SeedSubtitle(EditorPage page, params string[] texts)
        {
            var sub = page.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.SubTitle);
            SetPlaceholderText(page, PlaceholderCapability.SubTitle, texts.Select(t => new TextParagraph(t)).ToArray());
            page.Build(new Surface(), new Rect(0, 0, 1280, 800));
            return sub.Id;
        }

        private static List<TextParagraph> ObjectParagraphs(EditorPage page, Guid id) =>
            page.Slides.SelectMany(s => s.Objects).First(o => o.Id == id).Paragraphs.ToList();

        private static string Describe(IEnumerable<TextParagraph> paragraphs) =>
            string.Join(" | ", paragraphs.Select(p => p.Text + ":" + p.Bold + "/" + p.SizePt + "/" + p.Alignment));

        private static void SetPlaceholderText(EditorPage page, PlaceholderCapability cap, IReadOnlyList<TextParagraph> paragraphs)
        {
            var slide = page.Slides[page.SelectedSlideIndex];
            var obj = slide.Objects.First(o => o.Kind == SlideObjectKind.Placeholder && o.Placeholder == cap);
            var result = page.Editor.SetText(new TextEditRequest
            {
                SlideId = slide.Id,
                ObjectId = obj.Id,
                Paragraphs = paragraphs,
            });
            if (!result.Ok) throw new InvalidOperationException("写入占位符文本失败：" + result.Message);
            page.SelectObject(obj.Id);
        }

        private static string FirstPixelDiff(byte[] a, byte[] b, int width)
        {
            for (var i = 0; i < a.Length; i += 4)
            {
                if (a[i] == b[i] && a[i + 1] == b[i + 1] && a[i + 2] == b[i + 2]) continue;
                var p = i / 4;
                return $"首处差异 ({p % width},{p / width}) {a[i + 2]},{a[i + 1]},{a[i]}" + (a.Length > i + 3 ? $" a={a[i + 3]}" : "")
                     + $" vs {b[i + 2]},{b[i + 1]},{b[i]}" + (b.Length > i + 3 ? $" a={b[i + 3]}" : "");
            }
            return "无差异";
        }

        private static IEnumerable<DrawCommand> StripTitleBar(IReadOnlyList<DrawCommand> commands, double titleHeight)
        {
            foreach (var c in commands)
                if (c.Rect.Y >= titleHeight - 0.01) yield return c;
        }

        private static string StripPosition(string key) =>
            System.Text.RegularExpressions.Regex.Replace(key, @"^-?\d+(\.\d+)?;.*$\|", "|");

        private static string FirstIndexDiff(List<string> a, List<string> b)
        {
            var n = Math.Min(a.Count, b.Count);
            for (var i = 0; i < n; i++)
                if (a[i] != b[i]) return i + ": " + a[i] + " ≠ " + b[i];
            return n < Math.Max(a.Count, b.Count) ? "尾部长度不同" : "无";
        }

        private static List<Rect> pageTargets(Page page, string[] keys)
        {
            var rects = new List<Rect>();
            foreach (var k in keys)
                foreach (var t in page.Targets)
                    if (t.Key == k) rects.Add(t.Rect);
            return rects;
        }

        private static IEnumerable<DrawCommand> FilterOut(IReadOnlyList<DrawCommand> commands, List<Rect> excluded)
        {
            foreach (var c in commands)
            {
                var skip = false;
                foreach (var e in excluded)
                    if ((Math.Abs(c.Rect.X - e.X) < 0.01 && Math.Abs(c.Rect.Y - e.Y) < 0.01)) { skip = true; break; }
                if (!skip) yield return c;
            }
        }

        private static long CountNonWhite(Rasterizer r)
        {
            var count = 0L;
            var px = r.Pixels;
            for (var i = 0; i < px.Length; i += 4)
                if (px[i] < 250 || px[i + 1] < 250 || px[i + 2] < 250) count++;
            return count;
        }

        private static AppHost NewHost(PlatformKind platform)
        {
            var host = new AppHost(new PptxPresentationStore(), platform);
            host.FileDialog = (action, path) => (path ?? Path.Combine(_outDir, "dialog.pptx"), false);
            return host;
        }

        /// <summary>按指定像素尺寸渲染整个页面（页面以设计单位布局，栅格器按比例换算到设备像素）。</summary>
        /// <summary>
        /// 写一张指定尺寸的纯色 PNG（用来验证插入图片链路）。直接复用界面层的光栅器与 PNG 编码，
        /// 保证测试素材与产品输出同一种格式、不会出现“测试能读、图片工具不能读”的素材。
        /// </summary>
        public static void WriteTestPng(string path, int width, int height)
        {
            var surface = new Surface();
            surface.Fill(new Rect(0, 0, width, height), Tokens.Parse(Tokens.Brand));
            var raster = new Rasterizer(width, height);
            raster.Render(surface);
            File.WriteAllBytes(path, raster.ToPng());
        }

        /// <summary>
        /// 播放控制条：居中、距底 32、宽 320，填充色 #2A2D33、不透明度 0.92（与幻灯片背景不混）。
        /// 半透明填充按不透明度还原后比对 RGB。
        /// </summary>
        private static bool HasControlBar(Surface surface) =>
            surface.Commands.Any(c => c.Kind == CommandKind.Fill && Math.Abs(c.Rect.W - 320) < 0.01
                && c.Fill.A == Argb.WithAlpha(Tokens.Parse("#2A2D33"), 0.92).A
                && c.Fill.R == Tokens.Parse("#2A2D33").R && c.Fill.G == Tokens.Parse("#2A2D33").G
                && c.Fill.B == Tokens.Parse("#2A2D33").B);

        private static bool PlayerViewVisible(Surface surface) =>
            CountPresenterLines(surface) > 0;

        /// <summary>讲者视图叠层的内容行数：叠层固定带“第 N / M 页”与“下一页：…”两行，按此判定其存在。</summary>
        private static int CountPresenterLines(Surface surface) =>
            surface.Commands.Count(c => c.Kind == CommandKind.Text && !string.IsNullOrEmpty(c.Text)
                && (c.Text.StartsWith("第 ", StringComparison.Ordinal) || c.Text.StartsWith("下一页：", StringComparison.Ordinal)));

        /// <summary>
        /// 文字不重叠：文字绘制指令互相覆盖（超过 60% 重合）即视为排版缺陷。
        /// 用于走查页面时检查标签与控件、按钮文案之间的挤压。
        /// </summary>
        public static List<string> FindTextOverlaps(Surface surface)
        {
            var texts = new List<DrawCommand>();
            foreach (var c in surface.Commands)
                if (c.Kind == CommandKind.Text && !string.IsNullOrEmpty(c.Text) && c.Rect.W > 2 && c.Rect.H > 2) texts.Add(c);
            var overlaps = new List<string>();
            for (var i = 0; i < texts.Count; i++)
                for (var j = i + 1; j < texts.Count; j++)
                {
                    var a = texts[i].Rect;
                    var b = texts[j].Rect;
                    var w = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
                    var h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                    if (w <= 0 || h <= 0) continue;
                    var inter = w * h;
                    var smaller = Math.Min(a.W * a.H, b.W * b.H);
                    if (inter / smaller > 0.6)
                        overlaps.Add($"“{texts[i].Text}” {a} × “{texts[j].Text}” {b}");
                }
            return overlaps;
        }

        public static Rasterizer RenderPage(Page page, int width, int height, double scale = 1.0)
        {
            var surface = new Surface();
            page.Build(surface, new Rect(0, 0, width, height));
            var raster = new Rasterizer((int)(width * scale), (int)(height * scale), scale);
            raster.Render(surface);
            return raster;
        }

        private static void SaveShot(Rasterizer r, string path)
        {
            File.WriteAllBytes(path, r.ToPng());
        }
    }
}