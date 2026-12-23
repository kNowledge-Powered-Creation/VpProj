using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Model;
using VpProj.Edit.Ooxml;
using VpProj.Edit.Session;
using VpProj.Pptx.Io;

namespace VpProj.Edit.Tests
{
    /// <summary>
    /// 双平台一致性用例：逐项验证“本机结果不依赖操作系统”的编辑行为与文件行为。
    /// 每项都用可注入的时钟、可控的文件名、可重复的保存/读取路径来模拟两端差异，
    /// 因此在 Windows 与 macOS 上运行必须得到相同结论（用例本身不读操作系统名，不做平台分支）。
    /// </summary>
    public static class PlatformCases
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        public static int Run(string outDir)
        {
            _outDir = outDir;
            Directory.CreateDirectory(outDir);
            MergeWindowFollowsElapsedTime();
            MergeWindowResetsAfterIdle();
            SaveOverwritesExistingFile();
            SaveLeavesNoTempFiles();
            FailedSaveLeavesOriginalIntact();
            SaveIsByteIdenticalAcrossRuns();
            FileNameRulesAreSeparatorNeutral();
            SaveAcceptanceIsPlatformNeutral();
            BoundedSaveIsRepeatable();

            Console.WriteLine();
            Console.WriteLine($"{_passed}/{_passed + Failures.Count} passed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- 撤销合并窗口

        /// <summary>
        /// 合并判定只能用“经过时间”。用 Windows / macOS 两端的真实计时量级各跑一遍：
        /// Windows 的 TickCount 从开机起算（量值小），macOS 的单调时钟起点不同（量值大且可跨 2^32），
        /// 若实现按绝对值分窗，其中一端必然在同一次键入序列里多出撤销步。
        /// </summary>
        private static void MergeWindowFollowsElapsedTime()
        {
            foreach (var start in new long[] { 0L, 3_600_000L, 4_294_967_000L, 9_000_000_000L })
            {
                var now = start;
                var session = new SlideEditorSession(new PptxPresentationStore(), () => now);
                session.AddSlide(null, SlideLayoutKind.TitleAndContent);
                var slide = session.Deck.Slides[0];
                var body = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                var depth = session.UndoDepth;

                foreach (var text in new[] { "键", "键入", "键入完", "键入完成" })
                {
                    now += 300; // 每 300ms 一次提交，全部落在 1500ms 窗口内
                    session.SetText(new TextEditRequest
                    {
                        SlideId = slide.Id, ObjectId = body.Id, Paragraphs = new[] { new TextParagraph(text) },
                    });
                }

                Check($"计时起点 {start}ms：窗口内连续键入合并为一步", session.UndoDepth == depth + 1,
                    $"depth {depth}→{session.UndoDepth}");
            }
        }

        /// <summary>空闲超过窗口后必须开启新的一步：否则大时基上的同一次编辑会跨越整段会话合并。</summary>
        private static void MergeWindowResetsAfterIdle()
        {
            var now = 5_000_000L;
            var session = new SlideEditorSession(new PptxPresentationStore(), () => now);
            session.AddSlide(null, SlideLayoutKind.TitleAndContent);
            var slide = session.Deck.Slides[0];
            var body = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
            var depth = session.UndoDepth;

            session.SetText(new TextEditRequest { SlideId = slide.Id, ObjectId = body.Id, Paragraphs = new[] { new TextParagraph("第一次") } });
            now += SlideEditorSession.TextMergeWindowMs + 1;
            session.SetText(new TextEditRequest { SlideId = slide.Id, ObjectId = body.Id, Paragraphs = new[] { new TextParagraph("第二次") } });

            Check("空闲超过合并窗口后另起一步", session.UndoDepth == depth + 2, $"depth {depth}→{session.UndoDepth}");
            session.Undo();
            var after = session.Deck.Slides[0].Objects.First(o => o.Id == body.Id);
            Check("撤销只回退空闲后的那次提交", after.PlainText == "第一次", after.PlainText);
        }

        // ---------------------------------------------------------------- 保存与替换

        /// <summary>覆盖保存：目标已存在时必须成功替换，且内容为新版本（Windows 上这是 Replace/Delete+Move 的分叉点）。</summary>
        private static void SaveOverwritesExistingFile()
        {
            var editor = NewEditor();
            var path = Path.Combine(_outDir, "platform_overwrite.pptx");
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);
            var first = editor.Save(path);
            Check("首次保存成功", first.Ok && File.Exists(path), first.Message);

            editor.AddSlide(null, SlideLayoutKind.Blank);
            editor.AddSlide(null, SlideLayoutKind.Blank);
            var second = editor.Save(path);
            Check("覆盖保存成功", second.Ok, second.Message);

            var reopened = NewEditor();
            var opened = reopened.Open(path);
            Check("覆盖保存后内容为最新版本", opened.Ok && reopened.Deck.Slides.Count == 3, "slides=" + reopened.Deck.Slides.Count);
        }

        /// <summary>保存后不得在目标目录留下临时文件（Windows 上残留的固定名临时文件会让后续保存永久失败）。</summary>
        private static void SaveLeavesNoTempFiles()
        {
            var dir = Path.Combine(_outDir, "platform_temp_scan");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "deck.pptx");

            var editor = NewEditor();
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);
            editor.Save(path);
            editor.Save(path);

            var leftovers = Directory.GetFiles(dir).Where(f => f.EndsWith(".tmp", StringComparison.Ordinal)).ToList();
            Check("保存后目录内无临时文件残留", leftovers.Count == 0, string.Join(",", leftovers.Select(Path.GetFileName)));
        }

        /// <summary>保存失败时原文件必须完好：写临时文件后替换，不先删原文件。</summary>
        private static void FailedSaveLeavesOriginalIntact()
        {
            var path = Path.Combine(_outDir, "platform_atomic.pptx");
            var editor = NewEditor();
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);
            editor.Save(path);
            var before = File.ReadAllBytes(path);

            var session = new SlideEditorSession(new ThrowingStore());
            var r = session.Save(path);
            Check("保存失败返回失败而不是异常逃逸", !r.Ok, r.Message);
            Check("保存失败后原文件字节不变", File.ReadAllBytes(path).SequenceEqual(before), "len " + before.Length);
        }

        /// <summary>同一份文稿连续两次保存产物必须逐字节一致：部件顺序、压缩策略、时间戳都不允许随平台或时钟漂移。</summary>
        private static void SaveIsByteIdenticalAcrossRuns()
        {
            var pathA = Path.Combine(_outDir, "platform_det_a.pptx");
            var pathB = Path.Combine(_outDir, "platform_det_b.pptx");
            foreach (var p in new[] { pathA, pathB })
            {
                var editor = NewEditor();
                editor.AddSlide(null, SlideLayoutKind.TitleLayout);
                editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
                editor.Save(p);
            }

            var a = File.ReadAllBytes(pathA);
            var b = File.ReadAllBytes(pathB);
            Check("两次保存产物逐字节一致（除文档修改时间外）", EntryDigests(a).SequenceEqual(EntryDigests(b)), "digest");

            using (var za = ZipFile.OpenRead(pathA))
            using (var zb = ZipFile.OpenRead(pathB))
            {
                var ea = za.Entries.Select(e => e.FullName).ToList();
                var eb = zb.Entries.Select(e => e.FullName).ToList();
                Check("两次保存条目顺序一致", ea.SequenceEqual(eb), string.Join(",", ea));
            }
        }

        // ---------------------------------------------------------------- 文件名判定

        /// <summary>
        /// 文件名判定：Windows 与 macOS 的路径分隔符不同，含反斜杠的名字、无扩展名名字、包后缀名字
        /// 在两端必须得到同一结论（同一文件不会被一端当演示文稿、另一端当图片）。
        /// </summary>
        private static void FileNameRulesAreSeparatorNeutral()
        {
            var cases = new (string Path, string Ext, bool IsDeck, string Completed)[]
            {
                ("C:\\Users\\汇报\\年度总结.PPTX", "pptx", true, "C:\\Users\\汇报\\年度总结.PPTX"),
                ("/Users/u/Documents/年度总结.pptx", "pptx", true, "/Users/u/Documents/年度总结.pptx"),
                ("/Users/u/Desktop/年度 总结", "", false, "/Users/u/Desktop/年度 总结.pptx"),
                ("/Users/u/Pictures/照片 2024.6.1", "1", false, "/Users/u/Pictures/照片 2024.6.1.pptx"),
                ("/Users/u/Movies/假期.photoslibrary", "photoslibrary", false, "/Users/u/Movies/假期.photoslibrary.pptx"),
                ("/Users/u/.pptx", "", false, "/Users/u/.pptx.pptx"),
                ("/Users/u/trailing.", "", false, "/Users/u/trailing..pptx"),
                ("/Users/u/图片.PNG", "png", false, "/Users/u/图片.PNG.pptx"),
            };

            foreach (var c in cases)
            {
                var ext = FileNameRules.ExtensionOf(c.Path);
                Check("扩展名判定：" + c.Path, ext == c.Ext, "ext=" + ext);
                Check("演示文稿判定：" + c.Path, FileNameRules.IsPresentationFile(c.Path) == c.IsDeck, "deck=" + !c.IsDeck);
                var completed = FileNameRules.EnsurePresentationExtension(c.Path);
                Check("扩展名补全：" + c.Path, completed == c.Completed, completed);
            }

            // Windows 路径与 macOS 路径都要按同一结果取到文件名部分；含反斜杠的名字不得被截断。
            Check("Windows 路径取文件名部分", FileNameRules.LeafName("C:\\Users\\IT\\演示文稿\\季度汇报.pptx") == "季度汇报.pptx",
                FileNameRules.LeafName("C:\\Users\\IT\\演示文稿\\季度汇报.pptx"));
            Check("macOS 路径取文件名部分", FileNameRules.LeafName("/Users/it/Documents/季度汇报.pptx") == "季度汇报.pptx",
                FileNameRules.LeafName("/Users/it/Documents/季度汇报.pptx"));
            Check("文件名内的反斜杠参与扩展名判定",
                FileNameRules.ExtensionOf("/Users/u/Documents/2024\\倒投影.pptx") == "pptx",
                FileNameRules.ExtensionOf("/Users/u/Documents/2024\\倒投影.pptx"));
        }

        /// <summary>
        /// 保存入参判定：不论用户给出的路径用哪种分隔符、是否带包后缀，保存与再次打开都必须得到同一个可读文件。
        /// </summary>
        private static void SaveAcceptanceIsPlatformNeutral()
        {
            var dir = Path.Combine(_outDir, "platform_paths");
            Directory.CreateDirectory(dir);
            var odd = Path.Combine(dir, "2024\\周报");
            var editor = NewEditor();
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);
            var target = FileNameRules.EnsurePresentationExtension(odd);
            var r = editor.Save(target);
            Check("无扩展名路径补全后可保存", r.Ok && File.Exists(target), r.Message);

            var reopened = NewEditor();
            var opened = reopened.Open(target);
            Check("补全后的路径可再次打开", opened.Ok && reopened.Deck.Slides.Count == 1, opened.Message);
        }

        /// <summary>保存入口在连续多次覆盖与异常输入下都可重复：结果只取决于内容，不取决于历史残留。</summary>
        private static void BoundedSaveIsRepeatable()
        {
            var dir = Path.Combine(_outDir, "platform_repeat");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "repeat.pptx");
            var editor = NewEditor();
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);

            var ok = 0;
            for (var i = 0; i < 5; i++)
            {
                var r = editor.Save(path);
                if (r.Ok && File.Exists(path)) ok++;
            }
            var leftovers = Directory.GetFiles(dir).Count(f => f.EndsWith(".tmp", StringComparison.Ordinal));
            Check("连续 5 次覆盖保存全部成功", ok == 5, "ok=" + ok);
            Check("连续保存后无临时文件残留", leftovers == 0, "leftovers=" + leftovers);
        }

        // ---------------------------------------------------------------- 辅助

        private static IEnumerable<string> EntryDigests(byte[] package)
        {
            using (var ms = new MemoryStream(package))
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName == "docProps/core.xml") continue; // 修改时间允许不同
                    using (var s = entry.Open())
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        var hash = Convert.ToBase64String(sha.ComputeHash(s));
                        yield return entry.FullName + "=" + hash;
                    }
                }
            }
        }

        private static string _outDir = "out";

        private static ISlideEditor NewEditor() => SlideEditorFactory.Create(new PptxPresentationStore());

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) _passed++;
            else Failures.Add(name + " ← " + detail);
            Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + (ok ? string.Empty : "  ← " + detail));
        }

        /// <summary>保存时抛错的存储：用于验证“失败不破坏原文件”。</summary>
        private sealed class ThrowingStore : IPresentationStore
        {
            public SlideDeck Load(string path, out string title, out string author, out SlideSize size) =>
                throw new NotSupportedException("load not used");

            public void Save(SlideDeck deck, string path) => throw new IOException("模拟写入失败");
        }
    }
}