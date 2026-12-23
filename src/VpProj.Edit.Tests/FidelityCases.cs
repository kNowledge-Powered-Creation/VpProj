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
    /// <summary>
    /// 保存保真用例：拿一份“别的软件写的” .pptx（含本软件不解析的动画、表格、图表、组合、扩展切换、
    /// 分节、多格式混排文字），验证打开 → 保存 / 编辑 → 保存之后，没被编辑的内容原样留在文件里。
    /// </summary>
    public static partial class TestSuite
    {
        private const string NsP = "http://schemas.openxmlformats.org/presentationml/2006/main";
        private const string NsA = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string NsPkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string RelT = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

        private static void SourceFidelity()
        {
            var foreign = Path.Combine(_outDir, "fidelity_foreign.pptx");
            WriteForeignDeck(foreign);
            var original = ReadParts(foreign);
            Check("保真：样本文件自身结构完整", PackageProblems(foreign).Count == 0, string.Join("；", PackageProblems(foreign)));

            // ---- 1. 不编辑，直接保存
            {
                var ed = OpenForeign(foreign, out var open);
                Check("保真：第三方文件可打开（3 页）", open.Ok && ed.Deck.Slides.Count == 3, open.Message);
                var path = Path.Combine(_outDir, "fidelity_noedit.pptx");
                var save = ed.Save(path);
                Check("保真：含未知切换效果（百叶窗 / 棱镜）的文件可以保存", save.Ok, save.Message);
                var parts = ReadParts(path);
                var diff = DiffParts(original, parts);
                Check("保真：不编辑保存，部件集合与次序不变",
                    original.Keys.SequenceEqual(parts.Keys), string.Join(",", parts.Keys.Except(original.Keys).Concat(original.Keys.Except(parts.Keys))));
                Check("保真：不编辑保存，除 docProps/core.xml 外逐部件字节一致",
                    diff.Count == 1 && diff[0] == "docProps/core.xml", string.Join(",", diff));
                Check("保真：不编辑保存，结构完整", PackageProblems(path).Count == 0, string.Join("；", PackageProblems(path)));
            }

            // ---- 2. 只改一段文字（多格式混排段落里插入几个字）
            {
                var ed = OpenForeign(foreign, out _);
                var slide = ed.Deck.Slides[0];
                var body = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                Check("保真：混排段落读成一段文字", body.Paragraphs.Count == 2 && body.Paragraphs[0].Text == "Hello World link", body.PlainText);
                var paras = body.Paragraphs.Select(p => p.Clone()).ToList();
                paras[0].Text = "Hello Brave World link";
                var r = ed.SetText(new TextEditRequest { SlideId = slide.Id, ObjectId = body.Id, Paragraphs = paras });
                var path = Path.Combine(_outDir, "fidelity_textedit.pptx");
                var save = ed.Save(path);
                var parts = ReadParts(path);
                var diff = DiffParts(original, parts);
                Check("保真：改一段文字，只有该页与 core.xml 变化",
                    r.Ok && save.Ok && diff.OrderBy(x => x).SequenceEqual(new[] { "docProps/core.xml", "ppt/slides/slide1.xml" }), string.Join(",", diff));
                var xml = Encoding.UTF8.GetString(parts["ppt/slides/slide1.xml"]);
                var doc = LoadXmlText(xml);
                var runs = doc.GetElementsByTagName("r", NsA).Cast<XmlElement>().Where(e => e.ParentNode.ParentNode.ParentNode is XmlElement sp
                    && sp.OuterXml.Contains("<p:ph idx=\"1\"")).ToList();
                Check("保真：改字后文字段数不变，各段格式仍在（加粗红字 / 倾斜 / 超链接）",
                    runs.Count == 4 && runs[0].InnerText == "Hello Brave " && runs[0].OuterXml.Contains("b=\"1\"") && runs[0].OuterXml.Contains("FF0000")
                    && runs[1].InnerText == "World" && runs[1].OuterXml.Contains("i=\"1\"") && runs[1].OuterXml.Contains("Consolas")
                    && runs[2].InnerText == " link" && runs[2].OuterXml.Contains("hlinkClick"),
                    string.Join("|", runs.Select(x => x.InnerText)));
                Check("保真：改字后动画、组合、扩展切换、图片效果、扩展列表仍在",
                    xml.Contains("<p:timing>") && xml.Contains("<p:grpSp>") && xml.Contains("p14:prism") && xml.Contains("mc:AlternateContent")
                    && xml.Contains("<a:outerShdw") && xml.Contains("p14:creationId") && xml.Contains("rot=\"600000\"") && xml.Contains("<p:style>"),
                    xml.Length.ToString());
                Check("保真：改字后结构完整", PackageProblems(path).Count == 0, string.Join("；", PackageProblems(path)));
                var re = OpenForeign(path, out var reopen);
                Check("保真：改字后重新打开内容正确",
                    reopen.Ok && re.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body).Paragraphs[0].Text == "Hello Brave World link",
                    reopen.Message);
            }

            // ---- 3. 整段格式、样式、位置、切换
            {
                var ed = OpenForeign(foreign, out _);
                var slide = ed.Deck.Slides[0];
                var body = slide.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                var paras = body.Paragraphs.Select(p => p.Clone()).ToList();
                paras[0].Bold = true;
                paras.Add(new TextParagraph("新增一段"));
                ed.SetText(new TextEditRequest { SlideId = slide.Id, ObjectId = body.Id, Paragraphs = paras });
                var shape = slide.Objects.First(o => o.Kind == SlideObjectKind.Shape);
                var pic = slide.Objects.First(o => o.Kind == SlideObjectKind.Picture);
                var r1 = ed.SetObjectStyle(new ObjectStyleRequest { SlideId = slide.Id, ObjectId = shape.Id, FillColor = "00B050" });
                var r2 = ed.SetObjectStyle(new ObjectStyleRequest { SlideId = slide.Id, ObjectId = pic.Id, Bounds = new SlideRect(111111, 222222, 3333333, 2222222) });
                var r3 = ed.SetTransition(slide.Id, "push");
                var slide2 = ed.Deck.Slides[1];
                var title2 = slide2.Objects.First(o => o.Placeholder == PlaceholderCapability.Title);
                ed.SetText(new TextEditRequest { SlideId = slide2.Id, ObjectId = title2.Id, Paragraphs = new[] { new TextParagraph("改过的表格页标题") } });
                var path = Path.Combine(_outDir, "fidelity_style.pptx");
                var save = ed.Save(path);
                var parts = ReadParts(path);
                var xml = Encoding.UTF8.GetString(parts["ppt/slides/slide1.xml"]);
                var doc = LoadXmlText(xml);
                var bodyRuns = doc.GetElementsByTagName("r", NsA).Cast<XmlElement>().Where(e => e.ParentNode.ParentNode.ParentNode is XmlElement sp
                    && sp.OuterXml.Contains("<p:ph idx=\"1\"")).ToList();
                Check("保真：整段加粗写到每个文字段，原有颜色与超链接不丢",
                    r1.Ok && r2.Ok && r3.Ok && save.Ok && bodyRuns.Take(3).All(x => x.OuterXml.Contains("b=\"1\""))
                    && bodyRuns[0].OuterXml.Contains("FF0000") && bodyRuns[2].OuterXml.Contains("hlinkClick") && xml.Contains("新增一段"),
                    string.Join("|", bodyRuns.Select(x => x.OuterXml.Length)));
                Check("保真：改填充色只换填充，旋转角、形状样式、文字保留",
                    xml.Contains("00B050") && xml.Contains("rot=\"600000\"") && xml.Contains("<p:style>") && xml.Contains("形状里的字")
                    && !xml.Contains("<a:schemeClr val=\"accent2\"/></a:solidFill><a:ln"), "fill");
                Check("保真：移动图片只改位置，阴影效果与裁剪保留",
                    xml.Contains("x=\"111111\"") && xml.Contains("cx=\"3333333\"") && xml.Contains("<a:outerShdw") && xml.Contains("<a:srcRect"), "pic");
                Check("保真：改切换效果后换成新效果，动画仍在其后",
                    xml.Contains("<p:push") && !xml.Contains("p14:prism") && xml.IndexOf("<p:push", StringComparison.Ordinal) < xml.IndexOf("<p:timing", StringComparison.Ordinal), "transition");
                var xml2 = Encoding.UTF8.GetString(parts["ppt/slides/slide2.xml"]);
                Check("保真：改表格页标题，表格、图表框与百叶窗切换原样保留",
                    xml2.Contains("改过的表格页标题") && xml2.Contains("<a:tbl>") && xml2.Contains("单元格甲") && xml2.Contains("<c:chart") && xml2.Contains("<p:blinds"),
                    xml2.Length.ToString());
                Check("保真：改样式后结构完整", PackageProblems(path).Count == 0, string.Join("；", PackageProblems(path)));
            }

            // ---- 4. 插图不覆盖原图；删图回收
            {
                var ed = OpenForeign(foreign, out _);
                var slide = ed.Deck.Slides[0];
                var fresh = PngFixture(48, 24);
                var ins = ed.InsertPicture(new InsertPictureRequest { SlideId = slide.Id, Content = fresh, Format = ImageFormat.Png, PixelCx = 48, PixelCy = 24 });
                var ins2 = ed.InsertPicture(new InsertPictureRequest { SlideId = slide.Id, Content = fresh, Format = ImageFormat.Png, PixelCx = 48, PixelCy = 24 });
                var svg = ed.InsertPicture(new InsertPictureRequest { SlideId = ed.Deck.Slides[2].Id, Content = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"), Format = ImageFormat.Svg, PixelCx = 10, PixelCy = 10 });
                var path = Path.Combine(_outDir, "fidelity_picture.pptx");
                var save = ed.Save(path);
                var parts = ReadParts(path);
                var newName = slide.Objects[slide.Objects.Count - 1].MediaPartName.TrimStart('/');
                Check("保真：打开后插图，原图不被覆盖、新图另起名字",
                    ins.Ok && ins2.Ok && save.Ok && newName != "ppt/media/image1.png" && newName != "ppt/media/image7.png"
                    && parts.ContainsKey("ppt/media/image1.png") && parts["ppt/media/image1.png"].SequenceEqual(original["ppt/media/image1.png"])
                    && parts.ContainsKey("ppt/media/image7.png") && parts.ContainsKey(newName) && parts[newName].SequenceEqual(fresh),
                    newName);
                Check("保真：同一张图插两次共用一个媒体部件与一条关系",
                    slide.Objects[slide.Objects.Count - 1].MediaPartName == slide.Objects[slide.Objects.Count - 2].MediaPartName
                    && CountOccurrences(Encoding.UTF8.GetString(parts["ppt/slides/_rels/slide1.xml.rels"]), newName.Substring(newName.LastIndexOf('/') + 1)) == 1,
                    Encoding.UTF8.GetString(parts["ppt/slides/_rels/slide1.xml.rels"]));
                var ct = Encoding.UTF8.GetString(parts["[Content_Types].xml"]);
                Check("保真：新图片格式的内容类型补进原清单（svg 为 image/svg+xml）",
                    svg.Ok && ct.Contains("Extension=\"svg\"") && ct.Contains("image/svg+xml") && ct.Contains("Extension=\"png\"") && ct.Contains("chart+xml"), ct.Length.ToString());
                Check("保真：插图后结构完整（关系 Id 不重复、引用都能解析）", PackageProblems(path).Count == 0, string.Join("；", PackageProblems(path)));
                var re = OpenForeign(path, out var reopen);
                Check("保真：插图后重新打开，三张图各归各位",
                    reopen.Ok && re.Deck.Slides[0].Objects.Count(o => o.Kind == SlideObjectKind.Picture) == 3, reopen.Message);

                // 删掉原有的图片：对应媒体部件不再留在文件里。
                var oldPic = re.Deck.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.Picture);
                re.DeleteObject(re.Deck.Slides[0].Id, oldPic.Id);
                var path2 = Path.Combine(_outDir, "fidelity_picture_deleted.pptx");
                var save2 = re.Save(path2);
                var parts2 = ReadParts(path2);
                Check("保真：删掉图片后它的字节不留在文件里，版式用的图片不受影响",
                    save2.Ok && !parts2.ContainsKey("ppt/media/image1.png") && parts2.ContainsKey("ppt/media/image7.png")
                    && PackageProblems(path2).Count == 0, string.Join("；", PackageProblems(path2)));
            }

            // ---- 5. 页的增删、复制、重排与备注
            {
                var ed = OpenForeign(foreign, out _);
                var s1 = ed.Deck.Slides[0].Id;
                var s2 = ed.Deck.Slides[1].Id;
                var s3 = ed.Deck.Slides[2].Id;
                var dup = ed.DuplicateSlide(s1);
                var del = ed.DeleteSlide(s2);
                var add = ed.AddSlide(null, SlideLayoutKind.TitleAndContent);
                var added = ed.Deck.Slides[ed.Deck.Slides.Count - 1];
                ed.SetText(new TextEditRequest { SlideId = added.Id, ObjectId = added.Objects[0].Id, Paragraphs = new[] { new TextParagraph("新加的一页") } });
                var mv = ed.MoveSlide(s3, 0);
                var n1 = ed.SetNotes(s1, "改过的备注\n第二行");
                var n3 = ed.SetNotes(s3, "原来没有备注的页");
                var path = Path.Combine(_outDir, "fidelity_slides.pptx");
                var save = ed.Save(path);
                var problems = PackageProblems(path);
                Check("保真：增删页 / 复制页 / 重排后保存成功且结构完整",
                    dup.Ok && del.Ok && add.Ok && mv.Ok && n1.Ok && n3.Ok && save.Ok && problems.Count == 0, save.Message + string.Join("；", problems));
                var parts = ReadParts(path);
                var pres = Encoding.UTF8.GetString(parts["ppt/presentation.xml"]);
                var presDoc = LoadXmlText(pres);
                var ids = presDoc.GetElementsByTagName("sldId", NsP).Cast<XmlElement>().Select(e => e.GetAttribute("id")).ToList();
                Check("保真：页清单 4 项、页 id 不重复，母版清单 / 默认文字样式 / 分节仍在",
                    ids.Count == 4 && ids.Distinct().Count() == 4 && pres.Contains("<p:sldMasterIdLst>") && pres.Contains("<p:defaultTextStyle>")
                    && pres.Contains("p14:sectionLst") && !pres.Contains("<p14:sldId id=\"257\"/>")
                    && pres.IndexOf("notesMasterIdLst", StringComparison.Ordinal) < pres.IndexOf("<p:sldIdLst", StringComparison.Ordinal), pres);
                Check("保真：被删页的部件不再出现，原页与其余部件仍在",
                    !parts.ContainsKey("ppt/slides/slide2.xml") && parts.ContainsKey("ppt/slides/slide1.xml") && parts.ContainsKey("ppt/slides/slide3.xml")
                    && parts.ContainsKey("ppt/slides/slide4.xml") && parts.ContainsKey("ppt/slides/slide5.xml")
                    && parts["ppt/slideMasters/slideMaster1.xml"].SequenceEqual(original["ppt/slideMasters/slideMaster1.xml"])
                    && parts["ppt/theme/theme1.xml"].SequenceEqual(original["ppt/theme/theme1.xml"]),
                    string.Join(",", parts.Keys));
                var notes1 = Encoding.UTF8.GetString(parts["ppt/notesSlides/notesSlide1.xml"]);
                Check("保真：改备注只换正文段落，备注页上的页眉占位符保留",
                    notes1.Contains("改过的备注") && notes1.Contains("第二行") && notes1.Contains("type=\"hdr\"") && !notes1.Contains("原备注"), notes1);
                var re = OpenForeign(path, out var reopen);
                Check("保真：重新打开后页序、复制页内容与备注正确",
                    reopen.Ok && re.Deck.Slides.Count == 4
                    && re.Deck.Slides[0].Notes == "原来没有备注的页"
                    && re.Deck.Slides[1].Notes == "改过的备注\n第二行"
                    && re.Deck.Slides[2].Objects.Count == re.Deck.Slides[1].Objects.Count
                    && re.Deck.Slides[3].Objects[0].PlainText == "新加的一页",
                    reopen.Message + " " + string.Join("/", re.Deck.Slides.Select(s => s.Notes)));
                var copyXml = Encoding.UTF8.GetString(parts["ppt/slides/slide4.xml"]) + Encoding.UTF8.GetString(parts["ppt/slides/slide5.xml"]);
                Check("保真：复制页带上源页的动画与组合（以源页 XML 为骨架）", copyXml.Contains("<p:timing>") && copyXml.Contains("<p:grpSp>"), copyXml.Length.ToString());

                // 再存一次（保存 → 继续编辑 → 再保存）结果仍然完整。
                var path2 = Path.Combine(_outDir, "fidelity_slides_again.pptx");
                var save2 = re.Save(path2);
                Check("保真：保存后的文件再打开再保存，结构完整", save2.Ok && PackageProblems(path2).Count == 0, string.Join("；", PackageProblems(path2)));
            }

            // ---- 6. 同类占位符按 idx 取版式位置
            {
                var ed = OpenForeign(foreign, out _);
                var bodies = ed.Deck.Slides[2].Objects.Where(o => o.Placeholder == PlaceholderCapability.Body).ToList();
                Check("保真：两栏版式的两个正文占位符按 idx 各取各的位置",
                    bodies.Count == 2 && bodies[0].Bounds.X == 500000 && bodies[1].Bounds.X == 6300000,
                    string.Join("/", bodies.Select(b => b.Bounds.X)));
            }

            // ---- 6b. 不能编辑的内容读成只读显示项；主题色解析成具体颜色
            {
                var ed = OpenForeign(foreign, out _);
                var s1 = ed.Deck.Slides[0];
                var s2 = ed.Deck.Slides[1];
                var table = s2.Objects.FirstOrDefault(v => v.Table != null);
                var frame = s2.Visuals.FirstOrDefault(v => v.Label != null);
                Check("显示：表格读成只读显示项（2 列 1 行，单元格文字在）",
                    table != null && table.Table.ColumnWidths.Count == 2 && table.Table.Rows.Count == 1 && table.Table.HeaderRow
                    && table.Table.Rows[0].Cells[0].Paragraphs[0].Text == "单元格甲" && table.Bounds.X == 1000000 && table.Kind == SlideObjectKind.Table && s2.Objects.IndexOf(table) == 1,
                    s2.Visuals.Count.ToString());
                Check("显示：图表读成带说明的占位框", frame != null && frame.Label == "图表" && frame.Bounds.Cx == 4000000, s2.Visuals.Count.ToString());
                var child = s1.Visuals.FirstOrDefault(v => v.Shape != null);
                Check("显示：组合里的形状换算到页面坐标",
                    child != null && child.Shape.Geometry == ShapeGeometry.Ellipse && child.Bounds.X == 4000000 && child.Bounds.Y == 4500000
                    && child.Bounds.Cx == 500000 && child.Order == 4, child == null ? "无" : child.Bounds.X + "," + child.Bounds.Cx + " order=" + child.Order);
                var shape = s1.Objects.First(o => o.Kind == SlideObjectKind.Shape);
                Check("显示：主题色填充 / 线条 / 形状样式文字色解析成具体颜色",
                    shape.FillColor == "ED7D31" && shape.LineColor == "000000" && shape.Paragraphs[0].Color == "FFFFFF",
                    shape.FillColor + "/" + shape.LineColor + "/" + shape.Paragraphs[0].Color);
                Check("显示：主题的强调色与字体从文件读入（不再停留在本软件默认值）",
                    ed.Deck.Theme.Accent1 == "4472C4" && ed.Deck.Theme.MinorFont == "等线", ed.Deck.Theme.Accent1 + "/" + ed.Deck.Theme.MinorFont);
                var mixedBody = s1.Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                var rf = mixedBody.Paragraphs[0].RunFormat;
                Check("显示：混排段落记下各段文字的格式（加粗红字 / 倾斜 / 常规）",
                    rf != null && rf.Spans.Count == 3 && rf.Spans[0].Bold && rf.Spans[0].Color == "FF0000" && rf.Spans[0].Length == 6
                    && rf.Spans[1].Italic && !rf.Spans[1].Bold && rf.Spans[1].Start == 6 && rf.Spans[2].Start == 11 && !rf.Spans[2].Italic
                    && !rf.BaseBold && !rf.BaseItalic, rf == null ? "无" : rf.Spans.Count.ToString());
                Check("显示：整段同格式的段落不记分段格式", mixedBody.Paragraphs[1].RunFormat == null && s1.Objects.First(o => o.Placeholder == PlaceholderCapability.Title).Paragraphs[0].RunFormat == null, mixedBody.Paragraphs.Count.ToString());
                if (rf != null)
                {
                    var typed = rf.MapFor("Hello Brave World link");
                    var cut = rf.MapFor("Hello Wd link");
                    var head = rf.MapFor("XHello World link");
                    Check("显示：改字后分段跟着走（新字并入光标前那一段，与保存规则一致）",
                        typed.Length == 22 && typed[5] == 0 && typed[6] == 0 && typed[11] == 0 && typed[12] == 1 && typed[16] == 1 && typed[17] == 2
                        && cut[6] == 1 && cut[7] == 1 && cut[8] == 2 && head[0] == 0 && head[7] == 1,
                        string.Join(string.Empty, typed));
                    var clone = mixedBody.Paragraphs[0].Clone();
                    Check("显示：段落副本带着分段格式，格式刷（只拷整段格式）不带", clone.RunFormat == rf
                        && Painted(mixedBody.Paragraphs[0]).RunFormat == null, clone.Text);
                }
                var s3 = ed.Deck.Slides[2];
                Check("显示：版式的背景图读成页面衬底（版式盖过母版的背景）",
                    s1.Backdrop != null && s1.Backdrop.MediaPartName == "/ppt/media/image7.png" && ((VpProj.Edit.Collaboration.ISessionMediaSource)ed).TryGetMedia("/ppt/media/image7.png", out var backdropBytes) && backdropBytes != null,
                    s1.Backdrop == null ? "无" : s1.Backdrop.MediaPartName);
                Check("显示：版式没有背景时取母版的背景（主题背景引用解析成具体颜色）",
                    s3.Backdrop != null && s3.Backdrop.MediaPartName == null && s3.Backdrop.Color == "FFFFFF", s3.Backdrop == null ? "无" : s3.Backdrop.Color);
                Check("显示：母版上不是占位符的图形读成装饰，占位符不算",
                    s3.Backdrop != null && s3.Backdrop.Visuals.Count == 1 && s3.Backdrop.Visuals[0].Shape != null
                    && s3.Backdrop.Visuals[0].Shape.FillColor == "4472C4" && s3.Backdrop.Visuals[0].Bounds.Y == 6400000
                    && s1.Backdrop.Visuals.Count == 1, s3.Backdrop == null ? "无" : s3.Backdrop.Visuals.Count.ToString());
                var shapes3 = s3.Objects.Where(o => o.Kind == SlideObjectKind.Shape).ToList();
                Check("显示：预设形状记下形状名与旋转角，按矩形编辑（三角形转 90°、块箭头、圆角矩形）",
                    shapes3.Count == 4 && shapes3[0].PresetShape == "triangle" && shapes3[0].Geometry == ShapeGeometry.Rectangle
                    && Math.Abs(shapes3[0].RotationDeg - 90) < 0.001 && shapes3[1].PresetShape == "rightArrow" && shapes3[1].Geometry == ShapeGeometry.Rectangle
                    && shapes3[3].PresetShape == "roundRect" && shapes3[3].RotationDeg == 0,
                    string.Join(",", shapes3.Select(o => o.PresetShape + "/" + o.Geometry)));
                Check("显示：没有填充的 rightArrow 仍按线箭头读（本软件早期写法），普通矩形不记形状名",
                    shapes3.Count == 4 && shapes3[2].Geometry == ShapeGeometry.Arrow && shapes3[2].PresetShape == null
                    && shape.PresetShape == null && Math.Abs(shape.RotationDeg - 10) < 0.001, shape.PresetShape + "/" + shape.RotationDeg);
                {
                    var moved = ed.SetObjectStyle(new ObjectStyleRequest { SlideId = s3.Id, ObjectId = shapes3[0].Id, Bounds = new SlideRect(1200000, 4100000, 1500000, 1000000) });
                    var presetPath = Path.Combine(Path.GetDirectoryName(foreign), "preset-out.pptx");
                    var presetSave = ed.Save(presetPath);
                    var xml3 = presetSave.Ok ? Encoding.UTF8.GetString(ReadParts(presetPath)["ppt/slides/slide3.xml"]) : string.Empty;
                    Check("保真：移动预设形状后保存，形状名与旋转角仍在",
                        moved.Ok && presetSave.Ok && xml3.Contains("prst=\"triangle\"") && xml3.Contains("rot=\"5400000\"") && xml3.Contains("x=\"1200000\"")
                        && xml3.Contains("prst=\"roundRect\""), moved.Message + " " + presetSave.Message);
                    ed.Undo();
                    var extras = EditExtras.For(ed);
                    var pasted = extras.InsertObjectCopies(s3.Id, new[] { shapes3[0].Clone(), mixedBody.Clone() }, 2000000, 0);
                    var pastedObjects = ed.Deck.Slides.First(s => s.Id == s3.Id).Objects.Where(o => pasted.AffectedObjectIds.Contains(o.Id)).ToList();
                    var copySave = ed.Save(presetPath);
                    var xmlCopy = copySave.Ok ? Encoding.UTF8.GetString(ReadParts(presetPath)["ppt/slides/slide3.xml"]) : string.Empty;
                    Check("保真：复制粘贴预设形状，副本显示与保存都还是那个形状和旋转角；副本的文字带着段内格式",
                        pasted.Ok && pastedObjects.Count == 2 && pastedObjects[0].PresetShape == "triangle" && Math.Abs(pastedObjects[0].RotationDeg - 90) < 0.001
                        && pastedObjects[1].Paragraphs[0].RunFormat != null && TextRuns.Resolve(pastedObjects[1].Paragraphs[0]).Any(f => f.Bold) && TextRuns.Resolve(pastedObjects[1].Paragraphs[0]).Any(f => !f.Bold)
                        && System.Text.RegularExpressions.Regex.Matches(xmlCopy, "prst=\"triangle\"").Count == 2
                        && System.Text.RegularExpressions.Regex.Matches(xmlCopy, "rot=\"5400000\"").Count == 2 && PackageProblems(presetPath).Count == 0,
                        pasted.Message + " " + copySave.Message);
                    ed.Undo();
                }
                var added = ed.AddSlide(null, SlideLayoutKind.TitleAndContent);
                var addedSlide = ed.Deck.Slides.First(s => s.Id == added.AffectedObjectIds[0]);
                Check("显示：新建页按它将要挂上的版式带衬底（与保存时选版式的规则相同）",
                    added.Ok && addedSlide.Backdrop != null && addedSlide.Backdrop.MediaPartName == "/ppt/media/image7.png", added.Message);
                // 两栏版式在本软件里归为“标题和内容”一类：对它再套“标题和内容”，保存时仍挂在原来的两栏版式上，衬底也就不变。
                var relayout = ed.ApplyLayout(s3.Id, SlideLayoutKind.TitleAndContent);
                var s3now = ed.Deck.Slides.First(s => s.Id == s3.Id);
                Check("显示：版式类别没变的页衬底不变（与保存时仍挂原版式一致）",
                    relayout.Ok && s3now.Backdrop != null && s3now.Backdrop.MediaPartName == null && s3now.Backdrop.Color == "FFFFFF", relayout.Message);
                ed.Undo();
                ed.DeleteSlide(addedSlide.Id);
                var dup = ed.DuplicateSlide(s2.Id);
                Check("显示：复制页带上只读显示项", dup.Ok && ed.Deck.Slides[2].Visuals.Count == s2.Visuals.Count, dup.Message);
            }

            // ---- 6c. 隐藏页、页面背景、放映文件 / 模板
            {
                var ed = OpenForeign(foreign, out _);
                var extras = EditExtras.For(ed);
                var s1 = ed.Deck.Slides[0]; var s2 = ed.Deck.Slides[1]; var s3 = ed.Deck.Slides[2];
                var hide = extras.SetSlideHidden(s2.Id, true);
                var color = extras.SetSlideBackground(new SlideBackgroundRequest { SlideId = s3.Id, Color = "#1f4e79" });
                var bgPng = PngFixture(9, 7);
                var image = extras.SetSlideBackground(new SlideBackgroundRequest { SlideId = s1.Id, ImageContent = bgPng, ImageFormat = ImageFormat.Png });
                Check("背景：设纯色 / 图片后页面衬底跟着变，母版装饰仍在",
                    hide.Ok && color.Ok && image.Ok && s3.Backdrop.Color == "1F4E79" && s3.Backdrop.Visuals.Count == 1
                    && s1.Backdrop.MediaPartName != null && s1.Backdrop.MediaPartName != "/ppt/media/image7.png", color.Message + image.Message);
                var path = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_hidden_bg.pptx");
                var save = ed.Save(path);
                var parts = save.Ok ? ReadParts(path) : new Dictionary<string, byte[]>();
                var originalParts = ReadParts(foreign);
                string X(string name) => parts.TryGetValue(name, out var b) ? Encoding.UTF8.GetString(b) : string.Empty;
                Check("隐藏页：保存后该页根元素带 show=\"0\"，表格与图表框原样保留",
                    save.Ok && X("ppt/slides/slide2.xml").Contains("show=\"0\"") && X("ppt/slides/slide2.xml").Contains("<a:tbl>") && !X("ppt/slides/slide1.xml").Contains("show="),
                    save.Message);
                Check("背景：纯色背景写成 p:bg，排在形状树之前",
                    X("ppt/slides/slide3.xml").Contains("<p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"1F4E79\"")
                    && X("ppt/slides/slide3.xml").IndexOf("<p:bg>", StringComparison.Ordinal) < X("ppt/slides/slide3.xml").IndexOf("<p:spTree>", StringComparison.Ordinal), save.Message);
                var newMedia = parts.Keys.FirstOrDefault(k => k.StartsWith("ppt/media/", StringComparison.Ordinal) && !originalParts.ContainsKey(k));
                Check("背景：图片背景另起媒体部件并在该页建立图片关系，原有动画与组合仍在",
                    newMedia != null && parts[newMedia].SequenceEqual(bgPng) && X("ppt/slides/slide1.xml").Contains("<a:blipFill") && X("ppt/slides/slide1.xml").Contains("<p:bg>")
                    && X("ppt/slides/_rels/slide1.xml.rels").Contains(newMedia.Substring("ppt/".Length)) && X("ppt/slides/slide1.xml").Contains("<p:timing>") && X("ppt/slides/slide1.xml").Contains("<p:grpSp>"),
                    newMedia ?? "无新媒体");
                Check("隐藏页 / 背景：保存后结构完整，母版与版式逐字节不变", PackageProblems(path).Count == 0
                    && parts["ppt/slideMasters/slideMaster1.xml"].SequenceEqual(originalParts["ppt/slideMasters/slideMaster1.xml"])
                    && parts["ppt/slideLayouts/slideLayout1.xml"].SequenceEqual(originalParts["ppt/slideLayouts/slideLayout1.xml"]), string.Join("；", PackageProblems(path)));
                var re = OpenForeign(path, out var reopen);
                Check("隐藏页 / 背景：重新打开后隐藏标记与两种背景都读回",
                    reopen.Ok && re.Deck.Slides[1].Hidden && !re.Deck.Slides[0].Hidden && re.Deck.Slides[2].Backdrop.Color == "1F4E79"
                    && re.Deck.Slides[0].Backdrop.MediaPartName == "/" + newMedia, reopen.Message);
                var re2 = EditExtras.For(re);
                re2.SetSlideHidden(re.Deck.Slides[1].Id, false);
                re2.SetSlideBackground(new SlideBackgroundRequest { SlideId = re.Deck.Slides[2].Id, Reset = true });
                re2.SetSlideBackground(new SlideBackgroundRequest { SlideId = re.Deck.Slides[0].Id, Reset = true });
                var path2 = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_hidden_bg2.pptx");
                var save2 = re.Save(path2);
                var parts2 = save2.Ok ? ReadParts(path2) : new Dictionary<string, byte[]>();
                Check("隐藏页 / 背景：取消隐藏、恢复默认背景后标记与 p:bg 都去掉，背景图片不留在包里",
                    save2.Ok && !Encoding.UTF8.GetString(parts2["ppt/slides/slide2.xml"]).Contains("show=") && !Encoding.UTF8.GetString(parts2["ppt/slides/slide3.xml"]).Contains("<p:bg>")
                    && !Encoding.UTF8.GetString(parts2["ppt/slides/slide1.xml"]).Contains("<p:bg>") && !parts2.ContainsKey(newMedia) && PackageProblems(path2).Count == 0,
                    save2.Message + string.Join("；", PackageProblems(path2)));
                Check("背景：恢复默认后页面回到版式的背景图", re.Deck.Slides[0].Backdrop.MediaPartName == "/ppt/media/image7.png", re.Deck.Slides[0].Backdrop.MediaPartName);
                var all = re2.SetSlideBackground(new SlideBackgroundRequest { SlideId = re.Deck.Slides[0].Id, Color = "FFF2CC", ApplyToAll = true });
                Check("背景：应用到全部后每页都是该颜色，撤销一步全部还原",
                    all.Ok && re.Deck.Slides.All(s => s.Backdrop.Color == "FFF2CC") && re.Undo().Ok && re.Deck.Slides[0].Backdrop.MediaPartName == "/ppt/media/image7.png", all.Message);
                Check("背景：颜色写错时拒绝且不改动", !re2.SetSlideBackground(new SlideBackgroundRequest { SlideId = re.Deck.Slides[0].Id, Color = "red" }).Ok, "red");

                // 放映文件（.ppsx）与模板（.potx）：包结构相同，只差主部件的内容类型。
                const string showCt = "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml";
                const string presCt = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
                const string tmplCt = "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml";
                var ppsx = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_show.ppsx");
                RewriteContentType(foreign, ppsx, presCt, showCt);
                var show = OpenForeign(ppsx, out var showOpen);
                var showBack = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_show_out.ppsx");
                var showAsPptx = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_show_out.pptx");
                var showAsPotx = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_show_out.potx");
                var sv1 = show.Save(showBack); var sv2 = show.Save(showAsPptx); var sv3 = show.Save(showAsPotx);
                string Ct(string file) => Encoding.UTF8.GetString(ReadParts(file)["[Content_Types].xml"]);
                Check("放映文件：.ppsx 可打开（3 页）", showOpen.Ok && show.Deck.Slides.Count == 3, showOpen.Message);
                Check("放映文件：存回 .ppsx 内容类型不变，除 core.xml 外逐部件字节一致",
                    sv1.Ok && Ct(showBack).Contains(showCt) && DiffParts(ReadParts(ppsx), ReadParts(showBack)).All(n => n == "docProps/core.xml"),
                    sv1.Message + string.Join(",", sv1.Ok ? DiffParts(ReadParts(ppsx), ReadParts(showBack)) : new List<string>()));
                Check("放映文件：另存为 .pptx / .potx 时主部件内容类型跟着换，其余部件不变",
                    sv2.Ok && sv3.Ok && Ct(showAsPptx).Contains(presCt) && !Ct(showAsPptx).Contains(showCt) && Ct(showAsPotx).Contains(tmplCt)
                    && DiffParts(ReadParts(ppsx), ReadParts(showAsPptx)).All(n => n == "docProps/core.xml" || n == "[Content_Types].xml")
                    && PackageProblems(showAsPptx).Count == 0, sv2.Message + sv3.Message);
            }

            // ---- 6f. 表格编辑
            {
                TextParagraph[] T(string text) => new[] { new TextParagraph(text) };
                string Slide2(string file) => Encoding.UTF8.GetString(ReadParts(file)["ppt/slides/slide2.xml"]);
                var dir = Path.GetDirectoryName(foreign);
                var originalParts = ReadParts(foreign);
                var ed = OpenForeign(foreign, out _);
                var extras = EditExtras.For(ed);
                Slide S2() => ed.Deck.Slides[1];
                SlideObject Table2() => S2().Objects.First(o => o.Kind == SlideObjectKind.Table);
                var s2 = S2();
                var table = Table2();
                var edit = extras.SetTableCell(new TableCellRequest { SlideId = s2.Id, ObjectId = table.Id, Row = 0, Column = 0, Paragraphs = T("改过的甲") });
                var textOut = Path.Combine(dir, "fidelity_table_text.pptx");
                var textSave = ed.Save(textOut);
                var textXml = textSave.Ok ? Slide2(textOut) : string.Empty;
                Check("表格：改一个单元格的文字后保存，只有这一格变了——另一格、表格属性、图表框、切换效果都在",
                    edit.Ok && textSave.Ok && textXml.Contains("<a:t>改过的甲</a:t>") && !textXml.Contains("单元格甲") && textXml.Contains("<a:t>单元格乙</a:t>")
                    && textXml.Contains("<a:tblPr firstRow=\"1\"") && textXml.Contains("<a:gridCol w=\"2000000\"") && textXml.Contains("<a:tr h=\"400000\"")
                    && textXml.Contains("drawingml/2006/chart") && textXml.Contains("<p:blinds") && PackageProblems(textOut).Count == 0,
                    edit.Message + textSave.Message + string.Join("；", PackageProblems(textOut)));
                Check("表格：改文字后其余部件逐字节不变", textSave.Ok && DiffParts(originalParts, ReadParts(textOut)).All(n => n == "docProps/core.xml" || n == "ppt/slides/slide2.xml"),
                    string.Join(",", textSave.Ok ? DiffParts(originalParts, ReadParts(textOut)) : new List<string>()));
                Check("表格：撤销 / 恢复单元格文字", ed.Undo().Ok && Table2().Table.Rows[0].Cells[0].Paragraphs[0].Text == "单元格甲"
                    && ed.Redo().Ok && Table2().Table.Rows[0].Cells[0].Paragraphs[0].Text == "改过的甲", "undo/redo");
                s2 = S2(); table = Table2();

                // 移动表格：只改 p:xfrm，表格内容一字不动。
                var moved = ed.SetObjectStyle(new ObjectStyleRequest { SlideId = s2.Id, ObjectId = table.Id, Bounds = new SlideRect(1200000, 2500000, 4000000, 800000) });
                var moveOut = Path.Combine(dir, "fidelity_table_move.pptx");
                var moveSave = ed.Save(moveOut);
                var moveXml = moveSave.Ok ? Slide2(moveOut) : string.Empty;
                string Tbl(string xml) { var a = xml.IndexOf("<a:tbl>", StringComparison.Ordinal); var b = xml.IndexOf("</a:tbl>", StringComparison.Ordinal); return a < 0 || b < 0 ? string.Empty : xml.Substring(a, b - a); }
                Check("表格：移动后只改位置（p:xfrm），表格内容与改文字后那一版完全相同",
                    moved.Ok && moveSave.Ok && moveXml.Contains("<a:off x=\"1200000\" y=\"2500000\"") && Tbl(moveXml).Length > 0 && Tbl(moveXml) == Tbl(textXml), moved.Message + moveSave.Message);

                // 增删行列。
                s2 = S2(); table = Table2();
                var rowBelow = extras.EditTable(s2.Id, table.Id, TableEdit.InsertRowBelow, 0, 0);
                s2 = S2(); table = Table2();
                Check("表格：在下方插入一行，新行与参照行同高，表格框跟着长高", rowBelow.Ok && table.Table.Rows.Count == 2 && table.Table.Rows[1].Cells.Count == 2
                    && table.Table.Rows[0].Height == 800000 && table.Table.Rows[1].Height == 800000 && table.Bounds.Cy == 1600000, rowBelow.Message + table.Bounds.Cy);
                var fillNew = extras.SetTableCell(new TableCellRequest { SlideId = s2.Id, ObjectId = table.Id, Row = 1, Column = 1, Paragraphs = T("新行") });
                var colRight = extras.EditTable(s2.Id, table.Id, TableEdit.InsertColumnRight, 0, 1);
                s2 = S2(); table = Table2();
                Check("表格：在右侧插入一列，各行都多一格，表格框跟着变宽", fillNew.Ok && colRight.Ok && table.Table.ColumnWidths.Count == 3 && table.Table.Rows.All(r => r.Cells.Count == 3)
                    && table.Bounds.Cx == 6000000 && table.Table.Rows[1].Cells[1].Paragraphs[0].Text == "新行" && table.Table.Rows[1].Cells[2].Paragraphs.Count == 0, colRight.Message + table.Bounds.Cx);
                var structOut = Path.Combine(dir, "fidelity_table_struct.pptx");
                var structSave = ed.Save(structOut);
                var structXml = structSave.Ok ? Slide2(structOut) : string.Empty;
                Check("表格：增删行列后保存——表格属性保留，3 列 2 行按当前内容写出，文件结构完整",
                    structSave.Ok && CountOccurrences(structXml, "<a:gridCol ") == 3 && CountOccurrences(structXml, "<a:tr ") == 2 && CountOccurrences(structXml, "<a:tc>") == 6
                    && structXml.Contains("<a:tblPr firstRow=\"1\"") && structXml.Contains("<a:ext cx=\"6000000\" cy=\"1600000\"") && structXml.Contains("<a:t>新行</a:t>")
                    && structXml.Contains("drawingml/2006/chart") && PackageProblems(structOut).Count == 0, structSave.Message + string.Join("；", PackageProblems(structOut)));
                var reStruct = OpenForeign(structOut, out var reStructOpen);
                var reTable = reStruct.Deck.Slides[1].Objects.FirstOrDefault(o => o.Kind == SlideObjectKind.Table);
                Check("表格：重新打开后行列、文字、尺寸都读回", reStructOpen.Ok && reTable != null && reTable.Table.Rows.Count == 2 && reTable.Table.ColumnWidths.Count == 3
                    && reTable.Table.ColumnWidths.Sum() == 6000000 && reTable.Table.Rows.Sum(r => r.Height) == 1600000
                    && reTable.Table.Rows[0].Cells[0].Paragraphs[0].Text == "改过的甲" && reTable.Table.Rows[1].Cells[1].Paragraphs[0].Text == "新行" && reTable.Table.HeaderRow, reStructOpen.Message);
                var delRow = extras.EditTable(s2.Id, table.Id, TableEdit.DeleteRow, 1, 0);
                var delCol = extras.EditTable(s2.Id, table.Id, TableEdit.DeleteColumn, 0, 2);
                s2 = S2(); table = Table2();
                Check("表格：删除行、删除列后回到 1 行 2 列，表格框缩回去", delRow.Ok && delCol.Ok && table.Table.Rows.Count == 1 && table.Table.ColumnWidths.Count == 2
                    && table.Bounds.Cx == 4000000 && table.Bounds.Cy == 800000, delRow.Message + delCol.Message);
                Check("表格：只剩一行时不能再删行（提示用 Delete 删整张表），位置越界被拒绝",
                    !extras.EditTable(s2.Id, table.Id, TableEdit.DeleteRow, 0, 0).Ok && !extras.EditTable(s2.Id, table.Id, TableEdit.InsertRowAbove, 5, 0).Ok
                    && !extras.SetTableCell(new TableCellRequest { SlideId = s2.Id, ObjectId = table.Id, Row = 0, Column = 9, Paragraphs = T("x") }).Ok, "应拒绝");
                Check("表格：撤销四步回到插入行之前", ed.Undo().Ok && ed.Undo().Ok && ed.Undo().Ok && ed.Undo().Ok && ed.Undo().Ok
                    && Table2().Table.Rows.Count == 1 && Table2().Bounds.Cy == 800000, "undo");

                // 行不够高时按界面量出的高度长高。
                s2 = S2(); table = Table2();
                var grow = extras.SetTableCell(new TableCellRequest { SlideId = s2.Id, ObjectId = table.Id, Row = 0, Column = 1, Paragraphs = new[] { new TextParagraph("第一行"), new TextParagraph("第二行") }, NeededRowHeightEmu = 1000000 });
                s2 = S2(); table = Table2();
                Check("表格：文字放不下时行与表格框一起长高", grow.Ok && table.Table.Rows[0].Height == 1000000 && table.Bounds.Cy == 1000000 && table.Table.Rows[0].Cells[1].Paragraphs.Count == 2, grow.Message + table.Bounds.Cy);
                Check("表格：表格不能旋转", !extras.SetObjectRotation(s2.Id, table.Id, 30).Ok && table.RotationDeg == 0, "应拒绝");

                // 原来是空单元格：填字后不留多余的空段落。
                var emptySrc = Path.Combine(dir, "fidelity_table_empty_src.pptx");
                RewritePart(foreign, emptySrc, "ppt/slides/slide2.xml", "<a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>单元格乙</a:t></a:r></a:p>", "<a:p><a:endParaRPr lang=\"zh-CN\" sz=\"1400\"/></a:p>");
                var emptyEd = OpenForeign(emptySrc, out _);
                var emptyTable = emptyEd.Deck.Slides[1].Objects.First(o => o.Kind == SlideObjectKind.Table);
                var wasEmpty = emptyTable.Table.Rows[0].Cells[1].Paragraphs.Count == 0;
                var fill = EditExtras.For(emptyEd).SetTableCell(new TableCellRequest { SlideId = emptyEd.Deck.Slides[1].Id, ObjectId = emptyTable.Id, Row = 0, Column = 1, Paragraphs = T("填上") });
                var emptyOut = Path.Combine(dir, "fidelity_table_empty_out.pptx");
                var emptySave = emptyEd.Save(emptyOut);
                var emptyXml = emptySave.Ok ? Tbl(Slide2(emptyOut)) : string.Empty;
                Check("表格：空单元格读成没有段落；填字后保存只有一个段落，不多出空行",
                    wasEmpty && fill.Ok && emptySave.Ok && emptyXml.Contains("<a:t>填上</a:t>")
                    && CountOccurrences(emptyXml, "<a:p>") + CountOccurrences(emptyXml, "<a:p ") == 2, fill.Message + emptySave.Message + CountOccurrences(emptyXml, "<a:p>"));

                // 含合并单元格的表格：能改文字，不能增删行列。
                var mergedSrc = Path.Combine(dir, "fidelity_table_merged_src.pptx");
                RewritePart(foreign, mergedSrc, "ppt/slides/slide2.xml", "<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>单元格甲</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc><a:tc>",
                    "<a:tc gridSpan=\"2\"><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>单元格甲</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc><a:tc hMerge=\"1\">");
                var mergedEd = OpenForeign(mergedSrc, out _);
                var mergedSlide = mergedEd.Deck.Slides[1];
                var mergedTable = mergedSlide.Objects.First(o => o.Kind == SlideObjectKind.Table);
                var mx = EditExtras.For(mergedEd);
                Check("表格：含合并单元格时拒绝增删行列、拒绝改被并掉的格，但能改合并后的那一格",
                    mergedTable.Table.HasMergedCells && !mx.EditTable(mergedSlide.Id, mergedTable.Id, TableEdit.InsertRowBelow, 0, 0).Ok
                    && !mx.SetTableCell(new TableCellRequest { SlideId = mergedSlide.Id, ObjectId = mergedTable.Id, Row = 0, Column = 1, Paragraphs = T("x") }).Ok
                    && mx.SetTableCell(new TableCellRequest { SlideId = mergedSlide.Id, ObjectId = mergedTable.Id, Row = 0, Column = 0, Paragraphs = T("合并格") }).Ok, "合并");
                var mergedOut = Path.Combine(dir, "fidelity_table_merged_out.pptx");
                var mergedSave = mergedEd.Save(mergedOut);
                Check("表格：合并标记保存后原样保留", mergedSave.Ok && Slide2(mergedOut).Contains("<a:tc gridSpan=\"2\">") && Slide2(mergedOut).Contains("<a:tc hMerge=\"1\">")
                    && Slide2(mergedOut).Contains("<a:t>合并格</a:t>"), mergedSave.Message);

                // 新文稿里插入表格。
                var fresh = OpenForeign(foreign, out _);   // 借用会话，随后新建
                var store = new PptxPresentationStore();
                var blank = new SlideEditorSession(store);
                PptxPresentationStore.AttachSession(store, blank);
                var bx = EditExtras.For(blank);
                var first = blank.Deck.Slides.Count > 0 ? blank.Deck.Slides[0] : null;
                if (first == null) { blank.AddSlide(null, SlideLayoutKind.TitleAndContent); first = blank.Deck.Slides[0]; }
                var inserted = bx.InsertTable(first.Id, 3, 4);
                var newTable = first.Objects.LastOrDefault();
                Check("表格：新建 3 行 4 列——宽为页面三分之二并水平居中，首行为标题行，隔行底色",
                    inserted.Ok && newTable != null && newTable.Kind == SlideObjectKind.Table && newTable.Table.Rows.Count == 3 && newTable.Table.ColumnWidths.Count == 4
                    && newTable.Table.HeaderRow && newTable.Table.BandedRows && newTable.Bounds.Cx == blank.Deck.Size.Cx * 2 / 3
                    && newTable.Bounds.X == (blank.Deck.Size.Cx - newTable.Bounds.Cx) / 2 && newTable.Bounds.Cy == 370840 * 3, inserted.Message);
                Check("表格：行列数不合法时拒绝", !bx.InsertTable(first.Id, 0, 3).Ok && !bx.InsertTable(first.Id, 3, 76).Ok, "应拒绝");
                bx.SetTableCell(new TableCellRequest { SlideId = first.Id, ObjectId = newTable.Id, Row = 0, Column = 0, Paragraphs = T("季度") });
                bx.SetTableCell(new TableCellRequest { SlideId = first.Id, ObjectId = newTable.Id, Row = 2, Column = 3, Paragraphs = T("<合计> & \"备注\"") });
                var copies = bx.InsertObjectCopies(first.Id, new[] { first.Objects.Last() }, 200000, 200000);
                var newOut = Path.Combine(dir, "fidelity_table_new.pptx");
                var newSave = blank.Save(newOut);
                var newXml = newSave.Ok ? Encoding.UTF8.GetString(ReadParts(newOut)["ppt/slides/slide1.xml"]) : string.Empty;
                Check("表格：新文稿保存后是标准的表格图形框（样式引用、列定义、各行），特殊字符已转义，文件结构完整",
                    newSave.Ok && copies.Ok && CountOccurrences(newXml, "<p:graphicFrame>") == 2 && newXml.Contains("<a:tableStyleId>{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}</a:tableStyleId>")
                    && newXml.Contains("<a:tblPr firstRow=\"1\" bandRow=\"1\">") && CountOccurrences(newXml, "<a:gridCol ") == 8 && CountOccurrences(newXml, "<a:tr ") == 6
                    && newXml.Contains("&lt;合计&gt; &amp; ") && PackageProblems(newOut).Count == 0, newSave.Message + string.Join("；", PackageProblems(newOut)));
                var reNew = OpenForeign(newOut, out var reNewOpen);
                var reTables = reNew.Deck.Slides[0].Objects.Where(o => o.Kind == SlideObjectKind.Table).ToList();
                Check("表格：新文稿重新打开后两张表格都在，文字、行列、位置一致（副本偏移 200000）",
                    reNewOpen.Ok && reTables.Count == 2 && reTables.All(t => t.Table.Rows.Count == 3 && t.Table.ColumnWidths.Count == 4 && t.Table.Rows[0].Cells[0].Paragraphs[0].Text == "季度"
                        && t.Table.Rows[2].Cells[3].Paragraphs[0].Text == "<合计> & \"备注\"") && reTables[1].Bounds.X - reTables[0].Bounds.X == 200000
                    && reTables[0].Table.ColumnWidths.Sum() == reTables[0].Bounds.Cx, reNewOpen.Message + reTables.Count);
                // 重新打开后再改一格、再存：走“在原文件上打补丁”的路径，另一张表逐字不变。
                var reX = EditExtras.For(reNew);
                reX.SetTableCell(new TableCellRequest { SlideId = reNew.Deck.Slides[0].Id, ObjectId = reTables[0].Id, Row = 1, Column = 1, Paragraphs = T("42") });
                var newOut2 = Path.Combine(dir, "fidelity_table_new2.pptx");
                var newSave2 = reNew.Save(newOut2);
                var newXml2 = newSave2.Ok ? Encoding.UTF8.GetString(ReadParts(newOut2)["ppt/slides/slide1.xml"]) : string.Empty;
                Check("表格：自己写出的表格再打开、改一格、再保存，只多出这一格的文字", newSave2.Ok && newXml2.Contains("<a:t>42</a:t>") && CountOccurrences(newXml2, "<a:t>季度</a:t>") == 2
                    && CountOccurrences(newXml2, "<a:tr ") == 6 && PackageProblems(newOut2).Count == 0, newSave2.Message);

                // 默认表格样式的定义要跟着进包：别的软件不认内置编号，只看 tableStyles.xml。
                const string styleId = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";
                string PartText(string file, string name) { var all = ReadParts(file); return all.TryGetValue(name, out var b) ? Encoding.UTF8.GetString(b) : string.Empty; }
                Check("表格样式：新文稿带上 tableStyles.xml（含默认样式的整表 / 标题行 / 隔行定义），内容类型与文稿关系都已登记",
                    PartText(newOut, "ppt/tableStyles.xml").Contains("<a:tblStyle styleId=\"" + styleId + "\"") && PartText(newOut, "ppt/tableStyles.xml").Contains("<a:firstRow>")
                    && PartText(newOut, "ppt/tableStyles.xml").Contains("<a:band1H>") && PartText(newOut, "[Content_Types].xml").Contains("presentationml.tableStyles+xml")
                    && PartText(newOut, "ppt/_rels/presentation.xml.rels").Contains("relationships/tableStyles\" Target=\"tableStyles.xml\""), PartText(newOut, "ppt/_rels/presentation.xml.rels"));
                Check("表格样式：再保存一次不重复添加", CountOccurrences(PartText(newOut2, "ppt/tableStyles.xml"), "<a:tblStyle ") == 1
                    && CountOccurrences(PartText(newOut2, "ppt/_rels/presentation.xml.rels"), "relationships/tableStyles") == 1, "重复");
                var plainStore = new PptxPresentationStore();
                var plain = new SlideEditorSession(plainStore);
                PptxPresentationStore.AttachSession(plainStore, plain);
                if (plain.Deck.Slides.Count == 0) plain.AddSlide(null, SlideLayoutKind.TitleAndContent);
                var plainOut = Path.Combine(dir, "fidelity_table_none.pptx");
                var plainSave = plain.Save(plainOut);
                Check("表格样式：没有表格的新文稿不写这个部件", plainSave.Ok && !ReadParts(plainOut).ContainsKey("ppt/tableStyles.xml"), plainSave.Message);

                // 打开的文件里新插入表格：原件没有这条样式定义时补进去，原有定义不动。
                var hadStyles = originalParts.ContainsKey("ppt/tableStyles.xml");
                var hostEd = OpenForeign(foreign, out _);
                var hostInsert = EditExtras.For(hostEd).InsertTable(hostEd.Deck.Slides[0].Id, 2, 2);
                var hostOut = Path.Combine(dir, "fidelity_table_host.pptx");
                var hostSave = hostEd.Save(hostOut);
                var hostStyles = hostSave.Ok ? PartText(hostOut, "ppt/tableStyles.xml") : string.Empty;
                Check("表格样式：在打开的文件里插入表格，保存后包内有默认样式的定义且只有一条，文件结构完整",
                    hostInsert.Ok && hostSave.Ok && CountOccurrences(hostStyles, "styleId=\"" + styleId + "\"") == 1
                    && CountOccurrences(PartText(hostOut, "ppt/_rels/presentation.xml.rels"), "relationships/tableStyles") == 1
                    && PartText(hostOut, "[Content_Types].xml").Contains("presentationml.tableStyles+xml") && PackageProblems(hostOut).Count == 0,
                    hostSave.Message + " 原件有样式部件=" + hadStyles + " " + string.Join("；", PackageProblems(hostOut)));
                var withOther = Path.Combine(dir, "fidelity_table_otherstyle_src.pptx");
                const string otherStyle = "<a:tblStyle styleId=\"{11111111-2222-3333-4444-555555555555}\" styleName=\"别的样式\"><a:wholeTbl><a:tcStyle><a:tcBdr/></a:tcStyle></a:wholeTbl></a:tblStyle>";
                RewritePart(hostOut, withOther, "ppt/tableStyles.xml", hostStyles.Substring(hostStyles.IndexOf("<a:tblStyle ", StringComparison.Ordinal),
                    hostStyles.LastIndexOf("</a:tblStyle>", StringComparison.Ordinal) + 13 - hostStyles.IndexOf("<a:tblStyle ", StringComparison.Ordinal)), otherStyle);
                var otherEd = OpenForeign(withOther, out var otherOpen);
                var otherTable = otherEd.Deck.Slides[0].Objects.Last(o => o.Kind == SlideObjectKind.Table);
                EditExtras.For(otherEd).SetTableCell(new TableCellRequest { SlideId = otherEd.Deck.Slides[0].Id, ObjectId = otherTable.Id, Row = 0, Column = 0, Paragraphs = T("甲") });
                var otherOut = Path.Combine(dir, "fidelity_table_otherstyle_out.pptx");
                var otherSave = otherEd.Save(otherOut);
                var otherStyles = otherSave.Ok ? PartText(otherOut, "ppt/tableStyles.xml") : string.Empty;
                Check("表格样式：包里已有别的样式定义时，补上缺的那条，原有那条原样保留",
                    otherOpen.Ok && otherSave.Ok && otherStyles.Contains("styleName=\"别的样式\"") && CountOccurrences(otherStyles, "styleId=\"" + styleId + "\"") == 1
                    && CountOccurrences(otherStyles, "<a:tblStyle ") == 2 && PackageProblems(otherOut).Count == 0, otherSave.Message + otherStyles.Length);
                GC.KeepAlive(fresh);
            }

            // ---- 6g. 选中文字单独设格式、字体、删除线、行距
            {
                var dir = Path.GetDirectoryName(foreign);
                var originalParts = ReadParts(foreign);
                string Sig(TextParagraph p) => string.Concat(TextRuns.Resolve(p).Select(f => ((f.Bold ? 1 : 0) | (f.Italic ? 2 : 0) | (f.Underline ? 4 : 0) | (f.Strike ? 8 : 0)).ToString("x")));
                List<XmlElement> BodyRuns(string xml) => LoadXmlText(xml).GetElementsByTagName("r", NsA).Cast<XmlElement>()
                    .Where(e => e.ParentNode.ParentNode.ParentNode is XmlElement sp && sp.OuterXml.Contains("<p:ph idx=\"1\"")).ToList();

                // 纯模型：局部改格式、改字后跟着走、拆段、并段。
                var plain = new TextParagraph("Hello World") { SizePt = 20 };
                var changed = TextRuns.ApplyRange(plain, 0, 5, (ref CharFormat f) => f.Bold = true);
                Check("文字格式：只给前 5 个字加粗——分成两段，其余字不变，整段取值不动",
                    changed && plain.RunFormat != null && plain.RunFormat.Authored && plain.RunFormat.Spans.Count == 2 && Sig(plain) == "11111000000" && !plain.Bold
                    && TextRuns.Resolve(plain).All(f => f.SizePt == 20), Sig(plain));
                Check("文字格式：对已经是这个格式的字再设一次不算改动", !TextRuns.ApplyRange(plain, 0, 5, (ref CharFormat f) => f.Bold = true)
                    && !TextRuns.ApplyRange(plain, 3, 0, (ref CharFormat f) => f.Italic = true), "应为未改动");
                plain.Text = "Hello, World";
                TextRuns.Rebase(plain);
                Check("文字格式：在加粗的字后面键入，新字跟着加粗", Sig(plain) == "111111000000" && plain.RunFormat.SourceText == "Hello, World", Sig(plain));
                var tail = TextRuns.Split(plain, 3);
                Check("文字格式：回车拆段，两半各带自己的格式", plain.Text == "Hel" && tail.Text == "lo, World" && Sig(plain) == "111" && Sig(tail) == "111000000" && tail.SizePt == 20, Sig(plain) + "/" + Sig(tail));
                TextRuns.Join(plain, 3, tail, 0);
                Check("文字格式：退格并段，格式原样接回", plain.Text == "Hello, World" && Sig(plain) == "111111000000", Sig(plain));
                var italicPara = new TextParagraph("斜体") { Italic = true };
                var joined = new TextParagraph("常规");
                TextRuns.Join(joined, 2, italicPara, 0);
                Check("文字格式：两个整段格式不同的段落并成一段，各自的格式都留着", joined.Text == "常规斜体" && Sig(joined) == "0022", Sig(joined));
                TextRuns.ApplyWhole(plain, (ref CharFormat f) => f.Strike = true);
                Check("文字格式：整段加删除线，原有的局部加粗还在", Sig(plain) == "999999888888" && plain.Strike, Sig(plain));
                var caretFormat = TextRuns.FormatAt(plain, 6);
                Check("文字格式：光标处的格式取光标前一个字", caretFormat.Bold && caretFormat.Strike && !TextRuns.FormatAt(plain, 8).Bold && TextRuns.FormatAt(plain, 0).Bold, "FormatAt");

                // 在打开的文件上：跨两个原有文字段选中“lo Wo”，加下划线 + 删除线 + 30 磅 + Arial + 绿色。
                var ed = OpenForeign(foreign, out _);
                Slide S1() => ed.Deck.Slides[0];
                SlideObject Body() => S1().Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                var before = Sig(Body().Paragraphs[0]);
                Check("文字格式：读入时带出每段文字的字体与行距（Consolas、1.5 倍）",
                    before == "1111112222200000" && Body().Paragraphs[0].LineSpacing == 1.5 && TextRuns.Resolve(Body().Paragraphs[0])[7].Font == "Consolas"
                    && TextRuns.Resolve(Body().Paragraphs[0])[0].Font == null, before + " " + Body().Paragraphs[0].LineSpacing);
                var paras = Body().Paragraphs.Select(p => p.Clone()).ToList();
                TextRuns.ApplyRange(paras[0], 3, 5, (ref CharFormat f) => { f.Underline = true; f.Strike = true; f.SizePt = 30; f.Font = "Arial"; f.Color = "00B050"; });
                var set = ed.SetText(new TextEditRequest { SlideId = S1().Id, ObjectId = Body().Id, Paragraphs = paras, NoMerge = true });
                var rangeOut = Path.Combine(dir, "fidelity_runs_range.pptx");
                var rangeSave = ed.Save(rangeOut);
                var rangeXml = rangeSave.Ok ? Encoding.UTF8.GetString(ReadParts(rangeOut)["ppt/slides/slide1.xml"]) : string.Empty;
                var runs = rangeSave.Ok ? BodyRuns(rangeXml) : new List<XmlElement>();
                Check("文字格式：选中一部分文字改格式后保存，只有该页与 core.xml 变化，文件结构完整",
                    set.Ok && rangeSave.Ok && DiffParts(originalParts, ReadParts(rangeOut)).OrderBy(x => x).SequenceEqual(new[] { "docProps/core.xml", "ppt/slides/slide1.xml" })
                    && PackageProblems(rangeOut).Count == 0, set.Message + rangeSave.Message + string.Join("；", PackageProblems(rangeOut)));
                Check("文字格式：原来的文字段在格式变化处拆开（Hel|lo |Wo|rld| link），每一段带着原来的属性",
                    runs.Count == 6 && runs[0].InnerText == "Hel" && runs[1].InnerText == "lo " && runs[2].InnerText == "Wo" && runs[3].InnerText == "rld" && runs[4].InnerText == " link"
                    && runs[0].OuterXml.Contains("b=\"1\"") && runs[0].OuterXml.Contains("FF0000") && !runs[0].OuterXml.Contains("strike")
                    && runs[1].OuterXml.Contains("b=\"1\"") && runs[1].OuterXml.Contains("u=\"sng\"") && runs[1].OuterXml.Contains("strike=\"sngStrike\"") && runs[1].OuterXml.Contains("sz=\"3000\"")
                    && runs[1].OuterXml.Contains("00B050") && !runs[1].OuterXml.Contains("FF0000") && runs[1].OuterXml.Contains("typeface=\"Arial\"")
                    && runs[2].OuterXml.Contains("i=\"1\"") && runs[2].OuterXml.Contains("typeface=\"Arial\"") && !runs[2].OuterXml.Contains("Consolas") && runs[2].OuterXml.Contains("strike=\"sngStrike\"")
                    && runs[3].OuterXml.Contains("i=\"1\"") && runs[3].OuterXml.Contains("Consolas") && !runs[3].OuterXml.Contains("strike") && !runs[3].OuterXml.Contains("sz="),
                    runs.Count + ":" + string.Join("|", runs.Select(x => x.InnerText)));
                Check("文字格式：没碰到的文字段（超链接那一段）与段落属性（行距、无项目符号）逐字不变",
                    rangeXml.Contains("<a:r><a:rPr lang=\"en-US\" dirty=\"0\"><a:hlinkClick r:id=\"rId4\" /></a:rPr><a:t> link</a:t></a:r>")
                    || rangeXml.Contains("<a:r><a:rPr lang=\"en-US\" dirty=\"0\"><a:hlinkClick r:id=\"rId4\"/></a:rPr><a:t> link</a:t></a:r>"),
                    runs.Count > 4 ? runs[4].OuterXml : "无");
                Check("文字格式：段落属性原样保留", rangeXml.Contains("<a:pPr marL=\"0\" indent=\"0\"><a:lnSpc><a:spcPct val=\"150000\"") && rangeXml.Contains("<p:timing>"), "pPr");
                var reRange = OpenForeign(rangeOut, out var reRangeOpen);
                var reBody = reRange.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                var reFormats = TextRuns.Resolve(reBody.Paragraphs[0]);
                Check("文字格式：重新打开后逐字格式与保存前一致（下划线 / 删除线 / 字号 / 字体 / 颜色）",
                    reRangeOpen.Ok && Sig(reBody.Paragraphs[0]) == "111dddee22200000" && reFormats[3].SizePt == 30 && reFormats[7].SizePt == 30 && reFormats[8].SizePt == 0
                    && reFormats[3].Font == "Arial" && reFormats[7].Font == "Arial" && reFormats[8].Font == "Consolas" && reFormats[4].Color == "00B050" && reFormats[0].Color == "FF0000"
                    && reFormats[8].Color == null && reBody.Paragraphs[0].LineSpacing == 1.5, Sig(reBody.Paragraphs[0]));
                Check("文字格式：撤销回到原样，恢复又回来", ed.Undo().Ok && Sig(Body().Paragraphs[0]) == before && ed.Redo().Ok && Sig(Body().Paragraphs[0]) == "111dddee22200000", Sig(Body().Paragraphs[0]));

                // 改了格式再改字：新键入的字并入光标前那一段，保存与显示一致。
                var typed = Body().Paragraphs.Select(p => p.Clone()).ToList();
                typed[0].Text = "Hello!! World link";
                TextRuns.Rebase(typed[0]);
                var typedSet = ed.SetText(new TextEditRequest { SlideId = S1().Id, ObjectId = Body().Id, Paragraphs = typed });
                var typedOut = Path.Combine(dir, "fidelity_runs_typed.pptx");
                var typedSave = ed.Save(typedOut);
                var reTyped = OpenForeign(typedOut, out var reTypedOpen);
                var reTypedPara = reTyped.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body).Paragraphs[0];
                Check("文字格式：改过格式的段落里再键入，新字跟着前一个字的格式；保存再打开一致",
                    typedSet.Ok && typedSave.Ok && reTypedOpen.Ok && reTypedPara.Text == "Hello!! World link" && Sig(reTypedPara) == "111dddddee22200000"
                    && Sig(Body().Paragraphs[0]) == "111dddddee22200000" && PackageProblems(typedOut).Count == 0, Sig(reTypedPara));

                // 整段的删除线、字体、行距：写在原有文字段与段落属性上。
                var whole = Body().Paragraphs.Select(p => p.Clone()).ToList();
                whole[1].Strike = true; whole[1].Font = "楷体"; whole[1].LineSpacing = 2;
                whole[0].LineSpacing = 0;
                var wholeSet = ed.SetText(new TextEditRequest { SlideId = S1().Id, ObjectId = Body().Id, Paragraphs = whole, NoMerge = true });
                var wholeOut = Path.Combine(dir, "fidelity_runs_whole.pptx");
                var wholeSave = ed.Save(wholeOut);
                var wholeXml = wholeSave.Ok ? Encoding.UTF8.GetString(ReadParts(wholeOut)["ppt/slides/slide1.xml"]) : string.Empty;
                Check("文字格式：整段删除线 / 字体 / 2 倍行距写进文件，另一段去掉行距；行距排在段落属性最前面",
                    wholeSet.Ok && wholeSave.Ok && wholeXml.Contains("<a:pPr lvl=\"1\"><a:lnSpc><a:spcPct val=\"200000\"") && wholeXml.Contains("strike=\"sngStrike\"")
                    && wholeXml.Contains("<a:latin typeface=\"楷体\"") && wholeXml.Contains("<a:ea typeface=\"楷体\"") && !wholeXml.Contains("val=\"150000\"")
                    && PackageProblems(wholeOut).Count == 0, wholeSet.Message + wholeSave.Message);
                var reWhole = OpenForeign(wholeOut, out var reWholeOpen);
                var reWholeBody = reWhole.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
                Check("文字格式：重新打开后整段的删除线、字体、行距都读回",
                    reWholeOpen.Ok && reWholeBody.Paragraphs[1].Strike && reWholeBody.Paragraphs[1].Font == "楷体" && reWholeBody.Paragraphs[1].LineSpacing == 2
                    && reWholeBody.Paragraphs[0].LineSpacing == 0 && Sig(reWholeBody.Paragraphs[0]) == "111dddddee22200000", reWholeBody.Paragraphs[1].Font + "/" + reWholeBody.Paragraphs[1].LineSpacing);

                // 表格单元格里的局部格式。
                var cellEd = OpenForeign(foreign, out _);
                var cellSlide = cellEd.Deck.Slides[1];
                var cellTable = cellSlide.Objects.First(o => o.Kind == SlideObjectKind.Table);
                var cellParas = cellTable.Table.Rows[0].Cells[0].Paragraphs.Select(p => p.Clone()).ToList();
                TextRuns.ApplyRange(cellParas[0], 0, 3, (ref CharFormat f) => f.Bold = true);
                var cellSet = EditExtras.For(cellEd).SetTableCell(new TableCellRequest { SlideId = cellSlide.Id, ObjectId = cellTable.Id, Row = 0, Column = 0, Paragraphs = cellParas });
                var cellOut = Path.Combine(dir, "fidelity_runs_cell.pptx");
                var cellSave = cellEd.Save(cellOut);
                var cellXml = cellSave.Ok ? Encoding.UTF8.GetString(ReadParts(cellOut)["ppt/slides/slide2.xml"]) : string.Empty;
                Check("文字格式：单元格里只加粗前三个字，保存后拆成两段文字，另一格不动",
                    cellSet.Ok && cellSave.Ok && cellXml.Contains("<a:rPr lang=\"zh-CN\" b=\"1\" /><a:t>单元格</a:t>") | cellXml.Contains("<a:rPr lang=\"zh-CN\" b=\"1\"/><a:t>单元格</a:t>")
                    && cellXml.Contains("<a:t>甲</a:t>") && cellXml.Contains("<a:t>单元格乙</a:t>") && PackageProblems(cellOut).Count == 0, cellSet.Message + cellSave.Message);

                // 新文稿：按分段写出，段内换行写成 a:br。
                var store = new PptxPresentationStore();
                var blank = new SlideEditorSession(store);
                PptxPresentationStore.AttachSession(store, blank);
                if (blank.Deck.Slides.Count == 0) blank.AddSlide(null, SlideLayoutKind.TitleAndContent);
                var firstSlide = blank.Deck.Slides[0];
                var box = blank.InsertObject(firstSlide.Id, SlideObjectKind.TextBox, null, new SlideRect(1000000, 1000000, 5000000, 1500000));
                var boxId = box.AffectedObjectIds[0];
                var mixedPara = new TextParagraph("红色加粗普通") { LineSpacing = 1.5 };
                TextRuns.ApplyRange(mixedPara, 0, 4, (ref CharFormat f) => { f.Bold = true; f.Color = "FF0000"; f.Font = "黑体"; f.SizePt = 28; });
                var strikePara = new TextParagraph("整段删除线") { Strike = true, Font = "Arial" };
                var newSet = blank.SetText(new TextEditRequest { SlideId = firstSlide.Id, ObjectId = boxId, Paragraphs = new[] { mixedPara, strikePara } });
                var newOut = Path.Combine(dir, "fidelity_runs_new.pptx");
                var newSave = blank.Save(newOut);
                var newXml = newSave.Ok ? Encoding.UTF8.GetString(ReadParts(newOut)["ppt/slides/slide1.xml"]) : string.Empty;
                Check("文字格式：新文稿按分段写出（加粗红色黑体 28 磅一段、普通一段），行距、删除线、字体都在，文件结构完整",
                    newSet.Ok && newSave.Ok && newXml.Contains("<a:lnSpc><a:spcPct val=\"150000\"/></a:lnSpc>") && newXml.Contains("b=\"1\" sz=\"2800\"")
                    && newXml.Contains("<a:latin typeface=\"黑体\"/>") && newXml.Contains("<a:t>红色加粗</a:t>") && newXml.Contains("<a:t>普通</a:t>")
                    && newXml.Contains("strike=\"sngStrike\"") && newXml.Contains("<a:latin typeface=\"Arial\"/>") && PackageProblems(newOut).Count == 0,
                    newSet.Message + newSave.Message + string.Join("；", PackageProblems(newOut)));
                var reNew = OpenForeign(newOut, out var reNewOpen);
                var reBox = reNew.Deck.Slides[0].Objects.First(o => o.Kind == SlideObjectKind.TextBox);
                var reNewFormats = reBox.Paragraphs.Count > 0 ? TextRuns.Resolve(reBox.Paragraphs[0]) : new CharFormat[0];
                Check("文字格式：新文稿重新打开后逐字格式、行距、整段删除线与字体一致",
                    reNewOpen.Ok && reBox.Paragraphs.Count == 2 && Sig(reBox.Paragraphs[0]) == "111100" && reNewFormats[0].Color == "FF0000" && reNewFormats[0].Font == "黑体"
                    && reNewFormats[0].SizePt == 28 && reNewFormats[5].Color == null && reBox.Paragraphs[0].LineSpacing == 1.5
                    && reBox.Paragraphs[1].Strike && reBox.Paragraphs[1].Font == "Arial" && Sig(reBox.Paragraphs[1]) == "88888", Sig(reBox.Paragraphs[0]));
            }

            // ---- 6e. 图表数据
            {
                string Ser(int idx, string name, string fill, string cats, string vals) =>
                    "<c:ser><c:idx val=\"" + idx + "\"/><c:order val=\"" + idx + "\"/><c:tx><c:strRef><c:f>Sheet1!$B$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>" + name + "</c:v></c:pt></c:strCache></c:strRef></c:tx>"
                    + fill + "<c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f><c:strCache><c:ptCount val=\"3\"/>" + cats + "</c:strCache></c:strRef></c:cat>"
                    + "<c:val><c:numRef><c:f>Sheet1!$B$2:$B$4</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"3\"/>" + vals + "</c:numCache></c:numRef></c:val></c:ser>";
                const string cats3 = "<c:pt idx=\"0\"><c:v>一季度</c:v></c:pt><c:pt idx=\"1\"><c:v>二季度</c:v></c:pt><c:pt idx=\"2\"><c:v>三季度</c:v></c:pt>";
                const string title = "<c:title><c:tx><c:rich><a:bodyPr xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"/><a:p xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:r><a:t>销售</a:t></a:r><a:r><a:t>额</a:t></a:r></a:p></c:rich></c:tx></c:title>";
                const string emptyPlot = "<c:chart><c:plotArea><c:layout/></c:plotArea></c:chart>";
                const string a = " xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";
                var bar = "<c:chart>" + title + "<c:plotArea><c:layout/><c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/>"
                    + Ser(0, "华东", "<c:spPr><a:solidFill" + a + "><a:srgbClr val=\"C00000\"/></a:solidFill></c:spPr>", cats3, "<c:pt idx=\"0\"><c:v>12.5</c:v></c:pt><c:pt idx=\"1\"><c:v>30</c:v></c:pt><c:pt idx=\"2\"><c:v>18</c:v></c:pt>")
                    + Ser(1, "华南", string.Empty, cats3, "<c:pt idx=\"0\"><c:v>7</c:v></c:pt><c:pt idx=\"2\"><c:v>-4</c:v></c:pt>")
                    + "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart><c:catAx><c:axId val=\"1\"/></c:catAx><c:valAx><c:axId val=\"2\"/></c:valAx></c:plotArea><c:legend><c:legendPos val=\"b\"/></c:legend></c:chart>";
                var pie = "<c:chart><c:plotArea><c:layout/><c:pieChart><c:varyColors val=\"1\"/>"
                    + Ser(0, "占比", "<c:dPt><c:idx val=\"1\"/><c:spPr><a:solidFill" + a + "><a:schemeClr val=\"accent2\"/></a:solidFill></c:spPr></c:dPt>", cats3,
                        "<c:pt idx=\"0\"><c:v>50</c:v></c:pt><c:pt idx=\"1\"><c:v>30</c:v></c:pt><c:pt idx=\"2\"><c:v>20</c:v></c:pt>")
                    + "</c:pieChart></c:plotArea></c:chart>";
                var radar = "<c:chart><c:plotArea><c:layout/><c:radarChart>" + Ser(0, "x", string.Empty, cats3, "<c:pt idx=\"0\"><c:v>1</c:v></c:pt>") + "</c:radarChart></c:plotArea></c:chart>";
                ChartVisual Load(string name, string chartXml, out Dictionary<string, byte[]> source, out string file)
                {
                    file = Path.Combine(Path.GetDirectoryName(foreign), name);
                    RewritePart(foreign, file, "ppt/charts/chart1.xml", emptyPlot, chartXml);
                    source = ReadParts(file);
                    var deck = OpenForeign(file, out var opened);
                    return opened.Ok ? deck.Deck.Slides[1].Visuals.FirstOrDefault(v => v.Label == "图表")?.Chart : null;
                }
                var barChart = Load("fidelity_chart_bar.pptx", bar, out var barSource, out var barFile);
                Check("图表：柱形图读出标题、三个分类、两个系列的名字",
                    barChart != null && barChart.Kind == ChartKind.Column && barChart.Title == "销售额" && barChart.HasLegend && !barChart.Stacked
                    && barChart.Categories.SequenceEqual(new[] { "一季度", "二季度", "三季度" }) && barChart.Series.Count == 2
                    && barChart.Series[0].Name == "华东" && barChart.Series[1].Name == "华南", barChart == null ? "未读出" : barChart.Title + " " + barChart.Series.Count);
                Check("图表：数值按缓存读出，缺的点留空；写了颜色的按写的，没写的取主题强调色（按系列次序）",
                    barChart != null && barChart.Series[0].Values.SequenceEqual(new double?[] { 12.5, 30, 18 }) && barChart.Series[1].Values.SequenceEqual(new double?[] { 7, null, -4 })
                    && barChart.Series[0].Color == "C00000" && barChart.Series[1].Color == "ED7D31", barChart == null ? "未读出" : barChart.Series[0].Color + "/" + barChart.Series[1].Color);
                var pieChart = Load("fidelity_chart_pie.pptx", pie, out _, out _);
                Check("图表：饼图每个扇区一个颜色，单独指定的扇区按指定的",
                    pieChart != null && pieChart.Kind == ChartKind.Pie && pieChart.Series.Count == 1 && pieChart.Series[0].PointColors.Count == 3
                    && pieChart.Series[0].PointColors[0] == "4472C4" && pieChart.Series[0].PointColors[1] == "ED7D31" && pieChart.Series[0].PointColors[2] == "A5A5A5" && !pieChart.HasLegend,
                    pieChart == null ? "未读出" : string.Join(",", pieChart.Series[0].PointColors));
                var radarChart = Load("fidelity_chart_radar.pptx", radar, out _, out _);
                Check("图表：不认识的类型（雷达图）不读数据，仍显示占位框", radarChart == null, "应为 null");
                // 带数据的图表：改别处再保存，图表部件逐字节不变。
                var edited = OpenForeign(barFile, out _);
                edited.SetText(new TextEditRequest { SlideId = edited.Deck.Slides[1].Id, ObjectId = edited.Deck.Slides[1].Objects[0].Id, Paragraphs = new[] { new TextParagraph("改了标题") } });
                var barOut = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_chart_bar_out.pptx");
                var barSave = edited.Save(barOut);
                Check("图表：改同页文字后保存，图表部件与其关系逐字节不变，重新打开数据仍在",
                    barSave.Ok && ReadParts(barOut)["ppt/charts/chart1.xml"].SequenceEqual(barSource["ppt/charts/chart1.xml"])
                    && ReadParts(barOut)["ppt/slides/_rels/slide2.xml.rels"].SequenceEqual(barSource["ppt/slides/_rels/slide2.xml.rels"])
                    && OpenForeign(barOut, out _).Deck.Slides[1].Visuals.Any(v => v.Chart != null && v.Chart.Series.Count == 2), barSave.Message);
                var dupChart = edited.DuplicateSlide(edited.Deck.Slides[1].Id);
                Check("图表：复制页后副本也显示图表", dupChart.Ok && edited.Deck.Slides[2].Visuals.Any(v => v.Chart != null), dupChart.Message);
            }

            // ---- 6d. 旋转与自由路径
            {
                // 在第 3 页末尾加一个自由路径形状（直线 + 三次贝塞尔 + 圆弧 + 闭合，另有一段不填充的折线）和一张旋转 30° 的图片。
                const string custom = "<p:sp><p:nvSpPr><p:cNvPr id=\"20\" name=\"任意多边形 20\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm rot=\"1800000\"><a:off x=\"9000000\" y=\"4000000\"/><a:ext cx=\"2000000\" cy=\"1000000\"/></a:xfrm>"
                    + "<a:custGeom><a:avLst/><a:gdLst/><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"r\" b=\"b\"/><a:pathLst>"
                    + "<a:path w=\"200\" h=\"100\"><a:moveTo><a:pt x=\"0\" y=\"100\"/></a:moveTo><a:lnTo><a:pt x=\"100\" y=\"0\"/></a:lnTo>"
                    + "<a:cubicBezTo><a:pt x=\"150\" y=\"0\"/><a:pt x=\"200\" y=\"50\"/><a:pt x=\"200\" y=\"100\"/></a:cubicBezTo><a:close/></a:path>"
                    + "<a:path w=\"200\" h=\"100\" fill=\"none\"><a:moveTo><a:pt x=\"100\" y=\"50\"/></a:moveTo><a:arcTo wR=\"50\" hR=\"50\" stAng=\"10800000\" swAng=\"5400000\"/></a:path>"
                    + "</a:pathLst></a:custGeom><a:solidFill><a:srgbClr val=\"ED7D31\"/></a:solidFill><a:ln w=\"12700\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:ln></p:spPr></p:sp>";
                var withCustom = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_custgeom_src.pptx");
                RewritePart(foreign, withCustom, "ppt/slides/slide3.xml", "</p:spTree>", custom + "</p:spTree>");
                var ed = OpenForeign(withCustom, out var opened);
                var extras = EditExtras.For(ed);
                var s3 = ed.Deck.Slides[2];
                var free = s3.Objects.LastOrDefault();
                var outline = free?.CustomOutline;
                Check("自由路径：读出两段轮廓（闭合填充的一段、不填充的圆弧一段），旋转角 30°",
                    opened.Ok && outline != null && outline.Paths.Count == 2 && outline.Paths[0].Closed && outline.Paths[0].Fill && !outline.Paths[1].Fill && !outline.Paths[1].Closed
                    && free.RotationDeg == 30, opened.Message + (outline == null ? " 无轮廓" : " 段数 " + outline.Paths.Count));
                var p0 = outline == null ? null : outline.Paths[0].Points;
                Check("自由路径：坐标按路径自己的宽高归一，贝塞尔折成线段后终点落在右下角",
                    p0 != null && p0.Count == 14 && p0[0] == (0.0, 1.0) && p0[1] == (0.5, 0.0) && Math.Abs(p0[13].X - 1) < 1e-9 && Math.Abs(p0[13].Y - 1) < 1e-9
                    && p0.All(p => p.X >= -1e-9 && p.X <= 1 + 1e-9 && p.Y >= -1e-9 && p.Y <= 1 + 1e-9), p0 == null ? "无" : p0.Count.ToString());
                var arc = outline == null ? null : outline.Paths[1].Points;
                // 圆弧：起点 (100,50) 在圆的 180° 处，圆心 (150,50)，顺时针扫 90° 到正上方 (150,0)。
                Check("自由路径：圆弧从起点绕到正确的终点", arc != null && Math.Abs(arc[arc.Count - 1].X - 0.75) < 1e-6 && Math.Abs(arc[arc.Count - 1].Y - 0) < 1e-6,
                    arc == null ? "无" : arc[arc.Count - 1].X + "," + arc[arc.Count - 1].Y);

                var tri = s3.Objects.First(o => o.PresetShape == "triangle");
                var rotTri = extras.SetObjectRotation(s3.Id, tri.Id, 45);
                var rotFree = extras.SetObjectRotation(s3.Id, free.Id, -90);
                var round = s3.Objects.First(o => o.PresetShape == "roundRect");
                var rotRound = extras.SetObjectRotation(s3.Id, round.Id, 720);
                Check("旋转：设置角度后模型跟着变，负角度与整圈归一（-90 → 270，720 → 0 视为未变）",
                    rotTri.Ok && rotFree.Ok && rotRound.Ok && tri.RotationDeg == 45 && free.RotationDeg == 270 && round.RotationDeg == 0, rotTri.Message + rotFree.Message);
                var copy = extras.InsertObjectCopies(s3.Id, new[] { free }, 100000, 100000);
                var path = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_rotate.pptx");
                var save = ed.Save(path);
                var parts = save.Ok ? ReadParts(path) : new Dictionary<string, byte[]>();
                var xml = parts.TryGetValue("ppt/slides/slide3.xml", out var sb3) ? Encoding.UTF8.GetString(sb3) : string.Empty;
                Check("旋转：保存后只改 rot 属性——三角形 2700000、自由路径 16200000，原路径数据（cubicBezTo / arcTo）原样保留",
                    save.Ok && xml.Contains("rot=\"2700000\"") && xml.Contains("rot=\"16200000\"") && !xml.Contains("rot=\"5400000\"") && !xml.Contains("rot=\"1800000\"")
                    && xml.Contains("<a:cubicBezTo>") && xml.Contains("<a:arcTo wR=\"50\""), save.Message);
                Check("自由路径：复制出来的副本按折线写成 custGeom（不退化成矩形），文件结构完整",
                    copy.Ok && System.Text.RegularExpressions.Regex.Matches(xml, "<a:custGeom>").Count == 2 && xml.Contains("<a:path w=\"100000\" h=\"100000\" fill=\"none\">")
                    && PackageProblems(path).Count == 0, copy.Message + string.Join("；", PackageProblems(path)));
                var re = OpenForeign(path, out var reopen);
                var reObjs = re.Deck.Slides[2].Objects;
                Check("旋转 / 自由路径：重新打开后角度与轮廓都读回，副本也有轮廓",
                    reopen.Ok && reObjs.First(o => o.PresetShape == "triangle").RotationDeg == 45 && reObjs.Count(o => o.CustomOutline != null) == 2
                    && reObjs.Where(o => o.CustomOutline != null).All(o => o.RotationDeg == 270 && o.CustomOutline.Paths.Count == 2), reopen.Message);
                var back = EditExtras.For(re).SetObjectRotation(re.Deck.Slides[2].Id, reObjs.First(o => o.PresetShape == "triangle").Id, 0);
                var path2 = Path.Combine(Path.GetDirectoryName(foreign), "fidelity_rotate2.pptx");
                var save2 = re.Save(path2);
                Check("旋转：转回 0° 后 rot 属性去掉", back.Ok && save2.Ok && !Encoding.UTF8.GetString(ReadParts(path2)["ppt/slides/slide3.xml"]).Contains("rot=\"2700000\""), save2.Message);
                Check("旋转：撤销一步回到 45°", re.Undo().Ok && re.Deck.Slides[2].Objects.First(o => o.PresetShape == "triangle").RotationDeg == 45, "undo");
            }

            // ---- 7. 新建文稿路径：同图多次、关系与内容类型
            {
                var ed = NewEditor();
                var slideId = ed.AddSlide(null, SlideLayoutKind.Blank).AffectedObjectIds[0];
                var a = PngFixture(20, 10);
                var b = PngFixture(30, 10);
                ed.InsertPicture(new InsertPictureRequest { SlideId = slideId, Content = a, Format = ImageFormat.Png, PixelCx = 20, PixelCy = 10 });
                ed.InsertPicture(new InsertPictureRequest { SlideId = slideId, Content = a, Format = ImageFormat.Png, PixelCx = 20, PixelCy = 10 });
                ed.InsertPicture(new InsertPictureRequest { SlideId = slideId, Content = b, Format = ImageFormat.Jpeg, PixelCx = 30, PixelCy = 10 });
                ed.InsertPicture(new InsertPictureRequest { SlideId = slideId, Content = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"), Format = ImageFormat.Svg, PixelCx = 10, PixelCy = 10 });
                var path = Path.Combine(_outDir, "fidelity_newdeck_pictures.pptx");
                var save = ed.Save(path);
                var problems = PackageProblems(path);
                var ct = save.Ok ? Encoding.UTF8.GetString(ReadParts(path)["[Content_Types].xml"]) : string.Empty;
                Check("保真：新建文稿里同图多次 / 多种格式，关系 Id 不重复、内容类型正确",
                    save.Ok && problems.Count == 0 && ct.Contains("image/svg+xml") && ct.Contains("image/jpeg"), save.Message + string.Join("；", problems));
            }

            // ---- 8. 保存失败不抛异常、不动原文件
            {
                var ed = OpenForeign(foreign, out _);
                var blocker = Path.Combine(_outDir, "fidelity_blocker.bin");
                File.WriteAllBytes(blocker, new byte[] { 1 });
                var before = File.ReadAllBytes(foreign);
                SaveResult bad = null;
                Exception thrown = null;
                try { bad = ed.Save(Path.Combine(blocker, "x.pptx")); }
                catch (Exception ex) { thrown = ex; }
                Check("保真：写不进去时返回失败说明而不是抛异常，原文件不变",
                    thrown == null && bad != null && !bad.Ok && bad.Message.Contains("保存失败") && File.ReadAllBytes(foreign).SequenceEqual(before),
                    thrown?.ToString() ?? bad?.Message);
            }
        }

        /// <summary>真实样本（templates/ 下由 PowerPoint 写出的文件）：不编辑保存逐部件一致；改一处文字只动那一页。</summary>
        private static void RewriteContentType(string from, string to, string oldType, string newType) =>
            RewritePart(from, to, "[Content_Types].xml", oldType, newType);

        private static void RewritePart(string from, string to, string partName, string oldText, string newText)
        {
            if (File.Exists(to)) File.Delete(to);
            using (var input = System.IO.Compression.ZipFile.OpenRead(from))
            using (var output = System.IO.Compression.ZipFile.Open(to, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var entry in input.Entries)
                {
                    byte[] bytes;
                    using (var stream = entry.Open())
                    using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); bytes = buffer.ToArray(); }
                    if (entry.FullName == partName) bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace(oldText, newText));
                    using (var target = output.CreateEntry(entry.FullName).Open()) target.Write(bytes, 0, bytes.Length);
                }
            }
        }

        private static TextParagraph Painted(TextParagraph source)
        {
            var p = new TextParagraph("x");
            p.CopyFormatFrom(source);
            return p;
        }

        private static void RealSampleFidelity()
        {
            var dir = Directory.Exists("templates") ? "templates" : Path.Combine(AppContext.BaseDirectory, "templates");
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.pptx") : new string[0];
            Check("保真：找到真实样本文件", files.Length > 0, Path.GetFullPath(dir));
            var index = 0;
            foreach (var file in files)
            {
                index++;
                var label = Path.GetFileName(file);
                var original = ReadParts(file);
                var ed = OpenForeign(file, out var open);
                if (!open.Ok) { Check("保真：真实样本可打开 " + label, false, open.Message); continue; }
                var path = Path.Combine(_outDir, "fidelity_real" + index + "_noedit.pptx");
                var save = ed.Save(path);
                var diff = save.Ok ? DiffParts(original, ReadParts(path)) : new List<string> { save.Message };
                Check("保真：真实样本不编辑保存，除 core.xml 外逐部件字节一致 " + label,
                    save.Ok && diff.All(d => d == "docProps/core.xml") && PackageProblems(path).Count == 0,
                    string.Join(",", diff) + string.Join("；", save.Ok ? PackageProblems(path) : new List<string>()));

                Slide target = null;
                SlideObject obj = null;
                foreach (var slide in ed.Deck.Slides)
                {
                    obj = slide.Objects.FirstOrDefault(o => o.IsTextBearing && o.PlainText.Length > 0);
                    if (obj != null) { target = slide; break; }
                }
                if (obj == null) continue;
                var paras = obj.Paragraphs.Select(p => p.Clone()).ToList();
                paras[0].Text += "（已改）";
                var edit = ed.SetText(new TextEditRequest { SlideId = target.Id, ObjectId = obj.Id, Paragraphs = paras });
                var path2 = Path.Combine(_outDir, "fidelity_real" + index + "_edit.pptx");
                var save2 = ed.Save(path2);
                var diff2 = save2.Ok ? DiffParts(original, ReadParts(path2)).Where(d => d != "docProps/core.xml").ToList() : new List<string> { save2.Message };
                var re = OpenForeign(path2, out var reopen);
                Check("保真：真实样本改一处文字，只有那一页变化，重新打开文字正确 " + label,
                    edit.Ok && save2.Ok && diff2.Count == 1 && diff2[0].StartsWith("ppt/slides/slide", StringComparison.Ordinal)
                    && PackageProblems(path2).Count == 0 && reopen.Ok
                    && re.Deck.Slides.Any(s => s.Objects.Any(o => o.PlainText.Contains("（已改）"))),
                    string.Join(",", diff2) + string.Join("；", save2.Ok ? PackageProblems(path2) : new List<string>()));
            }
        }

        private static SlideEditorSession OpenForeign(string path, out OpenResult result)
        {
            var store = new PptxPresentationStore();
            var session = new SlideEditorSession(store);
            PptxPresentationStore.AttachSession(store, session);
            result = session.Open(path);
            return session;
        }

        private static int CountOccurrences(string text, string needle)
        {
            var count = 0;
            for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) count++;
            return count;
        }

        private static XmlDocument LoadXmlText(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(xml);
            return doc;
        }

        /// <summary>包内全部条目（按包内次序）。</summary>
        private static Dictionary<string, byte[]> ReadParts(string path)
        {
            var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            using (var zip = ZipFile.OpenRead(path))
                foreach (var entry in zip.Entries)
                    using (var s = entry.Open())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        parts[entry.FullName] = ms.ToArray();
                    }
            return parts;
        }

        private static List<string> DiffParts(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b)
        {
            var diff = new List<string>();
            foreach (var kv in a)
                if (!b.TryGetValue(kv.Key, out var other) || !other.SequenceEqual(kv.Value)) diff.Add(kv.Key);
            foreach (var kv in b)
                if (!a.ContainsKey(kv.Key)) diff.Add(kv.Key);
            return diff;
        }

        /// <summary>
        /// 包结构自查（不依赖外部工具）：每个 XML 部件可解析；关系 Id 不重复、内部目标都存在；
        /// 部件里用到的 r:id / r:embed / r:link 等都能在它的关系部件里找到；每个部件都有内容类型；Override 不指向不存在的部件。
        /// </summary>
        private static List<string> PackageProblems(string path)
        {
            var problems = new List<string>();
            Dictionary<string, byte[]> parts;
            try { parts = ReadParts(path); }
            catch (Exception ex) { problems.Add("无法读取：" + ex.Message); return problems; }
            if (parts.Count == 0 || parts.Keys.First() != "[Content_Types].xml") problems.Add("[Content_Types].xml 不是首个条目");

            var docs = new Dictionary<string, XmlDocument>(StringComparer.Ordinal);
            foreach (var kv in parts)
            {
                if (!kv.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && !kv.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var doc = new XmlDocument { XmlResolver = null };
                    using (var ms = new MemoryStream(kv.Value)) doc.Load(ms);
                    docs[kv.Key] = doc;
                }
                catch (XmlException ex) { problems.Add(kv.Key + " 不是合法 XML：" + ex.Message); }
            }
            if (!docs.TryGetValue("[Content_Types].xml", out var ct)) return problems;
            var defaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var overrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlNode n in ct.DocumentElement.ChildNodes)
            {
                if (!(n is XmlElement el)) continue;
                if (el.LocalName == "Default" && !defaults.Add(el.GetAttribute("Extension"))) problems.Add("内容类型 Default 重复：" + el.GetAttribute("Extension"));
                if (el.LocalName == "Override")
                {
                    var name = el.GetAttribute("PartName").TrimStart('/');
                    if (!overrides.Add(name)) problems.Add("内容类型 Override 重复：" + name);
                    if (!parts.ContainsKey(name)) problems.Add("Override 指向不存在的部件：" + name);
                }
            }
            foreach (var name in parts.Keys)
            {
                if (name == "[Content_Types].xml") continue;
                var ext = name.Substring(name.LastIndexOf('.') + 1);
                if (!overrides.Contains(name) && !defaults.Contains(ext)) problems.Add("部件没有内容类型：" + name);
            }

            foreach (var kv in docs)
            {
                if (!kv.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;
                var marker = kv.Key.LastIndexOf("_rels/", StringComparison.Ordinal);
                var owner = kv.Key.Substring(0, marker) + kv.Key.Substring(marker + 6, kv.Key.Length - marker - 6 - 5);
                var ownerDir = owner.Contains("/") ? owner.Substring(0, owner.LastIndexOf('/')) : string.Empty;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (XmlNode n in kv.Value.DocumentElement.ChildNodes)
                {
                    if (!(n is XmlElement rel)) continue;
                    var id = rel.GetAttribute("Id");
                    if (!ids.Add(id)) problems.Add(kv.Key + " 关系 Id 重复：" + id);
                    if (rel.GetAttribute("TargetMode") == "External") continue;
                    var target = ResolveTarget(ownerDir, rel.GetAttribute("Target"));
                    if (!parts.ContainsKey(target)) problems.Add(kv.Key + " 的关系 " + id + " 指向不存在的部件：" + target);
                }
                if (owner.Length == 0) continue;
                if (!parts.ContainsKey(owner)) { problems.Add("关系部件没有主人：" + kv.Key); continue; }
                if (!docs.TryGetValue(owner, out var ownerDoc)) continue;
                foreach (XmlNode n in ownerDoc.GetElementsByTagName("*"))
                {
                    if (!(n is XmlElement el)) continue;
                    foreach (XmlAttribute attr in el.Attributes)
                        if (attr.NamespaceURI == NsR && !ids.Contains(attr.Value) && attr.Value.Length > 0)
                            problems.Add(owner + " 用到的关系 " + attr.Value + " 不存在");
                }
            }
            // 没有关系部件、却用了关系属性的部件。
            foreach (var kv in docs)
            {
                if (kv.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) || kv.Key == "[Content_Types].xml") continue;
                var slash = kv.Key.LastIndexOf('/');
                var relsName = (slash < 0 ? string.Empty : kv.Key.Substring(0, slash + 1)) + "_rels/" + kv.Key.Substring(slash + 1) + ".rels";
                if (parts.ContainsKey(relsName)) continue;
                foreach (XmlNode n in kv.Value.GetElementsByTagName("*"))
                    if (n is XmlElement el && el.Attributes.Cast<XmlAttribute>().Any(a => a.NamespaceURI == NsR && a.Value.Length > 0))
                    {
                        problems.Add(kv.Key + " 用了关系属性但没有关系部件");
                        break;
                    }
            }
            // 页内形状 id 不重复。
            foreach (var kv in docs)
            {
                if (!kv.Key.StartsWith("ppt/slides/slide", StringComparison.Ordinal)) continue;
                var seen = new HashSet<string>();
                foreach (XmlNode n in kv.Value.GetElementsByTagName("cNvPr", NsP))
                    if (n is XmlElement el && !seen.Add(el.GetAttribute("id"))) problems.Add(kv.Key + " 形状 id 重复：" + el.GetAttribute("id"));
            }
            return problems;
        }

        private static string ResolveTarget(string baseDir, string target)
        {
            if (target.StartsWith("/", StringComparison.Ordinal)) return target.TrimStart('/');
            var segments = baseDir.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (var seg in target.Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..") { if (segments.Count > 0) segments.RemoveAt(segments.Count - 1); continue; }
                segments.Add(seg);
            }
            return string.Join("/", segments);
        }

        // ------------------------------------------------------------------ 第三方样本

        private const string XmlDecl = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";
        private const string NsDecl = " xmlns:a=\"" + NsA + "\" xmlns:r=\"" + NsR + "\" xmlns:p=\"" + NsP + "\"";
        private const string NsExt = " xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:p14=\"http://schemas.microsoft.com/office/powerpoint/2010/main\"";
        private const string TreeHead = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";

        private static string Rels(params string[] items)
        {
            var sb = new StringBuilder(XmlDecl + "<Relationships xmlns=\"" + NsPkgRel + "\">");
            for (var i = 0; i + 2 < items.Length; i += 3)
                sb.Append("<Relationship Id=\"").Append(items[i]).Append("\" Type=\"").Append(items[i + 1].Contains("://") ? items[i + 1] : RelT + items[i + 1])
                    .Append("\" Target=\"").Append(items[i + 2]).Append(items[i + 2].StartsWith("http", StringComparison.Ordinal) ? "\" TargetMode=\"External" : string.Empty).Append("\"/>");
            return sb.Append("</Relationships>").ToString();
        }

        private static string PhShape(int id, string name, string phAttrs, string spPr, string body) =>
            "<p:sp><p:nvSpPr><p:cNvPr id=\"" + id + "\" name=\"" + name + "\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph " + phAttrs + "/></p:nvPr></p:nvSpPr>"
            + spPr + "<p:txBody><a:bodyPr/><a:lstStyle/>" + body + "</p:txBody></p:sp>";

        private static string PresetSp(int id, string prst, string xfrmAttrs, long x, long y, string fill) =>
            "<p:sp><p:nvSpPr><p:cNvPr id=\"" + id + "\" name=\"" + prst + id + "\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm" + xfrmAttrs
            + "><a:off x=\"" + x + "\" y=\"" + y + "\"/><a:ext cx=\"1500000\" cy=\"1000000\"/></a:xfrm><a:prstGeom prst=\"" + prst
            + "\"><a:avLst/></a:prstGeom>" + fill + "</p:spPr></p:sp>";

        private static string Xfrm(long x, long y, long cx, long cy) =>
            "<p:spPr><a:xfrm><a:off x=\"" + x + "\" y=\"" + y + "\"/><a:ext cx=\"" + cx + "\" cy=\"" + cy + "\"/></a:xfrm></p:spPr>";

        /// <summary>写一份模拟“PowerPoint 另存”的文件：结构、前缀与扩展写法都按 PowerPoint 的习惯，含大量本软件不解析的内容。</summary>
        private static void WriteForeignDeck(string path)
        {
            var parts = new List<KeyValuePair<string, byte[]>>();
            void Add(string name, string text) => parts.Add(new KeyValuePair<string, byte[]>(name, new UTF8Encoding(false).GetBytes(text)));

            Add("[Content_Types].xml", XmlDecl + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/ppt/presentation.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml\"/>"
                + "<Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml\"/>"
                + "<Override PartName=\"/ppt/slides/slide1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>"
                + "<Override PartName=\"/ppt/slides/slide2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>"
                + "<Override PartName=\"/ppt/slides/slide3.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>"
                + "<Override PartName=\"/ppt/notesMasters/notesMaster1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml\"/>"
                + "<Override PartName=\"/ppt/notesSlides/notesSlide1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml\"/>"
                + "<Override PartName=\"/ppt/presProps.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.presProps+xml\"/>"
                + "<Override PartName=\"/ppt/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>"
                + "<Override PartName=\"/ppt/theme/theme2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>"
                + "<Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml\"/>"
                + "<Override PartName=\"/ppt/slideLayouts/slideLayout2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml\"/>"
                + "<Override PartName=\"/ppt/charts/chart1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/>"
                + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>"
                + "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/></Types>");
            Add("_rels/.rels", Rels("rId3", "extended-properties", "docProps/app.xml",
                "rId2", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml",
                "rId1", "officeDocument", "ppt/presentation.xml"));
            Add("ppt/presentation.xml", XmlDecl + "<p:presentation" + NsDecl + " saveSubsetFonts=\"1\">"
                + "<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>"
                + "<p:notesMasterIdLst><p:notesMasterId r:id=\"rId5\"/></p:notesMasterIdLst>"
                + "<p:sldIdLst><p:sldId id=\"256\" r:id=\"rId2\"/><p:sldId id=\"257\" r:id=\"rId3\"/><p:sldId id=\"258\" r:id=\"rId4\"/></p:sldIdLst>"
                + "<p:sldSz cx=\"12192000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/>"
                + "<p:defaultTextStyle><a:defPPr><a:defRPr lang=\"zh-CN\"/></a:defPPr></p:defaultTextStyle>"
                + "<p:extLst><p:ext uri=\"{521415D9-36F7-43E2-AB2F-B90AF26B5E84}\"><p14:sectionLst xmlns:p14=\"http://schemas.microsoft.com/office/powerpoint/2010/main\">"
                + "<p14:section name=\"开场\" id=\"{11111111-1111-1111-1111-111111111111}\"><p14:sldIdLst><p14:sldId id=\"256\"/><p14:sldId id=\"257\"/></p14:sldIdLst></p14:section>"
                + "<p14:section name=\"正文\" id=\"{22222222-2222-2222-2222-222222222222}\"><p14:sldIdLst><p14:sldId id=\"258\"/></p14:sldIdLst></p14:section>"
                + "</p14:sectionLst></p:ext></p:extLst></p:presentation>");
            Add("ppt/_rels/presentation.xml.rels", Rels("rId1", "slideMaster", "slideMasters/slideMaster1.xml", "rId2", "slide", "slides/slide1.xml",
                "rId3", "slide", "slides/slide2.xml", "rId4", "slide", "slides/slide3.xml", "rId5", "notesMaster", "notesMasters/notesMaster1.xml",
                "rId6", "presProps", "presProps.xml", "rId7", "theme", "theme/theme1.xml"));
            Add("ppt/presProps.xml", XmlDecl + "<p:presentationPr" + NsDecl + "><p:showPr showNarration=\"1\"/></p:presentationPr>");

            // ---- 第 1 页：混排文字、带效果的图片、主题色形状、组合、扩展切换、动画
            Add("ppt/slides/slide1.xml", XmlDecl + "<p:sld" + NsDecl + NsExt + " mc:Ignorable=\"p14\"><p:cSld><p:spTree>" + TreeHead
                + PhShape(2, "标题 1", "type=\"title\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\" altLang=\"en-US\" dirty=\"0\"/><a:t>第三方标题</a:t></a:r></a:p>")
                + PhShape(3, "内容占位符 2", "idx=\"1\"", "<p:spPr/>",
                    "<a:p><a:pPr marL=\"0\" indent=\"0\"><a:lnSpc><a:spcPct val=\"150000\"/></a:lnSpc><a:buNone/></a:pPr>"
                    + "<a:r><a:rPr lang=\"en-US\" b=\"1\" dirty=\"0\"><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill></a:rPr><a:t>Hello </a:t></a:r>"
                    + "<a:r><a:rPr lang=\"en-US\" i=\"1\" dirty=\"0\"><a:latin typeface=\"Consolas\"/></a:rPr><a:t>World</a:t></a:r>"
                    + "<a:r><a:rPr lang=\"en-US\" dirty=\"0\"><a:hlinkClick r:id=\"rId4\"/></a:rPr><a:t> link</a:t></a:r>"
                    + "<a:endParaRPr lang=\"zh-CN\" dirty=\"0\"/></a:p>"
                    + "<a:p><a:pPr lvl=\"1\"/><a:r><a:rPr lang=\"zh-CN\" dirty=\"0\"/><a:t>第二段</a:t></a:r></a:p><a:p><a:endParaRPr lang=\"zh-CN\"/></a:p>")
                + "<p:pic><p:nvPicPr><p:cNvPr id=\"4\" name=\"图片 3\" descr=\"说明文字\"/><p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>"
                + "<p:blipFill><a:blip r:embed=\"rId2\"><a:extLst><a:ext uri=\"{28A0092B-C50C-407E-A947-70E740481C1C}\"/></a:extLst></a:blip><a:srcRect l=\"1000\" r=\"2000\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>"
                + "<p:spPr><a:xfrm><a:off x=\"7000000\" y=\"2000000\"/><a:ext cx=\"2000000\" cy=\"1000000\"/></a:xfrm><a:prstGeom prst=\"roundRect\"><a:avLst/></a:prstGeom>"
                + "<a:effectLst><a:outerShdw blurRad=\"50800\" dist=\"38100\" dir=\"2700000\"><a:prstClr val=\"black\"><a:alpha val=\"40000\"/></a:prstClr></a:outerShdw></a:effectLst></p:spPr></p:pic>"
                + "<p:sp><p:nvSpPr><p:cNvPr id=\"5\" name=\"矩形 4\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>"
                + "<p:spPr><a:xfrm rot=\"600000\"><a:off x=\"1000000\" y=\"4500000\"/><a:ext cx=\"2400000\" cy=\"900000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>"
                + "<a:solidFill><a:schemeClr val=\"accent2\"/></a:solidFill><a:ln w=\"25400\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:prstDash val=\"dash\"/></a:ln></p:spPr>"
                + "<p:style><a:lnRef idx=\"2\"><a:schemeClr val=\"accent1\"/></a:lnRef><a:fillRef idx=\"1\"><a:schemeClr val=\"accent1\"/></a:fillRef><a:effectRef idx=\"0\"><a:schemeClr val=\"accent1\"/></a:effectRef><a:fontRef idx=\"minor\"><a:schemeClr val=\"lt1\"/></a:fontRef></p:style>"
                + "<p:txBody><a:bodyPr rtlCol=\"0\" anchor=\"ctr\"/><a:lstStyle/><a:p><a:pPr algn=\"ctr\"/><a:r><a:rPr lang=\"zh-CN\" dirty=\"0\"/><a:t>形状里的字</a:t></a:r></a:p></p:txBody></p:sp>"
                + "<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"6\" name=\"组合 5\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"4000000\" y=\"4500000\"/><a:ext cx=\"1000000\" cy=\"1000000\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"1000000\" cy=\"1000000\"/></a:xfrm></p:grpSpPr>"
                + "<p:sp><p:nvSpPr><p:cNvPr id=\"7\" name=\"椭圆 6\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"500000\" cy=\"500000\"/></a:xfrm><a:prstGeom prst=\"ellipse\"><a:avLst/></a:prstGeom></p:spPr></p:sp></p:grpSp>"
                + "<p:extLst><p:ext uri=\"{TREE}\"/></p:extLst></p:spTree>"
                + "<p:extLst><p:ext uri=\"{BB962C8B-B14F-4D97-AF65-F5344CB8AC3E}\"><p14:creationId val=\"123456\"/></p:ext></p:extLst></p:cSld>"
                + "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>"
                + "<mc:AlternateContent><mc:Choice Requires=\"p14\"><p:transition spd=\"slow\" p14:dur=\"2000\"><p14:prism/></p:transition></mc:Choice>"
                + "<mc:Fallback><p:transition spd=\"slow\"><p:fade/></p:transition></mc:Fallback></mc:AlternateContent>"
                + "<p:timing><p:tnLst><p:par><p:cTn id=\"1\" dur=\"indefinite\" restart=\"never\" nodeType=\"tmRoot\"/></p:par></p:tnLst></p:timing></p:sld>");
            Add("ppt/slides/_rels/slide1.xml.rels", Rels("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml", "rId2", "image", "../media/image1.png",
                "rId3", "notesSlide", "../notesSlides/notesSlide1.xml", "rId4", "hyperlink", "https://example.com/"));

            // ---- 第 2 页：表格 + 图表 + 基础但本软件不能设置的切换（百叶窗）
            Add("ppt/slides/slide2.xml", XmlDecl + "<p:sld" + NsDecl + "><p:cSld><p:spTree>" + TreeHead
                + PhShape(2, "标题 1", "type=\"title\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>表格页</a:t></a:r></a:p>")
                + "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"3\" name=\"表格 2\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr>"
                + "<p:xfrm><a:off x=\"1000000\" y=\"2000000\"/><a:ext cx=\"4000000\" cy=\"800000\"/></p:xfrm><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\">"
                + "<a:tbl><a:tblPr firstRow=\"1\"/><a:tblGrid><a:gridCol w=\"2000000\"/><a:gridCol w=\"2000000\"/></a:tblGrid><a:tr h=\"400000\">"
                + "<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>单元格甲</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc>"
                + "<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>单元格乙</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc></a:tr></a:tbl></a:graphicData></a:graphic></p:graphicFrame>"
                + "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"4\" name=\"图表 3\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>"
                + "<p:xfrm><a:off x=\"6000000\" y=\"2000000\"/><a:ext cx=\"4000000\" cy=\"3000000\"/></p:xfrm><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">"
                + "<c:chart xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" r:id=\"rId2\"/></a:graphicData></a:graphic></p:graphicFrame>"
                + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr><p:transition spd=\"med\"><p:blinds dir=\"vert\"/></p:transition></p:sld>");
            Add("ppt/slides/_rels/slide2.xml.rels", Rels("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml", "rId2", "chart", "../charts/chart1.xml"));
            Add("ppt/charts/chart1.xml", XmlDecl + "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart><c:plotArea><c:layout/></c:plotArea></c:chart></c:chartSpace>");

            // ---- 第 3 页：两栏版式，两个正文占位符靠 idx 区分
            Add("ppt/slides/slide3.xml", XmlDecl + "<p:sld" + NsDecl + "><p:cSld><p:spTree>" + TreeHead
                + PhShape(2, "标题 1", "type=\"title\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>两栏页</a:t></a:r></a:p>")
                + PhShape(3, "内容占位符 2", "sz=\"half\" idx=\"1\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>左栏</a:t></a:r></a:p>")
                + PhShape(4, "内容占位符 3", "sz=\"half\" idx=\"2\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>右栏</a:t></a:r></a:p>")
                + PresetSp(5, "triangle", " rot=\"5400000\"", 1000000, 4000000, "<a:solidFill><a:srgbClr val=\"70AD47\"/></a:solidFill>")
                + PresetSp(6, "rightArrow", string.Empty, 3000000, 4000000, "<a:solidFill><a:srgbClr val=\"FFC000\"/></a:solidFill>")
                + PresetSp(7, "rightArrow", string.Empty, 5000000, 4000000, "<a:noFill/><a:ln w=\"19050\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:ln>")
                + PresetSp(8, "roundRect", string.Empty, 7000000, 4000000, "<a:solidFill><a:srgbClr val=\"5B9BD5\"/></a:solidFill>")
                + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
            Add("ppt/slides/_rels/slide3.xml.rels", Rels("rId1", "slideLayout", "../slideLayouts/slideLayout2.xml"));

            Add("ppt/slideLayouts/slideLayout1.xml", XmlDecl + "<p:sldLayout" + NsDecl + " type=\"obj\" preserve=\"1\"><p:cSld name=\"标题和内容\"><p:bg><p:bgPr><a:blipFill><a:blip r:embed=\"rId2\"/><a:stretch><a:fillRect/></a:stretch></a:blipFill><a:effectLst/></p:bgPr></p:bg><p:spTree>" + TreeHead
                + PhShape(2, "标题 1", "type=\"title\"", Xfrm(838200, 365125, 10515600, 1325563), "<a:p/>")
                + PhShape(3, "内容占位符 2", "idx=\"1\"", Xfrm(838200, 1825625, 10515600, 2351338), "<a:p/>")
                + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            Add("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Rels("rId1", "slideMaster", "../slideMasters/slideMaster1.xml", "rId2", "image", "../media/image7.png"));
            Add("ppt/slideLayouts/slideLayout2.xml", XmlDecl + "<p:sldLayout" + NsDecl + " type=\"twoObj\" preserve=\"1\"><p:cSld name=\"两栏内容\"><p:spTree>" + TreeHead
                + PhShape(2, "标题 1", "type=\"title\"", Xfrm(838200, 365125, 10515600, 1325563), "<a:p/>")
                + PhShape(3, "内容占位符 2", "sz=\"half\" idx=\"1\"", Xfrm(500000, 1825625, 5200000, 4351338), "<a:p/>")
                + PhShape(4, "内容占位符 3", "sz=\"half\" idx=\"2\"", Xfrm(6300000, 1825625, 5200000, 4351338), "<a:p/>")
                + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            Add("ppt/slideLayouts/_rels/slideLayout2.xml.rels", Rels("rId1", "slideMaster", "../slideMasters/slideMaster1.xml"));
            Add("ppt/slideMasters/slideMaster1.xml", XmlDecl + "<p:sldMaster" + NsDecl + "><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>" + TreeHead
                + PhShape(2, "标题占位符 1", "type=\"title\"", Xfrm(838200, 365125, 10515600, 1325563), "<a:p/>")
                + PhShape(3, "文本占位符 2", "type=\"body\" idx=\"1\"", Xfrm(838200, 1825625, 10515600, 4351338), "<a:p/>")
                + "<p:sp><p:nvSpPr><p:cNvPr id=\"9\" name=\"装饰条\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"0\" y=\"6400000\"/><a:ext cx=\"12192000\" cy=\"458000\"/></a:xfrm>"
                + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill><a:ln><a:noFill/></a:ln></p:spPr></p:sp>"
                + "</p:spTree></p:cSld><p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>"
                + "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/><p:sldLayoutId id=\"2147483650\" r:id=\"rId2\"/></p:sldLayoutIdLst>"
                + "<p:txStyles><p:titleStyle><a:lvl1pPr><a:defRPr sz=\"4400\"/></a:lvl1pPr></p:titleStyle><p:bodyStyle><a:lvl1pPr><a:defRPr sz=\"2800\"/></a:lvl1pPr></p:bodyStyle></p:txStyles></p:sldMaster>");
            Add("ppt/slideMasters/_rels/slideMaster1.xml.rels", Rels("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml", "rId2", "slideLayout", "../slideLayouts/slideLayout2.xml", "rId3", "theme", "../theme/theme1.xml"));
            foreach (var n in new[] { 1, 2 })
                Add("ppt/theme/theme" + n + ".xml", XmlDecl + "<a:theme xmlns:a=\"" + NsA + "\" name=\"Office 主题\"><a:themeElements><a:clrScheme name=\"Office\">"
                    + "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1><a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2>"
                    + "<a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1><a:accent2><a:srgbClr val=\"ED7D31\"/></a:accent2><a:accent3><a:srgbClr val=\"A5A5A5\"/></a:accent3><a:accent4><a:srgbClr val=\"FFC000\"/></a:accent4>"
                    + "<a:accent5><a:srgbClr val=\"5B9BD5\"/></a:accent5><a:accent6><a:srgbClr val=\"70AD47\"/></a:accent6><a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink><a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>"
                    + "<a:fontScheme name=\"Office\"><a:majorFont><a:latin typeface=\"等线 Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont><a:minorFont><a:latin typeface=\"等线\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>"
                    + "<a:fmtScheme name=\"Office\"><a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:fillStyleLst>"
                    + "<a:lnStyleLst><a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln><a:ln w=\"12700\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln><a:ln w=\"19050\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst>"
                    + "<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>"
                    + "<a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>");
            Add("ppt/notesMasters/notesMaster1.xml", XmlDecl + "<p:notesMaster" + NsDecl + "><p:cSld><p:spTree>" + TreeHead
                + PhShape(2, "页眉占位符 1", "type=\"hdr\" sz=\"quarter\"", "<p:spPr/>", "<a:p/>")
                + PhShape(3, "备注占位符 2", "type=\"body\" sz=\"quarter\" idx=\"3\"", "<p:spPr/>", "<a:p/>")
                + "</p:spTree></p:cSld><p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/></p:notesMaster>");
            Add("ppt/notesMasters/_rels/notesMaster1.xml.rels", Rels("rId1", "theme", "../theme/theme2.xml"));
            Add("ppt/notesSlides/notesSlide1.xml", XmlDecl + "<p:notes" + NsDecl + "><p:cSld><p:spTree>" + TreeHead
                + "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"幻灯片图像占位符 1\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>"
                + PhShape(3, "备注占位符 2", "type=\"body\" idx=\"1\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\" b=\"1\"/><a:t>原备注</a:t></a:r></a:p>")
                + PhShape(4, "页眉占位符 3", "type=\"hdr\" sz=\"quarter\"", "<p:spPr/>", "<a:p><a:r><a:rPr lang=\"zh-CN\"/><a:t>页眉文字</a:t></a:r></a:p>")
                + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>");
            Add("ppt/notesSlides/_rels/notesSlide1.xml.rels", Rels("rId1", "notesMaster", "../notesMasters/notesMaster1.xml", "rId2", "slide", "../slides/slide1.xml"));
            parts.Add(new KeyValuePair<string, byte[]>("ppt/media/image1.png", PngFixture(64, 32)));
            parts.Add(new KeyValuePair<string, byte[]>("ppt/media/image7.png", PngFixture(16, 16)));
            Add("docProps/core.xml", XmlDecl + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:dcmitype=\"http://purl.org/dc/dcmitype/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
                + "<dc:title>第三方文稿</dc:title><dc:creator>别人</dc:creator><cp:lastModifiedBy>别人</cp:lastModifiedBy><cp:revision>7</cp:revision>"
                + "<dcterms:created xsi:type=\"dcterms:W3CDTF\">2020-01-01T00:00:00Z</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">2020-01-02T00:00:00Z</dcterms:modified></cp:coreProperties>");
            Add("docProps/app.xml", XmlDecl + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">"
                + "<TotalTime>5</TotalTime><Words>10</Words><Application>Microsoft Office PowerPoint</Application><Slides>3</Slides><AppVersion>16.0000</AppVersion></Properties>");

            if (File.Exists(path)) File.Delete(path);
            using (var fs = File.Create(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var kv in parts)
                {
                    var entry = zip.CreateEntry(kv.Key, CompressionLevel.Optimal);
                    using (var s = entry.Open()) s.Write(kv.Value, 0, kv.Value.Length);
                }
        }
    }
}
