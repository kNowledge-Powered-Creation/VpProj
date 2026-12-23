using System;
using System.IO;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Model;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Pages;
using VpProj.Ui.Shell;

namespace VpProj.Ui.Verify
{
    /// <summary>
    /// 走查截图：用同一页面渲染管线生成编辑页、设置页、放映页与演讲者视图的位图，
    /// 供逐条核对设计规范与双平台呈现（像素由软件光栅器生成，不依赖 GPU）。
    /// </summary>
    public static class Shots
    {
        public static void Capture(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var host = new AppHost(new PptxPresentationStore(), PlatformKind.Windows);
            host.NewDeck();
            var page = host.Editor;
            var viewport = new Rect(0, 0, 1280, 800);
            page.Build(new Surface(), viewport);

            // 第 1 页：标题幻灯片
            Set(page, PlaceholderCapability.Title, new[] { new TextParagraph("VP Proj 演示文稿", 1, false) });
            Set(page, PlaceholderCapability.SubTitle, new[] { new TextParagraph("界面组件与页面层交付说明", 1, false) });

            // 第 2 页：标题与内容 + 形状
            page.Click("newSlide");
            page.Build(new Surface(), viewport);
            Set(page, PlaceholderCapability.Title, new[] { new TextParagraph("设计规范落地", 1, false) });
            Set(page, PlaceholderCapability.Body, new[]
            {
                new TextParagraph("品牌紫 #9F67D2 仅用于品牌与关键操作", 1, true),
                new TextParagraph("4px 间距基准，字号 12—20px", 2, true),
                new TextParagraph("Lucide 线性图标 14—20px", 2, true),
            });
            page.PlaceWithTool("insertRect", 0.72, 0.62);
            page.Build(new Surface(), viewport);
            Save(EditorShot(page, 1280, 800), outDir, "01-editor-overview");

            // 版式下拉展开
            page.Click("layoutCombo");
            page.Build(new Surface(), viewport);
            Save(EditorShot(page, 1280, 800), outDir, "02-editor-layout-menu");
            page.Click("layoutCombo");

            // 主题窗格（含非法色值错误态）
            var dialogHost = new AppHost(new PptxPresentationStore(), PlatformKind.Windows);
            dialogHost.NewDeck();
            dialogHost.Editor.Build(new Surface(), viewport);
            dialogHost.Editor.Click("applyTheme");
            dialogHost.Editor.Build(new Surface(), viewport);
            dialogHost.Editor.Click("accentInput");
            dialogHost.Editor.ReplaceTextOnFocus("9F67D");
            dialogHost.Editor.RunAction("applyTheme");
            dialogHost.Editor.Build(new Surface(), viewport);
            Save(EditorShot(dialogHost.Editor, 1280, 800), outDir, "03-editor-theme-error");

            // 未保存确认弹窗
            dialogHost.RequestClose();
            dialogHost.Editor.Build(new Surface(), viewport);
            Save(EditorShot(dialogHost.Editor, 1280, 800), outDir, "04-dialog-unsaved");

            // 双平台对照（同一状态）
            var mac = new AppHost(new PptxPresentationStore(), PlatformKind.MacOS);
            mac.NewDeck();
            mac.Editor.Build(new Surface(), viewport);
            Save(EditorShot(page, 1280, 800), outDir, "05-platform-windows");
            Save(EditorShot(mac.Editor, 1280, 800), outDir, "06-platform-macos");

            // 放映：首页、演讲者视图、切换动画中间帧
            host.StartPresenting(0);
            var player = host.Player;
            var stageViewport = new Rect(0, 0, 1280, 720);
            player.Build(new Surface(), stageViewport);
            Save(Full(player, 1280, 720), outDir, "07-present-first");
            player.Handle(InputEvent.KeyPress("p"));
            player.Build(new Surface(), stageViewport);
            Save(Full(player, 1280, 720), outDir, "08-present-controls");
            player.Handle(InputEvent.KeyPress("p"));
            player.Next();
            player.AdvanceAnimation(120);
            player.Build(new Surface(), stageViewport);
            Save(Full(player, 1280, 720), outDir, "09-present-transition");
            player.SkipAnimation();
            player.GoTo(1);
            player.Build(new Surface(), stageViewport);
            Save(Full(player, 1280, 720), outDir, "10-present-second");
        }

        private static void Set(EditorPage page, PlaceholderCapability cap, System.Collections.Generic.IReadOnlyList<TextParagraph> paragraphs)
        {
            var slide = page.Slides[page.SelectedSlideIndex];
            var obj = slide.Objects.Find(o => o.Kind == SlideObjectKind.Placeholder && o.Placeholder == cap);
            if (obj == null) return;
            page.Editor.SetText(new VpProj.Edit.TextEditRequest { SlideId = slide.Id, ObjectId = obj.Id, Paragraphs = paragraphs });
            page.BuildDirty = true;
        }

        private static Rasterizer EditorShot(EditorPage page, int w, int h)
        {
            var surface = new Surface();
            page.Build(surface, new Rect(0, 0, w, h));
            var r = new Rasterizer(w, h);
            r.Render(surface);
            return r;
        }

        private static Rasterizer Full(Page page, int w, int h)
        {
            var surface = new Surface();
            page.Build(surface, new Rect(0, 0, w, h));
            var r = new Rasterizer(w, h);
            r.Render(surface);
            return r;
        }

        private static void Save(Rasterizer r, string dir, string name)
        {
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), r.ToPng());
        }
    }
}
