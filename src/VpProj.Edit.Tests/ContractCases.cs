using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Edit.Session;

namespace VpProj.Edit.Tests
{
    /// <summary>
    /// 编辑↔放映共享文稿模型契约的验收用例。
    /// 运行：dotnet run --project src/VpProj.Edit.Tests [输出目录]
    /// </summary>
    public static class ContractCases
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        public static int Run(string outDir)
        {
            Directory.CreateDirectory(outDir);
            PresentedFieldsCoverEditedFields();
            EditVisibleEqualsPresented();
            VersionGate();
            PresentationSnapshotIsImmutable();
            ProjectionAfterEachCommand();
            SaveOpenKeepsViewIdentical(outDir);

            Console.WriteLine();
            Console.WriteLine($"{_passed}/{_passed + Failures.Count} passed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        /// <summary>
        /// 边界声明核对：契约描述的每个字段都真实存在于放映模型上，且放映模型不含契约未声明的字段。
        /// 模型结构单边变更（编辑加了字段、放映没加，或反之）在此处立即失败。
        /// </summary>
        private static void PresentedFieldsCoverEditedFields()
        {
            var actual = new List<string>();
            foreach (var p in typeof(PresentedDeck).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                actual.Add("deck:" + Lower(p.Name));
            foreach (var p in typeof(PresentedSlide).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                actual.Add("slide:" + Lower(p.Name));
            foreach (var p in typeof(PresentedObject).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                actual.Add("object:" + Lower(p.Name));

            var declared = DeckContract.FieldDescriptors.ToList();
            var missing = declared.Where(d => !actual.Contains(d)).ToList();
            var undeclared = actual.Where(a => !declared.Contains(a)).ToList();
            Check("放映模型字段与契约声明逐项对齐",
                missing.Count == 0 && undeclared.Count == 0,
                "缺=" + string.Join(",", missing) + " 未声明=" + string.Join(",", undeclared));

            // 编辑侧每个可改字段，放映侧都必须有承载它的字段（编辑所见即放映所得）。
            var editToShow = new Dictionary<string, string>
            {
                ["页面尺寸 cx/cy"] = "deck:slideCx",
                ["页面尺寸 cy"] = "deck:slideCy",
                ["切换效果"] = "slide:transition",
                ["演讲者备注"] = "slide:notes",
                ["占位符类型"] = "object:placeholder",
                ["形状几何"] = "object:geometry",
                ["位置尺寸"] = "object:bounds",
                ["填充色"] = "object:fillColor",
                ["描边色"] = "object:lineColor",
                ["描边宽度"] = "object:lineWidthEmu",
                ["段落级别/项目符号/文本"] = "object:paragraphs",
                ["图片部件"] = "object:mediaPartName",
            };
            var unmapped = editToShow.Where(kv => !declared.Contains(kv.Value)).Select(kv => kv.Key).ToList();
            Check("编辑侧每个可改字段都有放映字段承载", unmapped.Count == 0, string.Join(",", unmapped));

            // 放映字段无冗余：除身份/顺序（id、index）外，其余字段都必须是编辑侧某字段的投影。
            var projectedShow = new HashSet<string>(editToShow.Values)
            {
                "deck:contractVersion", "deck:revision", "slide:id", "slide:index",
            };
            var orphans = declared.Where(d => !projectedShow.Contains(d) && !d.StartsWith("object:id", StringComparison.Ordinal)
                && d != "object:text" && d != "object:hasText" && d != "object:kind"
                && d != "deck:slides" && d != "slide:objects").ToList();
            Check("放映字段均可回溯到编辑侧字段", orphans.Count == 0, string.Join(",", orphans));

            var dup = declared.GroupBy(d => d).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Check("契约字段描述符无重复", dup.Count == 0, string.Join(",", dup));
        }

        /// <summary>编辑改什么、放映看什么：逐类编辑后视图与编辑模型逐字段一致。</summary>
        private static void EditVisibleEqualsPresented()
        {
            var session = new SlideEditorSession(new PptxPresentationStore());
            var editor = (ISlideEditor)session;

            var titleId = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
            var title = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
            var sub = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.SubTitle);
            editor.SetText(new TextEditRequest { SlideId = titleId, ObjectId = title.Id, Paragraphs = new[] { new TextParagraph("编辑所见即放映所得") } });
            editor.SetText(new TextEditRequest { SlideId = titleId, ObjectId = sub.Id, Paragraphs = new[] { new TextParagraph("共享文稿模型契约") } });

            var contentId = editor.AddSlide(titleId, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
            var body = editor.Deck.Slides[1].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
            editor.SetText(new TextEditRequest
            {
                SlideId = contentId,
                ObjectId = body.Id,
                Paragraphs = new[]
                {
                    new TextParagraph("一级段落"),
                    new TextParagraph("二级项目符号", 2, true),
                    new TextParagraph("三级项目符号", 3, true),
                },
            });

            var shape = editor.InsertObject(contentId, SlideObjectKind.Shape, ShapeGeometry.Ellipse, SlideRect.FromPoints(120, 100, 260, 160)).AffectedObjectIds[0];
            editor.SetObjectStyle(new ObjectStyleRequest
            {
                SlideId = contentId,
                ObjectId = shape,
                FillColor = "9F67D2",
                LineColor = "1F2329",
                LineWidthEmu = 25400,
            });
            editor.SetTransition(contentId, "fade");

            var pngPath = Path.Combine(Path.GetTempPath(), "vp_presenter_probe.png");
            File.WriteAllBytes(pngPath, Png(64, 32));
            editor.InsertPicture(new InsertPictureRequest
            {
                SlideId = contentId,
                Content = File.ReadAllBytes(pngPath),
                Format = ImageFormat.Png,
                PixelCx = 64,
                PixelCy = 32,
            });
            File.Delete(pngPath);

            var err = DeckPresenter.Verify(editor.Deck);
            Check("多类编辑后投影逐字段一致", err == null, err ?? string.Empty);

            var view = DeckPresenter.Project(editor.Deck);
            Check("放映页序与编辑页序一致",
                view.Slides.Select(s => s.Id).SequenceEqual(editor.Deck.Slides.Select(s => s.Id)), "order");
            Check("放映对象与编辑对象一一对应",
                view.Slides[1].Objects.Select(o => o.Id).SequenceEqual(editor.Deck.Slides[1].Objects.Select(o => o.Id)), "objects");

            var pBody = view.Slides[1].Objects.First(o => o.Id == body.Id);
            Check("放映读到正文 3 段与级别",
                pBody.Paragraphs.Count == 3 && pBody.Paragraphs[1].Level == 2 && pBody.Paragraphs[2].Level == 3 && pBody.Paragraphs[2].Bullet,
                "paras=" + pBody.Paragraphs.Count);
            Check("放映文本口径与编辑一致", pBody.Text == body.PlainText, pBody.Text);

            var pShape = view.Slides[1].Objects.First(o => o.Id == shape);
            Check("放映读到形状几何/填充/描边/位置",
                pShape.Geometry == "Ellipse" && pShape.FillColor == "9F67D2" && pShape.LineColor == "1F2329"
                && pShape.LineWidthEmu == 25400 && pShape.Bounds.Equals(editor.Deck.Slides[1].Objects.First(o => o.Id == shape).Bounds),
                pShape.Geometry + "/" + pShape.FillColor);

            var pPic = view.Slides[1].Objects.First(o => o.Kind == "Picture");
            Check("放映读到图片部件名", !string.IsNullOrEmpty(pPic.MediaPartName), pPic.MediaPartName);
            Check("放映读到切换效果", view.Slides[1].Transition == "fade", view.Slides[1].Transition);
            Check("放映读到页面尺寸", view.SlideCx == editor.Deck.Size.Cx && view.SlideCy == editor.Deck.Size.Cy, "size");

            // 放映裁剪：不存在的对象/页不可被投影出来
            var deleted = editor.DeleteObject(contentId, shape);
            var afterDelete = DeckPresenter.Project(editor.Deck);
            Check("删除对象后放映不再出现该对象",
                deleted.Ok && afterDelete.Slides[1].Objects.All(o => o.Id != shape), "still present");
            var moved = editor.MoveSlide(contentId, 0);
            var afterMove = DeckPresenter.Project(editor.Deck);
            Check("调整顺序后放映顺序同步",
                moved.Ok && afterMove.Slides[0].Id == contentId && afterMove.Slides[0].Index == 0, "order");
            Check("编辑/放映一致性在顺序变更后仍成立", DeckPresenter.Verify(editor.Deck) == null, DeckPresenter.Verify(editor.Deck));
        }

        /// <summary>契约版本与修订号的门禁：放映只能消费与自身编译版本一致、且为最新一次编辑的模型。</summary>
        private static void VersionGate()
        {
            Check("契约版本可读", !string.IsNullOrEmpty(DeckContract.Version), DeckContract.Version);

            var session = new SlideEditorSession(new PptxPresentationStore());
            var editor = (ISlideEditor)session;
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);
            var view = DeckPresenter.Project(editor.Deck);
            Check("放映视图带产出时的编辑版本号", view.Revision == editor.Deck.Revision, view.Revision + "≠" + editor.Deck.Revision);
            Check("放映视图带契约版本号", view.ContractVersion == DeckContract.Version, view.ContractVersion);

            var stale = editor.AddSlide(null, SlideLayoutKind.Blank);
            Check("编辑后再放映时旧视图被视为过期", stale.Ok && view.Revision != editor.Deck.Revision, "rev=" + view.Revision);
            Check("重新投影后版本追平", DeckPresenter.Project(editor.Deck).Revision == editor.Deck.Revision, "rev");
        }

        /// <summary>放映视图是快照：编辑后续改动不得穿透已产出的视图，避免“放映中途画面变形”。</summary>
        private static void PresentationSnapshotIsImmutable()
        {
            var session = new SlideEditorSession(new PptxPresentationStore());
            var editor = (ISlideEditor)session;
            var id = editor.AddSlide(null, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
            var body = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
            editor.SetText(new TextEditRequest { SlideId = id, ObjectId = body.Id, Paragraphs = new[] { new TextParagraph("放映前") } });

            var view = DeckPresenter.Project(editor.Deck);
            editor.SetText(new TextEditRequest { SlideId = id, ObjectId = body.Id, Paragraphs = new[] { new TextParagraph("放映后") } });
            Check("编辑改动不穿透已产出的放映视图",
                view.Slides[0].Objects.First(o => o.Id == body.Id).Text == "放映前", "mutated");

            var shape = editor.InsertObject(id, SlideObjectKind.TextBox, null, SlideRect.FromPoints(40, 40, 200, 100)).AffectedObjectIds[0];
            Check("新增对象不穿透已产出的放映视图", view.Slides[0].Objects.All(o => o.Id != shape), "leak");
        }

        /// <summary>每类编辑指令成功后立即投影，逐条核对，定位到单条指令的偏差。</summary>
        private static void ProjectionAfterEachCommand()
        {
            var session = new SlideEditorSession(new PptxPresentationStore());
            var editor = (ISlideEditor)session;

            var steps = new List<(string Name, Func<EditResult> Act)>();

            steps.Add(("新建标题页", () => editor.AddSlide(null, SlideLayoutKind.TitleLayout)));
            steps.Add(("插入内容页", () => editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleAndContent)));
            steps.Add(("移动页", () => editor.MoveSlide(editor.Deck.Slides[1].Id, 0)));
            steps.Add(("复制页", () => editor.DuplicateSlide(editor.Deck.Slides[0].Id)));
            steps.Add(("删除页", () => editor.DeleteSlide(editor.Deck.Slides[1].Id)));
            steps.Add(("插入矩形", () => editor.InsertObject(editor.Deck.Slides[0].Id, SlideObjectKind.Shape, ShapeGeometry.Rectangle, SlideRect.FromPoints(80, 80, 200, 120))));
            steps.Add(("设置切换", () => editor.SetTransition(editor.Deck.Slides[0].Id, "fade")));
            steps.Add(("撤销", () => editor.Undo()));
            steps.Add(("恢复", () => editor.Redo()));

            foreach (var step in steps)
            {
                var r = step.Act();
                var err = DeckPresenter.Verify(editor.Deck);
                Check("指令后投影一致：" + step.Name, r.Ok && err == null, (r.Ok ? "" : r.Message + " ") + (err ?? string.Empty));
            }

            var target = editor.Deck.Slides[0];
            var text = editor.SetText(new TextEditRequest
            {
                SlideId = target.Id,
                ObjectId = target.Objects[0].Id,
                Paragraphs = new[] { new TextParagraph("标题", 1), new TextParagraph("二级", 2) },
            });
            Check("文本编辑后投影一致", text.Ok && DeckPresenter.Verify(editor.Deck) == null, DeckPresenter.Verify(editor.Deck) ?? text.Message);

            var theme = editor.ApplyTheme(new ThemeRequest { Accent1 = "7C3AED" });
            Check("主题修改后投影一致（对象色不变，主题色不经对象外溢）",
                theme.Ok && DeckPresenter.Verify(editor.Deck) == null, DeckPresenter.Verify(editor.Deck) ?? theme.Message);

            var setup = editor.ApplyPageSetup(new PageSetupRequest { Cx = 9144000, Cy = 6858000 });
            var sized = DeckPresenter.Project(editor.Deck);
            Check("页面设置后放映页尺寸同步",
                setup.Ok && sized.SlideCx == 9144000 && sized.SlideCy == 6858000, sized.SlideCx + "x" + sized.SlideCy);

            var replaced = editor.ReplaceAll(new ReplaceRequest { Needle = "标题", Replacement = "新标题" });
            Check("替换后投影文本同步",
                replaced.Ok && DeckPresenter.Project(editor.Deck).Slides.Any(s => s.Objects.Any(o => o.Text.Contains("新标题"))),
                replaced.Message);
        }

        /// <summary>真实文件闭环：编辑→保存→（放映模块打开）→再投影，放映所见与保存前一致。</summary>
        private static void SaveOpenKeepsViewIdentical(string outDir)
        {
            var path = Path.Combine(outDir, "contract_edit_to_show.pptx");
            var session = new SlideEditorSession(new PptxPresentationStore());
            var store = PptxPresentationStore.ForSession(session);
            var editor = SlideEditorFactory.Create(store);

            var titleId = editor.AddSlide(null, SlideLayoutKind.TitleLayout).AffectedObjectIds[0];
            var title = editor.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
            editor.SetText(new TextEditRequest { SlideId = titleId, ObjectId = title.Id, Paragraphs = new[] { new TextParagraph("放映直接使用编辑模型") } });
            var contentId = editor.AddSlide(titleId, SlideLayoutKind.TitleAndContent).AffectedObjectIds[0];
            var body = editor.Deck.Slides[1].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
            editor.SetText(new TextEditRequest
            {
                SlideId = contentId,
                ObjectId = body.Id,
                Paragraphs = new[] { new TextParagraph("第一项"), new TextParagraph("第二项", 2, true) },
            });
            editor.InsertObject(contentId, SlideObjectKind.Shape, ShapeGeometry.Rectangle, SlideRect.FromPoints(600, 420, 220, 120));
            editor.SetTransition(contentId, "fade");

            var before = DeckPresenter.Project(editor.Deck);
            var saved = editor.Save(path);
            Check("保存成功", saved.Ok, saved.Message);

            var reopened = SlideEditorFactory.Create(store);
            var opened = reopened.Open(path);
            Check("放映侧打开编辑产物成功", opened.Ok && opened.SlideCount == 2, opened.Message);
            var after = DeckPresenter.Project(reopened.Deck);

            Check("保存前后页数一致", before.Slides.Count == after.Slides.Count, before.Slides.Count + "≠" + after.Slides.Count);
            Check("保存前后放映文本/级别一致", SameText(before, after), TextDiff(before, after));
            Check("保存前后切换效果一致",
                before.Slides.Select(s => s.Transition).SequenceEqual(after.Slides.Select(s => s.Transition)), "transition");
            Check("保存前后对象几何与位置一致", SameGeometry(before, after), GeometryDiff(before, after));
            Check("重新打开后自身投影一致", DeckPresenter.Verify(reopened.Deck) == null, DeckPresenter.Verify(reopened.Deck));
        }

        // ---------------------------------------------------------------- 辅助

        private static string Lower(string name) =>
            char.ToLowerInvariant(name[0]) + (name.Length > 1 ? name.Substring(1) : string.Empty);

        private static bool SameText(PresentedDeck a, PresentedDeck b)
        {
            if (a.Slides.Count != b.Slides.Count) return false;
            for (var i = 0; i < a.Slides.Count; i++)
            {
                var x = a.Slides[i].Objects.Select(o => o.Text + "/" + string.Join(",", o.Paragraphs.Select(p => p.Level + (p.Bullet ? "*" : "")))).ToList();
                var y = b.Slides[i].Objects.Select(o => o.Text + "/" + string.Join(",", o.Paragraphs.Select(p => p.Level + (p.Bullet ? "*" : "")))).ToList();
                if (!x.SequenceEqual(y)) return false;
            }
            return true;
        }

        private static string TextDiff(PresentedDeck a, PresentedDeck b)
        {
            for (var i = 0; i < Math.Min(a.Slides.Count, b.Slides.Count); i++)
                for (var k = 0; k < Math.Min(a.Slides[i].Objects.Count, b.Slides[i].Objects.Count); k++)
                    if (a.Slides[i].Objects[k].Text != b.Slides[i].Objects[k].Text)
                        return $"第{i + 1}页第{k + 1}个对象 {a.Slides[i].Objects[k].Text}≠{b.Slides[i].Objects[k].Text}";
            return "文本一致";
        }

        private static bool SameGeometry(PresentedDeck a, PresentedDeck b)
        {
            for (var i = 0; i < a.Slides.Count; i++)
            {
                var x = a.Slides[i].Objects.Select(o => o.Kind + "/" + o.Bounds).ToList();
                var y = b.Slides[i].Objects.Select(o => o.Kind + "/" + o.Bounds).ToList();
                if (!x.SequenceEqual(y)) return false;
            }
            return true;
        }

        private static string GeometryDiff(PresentedDeck a, PresentedDeck b)
        {
            for (var i = 0; i < Math.Min(a.Slides.Count, b.Slides.Count); i++)
                for (var k = 0; k < Math.Min(a.Slides[i].Objects.Count, b.Slides[i].Objects.Count); k++)
                    if (!a.Slides[i].Objects[k].Bounds.Equals(b.Slides[i].Objects[k].Bounds))
                        return $"第{i + 1}页第{k + 1}个对象 {a.Slides[i].Objects[k].Bounds}≠{b.Slides[i].Objects[k].Bounds}";
            return "几何一致";
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) _passed++;
            else Failures.Add(name + " ← " + detail);
            Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + (ok ? string.Empty : "  ← " + detail));
        }

        private static byte[] Png(int w, int h)
        {
            var raw = new byte[(w * 3 + 1) * h];
            using (var ms = new MemoryStream())
            {
                ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                var ihdr = new byte[13];
                WriteBe(ihdr, 0, w);
                WriteBe(ihdr, 4, h);
                ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
                Chunk(ms, "IHDR", ihdr);
                Chunk(ms, "IDAT", Zlib(raw));
                Chunk(ms, "IEND", Array.Empty<byte>());
                return ms.ToArray();
            }
        }

        private static void WriteBe(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; WriteBe(len, 0, data.Length); s.Write(len, 0, 4);
            var t = System.Text.Encoding.ASCII.GetBytes(type); s.Write(t, 0, 4); s.Write(data, 0, data.Length);
            var crcInput = new byte[4 + data.Length];
            Buffer.BlockCopy(t, 0, crcInput, 0, 4); Buffer.BlockCopy(data, 0, crcInput, 4, data.Length);
            var crc = new byte[4]; WriteBe(crc, 0, unchecked((int)Crc32(crcInput))); s.Write(crc, 0, 4);
        }

        private static uint Crc32(byte[] data)
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                var c = i;
                for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[i] = c;
            }
            var crc = 0xFFFFFFFFu;
            foreach (var b in data) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        private static byte[] Zlib(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78); ms.WriteByte(0x9C);
                using (var d = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                    d.Write(data, 0, data.Length);
                uint a = 1, b = 0;
                foreach (var x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
                var adler = (b << 16) | a;
                ms.WriteByte((byte)(adler >> 24)); ms.WriteByte((byte)(adler >> 16));
                ms.WriteByte((byte)(adler >> 8)); ms.WriteByte((byte)adler);
                return ms.ToArray();
            }
        }
    }
}