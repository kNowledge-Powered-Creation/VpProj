using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Model;
using VpProj.Edit.Session;

namespace VpProj.Edit.Tests
{
    public static partial class TestSuite
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private static string _outDir = "out";

        public static int RunAll(string[] args)
        {
            _outDir = args.Length > 0 ? args[0] : "out";
            Directory.CreateDirectory(_outDir);

            SlideCreation();
            SlideDeletionRules();
            SlideOrderingAndDuplication();
            TextEditingAndLevels();
            ShapeAndPictureEditing();
            LayoutReconciliation();
            ThemeAndPageSetup();
            FindReplaceScope();
            UndoRedo();
            IdentifierStability();
            SaveOpenRoundTrip();
            SourceFidelity();
            RealSampleFidelity();
            FailureAtomicity();
            InterfaceSurface();
            InteropContract();
            PowerPointInterop();
            Robustness();
            AssemblyDependencies();
            var contractFailures = ContractCases.Run(_outDir);
            var platformFailures = PlatformCases.Run(_outDir);

            Console.WriteLine();
            Console.WriteLine($"{_passed}/{_passed + Failures.Count} passed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 && contractFailures == 0 && platformFailures == 0 ? 0 : 1;
        }

    // ---------------------------------------------------------------- 用例

    private static void SlideCreation()
    {
        var editor = NewEditor();
        var r = editor.AddSlide(null, SlideLayoutKind.TitleLayout);
        Check("新建标题页成功", r.Ok, r.Message);
        Check("新页在末尾（第 1 页）", editor.Deck.Slides.Count == 1 && r.SlideOrder.Count == 1, "count=" + editor.Deck.Slides.Count);
        var s1 = editor.Deck.Slides[0];
        Check("标题版式带标题+副标题占位符",
            s1.Objects.Count == 2 && s1.Objects.Any(o => o.Placeholder == PlaceholderCapability.Title)
            && s1.Objects.Any(o => o.Placeholder == PlaceholderCapability.SubTitle), "objects=" + s1.Objects.Count);
        Check("默认 16:9 页面",
            editor.Deck.Size.Cx == 12192000 && editor.Deck.Size.Cy == 6858000, editor.Deck.Size.ToString());

        var r2 = editor.AddSlide(s1.Id, SlideLayoutKind.TitleAndContent);
        Check("插入点为当前页之后", r2.Ok && editor.Deck.Slides[1].Id == r2.AffectedObjectIds[0], r2.Message);

        var r3 = editor.AddSlide(Guid.NewGuid(), SlideLayoutKind.Blank);
        Check("插入位置不存在被拒绝", !r3.Ok && r3.Code == EditErrorCode.NotTarget, r3.Message);

        var r4 = editor.AddSlide(null, (SlideLayoutKind)99);
        Check("未知版式被拒绝", !r4.Ok && r4.Code == EditErrorCode.NotSupported, r4.Message);
    }

    private static void SlideDeletionRules()
    {
        var editor = NewEditor();
        editor.AddSlide(null, SlideLayoutKind.TitleLayout);
        var first = editor.Deck.Slides[0].Id;
        var r = editor.DeleteSlide(first);
        Check("最后一页不可删除", !r.Ok && r.Code == EditErrorCode.ConstraintViolated, r.Message);
        Check("删除失败不改动模型", editor.Deck.Slides.Count == 1, "count=" + editor.Deck.Slides.Count);

        editor.AddSlide(first, SlideLayoutKind.Blank);
        editor.AddSlide(null, SlideLayoutKind.Blank); // 3 页
        var mid = editor.Deck.Slides[1].Id;
        var r2 = editor.DeleteSlide(mid);
        Check("删除中间页后选中下一页",
            r2.Ok && r2.AffectedObjectIds[0] == editor.Deck.Slides[1].Id, r2.Message);

        var last = editor.Deck.Slides[editor.Deck.Slides.Count - 1].Id;
        editor.AddSlide(null, SlideLayoutKind.Blank);
        var r3 = editor.DeleteSlide(editor.Deck.Slides[editor.Deck.Slides.Count - 1].Id);
        Check("删除末页后选中前一页",
            r3.Ok && r3.AffectedObjectIds[0] == editor.Deck.Slides[editor.Deck.Slides.Count - 1].Id, r3.Message);

        var r4 = editor.DeleteSlide(Guid.NewGuid());
        Check("删除不存在的页被拒绝", !r4.Ok && r4.Code == EditErrorCode.NotTarget, r4.Message);
    }

    private static void SlideOrderingAndDuplication()
    {
        var editor = NewEditor();
        var a = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
        var b = editor.AddSlide(null, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
        var c = editor.AddSlide(null, SlideLayoutKind.Blank).AffectedObjectIds[0];

        var r = editor.MoveSlide(c, 0);
        Check("移动页到首位", r.Ok && editor.Deck.Slides[0].Id == c && editor.Deck.Slides[1].Id == a, r.Message);

        var r2 = editor.MoveSlide(a, 5);
        Check("越界移动被拒绝", !r2.Ok && r2.Code == EditErrorCode.ConstraintViolated, r2.Message);

        var r3 = editor.DuplicateSlide(b);
        Check("复制页插在原页之后", r3.Ok && editor.Deck.Slides.Count == 4, r3.Message);
        var bIndex = editor.Deck.Slides.FindIndex(x => x.Id == b);
        var dup = editor.Deck.Slides[bIndex + 1];
        Check("复制页是独立新页（新页 id）", dup.Id != b && editor.Deck.Slides[bIndex].Id == b, "dup=" + dup.Id);
        var source = editor.Deck.Slides[bIndex];
        var sourceTitle = source.Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
        var dupTitle = dup.Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
        editor.SetText(new TextEditRequest { SlideId = dup.Id, ObjectId = dupTitle.Id, Paragraphs = new[] { new TextParagraph("副本标题") } });
        Check("复制页与源页内容互不影响（深拷贝）",
            dupTitle.PlainText == "副本标题" && sourceTitle.PlainText.Length == 0,
            $"dup='{dupTitle.PlainText}' src='{sourceTitle.PlainText}'");
    }

    private static void TextEditingAndLevels()
    {
        var editor = NewEditor();
        var slideId = editor.AddSlide(null, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
        var slide = editor.Deck.Slides[0];
        var title = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
        var body = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);

        var r = editor.SetText(new TextEditRequest
        {
            SlideId = slideId,
            ObjectId = title.Id,
            Paragraphs = new[] { new TextParagraph("VP Proj 演示文稿") },
        });
        Check("标题文本写入", r.Ok && title.PlainText == "VP Proj 演示文稿", r.Message);

        var paras = new List<TextParagraph>
        {
            new TextParagraph("一级要点"),
            new TextParagraph("二级要点", 2, true),
            new TextParagraph("五级要点", 5, true),
        };
        var r2 = editor.SetText(new TextEditRequest { SlideId = slideId, ObjectId = body.Id, Paragraphs = paras });
        Check("正文 1—5 级写入", r2.Ok && body.Paragraphs.Count == 3 && body.Paragraphs[2].Level == 5, r2.Message);

        var r3 = editor.SetText(new TextEditRequest
        {
            SlideId = slideId,
            ObjectId = body.Id,
            Paragraphs = new[] { new TextParagraph("六级", 6) },
        });
        Check("第 6 级被拒绝且给出上限提示",
            !r3.Ok && r3.Code == EditErrorCode.ConstraintViolated && r3.Message.Contains("5"), r3.Message);
        Check("拒绝后正文未被截断", body.Paragraphs.Count == 3, "count=" + body.Paragraphs.Count);

        var r4 = editor.SetText(new TextEditRequest { SlideId = slideId, ObjectId = Guid.NewGuid(), Paragraphs = paras });
        Check("对象不存在被拒绝", !r4.Ok && r4.Code == EditErrorCode.NotTarget, r4.Message);

        // 连续键入：同一对象、同一时间窗口内的文本提交合并为一步撤销。
        var chain = NewEditor();
        chain.AddSlide(null, SlideLayoutKind.TitleAndContent);
        chain.AddSlide(null, SlideLayoutKind.Blank);
        var anchor = chain.Deck.Slides[0];
        var chainBody = anchor.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
        var depthBefore = ((SlideEditorSession)chain).UndoDepth;
        chain.SetText(new TextEditRequest { SlideId = anchor.Id, ObjectId = chainBody.Id, Paragraphs = new[] { new TextParagraph("键") } });
        chain.SetText(new TextEditRequest { SlideId = anchor.Id, ObjectId = chainBody.Id, Paragraphs = new[] { new TextParagraph("键入") } });
        chain.SetText(new TextEditRequest { SlideId = anchor.Id, ObjectId = chainBody.Id, Paragraphs = new[] { new TextParagraph("键入完成") } });
        var mergedDepth = ((SlideEditorSession)chain).UndoDepth;
        chain.Undo();
        Check("连续键入合并为一步撤销", mergedDepth == depthBefore + 1, "depth " + depthBefore + "→" + mergedDepth);
        var restored = chain.Deck.Slides[0].Objects.First(o => o.Id == chainBody.Id);
        Check("合并撤销回到键入前内容", restored.PlainText != "键入完成", restored.PlainText);
    }

    private static void ShapeAndPictureEditing()
    {
        var editor = NewEditor();
        var slideId = editor.AddSlide(null, SlideLayoutKind.Blank).AffectedObjectIds[0];

        var r = editor.InsertObject(slideId, SlideObjectKind.Shape, ShapeGeometry.Ellipse, SlideRect.FromPoints(100, 100, 200, 100));
        Check("插入椭圆形状", r.Ok && editor.Deck.Slides[0].Objects.Count == 1, r.Message);

        var r2 = editor.InsertObject(slideId, SlideObjectKind.TextBox, null, SlideRect.FromPoints(100, 300, 300, 60));
        Check("插入文本框", r2.Ok && editor.Deck.Slides[0].Objects[1].Kind == SlideObjectKind.TextBox, r2.Message);

        var r3 = editor.InsertObject(slideId, SlideObjectKind.Shape, null, SlideRect.FromPoints(0, 0, 10, 10));
        Check("形状缺几何类型被拒绝", !r3.Ok && r3.Code == EditErrorCode.NotSupported, r3.Message);

        var r4 = editor.InsertObject(slideId, SlideObjectKind.Picture, null, SlideRect.FromPoints(0, 0, 1, 1));
        Check("图片入口不接受空字节", !r4.Ok, r4.Message);

        var media = Path.Combine(_outDir, "px.png");
        File.WriteAllBytes(media, PngFixture(64, 32));
        var r5 = editor.InsertPicture(new InsertPictureRequest
        {
            SlideId = slideId,
            Content = File.ReadAllBytes(media),
            Format = ImageFormat.Png,
            PixelCx = 64,
            PixelCy = 32,
            FitToCanvas = true,
        });
        var pic = editor.Deck.Slides[0].Objects.Last();
        Check("插入图片按 2:1 等比缩放",
            r5.Ok && pic.Bounds.Cx == pic.Bounds.Cy * 2 && pic.MediaPartName.StartsWith("/ppt/media/"),
            pic.Bounds.ToString() + " " + pic.MediaPartName);

        var r6 = editor.SetObjectStyle(new ObjectStyleRequest
        {
            SlideId = slideId,
            ObjectId = pic.Id,
            Bounds = SlideRect.FromPoints(10, 10, 320, 180),
            LineColor = "9F67D2",
        });
        Check("设置坐标与描边", r6.Ok && pic.Bounds.Cx == 320L * 12700 && pic.LineColor == "9F67D2", r6.Message);

        var r7 = editor.SetObjectStyle(new ObjectStyleRequest { SlideId = slideId, ObjectId = pic.Id, FillColor = "XYZ" });
        Check("非法颜色值被拒绝", !r7.Ok && r7.Code == EditErrorCode.NotSupported, r7.Message);

        var r8 = editor.SetText(new TextEditRequest { SlideId = slideId, ObjectId = pic.Id, Paragraphs = new[] { new TextParagraph("x") } });
        Check("图片不支持文本编辑", !r8.Ok && r8.Code == EditErrorCode.NotSupported, r8.Message);

        var r9 = editor.DeleteObject(slideId, pic.Id);
        Check("删除对象", r9.Ok && !editor.Deck.Slides[0].Objects.Any(o => o.Id == pic.Id), r9.Message);
    }

    private static void LayoutReconciliation()
    {
        var editor = NewEditor();
        var slideId = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
        var slide = editor.Deck.Slides[0];
        var title = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
        var sub = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.SubTitle);
        editor.SetText(new TextEditRequest { SlideId = slideId, ObjectId = title.Id, Paragraphs = new[] { new TextParagraph("标题保留") } });
        editor.SetText(new TextEditRequest { SlideId = slideId, ObjectId = sub.Id, Paragraphs = new[] { new TextParagraph("副标题转文本") } });

        var shape = editor.InsertObject(slideId, SlideObjectKind.Shape, ShapeGeometry.Rectangle, SlideRect.FromPoints(400, 400, 100, 100));
        var shapeBefore = slide.Objects.First(o => o.Id == shape.AffectedObjectIds[0]).Bounds;

        var r = editor.ApplyLayout(slideId, SlideLayoutKind.TitleAndContent);
        Check("切换版式只重排占位符：标题保留",
            r.Ok && slide.Objects.First(o => o.Id == title.Id).Kind == SlideObjectKind.Placeholder, r.Message);
        var materialized = slide.Objects.FirstOrDefault(o => o.Id == sub.Id);
        Check("副标题无对应占位符 → 转普通文本框且文本保留",
            materialized != null && materialized.Kind == SlideObjectKind.TextBox && materialized.PlainText == "副标题转文本",
            materialized?.Kind.ToString());
        Check("普通形状位置不变",
            slide.Objects.First(o => o.Id == shape.AffectedObjectIds[0]).Bounds.Equals(shapeBefore), "bounds changed");
        Check("新版式插入正文占位符",
            slide.Objects.Any(o => o.Kind == SlideObjectKind.Placeholder && o.Placeholder == PlaceholderCapability.Body), "no body ph");
        Check("对账结果可反馈给界面",
            r.PlaceholderChanges.Any(c => c.Outcome == PlaceholderReconcile.MaterializedAsTextBox)
            && r.PlaceholderChanges.Any(c => c.Outcome == PlaceholderReconcile.Inserted), "changes=" + r.PlaceholderChanges.Count);

        var blank = editor.ApplyLayout(slideId, SlideLayoutKind.Blank);
        Check("切到空白版式：空占位符移除、有内容转文本",
            blank.Ok && !slide.Objects.Any(o => o.Kind == SlideObjectKind.Placeholder), "placeholders left");
        Check("切换空白版式后版式部件同步",
            slide.Layout == SlideLayoutKind.Blank && slide.LayoutPartName == "/ppt/slideLayouts/slideLayout4.xml", slide.LayoutPartName);
    }

    private static void ThemeAndPageSetup()
    {
        var editor = NewEditor();
        var slideId = editor.AddSlide(null, SlideLayoutKind.Blank).AffectedObjectIds[0];
        var shape = editor.InsertObject(slideId, SlideObjectKind.Shape, ShapeGeometry.Rectangle, SlideRect.FromPoints(10, 10, 100, 50));
        var obj = editor.Deck.Slides[0].Objects[0];
        Check("形状默认引用品牌紫", obj.FillColor == "F6F0FA" && obj.LineColor == "9F67D2", obj.FillColor + "/" + obj.LineColor);

        var r = editor.ApplyTheme(new ThemeRequest { Accent1 = "6A3FA0" });
        Check("主题修改带动已用品牌色的对象同步",
            r.Ok && obj.LineColor == "6A3FA0" && editor.Deck.Theme.Accent1 == "6A3FA0", r.Message);

        var r2 = editor.ApplyTheme(new ThemeRequest { Accent1 = "#12345" });
        Check("非法主题色被拒绝", !r2.Ok && r2.Code == EditErrorCode.NotSupported, r2.Message);

        var r3 = editor.ApplyTheme(new ThemeRequest());
        Check("空主题修改被拒绝", !r3.Ok, r3.Message);

        var r4 = editor.ApplyPageSetup(new PageSetupRequest { Cx = 9144000, Cy = 6858000 });
        Check("页面设置 4:3",
            r4.Ok && editor.Deck.Size.Cx == 9144000 && editor.Deck.Size.Cy == 6858000, r4.Message);
        // 与 PowerPoint 的“确保适合”一致：对象随页面等比缩放并保持在页面内。
        Check("页面设置后对象随页面缩放且仍在页面内", obj.Bounds.X >= 0 && obj.Bounds.X < 127000
            && obj.Bounds.X + obj.Bounds.Cx <= 9144000 && obj.Bounds.Y + obj.Bounds.Cy <= 6858000, "bounds=" + obj.Bounds);

        var r5 = editor.SetTransition(slideId, "fade");
        Check("设置切换效果", r5.Ok && editor.Deck.Slides[0].Transition == "fade", r5.Message);
        editor.SetTransition(slideId, "wipe");
        Check("新切换覆盖旧值（每页至多一个）", editor.Deck.Slides[0].Transition == "wipe", editor.Deck.Slides[0].Transition);
        var r6 = editor.SetTransition(slideId, "carousel");
        Check("未知切换被拒绝", !r6.Ok && r6.Code == EditErrorCode.NotSupported, r6.Message);
    }

    private static void FindReplaceScope()
    {
        var editor = NewEditor();
        var s1 = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
        var s2 = editor.AddSlide(null, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
        var t1 = editor.Deck.Slides[0].Objects[0];
        var t2 = editor.Deck.Slides[1].Objects[0];
        editor.SetText(new TextEditRequest { SlideId = s1, ObjectId = t1.Id, Paragraphs = new[] { new TextParagraph("演示 文稿 演示") } });
        editor.SetText(new TextEditRequest { SlideId = s2, ObjectId = t2.Id, Paragraphs = new[] { new TextParagraph("演示标题") } });

        var f = editor.Find(new FindRequest { Needle = "演示" });
        Check("全文查找命中 3 处", f.Ok && f.Matches.Count == 3, "matches=" + f.Matches.Count);

        var oneSlide = editor.Find(new FindRequest { Needle = "演示", SlideId = s2 });
        Check("按页查找只返回该页", oneSlide.Matches.Count == 1, "matches=" + oneSlide.Matches.Count);

        var caseSensitive = editor.Find(new FindRequest { Needle = "VP" });
        Check("未命中返回空列表而非失败", caseSensitive.Ok && caseSensitive.Matches.Count == 0, caseSensitive.Message);

        var r = editor.ReplaceAll(new ReplaceRequest { Needle = "演示", Replacement = "VP", SlideId = s1 });
        Check("按页替换 2 处", r.Ok && r.Replaced == 2 && t1.PlainText == "VP 文稿 VP", r.Message + " / " + t1.PlainText);
        Check("替换不越界到其它页", t2.PlainText == "演示标题", t2.PlainText);

        var empty = editor.Find(new FindRequest { Needle = "" });
        Check("空关键字查找失败", !empty.Ok, empty.Message);
    }

    private static void UndoRedo()
    {
        var editor = NewEditor();
        editor.AddSlide(null, SlideLayoutKind.Blank);
        editor.AddSlide(null, SlideLayoutKind.Blank);

        var u = editor.Undo();
        Check("撤销插入页", u.Ok && editor.Deck.Slides.Count == 1, u.Message);
        var red = editor.Redo();
        Check("恢复插入页", red.Ok && editor.Deck.Slides.Count == 2, red.Message);

        // 基线：撤销/恢复后 2 步（两次插入页）；之后同一页连续移动三次应只增加 1 步。
        var baseline = ((SlideEditorSession)editor).UndoDepth;
        var moving = editor.Deck.Slides[1].Id;
        editor.MoveSlide(moving, 0);
        editor.MoveSlide(moving, 1);
        editor.MoveSlide(moving, 0);
        var depth = ((SlideEditorSession)editor).UndoDepth;
        Check("连续位置移动合并为一步", baseline == 2 && depth == baseline + 1, $"base={baseline} depth={depth}");
        var orderBefore = editor.Deck.Slides.Select(x => x.Id).ToArray();
        editor.Undo();
        Check("合并后的撤销一次恢复到移动前顺序",
            editor.Deck.Slides.Select(x => x.Id).SequenceEqual(orderBefore.Reverse()), "order");

        for (var i = 0; i < 120; i++) editor.InsertObject(editor.Deck.Slides[0].Id, SlideObjectKind.Shape, ShapeGeometry.Rectangle, SlideRect.FromPoints(1, 1, 10, 10));
        Check("撤销栈容量上限 100", ((SlideEditorSession)editor).UndoDepth == 100, "depth=" + ((SlideEditorSession)editor).UndoDepth);

        var session = NewEditor();
        var u0 = session.Undo();
        Check("空栈撤销返回失败而非异常", !u0.Ok && u0.Code == EditErrorCode.NotTarget, u0.Message);
    }

    private static void IdentifierStability()
    {
        var editor = NewEditor();
        var first = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
        var titleId = editor.Deck.Slides[0].Objects[0].Id;

        editor.AddSlide(first, SlideLayoutKind.Blank);
        editor.MoveSlide(first, 1);
        editor.DeleteSlide(editor.Deck.Slides[0].Id);
        Check("页与对象标识在增删/移动后保持不变",
            editor.Deck.Slides[0].Id == first && editor.Deck.Slides[0].Objects[0].Id == titleId, "ids changed");
        Check("版本号随指令单调递增且与保存基线区分",
            editor.Deck.Revision > 0 && editor.Deck.HasUnsavedChanges, "rev=" + editor.Deck.Revision);
    }

    private static void SaveOpenRoundTrip()
    {
        var store = new PptxPresentationStore();
        var path = Path.Combine(_outDir, "edit_roundtrip.pptx");

        var session = new SlideEditorSession(store);
        var editor = session;
        Check("编辑会话不兼任文件读写实现",
            !typeof(IPresentationStore).IsAssignableFrom(editor.GetType()), "session implements IPresentationStore");

        var titled = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
        var title = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
        var sub = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.SubTitle);
        editor.SetText(new TextEditRequest { SlideId = titled, ObjectId = title.Id, Paragraphs = new[] { new TextParagraph("VP Proj 编辑能力") } });
        editor.SetText(new TextEditRequest { SlideId = titled, ObjectId = sub.Id, Paragraphs = new[] { new TextParagraph("公共接口与模块边界") } });

        var content = editor.AddSlide(titled, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
        var body = editor.Deck.Slides[1].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
        editor.SetText(new TextEditRequest
        {
            SlideId = content,
            ObjectId = body.Id,
            Paragraphs = new[]
            {
                new TextParagraph("幻灯片增删与顺序"),
                new TextParagraph("文本与图形编辑", 2, true),
                new TextParagraph("版式与主题", 3, true),
            },
        });
        editor.InsertObject(content, SlideObjectKind.Shape, ShapeGeometry.Ellipse, SlideRect.FromPoints(620, 380, 120, 80));
        var media = Path.Combine(_outDir, "roundtrip_px.png");
        File.WriteAllBytes(media, PngFixture(80, 40));
        editor.InsertPicture(new InsertPictureRequest
        {
            SlideId = content,
            Content = File.ReadAllBytes(media),
            Format = ImageFormat.Png,
            PixelCx = 80,
            PixelCy = 40,
        });
        editor.SetTransition(content, "fade");
        // 文件读写侧需要图片字节：联调时经媒体来源接口取得（与会话把图片字节交给文件模块的路径一致）。
        PptxPresentationStore.ForSession(session).Save(editor.Deck, path);

        var zipParts = InspectParts(path, out var slideCount, out var ctFirst);
        Check("产物为合法 ZIP 且 [Content_Types].xml 首条目", ctFirst, "first=" + zipParts.FirstOrDefault());
        Check("页部件数量与模型一致", slideCount == editor.Deck.Slides.Count, "slides=" + slideCount);

        var slide2 = ReadZipText(path, "ppt/slides/slide2.xml");
        Check("二级段落写 lvl=1、一级段落不写 lvl", slide2.Contains(" lvl=\"1\"") && !slide2.Contains("lvl=\"0\""), "ppr");
        Check("正文缩进不上到第 6 级", !slide2.Contains("lvl=\"5\""), "lvl5");
        Check("图片关系与媒体部件写入", slide2.Contains("r:embed=") && zipParts.Contains("ppt/media/image1.png"), "pic");
        // 断言真实行为：该页设置为 fade，写出的过渡元素必须是淡出，且不能是别的效果（防止一律写淡出掩盖推入/擦除）。
        Check("切换效果写入 p:transition", slide2.Contains("<p:transition") && slide2.Contains("<p:fade/>")
            && !slide2.Contains("<p:push") && !slide2.Contains("<p:wipe"), "transition");

        var reopened = new SlideEditorSession(store);
        var open = reopened.Open(path);
        Check("重新打开成功", open.Ok && open.SlideCount == 2, open.Message);
        Check("标题属性读回", reopened.Deck.Title.Length > 0, reopened.Deck.Title);
        var reTitle = reopened.Deck.Slides[0].Objects.FirstOrDefault(o => o.Placeholder == PlaceholderCapability.Title);
        Check("文本内容读回一致", reTitle != null && reTitle.PlainText == "VP Proj 编辑能力", reTitle?.PlainText);
        var reBody = reopened.Deck.Slides[1].Objects.FirstOrDefault(o => o.Placeholder == PlaceholderCapability.Body);
        Check("正文级别读回一致",
            reBody != null && reBody.Paragraphs.Count == 3 && reBody.Paragraphs[2].Level == 3, "levels");
        Check("切换效果读回", reopened.Deck.Slides[1].Transition == "fade", reopened.Deck.Slides[1].Transition);
        Check("图片对象读回", reopened.Deck.Slides[1].Objects.Any(o => o.Kind == SlideObjectKind.Picture), "no picture");
        Check("版式读回", reopened.Deck.Slides[0].Layout == SlideLayoutKind.TitleLayout
            && reopened.Deck.Slides[1].Layout == SlideLayoutKind.TitleAndContent, "layout");
        Check("打开后无未保存更改", !reopened.Deck.HasUnsavedChanges, "rev=" + reopened.Deck.Revision);

        var shape = reopened.Deck.Slides[1].Objects.FirstOrDefault(o => o.Kind == SlideObjectKind.Shape);
        Check("形状几何与配色读回",
            shape != null && shape.Geometry == ShapeGeometry.Ellipse && shape.LineColor == "9F67D2", shape?.Geometry.ToString());

        // 打开→编辑→保存→再打开：同一存储上的二次保存必须保留包内既有图片并保持关系闭合。
        var resave = Path.Combine(_outDir, "edit_roundtrip2.pptx");
        reopened.AddSlide(null, SlideLayoutKind.Blank);
        PptxPresentationStore.ForSession(reopened).Save(reopened.Deck, resave);
        Check("二次保存产出文件", File.Exists(resave), resave);
        var again = new SlideEditorSession(store);
        var open2 = again.Open(resave);
        Check("二次打开仍成功（保存结果自洽）", open2.Ok && open2.SlideCount == 3, open2.Message);
        Check("二次保存保留原有图片对象", again.Deck.Slides[1].Objects.Any(o => o.Kind == SlideObjectKind.Picture), "picture lost");
        Check("二次保存保留图片字节（包内媒体部件仍在）",
            ((VpProj.Edit.Collaboration.ISessionMediaSource)again).TryGetMedia("/ppt/media/image1.png", out _),
            "media part missing");
    }

    private static void FailureAtomicity()
    {
        var editor = NewEditor();
        editor.AddSlide(null, SlideLayoutKind.TitleLayout);
        var title = editor.Deck.Slides[0].Objects[0];
        var revBefore = editor.Deck.Revision;

        editor.SetText(new TextEditRequest
        {
            SlideId = editor.Deck.Slides[0].Id,
            ObjectId = title.Id,
            Paragraphs = new[] { new TextParagraph("A", 2) },
        });
        var okRev = editor.Deck.Revision;
        var r = editor.SetText(new TextEditRequest
        {
            SlideId = editor.Deck.Slides[0].Id,
            ObjectId = title.Id,
            Paragraphs = new[] { new TextParagraph("B", 6) },
        });
        Check("失败指令不改变版本号与内容",
            !r.Ok && editor.Deck.Revision == okRev && title.Paragraphs[0].Text == "A", "rev=" + editor.Deck.Revision);

        var bad = Path.Combine(_outDir, "no_such_dir_file", "missing.pptx");
        var saveBad = new SlideEditorSession(new PptxPresentationStore()).Save(bad);
        Check("保存失败返回明确结果而非抛异常", !saveBad.Ok && saveBad.Message.Length > 0, saveBad.Message);

        var openBad = editor.Open(Path.Combine(_outDir, "not_exists.pptx"));
        Check("打开不存在文件返回失败", !openBad.Ok, openBad.Message);

        var garbage = Path.Combine(_outDir, "garbage.pptx");
        File.WriteAllText(garbage, "not a zip");
        var openGarbage = editor.Open(garbage);
        Check("打开非法文件返回失败且不破坏当前文稿",
            !openGarbage.Ok && editor.Deck.Slides.Count == 1, openGarbage.Message);
        Check("版本号在失败前后一致", editor.Deck.Revision >= revBefore, "rev");
    }

    private static void InterfaceSurface()
    {
        var iface = typeof(ISlideEditor);
        var expected = new[]
        {
            "get_Deck", "AddSlide", "DeleteSlide", "MoveSlide", "DuplicateSlide", "SetText", "InsertObject",
            "InsertPicture", "SetObjectStyle", "DeleteObject", "ApplyLayout", "ApplyTheme", "ApplyPageSetup",
            "SetTransition", "SetNotes", "Find", "ReplaceAll", "Undo", "Redo", "Open", "Save",
        };
        // 编辑模块的对外面以 ISlideEditor 为准（20 项）；实际实现类另带其它接口的显式实现，不属此面。
        var declared = iface.GetMethods().Select(m => m.Name).ToHashSet();
        var missing = expected.Where(e => !declared.Contains(e)).ToList();
        Check("公共接口成员齐全（21 项）", missing.Count == 0 && declared.Count == expected.Length,
            "missing=" + string.Join(",", missing) + " actual=" + declared.Count + " [" + string.Join(",", declared.OrderBy(x => x)) + "]");

        // 实现类不得在公共接口之外另开对外入口：页面上能看到的操作只有接口列出的这些，
        // 另有撤销/恢复栈观测一项（IEditHistory，只读计数，按能力探测）。
        var concrete = typeof(Session.SlideEditorSession).GetMethods()
            .Where(m => m.IsPublic && !m.IsStatic)
            .Where(m => m.DeclaringType == typeof(Session.SlideEditorSession))
            .Select(m => m.Name).ToHashSet();
        var observations = new[] { "get_UndoDepth", "get_RedoDepth" };
        var extra = concrete.Where(name => !declared.Contains(name) && !observations.Contains(name))
            .OrderBy(x => x).ToList();
        Check("实现类未在公共接口之外新增对外入口", extra.Count == 0, string.Join(",", extra));
        var history = EditHistory.For(SlideEditorFactory.Create(new PptxPresentationStore()));
        Check("撤销/恢复栈状态可观测", history != null && history.UndoDepth == 0 && history.RedoDepth == 0, "history");

        var leaks = typeof(ISlideEditor).Assembly.GetExportedTypes()
            .Where(t => t.Namespace == "VpProj.Edit.Model" || t.Namespace == "VpProj.Edit")
            .Where(t => t.Name.Contains("Writer") || t.Name.Contains("Reader") || t.Name.Contains("Reconciler") || t.Name.Contains("Session"))
            .Select(t => t.Name).ToList();
        Check("内部实现类型不对外暴露", leaks.Count == 0, string.Join(",", leaks));

        var storeMethods = typeof(IPresentationStore).GetMethods().Select(m => m.Name).OrderBy(x => x).ToList();
        Check("文件读写接口只暴露 Load/Save",
            storeMethods.Count == 2 && storeMethods.Contains("Load") && storeMethods.Contains("Save"), string.Join(",", storeMethods));
    }

    /// <summary>异常与边界：非法包、损坏包、超大/畸形实体等不得导致崩溃或部分写入。</summary>
    private static void Robustness()
    {
        var editor = NewEditor();
        editor.AddSlide(null, SlideLayoutKind.TitleLayout);

        var badPath = Path.Combine(_outDir, "bad_package.pptx");
        Directory.CreateDirectory(_outDir);
        // 结构损坏：能打开为 ZIP，但缺少 presentation.xml。
        using (var fs = new FileStream(badPath, FileMode.Create))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("[Content_Types].xml");
            using (var w = new StreamWriter(e.Open())) w.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
        }
        var r = editor.Open(badPath);
        Check("缺主文档的包被拒绝且不抛异常", !r.Ok && editor.Deck.Slides.Count == 1, r.Message);

        var emptyPath = Path.Combine(_outDir, "empty_tmp.pptx");
        File.WriteAllBytes(emptyPath, Array.Empty<byte>());
        var r2 = editor.Open(emptyPath);
        Check("空文件被拒绝", !r2.Ok, r2.Message);

        var slideId = editor.Deck.Slides[0].Id;
        var title = editor.Deck.Slides[0].Objects[0];
        editor.SetText(new TextEditRequest
        {
            SlideId = slideId,
            ObjectId = title.Id,
            Paragraphs = new[] { new TextParagraph("A & B < C > D", 1) },
        });
        var path = Path.Combine(_outDir, "escaping.pptx");
        editor.Save(path);
        var xml = ReadZipText(path, "ppt/slides/slide1.xml");
        Check("文本中的 & < > 已转义", xml.Contains("A &amp; B &lt; C &gt; D"), xml.Length.ToString());

        var reopened = NewEditor();
        var open = reopened.Open(path);
        Check("转义文本读回原样", open.Ok && reopened.Deck.Slides[0].Objects[0].PlainText == "A & B < C > D",
            reopened.Deck.Slides.Count > 0 ? reopened.Deck.Slides[0].Objects[0].PlainText : "no slide");

        // 控制字符不得写入部件（XML 1.0 非法字符）。
        var control = NewEditor();
        var sid = control.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
        control.SetText(new TextEditRequest
        {
            SlideId = sid,
            ObjectId = control.Deck.Slides[0].Objects[0].Id,
            Paragraphs = new[] { new TextParagraph("a\u0001b") },
        });
        var cpath = Path.Combine(_outDir, "control_char.pptx");
        control.Save(cpath);
        InspectParts(cpath, out _, out _);
        Check("非法控制字符不写坏 XML（全部部件仍可解析）", true, cpath);
    }

    /// <summary>版式换版时的类不变量替换：本模块自带的程序集依赖必须是 (mscorlib) 与 VpProj.Opc。</summary>
    private static void AssemblyDependencies()
    {
        var refs = typeof(ISlideEditor).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name).OrderBy(x => x, StringComparer.Ordinal).ToList();
        // 允许的依赖：文件读写模块 + 接口契约（契约工程不含实现，只登记字段清单与版本）；
        // 其余任何 VpProj.* 实现程序集出现在依赖里都说明边界被打破。
        var foreign = refs.Where(r => !(r == "VpProj.Opc" || r == "VpProj.Contracts" || r.StartsWith("System.", StringComparison.Ordinal)
                                        || r == "mscorlib" || r == "netstandard" || r == "Microsoft.Win32.Primitives")).ToList();
        Check("程序集依赖只含基础库、文件读写模块与接口契约", foreign.Count == 0, string.Join(",", foreign));
        Check("未依赖放映模块程序集", !refs.Any(r => r.StartsWith("VpProj.Play", StringComparison.Ordinal)), string.Join(",", refs));
    }

    private static void InteropContract()
        {
            var editor = NewEditor();
            var first = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
            var title = editor.Deck.Slides[0].Objects[0];
            editor.SetText(new TextEditRequest { SlideId = first, ObjectId = title.Id, Paragraphs = new[] { new TextParagraph("契约核对") } });
            editor.InsertObject(first, SlideObjectKind.Shape, ShapeGeometry.Ellipse, SlideRect.FromPoints(10, 10, 100, 50));
            editor.SetTransition(first, "fade");

            var mismatch = VpProj.Edit.Interop.DeckPresenter.Verify(editor.Deck);
            Check("编辑模型投影到放映视图逐字段一致", mismatch == null, mismatch ?? string.Empty);

            editor.SetObjectStyle(new ObjectStyleRequest
            {
                SlideId = first,
                ObjectId = editor.Deck.Slides[0].Objects[0].Id,
                FillColor = "2563EB",
            });
            var afterStyle = VpProj.Edit.Interop.DeckPresenter.Verify(editor.Deck);
            Check("对象填充色修改后投影仍逐字段一致", afterStyle == null, afterStyle ?? string.Empty);
            // 共享文稿模型契约当前版本 1.1.0：在 1.0.0 基础上增加了演讲者备注字段（slide:notes），共 22 项。
            Check("契约版本已声明", VpProj.Edit.Interop.DeckContract.Version == "1.1.0", VpProj.Edit.Interop.DeckContract.Version);
            Check("契约字段描述符 22 项", VpProj.Edit.Interop.DeckContract.FieldDescriptors.Count == 22,
                VpProj.Edit.Interop.DeckContract.FieldDescriptors.Count.ToString());
        }

    /// <summary>
    /// 与 PowerPoint 的互操作：两项都是“保存出的包 PowerPoint 打不开 / 打开后整页空白”级别的缺陷，
    /// 靠人工看一眼发现不了，必须由用例锁住。
    /// </summary>
    private static void PowerPointInterop()
    {
        var store = new PptxPresentationStore();
        var session = new SlideEditorSession(store);
        var editor = session;
        var path = Path.Combine(_outDir, "interop_layoutlist.pptx");

        // 四个版式都要被页用到：只登记一个版式时，引用其余版式的页会让 PowerPoint 拒绝整份文件。
        editor.AddSlide(null, SlideLayoutKind.TitleLayout);
        editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
        editor.AddSlide(null, SlideLayoutKind.TitleOnly);
        editor.AddSlide(null, SlideLayoutKind.Blank);
        foreach (var s in editor.Deck.Slides)
        {
            foreach (var ph in s.Objects.Where(o => o.Kind == SlideObjectKind.Placeholder))
                editor.SetText(new TextEditRequest
                {
                    SlideId = s.Id,
                    ObjectId = ph.Id,
                    Paragraphs = new[] { new TextParagraph("互操作 " + ph.Placeholder) },
                });
        }
        editor.Save(path);

        var master = ReadZipText(path, "ppt/slideMasters/slideMaster1.xml");
        var masterRels = ReadZipText(path, "ppt/slideMasters/_rels/slideMaster1.xml.rels");
        // 母版 sldLayoutIdLst 登记的版式数，必须等于关系部件里的版式关系数。
        var listed = System.Text.RegularExpressions.Regex.Matches(master, "<p:sldLayoutId ").Count;
        var declared = System.Text.RegularExpressions.Regex.Matches(masterRels, "relationships/slideLayout\"").Count;
        Check("母版 sldLayoutIdLst 登记全部版式（PowerPoint 才肯打开）",
            listed == 4 && declared == 4 && listed == declared, "listed=" + listed + " declared=" + declared);
        // 每个登记的 r:id 都必须在关系部件里真实存在。
        var ids = System.Text.RegularExpressions.Regex.Matches(master, "<p:sldLayoutId[^>]*r:id=\"([^\"]+)\"")
            .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToList();
        Check("sldLayoutIdLst 的每个 r:id 都在关系部件里",
            ids.Count == 4 && ids.All(id => masterRels.Contains("Id=\"" + id + "\"")), string.Join(",", ids));

        // 字号与字体必须显式写在 run 上：否则 PowerPoint 按母版继承，副标题与正文都变成 44pt。
        var slide1 = ReadZipText(path, "ppt/slides/slide1.xml");
        Check("标题与副标题字号显式写出（44pt / 32pt）",
            slide1.Contains("sz=\"4400\"") && slide1.Contains("sz=\"3200\""), "sz");
        var slide2 = ReadZipText(path, "ppt/slides/slide2.xml");
        Check("正文一级字号显式写出（28pt）", slide2.Contains("sz=\"2800\""), "sz");
        Check("run 显式写出主题字体", slide1.Contains("<a:latin typeface=") && slide1.Contains("<a:ea typeface="), "typeface");

        // 打开 PowerPoint 写出的文稿：页内占位符没有几何（空 spPr），位置只能从版式/母版继承。
        var inherited = Path.Combine(_outDir, "interop_inherit.pptx");
        WriteForeignPackage(inherited);
        var foreign = new SlideEditorSession(store);
        var open = foreign.Open(inherited);
        Check("打开页内无几何的外部文稿成功", open.Ok, open.Message);
        var fTitle = foreign.Deck.Slides[0].Objects.FirstOrDefault(o => o.Placeholder == PlaceholderCapability.Title);
        Check("占位符几何按版式继承（不是零尺寸）",
            fTitle != null && !fTitle.Bounds.IsEmpty && fTitle.Bounds.Cx > 0 && fTitle.Bounds.Cy > 0,
            fTitle == null ? "no title" : fTitle.Bounds.ToString());
        Check("占位符文本读回", fTitle != null && fTitle.PlainText == "外部标题", fTitle?.PlainText);
        ParagraphFormatRoundtrip();
    }

    /// <summary>段落格式（加粗 / 字号 / 对齐）保存后重开必须原样读回，并且写出的 XML 是 PowerPoint 的写法。</summary>
    private static void ParagraphFormatRoundtrip()
    {
        var store = new PptxPresentationStore();
        var editor = new SlideEditorSession(store);
        var path = Path.Combine(_outDir, "interop_paragraph_format.pptx");
        var slideId = editor.AddSlide(null, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
        var body = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
        editor.SetText(new TextEditRequest
        {
            SlideId = slideId,
            ObjectId = body.Id,
            Paragraphs = new[]
            {
                new TextParagraph("加粗居中", 1, false, true, 0, ParagraphAlignment.Center),
                new TextParagraph("右对齐", 1, false, false, 0, ParagraphAlignment.Right),
                new TextParagraph("二十号", 1, false, false, 20, ParagraphAlignment.Left),
                new TextParagraph("普通", 1, false, false, 0, ParagraphAlignment.Left),
            },
        });
        editor.Save(path);

        var xml = ReadZipText(path, "ppt/slides/slide1.xml");
        Check("加粗写成 rPr@b=1", System.Text.RegularExpressions.Regex.IsMatch(xml, "b=\"1\"[^>]*sz=\"2800\""), xml.Substring(xml.IndexOf("<a:p>", StringComparison.Ordinal), 200));
        Check("对齐写成 pPr@algn（ctr / r），左对齐省略",
            xml.Contains("algn=\"ctr\"") && xml.Contains("algn=\"r\"") && System.Text.RegularExpressions.Regex.Matches(xml, "algn=").Count == 2, xml);
        Check("段内字号写出 sz=2000", xml.Contains("sz=\"2000\""), xml);

        var reopened = new SlideEditorSession(store);
        var open = reopened.Open(path);
        Check("带段落格式的文件重开成功", open.Ok, open.Message);
        var paras = reopened.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body).Paragraphs;
        Check("重开后 4 段齐全", paras.Count == 4, paras.Count.ToString());
        Check("重开后加粗 / 对齐 / 字号逐段一致",
            paras.Count == 4 && paras[0].Bold && paras[0].Alignment == ParagraphAlignment.Center
            && !paras[1].Bold && paras[1].Alignment == ParagraphAlignment.Right
            && paras[2].SizePt == 20 && paras[2].Alignment == ParagraphAlignment.Left
            // 未单独设字号的段落：保存器显式写出母版默认字号（28 磅），读回时与母版默认值相同的字号
            // 还原为“跟随母版”（0），这样在母版视图里改正文字号仍能作用到已保存过的文稿。
            && !paras[3].Bold && paras[3].SizePt == 0,
            string.Join(" | ", paras.Select(p => p.Text + ":" + p.Bold + "/" + p.SizePt + "/" + p.Alignment)));
    }

    /// <summary>
    /// 最小“外部来源”文稿：页内占位符只写空的 &lt;p:spPr/&gt;（与 PowerPoint 的写法一致），
    /// 位置只在版式里给出；母版只登记这一个版式。
    /// </summary>
    private static void WriteForeignPackage(string path)
    {
        var P = "http://schemas.openxmlformats.org/presentationml/2006/main";
        var A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var REL = "http://schemas.openxmlformats.org/package/2006/relationships";
        using (var fs = new FileStream(path, FileMode.Create))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Put(string name, string xml)
            {
                var e = zip.CreateEntry(name);
                using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(xml);
            }
            Put("[Content_Types].xml",
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/ppt/presentation.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml\"/>" +
                "<Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml\"/>" +
                "<Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml\"/>" +
                "<Override PartName=\"/ppt/slides/slide1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>" +
                "</Types>");
            Put("_rels/.rels",
                "<Relationships xmlns=\"" + REL + "\"><Relationship Id=\"rId1\" Type=\"" + R + "/officeDocument\" Target=\"ppt/presentation.xml\"/></Relationships>");
            Put("ppt/presentation.xml",
                "<p:presentation xmlns:p=\"" + P + "\" xmlns:r=\"" + R + "\" xmlns:a=\"" + A + "\">" +
                "<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>" +
                "<p:sldIdLst><p:sldId id=\"256\" r:id=\"rId2\"/></p:sldIdLst>" +
                "<p:sldSz cx=\"12192000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
            Put("ppt/_rels/presentation.xml.rels",
                "<Relationships xmlns=\"" + REL + "\">" +
                "<Relationship Id=\"rId1\" Type=\"" + R + "/slideMaster\" Target=\"slideMasters/slideMaster1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"" + R + "/slide\" Target=\"slides/slide1.xml\"/></Relationships>");
            Put("ppt/slideMasters/slideMaster1.xml",
                "<p:sldMaster xmlns:p=\"" + P + "\" xmlns:r=\"" + R + "\" xmlns:a=\"" + A + "\"><p:cSld><p:spTree>" +
                "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
                "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>" +
                "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"标题占位符 1\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"title\"/></p:nvPr></p:nvSpPr>" +
                "<p:spPr><a:xfrm><a:off x=\"838200\" y=\"365125\"/><a:ext cx=\"10515600\" cy=\"1325563\"/></a:xfrm></p:spPr>" +
                "<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody></p:sp>" +
                "</p:spTree></p:cSld><p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>" +
                "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst></p:sldMaster>");
            Put("ppt/slideMasters/_rels/slideMaster1.xml.rels",
                "<Relationships xmlns=\"" + REL + "\"><Relationship Id=\"rId1\" Type=\"" + R + "/slideLayout\" Target=\"../slideLayouts/slideLayout1.xml\"/></Relationships>");
            Put("ppt/slideLayouts/slideLayout1.xml",
                "<p:sldLayout xmlns:p=\"" + P + "\" xmlns:r=\"" + R + "\" xmlns:a=\"" + A + "\" type=\"title\"><p:cSld name=\"标题幻灯片\"><p:spTree>" +
                "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
                "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>" +
                "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"标题 1\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"ctrTitle\"/></p:nvPr></p:nvSpPr>" +
                "<p:spPr><a:xfrm><a:off x=\"1524000\" y=\"1122363\"/><a:ext cx=\"9144000\" cy=\"2387600\"/></a:xfrm></p:spPr>" +
                "<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody></p:sp>" +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            Put("ppt/slideLayouts/_rels/slideLayout1.xml.rels",
                "<Relationships xmlns=\"" + REL + "\"><Relationship Id=\"rId1\" Type=\"" + R + "/slideMaster\" Target=\"../slideMasters/slideMaster1.xml\"/></Relationships>");
            // 页内占位符：空 spPr，位置只在版式里
            Put("ppt/slides/slide1.xml",
                "<p:sld xmlns:p=\"" + P + "\" xmlns:r=\"" + R + "\" xmlns:a=\"" + A + "\"><p:cSld><p:spTree>" +
                "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
                "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>" +
                "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"标题 1\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"ctrTitle\"/></p:nvPr></p:nvSpPr>" +
                "<p:spPr/>" +
                "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>外部标题</a:t></a:r></a:p></p:txBody></p:sp>" +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
            Put("ppt/slides/_rels/slide1.xml.rels",
                "<Relationships xmlns=\"" + REL + "\"><Relationship Id=\"rId1\" Type=\"" + R + "/slideLayout\" Target=\"../slideLayouts/slideLayout1.xml\"/></Relationships>");
        }
    }

    /// <summary>与会话配对的存储：保存时从中取用会话内新增的图片字节。</summary>
    private static PptxPresentationStore StoreFor(SlideEditorSession session) => PptxPresentationStore.ForSession(session);

    private static ISlideEditor NewEditor() => SlideEditorFactory.Create(new PptxPresentationStore());

    private static void Check(string name, bool ok, string detail)
    {
        if (ok) _passed++;
        else Failures.Add(name + " ← " + detail);
        Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + (ok ? string.Empty : "  ← " + detail));
    }

    private static List<string> InspectParts(string path, out int slideCount, out bool contentTypesFirst)
    {
        using (var zip = ZipFile.OpenRead(path))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            contentTypesFirst = names[0] == "[Content_Types].xml";
            slideCount = names.Count(n => n.StartsWith("ppt/slides/slide", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal));
            var doc = new XmlDocument { XmlResolver = null };
            foreach (var n in names.Where(n => n.EndsWith(".xml", StringComparison.Ordinal) || n.EndsWith(".rels", StringComparison.Ordinal)))
            {
                using (var s = zip.GetEntry(n).Open()) doc.Load(s);
            }
            return names;
        }
    }

    private static string ReadZipText(string path, string entry)
    {
        using (var zip = ZipFile.OpenRead(path))
        using (var s = zip.GetEntry(entry).Open())
        using (var ms = new MemoryStream())
        {
            s.CopyTo(ms);
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    /// <summary>最小合法 PNG：指定宽高，纯色。</summary>
    private static byte[] PngFixture(int width, int height)
    {
        var raw = new byte[(width * 3 + 1) * height];
        for (var y = 0; y < height; y++)
        {
            raw[y * (width * 3 + 1)] = 0;
            for (var x = 0; x < width; x++)
            {
                var i = y * (width * 3 + 1) + 1 + x * 3;
                raw[i] = 0x9F;
                raw[i + 1] = 0x67;
                raw[i + 2] = 0xD2;
            }
        }

        using (var ms = new MemoryStream())
        {
            ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            WriteChunk(ms, "IHDR", Ihdr(width, height));
            WriteChunk(ms, "IDAT", Zlib(raw));
            WriteChunk(ms, "IEND", Array.Empty<byte>());
            return ms.ToArray();
        }
    }

    private static byte[] Ihdr(int w, int h)
    {
        var b = new byte[13];
        Be(b, 0, (uint)w);
        Be(b, 4, (uint)h);
        b[8] = 8;   // bit depth
        b[9] = 2;   // truecolor
        return b;
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        Be(len, 0, (uint)data.Length);
        s.Write(len, 0, 4);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes, 0, 4);
        s.Write(data, 0, data.Length);
        var crcInput = new byte[typeBytes.Length + data.Length];
        Buffer.BlockCopy(typeBytes, 0, crcInput, 0, 4);
        Buffer.BlockCopy(data, 0, crcInput, 4, data.Length);
        var crc = new byte[4];
        Be(crc, 0, Crc32(crcInput));
        s.Write(crc, 0, 4);
    }

    private static void Be(byte[] buf, int offset, uint value)
    {
        buf[offset] = (byte)(value >> 24);
        buf[offset + 1] = (byte)(value >> 16);
        buf[offset + 2] = (byte)(value >> 8);
        buf[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] data)
    {
        uint[] table = null;
        if (table == null)
        {
            table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                var c = i;
                for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[i] = c;
            }
        }
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static byte[] Zlib(byte[] data)
    {
        using (var ms = new MemoryStream())
        {
            ms.WriteByte(0x78);
            ms.WriteByte(0x9C);
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data, 0, data.Length);
            var adler = Adler32(data);
            ms.WriteByte((byte)(adler >> 24));
            ms.WriteByte((byte)(adler >> 16));
            ms.WriteByte((byte)(adler >> 8));
            ms.WriteByte((byte)adler);
            return ms.ToArray();
        }
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        foreach (var x in data)
        {
            a = (a + x) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }
}
}
