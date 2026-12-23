using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VpProj.Edit;
using VpProj.Edit.Model;

namespace VpProj.App
{
    /// <summary>
    /// 建稿导演：按 PowerPoint 老用户从空稿到放映的操作顺序，逐条经编辑能力的公共接口下达指令，
    /// 形成一次真实可运行的建稿流程（文档正文由调用方经指令参数给出）。
    /// 每一步的成败都留在 <see cref="Steps"/> 里，任一步失败即停止并返回原因。
    /// </summary>
    public sealed class Director
    {
        public const string DefaultTitle = "VP Proj 交付示例";

        private readonly RehearsalController _controller;
        private readonly List<string> _steps = new List<string>();

        private Director(RehearsalController controller)
        {
            _controller = controller;
        }

        public ISlideEditor Editor => _controller.Editor;

        public IReadOnlyList<string> Steps => _steps;

        public string Failure { get; private set; }

        public RehearsalController Controller => _controller;

        /// <summary>读入待建稿的文档正文：按空行分页，第一行作页标题，其余为正文要点。</summary>
        public static IReadOnlyList<(string Title, IReadOnlyList<string> Points)> ParseScript(string payload)
        {
            var slides = new List<(string, IReadOnlyList<string>)>();
            if (string.IsNullOrWhiteSpace(payload)) payload = DefaultTitle;
            foreach (var block in payload.Replace("\r\n", "\n").Split("\n\n"))
            {
                var lines = block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (lines.Length == 0) continue;
                slides.Add((lines[0], lines.Skip(1).ToArray()));
            }
            if (slides.Count == 0) slides.Add((DefaultTitle, new[] { "幻灯片编辑与播放软件" }));
            return slides;
        }

        public static Director Build(RehearsalController controller, string payload)
        {
            var director = new Director(controller);
            director.Compose(ParseScript(payload));
            return director;
        }

        private void Compose(IReadOnlyList<(string Title, IReadOnlyList<string> Points)> script)
        {
            var editor = _controller.Editor;
            if (!Step("新建标题页", () => editor.AddSlide(null, SlideLayoutKind.TitleLayout))) return;

            var titleSlide = editor.Deck.Slides[0];
            var title = titleSlide.Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
            if (!Step("填写首页标题", () => editor.SetText(new TextEditRequest
                {
                    SlideId = titleSlide.Id,
                    ObjectId = title.Id,
                    Paragraphs = new[] { new TextParagraph(script[0].Title) },
                })))
                return;
            var subtitle = titleSlide.Objects.FirstOrDefault(o => o.Placeholder == PlaceholderCapability.SubTitle);
            if (subtitle != null && script[0].Points.Count > 0)
                if (!Step("填写首页副标题", () => editor.SetText(new TextEditRequest
                    {
                        SlideId = titleSlide.Id,
                        ObjectId = subtitle.Id,
                        Paragraphs = new[] { new TextParagraph(script[0].Points[0]) },
                    })))
                    return;
            if (!Step("首页切换：淡出", () => editor.SetTransition(titleSlide.Id, "fade"))) return;
            if (!Step("首页备注", () => editor.SetNotes(titleSlide.Id, "讲者备注：" + script[0].Title))) return;

            for (var i = 1; i < script.Count; i++)
            {
                var (heading, points) = script[i];
                var number = i + 1;
                if (!Step("新建第 " + number + " 页（标题和内容）", () => editor.AddSlide(null, SlideLayoutKind.TitleAndContent)))
                    return;
                var content = editor.Deck.Slides[i];
                var headingObject = content.Objects.FirstOrDefault(o => o.Placeholder == PlaceholderCapability.Title);
                if (headingObject != null)
                    if (!Step("第 " + number + " 页标题", () => editor.SetText(new TextEditRequest
                        {
                            SlideId = content.Id,
                            ObjectId = headingObject.Id,
                            Paragraphs = new[] { new TextParagraph(heading) },
                        })))
                        return;
                var body = content.Objects.FirstOrDefault(o => o.Placeholder == PlaceholderCapability.Body);
                if (body != null && points.Count > 0)
                    if (!Step("第 " + number + " 页正文（" + points.Count + " 条）", () => editor.SetText(new TextEditRequest
                        {
                            SlideId = content.Id,
                            ObjectId = body.Id,
                            Paragraphs = points.Select(p => new TextParagraph(p, 1, true)).ToArray(),
                        })))
                        return;
                if (!Step("第 " + number + " 页切换：" + (i % 2 == 0 ? "推入" : "擦除"),
                        () => editor.SetTransition(content.Id, i % 2 == 0 ? "push" : "wipe"))) return;
                if (!Step("第 " + number + " 页备注", () => editor.SetNotes(content.Id, "讲者备注：" + heading))) return;
                if (i == 1)
                    if (!Step("插入品牌色矩形", () => editor.InsertObject(content.Id, SlideObjectKind.Shape,
                        ShapeGeometry.Rectangle, SlideRect.FromPoints(880, 60, 160, 60))))
                        return;
            }

            if (!Step("应用品牌主题", () => editor.ApplyTheme(new ThemeRequest
                {
                    Accent1 = "9F67D2",
                    Accent2 = "8752B7",
                    MajorFont = "阿里巴巴普惠体",
                    MinorFont = "阿里巴巴普惠体",
                })))
                return;
            if (!Step("撤销一次", () => editor.Undo())) return;
            if (!Step("恢复一次", () => editor.Redo())) return;
            var found = editor.Find(new FindRequest { Needle = "VP Proj" });
            _steps.Add("查找正文关键词：“VP Proj”命中 " + found.Matches.Count + " 处（只作走查记录，不阻断建稿）");
            _controller.FileNameNotice("VP Proj 交付示例.pptx");
            _steps.Add("建稿完成：共 " + editor.Deck.Slides.Count + " 页，版本号 " + editor.Deck.Revision);
        }

        private bool Step(string label, Func<EditResult> action)
        {
            if (!string.IsNullOrEmpty(Failure)) return false;
            try
            {
                var result = action();
                if (result == null)
                {
                    _steps.Add("失败：" + label + "（无返回结果）");
                    Failure = label + "：无返回结果";
                    return false;
                }
                _steps.Add((result.Ok ? "成功" : "失败") + "：" + label);
                if (!result.Ok)
                {
                    Failure = label + "：" + result.Message;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                _steps.Add("失败：" + label);
                Failure = label + "：" + ex.GetType().Name + " " + ex.Message;
                return false;
            }
        }
    }
}
