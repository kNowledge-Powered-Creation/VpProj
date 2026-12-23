using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using VpProj.Edit.Model;
using VpProj.Edit.Ooxml;
using VpProj.Pptx.Io;

namespace VpProj.Edit.Collaboration
{
    /// <summary>
    /// 文件读写模块的参考实现：把编辑模块的模型与部件包落成 .pptx，并读回。
    /// 编辑模块本身不直接使用本类（只依赖 IPresentationStore），此处用于装配期联调与端到端验证。
    /// 包级结构（[Content_Types].xml、rels、presentation.xml）由本模块生成——这是文件读写模块的职责边界。
    /// </summary>
    public sealed class PptxPresentationStore : IPresentationStore
    {
        private const string SlideCt = SlidePartWriter.SlideContentType;
        private const string MasterCt = SlidePartWriter.MasterContentType;
        private const string LayoutCt = SlidePartWriter.LayoutContentType;
        private const string ThemeCt = SlidePartWriter.ThemeContentType;
        private const string NotesCt = "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml";
        private const string NotesMasterCt = "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml";
        private const string PresCt = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
        private const string CoreCt = "application/vnd.openxmlformats-package.core-properties+xml";
        private const string AppCt = "application/vnd.openxmlformats-officedocument.extended-properties+xml";
        private const string RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";
        private const string P = SlidePartWriter.MainNs;
        private const string R = SlidePartWriter.RelNs;

        /// <summary>默认实例：图片字节来自最近一次在本存储上打开的包，以及最近一次在其上保存过的编辑会话。</summary>
        public static PptxPresentationStore Default { get; } = new PptxPresentationStore();

        /// <summary>创建与某个编辑会话配对的存储：保存时可取到会话中新增的图片字节。</summary>
        public static PptxPresentationStore ForSession(ISessionMediaSource session) => new PptxPresentationStore(session);

        private ISessionMediaSource _sessionMedia;
        private readonly Dictionary<string, byte[]> _media = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        /// <summary>打开时读入、本模块不解析的包内部件（如备注页母版）：再保存时原样写回，不让一次保存把外来内容抹掉。</summary>
        private readonly Dictionary<string, byte[]> _carriedParts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        // 打开时带下来的备注页部件按“原页码”记录：保存时页面已增删重排，关系必须改写指向新部件，
        // 否则只搬原来的关系文件会指向不存在的备注页（PowerPoint 打开即报修复）。
        private readonly Dictionary<int, byte[]> _carriedNotesSlides = new Dictionary<int, byte[]>();

        public PptxPresentationStore() { }

        /// <summary>
        /// 把编辑会话接到存储上：此后保存该存储时，图片字节从会话取用（打开→编辑→保存不丢图片）。
        /// 存储由装配方创建，会话由编辑模块创建，二者在此配对，编辑模块不反向依赖存储实现。
        /// </summary>
        public static void AttachSession(IPresentationStore store, ISessionMediaSource session)
        {
            if (store is PptxPresentationStore png) png._sessionMedia = session;
        }

        /// <summary>联调用构造：提供图片字节来源（编辑会话），仅本参考实现需要。</summary>
        public PptxPresentationStore(ISessionMediaSource sessionMedia) => _sessionMedia = sessionMedia;

        public void Save(SlideDeck deck, string path)
        {
            if (deck == null) throw new ArgumentNullException(nameof(deck));
            if (deck.Slides.Count == 0) throw new FormatException("演示文稿至少需要一页");

            // 打开的文件：以原包为基底保存，没被编辑的部件逐字节写回（见 SourcePackageSaver）。
            if (deck.Source != null)
            {
                var ordered = SourcePackageSaver.Build(deck, name => ResolveMedia(deck, name), path);
                WritePackage(path, ordered.Select(kv => new KeyValuePair<string, byte[]>(
                    kv.Key == PackageSource.ContentTypesName ? "[Content_Types].xml" : kv.Key, kv.Value)));
                return;
            }

            var parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            parts["/ppt/theme/theme1.xml"] = SlidePartWriter.WriteTheme(deck.Theme);
            parts["/ppt/slideMasters/slideMaster1.xml"] = SlidePartWriter.WriteMaster(deck.Theme, "/ppt/theme/theme1.xml");
            for (var i = 0; i < SlidePartWriter.LayoutCount; i++)
            {
                var kind = (SlideLayoutKind)(i + 1);
                parts["/ppt/slideLayouts/slideLayout" + (i + 1) + ".xml"] = SlidePartWriter.WriteLayout(kind, deck.MasterPartName);
            }
            for (var i = 0; i < deck.Slides.Count; i++)
                parts["/ppt/slides/slide" + (i + 1) + ".xml"] = SlidePartWriter.WriteSlide(deck.Slides[i], deck.Theme);
            // 备注页：每页一个 p:notes 部件 + 一个共用的备注页母版；没有备注的页也写（结构与 PowerPoint 一致）。
            parts["/ppt/notesMasters/notesMaster1.xml"] = SlidePartWriter.WriteNotesMaster();
            for (var i = 0; i < deck.Slides.Count; i++)
                parts["/ppt/notesSlides/notesSlide" + (i + 1) + ".xml"] = SlidePartWriter.WriteNotes(deck.Slides[i].Notes);
            ReuseOrphanedNotesParts(parts, deck);

            // 只写页面上确实用到的图片；字节取不到时拒绝保存，不能写出指向空处的图片关系。
            var mediaNames = new List<string>();
            foreach (var slide in deck.Slides)
            {
                var background = slide.OwnBackground?.MediaPartName;
                if (!string.IsNullOrEmpty(background) && mediaNames.FindIndex(n => string.Equals(n, background, StringComparison.OrdinalIgnoreCase)) < 0) mediaNames.Add(background);
                foreach (var obj in slide.Objects)
                {
                    if (obj.Kind != SlideObjectKind.Picture || string.IsNullOrEmpty(obj.MediaPartName)) continue;
                    if (mediaNames.FindIndex(n => string.Equals(n, obj.MediaPartName, StringComparison.OrdinalIgnoreCase)) < 0) mediaNames.Add(obj.MediaPartName);
                }
            }
            foreach (var name in mediaNames)
            {
                var bytes = ResolveMedia(deck, name);
                if (bytes == null) throw new FormatException("找不到图片内容：" + name);
                parts[name] = bytes;
                _media[name] = bytes;
            }

            if (SlidePartWriter.HasTables(deck)) parts[SlidePartWriter.TableStylesPart] = SlidePartWriter.WriteTableStyles();
            parts["/ppt/presentation.xml"] = BuildPresentation(deck);
            parts["/docProps/core.xml"] = BuildCore(deck);
            parts["/docProps/app.xml"] = BuildApp(deck);

            WriteRelationships(parts, deck, mediaNames);
            parts["[Content_Types].xml"] = BuildContentTypes(parts);


            var list = new List<KeyValuePair<string, byte[]>> { new KeyValuePair<string, byte[]>("[Content_Types].xml", parts["[Content_Types].xml"]) };
            list.AddRange(parts.Where(k => k.Key != "[Content_Types].xml").OrderBy(k => k.Key, StringComparer.Ordinal));
            WritePackage(path, list);
        }

        /// <summary>图片字节来源：① 打开时读入的包内字节；② 本存储上保存过的；③ 编辑会话中新插入的。</summary>
        private byte[] ResolveMedia(SlideDeck deck, string name)
        {
            if (deck.MediaBlobs.TryGetValue(name, out var loaded)) return loaded;
            if (_media.TryGetValue(name, out var stored)) return stored;
            if (_sessionMedia != null && _sessionMedia.TryGetMedia(name, out var bytes) && bytes != null) return bytes;
            return null;
        }

        /// <summary>按给定次序把部件写成 ZIP 并原子替换目标文件；首个条目必须是 [Content_Types].xml（ECMA-376 Part 2 §10.1.6）。</summary>
        private static void WritePackage(string path, IEnumerable<KeyValuePair<string, byte[]>> orderedParts)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            byte[] package;
            using (var ms = new MemoryStream(64 * 1024))
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var kv in orderedParts) WriteEntry(zip, kv.Key.TrimStart('/'), kv.Value);
                }
                package = ms.ToArray();
            }

            // 落盘与替换统一走 PptxSaveService：同目录随机临时名 + 关闭句柄后替换 + 失败清理。
            // 直接 Delete 目标再 Move 在 Windows 上会因句柄/索引占用失败，且失败时目标已不存在。
            var temp = PptxSaveService.TempPathFor(path, dir);
            try
            {
                PptxSaveService.WriteAndReplace(temp, path, package);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        public SlideDeck Load(string path, out string title, out string author, out SlideSize size)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("presentation not found", path);
            using (var zip = ZipFile.OpenRead(path))
            {
                var pres = ReadText(zip, "ppt/presentation.xml");
                var presDoc = LoadXml(pres);
                var sldSz = presDoc.GetElementsByTagName("sldSz", P).Cast<XmlNode>().FirstOrDefault();
                size = new SlideSize(
                    sldSz != null && long.TryParse(sldSz.Attributes?["cx"]?.Value, out var cx) ? cx : SlideDeck.DefaultSlideCx,
                    sldSz != null && long.TryParse(sldSz.Attributes?["cy"]?.Value, out var cy) ? cy : SlideDeck.DefaultSlideCy);

                title = "演示文稿";
                author = "VP Proj";
                if (zip.GetEntry("docProps/core.xml") != null)
                {
                    var core = LoadXml(ReadText(zip, "docProps/core.xml"));
                    var t = core.GetElementsByTagName("title", "http://purl.org/dc/elements/1.1/");
                    if (t.Count > 0 && !string.IsNullOrEmpty(t[0].InnerText)) title = t[0].InnerText;
                    var c = core.GetElementsByTagName("creator", "http://purl.org/dc/elements/1.1/");
                    if (c.Count > 0 && !string.IsNullOrEmpty(c[0].InnerText)) author = c[0].InnerText;
                }

                var rels = LoadXml(ReadText(zip, "ppt/_rels/presentation.xml.rels"));
                var relMap = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (XmlNode rel in rels.GetElementsByTagName("Relationship", RelNs))
                    relMap[rel.Attributes?["Id"]?.Value] = rel.Attributes?["Target"]?.Value;

                var deck = new SlideDeck { Size = size, Title = title, Author = author };
                var layouts = new Dictionary<string, SlideLayoutKind>(StringComparer.OrdinalIgnoreCase);
                var layoutBounds = new Dictionary<string, Dictionary<PlaceholderCapability, SlideRect>>(StringComparer.OrdinalIgnoreCase);
                var layoutBoundsByIdx = new Dictionary<string, Dictionary<string, SlideRect>>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                {
                    var bytes = ReadBytes(entry);
                    layouts["/" + entry.FullName] = SlidePartReader.ReadLayoutKind(bytes);
                    layoutBounds["/" + entry.FullName] = SlidePartReader.ReadPlaceholderBounds(bytes);
                    layoutBoundsByIdx["/" + entry.FullName] = SlidePartReader.ReadPlaceholderBoundsByIdx(bytes);
                }
                // 母版的占位符几何是继承链的最后一环：版式里没给位置的占位符取母版的位置。
                var masterBounds = new Dictionary<PlaceholderCapability, SlideRect>();
                foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("ppt/slideMasters/slideMaster", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                    foreach (var kv in SlidePartReader.ReadPlaceholderBounds(ReadBytes(entry)))
                        if (!masterBounds.ContainsKey(kv.Key)) masterBounds[kv.Key] = kv.Value;

                var themeColors = ReadThemeColors(zip);
                var layoutBackdrops = ReadLayoutBackdrops(zip, themeColors, out var layoutTypes);
                foreach (XmlNode sldId in presDoc.GetElementsByTagName("sldId", P))
                {
                    var rid = sldId.Attributes?["id", R]?.Value;
                    if (rid == null || !relMap.TryGetValue(rid, out var target)) continue;
                    var partName = Dom.Resolve("/ppt/presentation.xml", target);
                    var bytes = ReadBytes(zip.GetEntry(partName.TrimStart('/')));
                    var slideRels = ReadSlideRels(zip, partName, out var layoutRelPart);
                    var layoutPart = layoutRelPart;
                    var kind = layoutPart != null && layouts.TryGetValue(layoutPart, out var k) ? k : SlideLayoutKind.TitleAndContent;
                    // 继承表：版式优先，母版兜底。
                    var inherited = new Dictionary<PlaceholderCapability, SlideRect>(masterBounds);
                    if (layoutPart != null && layoutBounds.TryGetValue(layoutPart, out var fromLayout))
                        foreach (var kv in fromLayout) inherited[kv.Key] = kv.Value;
                    var loadedSlide = SlidePartReader.ReadSlide(bytes, kind, layoutPart ?? "/ppt/slideLayouts/slideLayout2.xml",
                        deck.MasterPartName, _ => slideRels, inherited,
                        layoutPart != null && layoutBoundsByIdx.TryGetValue(layoutPart, out var byIdx) ? byIdx : null, themeColors);
                    loadedSlide.Notes = ReadSlideNotes(zip, partName);
                    // 图表：读图表部件里缓存的数据用于显示；读不出来的保持占位框。
                    foreach (var visual in loadedSlide.Visuals)
                    {
                        if (visual.ChartPartName == null) continue;
                        var chartEntry = zip.GetEntry(visual.ChartPartName.TrimStart('/'));
                        if (chartEntry != null && chartEntry.Length <= 8 * 1024 * 1024) visual.Chart = ChartReader.Read(ReadBytes(chartEntry), themeColors);
                    }
                    // 来源标记：页记住它的部件名，对象记住它是该部件里的第几个形状元素（保存时据此在原 XML 上打补丁）。
                    loadedSlide.SourcePartName = partName;
                    for (var oi = 0; oi < loadedSlide.Objects.Count; oi++)
                        loadedSlide.Objects[oi].SourceKey = PackageSource.KeyOf(partName, oi);
                    deck.Slides.Add(loadedSlide);
                }

                if (zip.GetEntry("ppt/theme/theme1.xml") != null)
                {
                    var themeDoc = LoadXml(ReadText(zip, "ppt/theme/theme1.xml"));
                    deck.Theme.Accent1 = ReadColor(themeDoc, "accent1") ?? deck.Theme.Accent1;
                    deck.Theme.Accent2 = ReadColor(themeDoc, "accent2") ?? deck.Theme.Accent2;
                    deck.Theme.Accent3 = ReadColor(themeDoc, "accent3") ?? deck.Theme.Accent3;
                    deck.Theme.MajorFont = ReadFont(themeDoc, "majorFont") ?? deck.Theme.MajorFont;
                    deck.Theme.MinorFont = ReadFont(themeDoc, "minorFont") ?? deck.Theme.MinorFont;
                }

                ReadMasterStyle(zip, deck.Theme);
                // 与母版默认字号相同的显式字号视为“未单独设字号”：这样母版字号改动仍能作用到这些段落，
                // 增大 / 减小字号也仍以默认字号为起点（本软件保存时总是显式写出字号，见 SlidePartWriter）。
                foreach (var loaded in deck.Slides)
                    foreach (var obj in loaded.Objects)
                        foreach (var para in obj.Paragraphs)
                            if (para.SizePt > 0 && Math.Abs(para.SizePt - deck.Theme.DefaultPoints(obj.Kind, obj.Placeholder, para.Level)) < 0.01)
                                para.SizePt = 0;

                // 图片字节随包读入本存储：同一存储上的“打开→再保存”不会丢图片。
                CaptureCarriedParts(zip);
                deck.Source = CaptureSource(zip, deck);
                foreach (var kv in layoutBackdrops) deck.Source.LayoutBackdrops[kv.Key] = kv.Value;
                foreach (var kv in layoutTypes) deck.Source.LayoutTypes[kv.Key] = kv.Value;
                // 每页的衬底 = 它的版式衬底（已含母版）+ 页自己的背景；快照页也带上，免得“只是显示内容”被当成改动。
                foreach (var loaded in deck.Slides)
                {
                    loaded.Backdrop = deck.Source.Compose(loaded.LayoutPartName, loaded.OwnBackground, loaded.HideMasterShapes);
                    if (loaded.SourcePartName != null && deck.Source.Slides.TryGetValue(loaded.SourcePartName, out var snap)) snap.Backdrop = loaded.Backdrop;
                }
                ApplyMediaSources(deck, zip);
                return deck;
            }
        }

        /// <summary>
        /// 读每个版式的衬底，并与它的母版合成：背景取版式的、没有则取母版的；装饰图形母版在下、版式在上
        /// （版式声明不显示母版图形时不带母版的）。读不出来的版式没有衬底，页面按主题底色画。
        /// </summary>
        private static Dictionary<string, SlideBackdrop> ReadLayoutBackdrops(ZipArchive zip, ThemeColors colors, out Dictionary<string, string> layoutTypes)
        {
            var result = new Dictionary<string, SlideBackdrop>(StringComparer.OrdinalIgnoreCase);
            layoutTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var masters = new Dictionary<string, SlidePartReader.BackdropLayer>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase)
                    || !entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                var part = "/" + entry.FullName;
                try
                {
                    var images = ReadSlideRels(zip, part, out _);
                    var layer = SlidePartReader.ReadBackdropLayer(ReadBytes(entry), images, colors);
                    layoutTypes[part] = layer.LayoutType ?? string.Empty;
                    SlidePartReader.BackdropLayer master = null;
                    var masterPart = RelatedPart(zip, part, "/slideMaster");
                    if (masterPart != null && !masters.TryGetValue(masterPart, out master))
                    {
                        var masterEntry = zip.GetEntry(masterPart.TrimStart('/'));
                        if (masterEntry != null)
                            master = SlidePartReader.ReadBackdropLayer(ReadBytes(masterEntry), ReadSlideRels(zip, masterPart, out _), colors);
                        masters[masterPart] = master;
                    }
                    var background = layer.Background ?? master?.Background;
                    var visuals = new List<SlideVisual>();
                    if (master != null && layer.ShowMasterShapes) visuals.AddRange(master.Decor);
                    visuals.AddRange(layer.Decor);
                    if (background == null && visuals.Count == 0) continue;
                    result[part] = new SlideBackdrop { Color = background?.Color, MediaPartName = background?.MediaPartName, Visuals = visuals };
                }
                catch (XmlException) { }
                catch (InvalidDataException) { }
            }
            return result;
        }

        /// <summary>部件的关系里第一条类型以给定后缀结尾的关系所指的部件名；没有时返回 null。</summary>
        private static string RelatedPart(ZipArchive zip, string partName, string typeSuffix)
        {
            var relsEntry = zip.GetEntry(Dom.RelsNameOf(partName).TrimStart('/'));
            if (relsEntry == null) return null;
            var doc = LoadXml(ReadText(zip, relsEntry.FullName));
            foreach (XmlNode rel in doc.GetElementsByTagName("Relationship", RelNs))
            {
                var type = rel.Attributes?["Type"]?.Value ?? string.Empty;
                if (!type.EndsWith(typeSuffix, StringComparison.Ordinal)) continue;
                if (string.Equals(rel.Attributes?["TargetMode"]?.Value, "External", StringComparison.OrdinalIgnoreCase)) continue;
                return Dom.Resolve(partName, rel.Attributes?["Target"]?.Value ?? string.Empty);
            }
            return null;
        }

        /// <summary>主题色表：主题部件的 12 个色槽 + 母版的配色映射。读不到的部分留空（对应的主题色按“未设置”处理）。</summary>
        private static ThemeColors ReadThemeColors(ZipArchive zip)
        {
            var colors = new ThemeColors();
            try
            {
                var themeEntry = zip.GetEntry("ppt/theme/theme1.xml");
                if (themeEntry != null)
                {
                    var theme = LoadXml(Encoding.UTF8.GetString(ReadBytes(themeEntry)));
                    var schemes = theme.GetElementsByTagName("clrScheme", SlidePartWriter.DrawingNs);
                    if (schemes.Count > 0)
                        foreach (XmlNode slot in schemes[0].ChildNodes)
                        {
                            if (!(slot is XmlElement se)) continue;
                            foreach (XmlNode c in se.ChildNodes)
                            {
                                if (!(c is XmlElement ce)) continue;
                                colors.SetSlot(se.LocalName, ce.LocalName == "sysClr" ? ce.GetAttribute("lastClr") : ce.GetAttribute("val"));
                                break;
                            }
                        }
                }
                var masterEntry = zip.GetEntry("ppt/slideMasters/slideMaster1.xml");
                if (masterEntry != null)
                {
                    var master = LoadXml(Encoding.UTF8.GetString(ReadBytes(masterEntry)));
                    var maps = master.GetElementsByTagName("clrMap", P);
                    if (maps.Count > 0 && maps[0] is XmlElement map)
                        foreach (XmlAttribute attr in map.Attributes) colors.SetMapping(attr.LocalName, attr.Value);
                }
            }
            catch (XmlException) { }
            return colors;
        }

        /// <summary>记下原包的全部部件与读入时的模型快照：保存时以它为基底。</summary>
        private static PackageSource CaptureSource(ZipArchive zip, SlideDeck deck)
        {
            var source = new PackageSource { Theme = deck.Theme.Clone(), Size = deck.Size, Title = deck.Title };
            foreach (var entry in zip.Entries)
            {
                // 目录条目（以 / 结尾）不是部件。
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                var name = "/" + entry.FullName.Replace('\\', '/');
                if (source.Parts.ContainsKey(name)) continue;
                source.Parts[name] = ReadBytes(entry);
                source.Order.Add(name);
            }
            foreach (var slide in deck.Slides)
                if (slide.SourcePartName != null && !source.Slides.ContainsKey(slide.SourcePartName))
                    source.Slides[slide.SourcePartName] = slide.Clone();
            return source;
        }

        /// <summary>读一页的备注全文：按该页关系部件里的 notesSlide 指向取部件；没有备注页时为空字符串。</summary>
        private static string ReadSlideNotes(ZipArchive zip, string slidePartName)
        {
            var relsName = slidePartName.TrimStart('/').Replace("/slides/", "/slides/_rels/") + ".rels";
            var relsEntry = zip.GetEntry(relsName);
            if (relsEntry == null) return string.Empty;
            var doc = LoadXml(ReadText(zip, relsName));
            foreach (XmlNode rel in doc.GetElementsByTagName("Relationship", RelNs))
            {
                var type = rel.Attributes?["Type"]?.Value;
                if (type == null || !type.EndsWith("/notesSlide", StringComparison.Ordinal)) continue;
                var target = rel.Attributes?["Target"]?.Value;
                if (string.IsNullOrEmpty(target)) continue;
                var entry = zip.GetEntry(ResolveFromSlide(target).TrimStart('/'));
                return entry == null ? string.Empty : SlidePartReader.ReadNotes(ReadBytes(entry));
            }
            return string.Empty;
        }

        /// <summary>
        /// 打开时把“本模块不解析、但必须原样保住”的部件记下来：备注页母版及其关系、
        /// 以及无法按页归属的备注页（如指定的备注页母版样式）。不记录会让一次保存丢掉这些内容。
        /// </summary>
        private void CaptureCarriedParts(ZipArchive zip)
        {
            _carriedParts.Clear();
            _carriedNotesSlides.Clear();
            foreach (var entry in zip.Entries)
            {
                var name = "/" + entry.FullName;
                var keep = entry.FullName.StartsWith("ppt/notesMasters/", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.StartsWith("ppt/notesSlides/", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.StartsWith("ppt/notesMasters/_rels/", StringComparison.OrdinalIgnoreCase);
                if (!keep) continue;
                var notesIndex = NotesSlideIndex(entry.FullName);
                if (notesIndex > 0 && entry.FullName.StartsWith("ppt/notesSlides/notesSlide", StringComparison.OrdinalIgnoreCase)
                    && entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    _carriedNotesSlides[notesIndex] = ReadBytes(entry);
                    continue;
                }
                _carriedParts[name] = ReadBytes(entry);
            }
        }

        /// <summary>保存前把打开时带下来的备注页母版等部件写回；本次保存生成的同名部件优先。</summary>
        private void ReuseOrphanedNotesParts(Dictionary<string, byte[]> parts, SlideDeck deck)
        {
            foreach (var kv in _carriedParts)
            {
                // 备注页母版由本模块重新生成（页码与占位符口径固定），其余外来部件原样写回。
                if (string.Equals(kv.Key, "/ppt/notesMasters/notesMaster1.xml", StringComparison.OrdinalIgnoreCase)) continue;
                if (parts.ContainsKey(kv.Key)) continue;
                // 备注页关系只在对应备注页确实存在时写回：页码重排后旧关系会指向不存在的部件。
                var notesIndex = NotesSlideIndex(kv.Key);
                if (notesIndex > 0 && !_carriedNotesSlides.ContainsKey(notesIndex)) continue;
                if (!parts.ContainsKey("/ppt/notesSlides/notesSlide" + notesIndex + ".xml")) continue;
                parts[kv.Key] = kv.Value;
            }
        }

        /// <summary>从部件名取备注页序号（notesSlide3.xml / notesSlide3.xml.rels → 3）；非备注页返回 0。</summary>
        private static int NotesSlideIndex(string name)
        {
            const string marker = "notesslide";
            var start = name.ToLowerInvariant().IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return 0;
            start += marker.Length;
            var end = start;
            while (end < name.Length && char.IsDigit(name[end])) end++;
            if (end == start) return 0;
            return int.TryParse(name.Substring(start, end - start), out var index) ? index : 0;
        }

        /// <summary>
        /// 把相对幻灯片部件目录的目标解析成包内部件名（RFC 3986 §5.2：处理 ../ 与 ./）。
        /// 例：/ppt/slides/slide2.xml + ../media/image1.png → /ppt/media/image1.png。
        /// </summary>
        private static string ResolveFromSlide(string target)
        {
            if (target.StartsWith("/", StringComparison.Ordinal)) return target;
            var segments = new List<string> { "ppt", "slides" };
            foreach (var seg in target.Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                {
                    segments.RemoveAt(segments.Count - 1);
                    continue;
                }
                segments.Add(seg);
            }
            return "/" + string.Join("/", segments);
        }

        /// <summary>读取页部件的关系：返回（图片关系 Id → 媒体部件名）并给出其版式部件名。</summary>
        private static Dictionary<string, string> ReadSlideRels(ZipArchive zip, string slidePartName, out string layoutPart)
        {
            layoutPart = null;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var name = slidePartName.TrimStart('/');
            var idx = name.LastIndexOf('/');
            var relsPath = name.Substring(0, idx + 1) + "_rels/" + name.Substring(idx + 1) + ".rels";
            if (zip.GetEntry(relsPath) == null) return map;
            var doc = LoadXml(ReadText(zip, relsPath));
            foreach (XmlNode rel in doc.GetElementsByTagName("Relationship", RelNs))
            {
                var type = rel.Attributes?["Type"]?.Value;
                var id = rel.Attributes?["Id"]?.Value;
                var target = rel.Attributes?["Target"]?.Value ?? string.Empty;
                if (string.Equals(type, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout", StringComparison.Ordinal))
                {
                    // 目标相对页部件目录：../slideLayouts/slideLayout2.xml → /ppt/slideLayouts/slideLayout2.xml
                    layoutPart = ResolveFromSlide(target);
                    continue;
                }
                var isChart = string.Equals(type, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart", StringComparison.Ordinal);
                if (!isChart && !string.Equals(type, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", StringComparison.Ordinal)) continue;
                // 页部件位于 /ppt/slides/，图片目标通常为 ../media/imageN.png。
                map[id] = ResolveFromSlide(target);
            }
            return map;
        }

        // ------------------------------------------------------------------ 包级部件

        private static byte[] BuildPresentation(SlideDeck deck)
        {
            var sb = new StringBuilder(1024);
            sb.Append("<p:presentation xmlns:a=\"").Append(SlidePartWriter.DrawingNs).Append("\" xmlns:r=\"").Append(R)
                .Append("\" xmlns:p=\"").Append(P).Append("\">");
            sb.Append("<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>");
            sb.Append("<p:sldIdLst>");
            for (var i = 0; i < deck.Slides.Count; i++)
                sb.Append("<p:sldId id=\"").Append(256 + i).Append("\" r:id=\"rId").Append(i + 2).Append("\"/>");
            sb.Append("</p:sldIdLst>");
            sb.Append("<p:sldSz cx=\"").Append(deck.Size.Cx).Append("\" cy=\"").Append(deck.Size.Cy).Append("\"/>");
            sb.Append("<p:notesSz cx=\"6858000\" cy=\"9144000\"/>");
            sb.Append("</p:presentation>");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        private static byte[] BuildCore(SlideDeck deck)
        {
            var sb = new StringBuilder(512);
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
                .Append("<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\"")
                .Append(" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\"")
                .Append(" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">");
            sb.Append("<dc:title>").Append(Escape(deck.Title)).Append("</dc:title>");
            sb.Append("<dc:creator>").Append(Escape(deck.Author)).Append("</dc:creator>");
            sb.Append("<cp:lastModifiedBy>").Append(Escape(deck.Author)).Append("</cp:lastModifiedBy>");
            sb.Append("<dcterms:modified xsi:type=\"dcterms:W3CDTF\">")
                .Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                .Append("</dcterms:modified>");
            sb.Append("</cp:coreProperties>");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        private static byte[] BuildApp(SlideDeck deck)
        {
            var sb = new StringBuilder(256);
            sb.Append("<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\">")
                .Append("<Application>VP Proj</Application><Slides>").Append(deck.Slides.Count).Append("</Slides></Properties>");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        private static byte[] BuildContentTypes(IReadOnlyDictionary<string, byte[]> parts)
        {
            var sb = new StringBuilder(1536);
            sb.Append("<Types xmlns=\"").Append(CtNs).Append("\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            // 图片按扩展名声明内容类型（svg 是 image/svg+xml，jpeg 与 jpg 同为 image/jpeg）。
            foreach (var ext in new[] { "png", "jpg", "jpeg", "gif", "bmp", "svg", "emf", "wmf", "tif", "tiff" })
            {
                var has = parts.Keys.Any(k => k.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase));
                if (has) sb.Append("<Default Extension=\"").Append(ext).Append("\" ContentType=\"")
                    .Append(SlidePartWriter.ImageContentType(ext)).Append("\"/>");
            }
            foreach (var kv in parts.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                // 关系部件（*.rels）由 Default(rels) 统一声明，不写 Override。
                if (kv.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;
                // 非 XML 部件（图片等）由 Default(扩展名) 覆盖，不写 Override。
                if (!kv.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append("<Override PartName=\"").Append(kv.Key).Append("\" ContentType=\"").Append(TypeOf(kv.Key)).Append("\"/>");
            }
            sb.Append("</Types>");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        private static string TypeOf(string partName)
        {
            if (partName.EndsWith("/presentation.xml", StringComparison.Ordinal)) return PresCt;
            if (partName.Contains("/slides/slide")) return SlideCt;
            if (partName.Contains("/slideMasters/")) return MasterCt;
            if (partName.Contains("/slideLayouts/")) return LayoutCt;
            if (partName.Contains("/notesSlides/")) return NotesCt;
            if (partName.Contains("/notesMasters/")) return NotesMasterCt;
            if (partName.Contains("/theme/")) return ThemeCt;
            if (partName.EndsWith("/tableStyles.xml", StringComparison.Ordinal)) return SlidePartWriter.TableStylesContentType;
            if (partName.EndsWith("/core.xml", StringComparison.Ordinal)) return CoreCt;
            if (partName.EndsWith("/app.xml", StringComparison.Ordinal)) return AppCt;
            return "application/xml";
        }

        private static void WriteRelationships(Dictionary<string, byte[]> parts, SlideDeck deck, List<string> mediaNames)
        {
            var sb = new StringBuilder(512);
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
            sb.Append("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"ppt/presentation.xml\"/>");
            sb.Append("<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>");
            sb.Append("<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>");
            sb.Append("</Relationships>");
            parts["/_rels/.rels"] = Encoding.UTF8.GetBytes(sb.ToString());

            for (var i = 0; i < deck.Slides.Count; i++)
            {
                var slide = deck.Slides[i];
                var ssb = new StringBuilder(512);
                ssb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
                var layoutIndex = (int)slide.Layout;
                ssb.Append("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout\" Target=\"../slideLayouts/slideLayout")
                    .Append(layoutIndex).Append(".xml\"/>");
                // 每张图一条关系：同一张图在本页出现多次也只写一条（关系 Id 不得重复），与页 XML 里的 r:embed 同源。
                foreach (var media in SlidePartWriter.MediaRelIds(slide))
                    ssb.Append("<Relationship Id=\"").Append(media.Value)
                        .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"")
                        .Append(Dom.Relative("/ppt/slides/slide" + (i + 1) + ".xml", media.Key)).Append("\"/>");
                ssb.Append("<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide\" Target=\"../notesSlides/notesSlide")
                    .Append(i + 1).Append(".xml\"/>");
                ssb.Append("</Relationships>");
                parts["/ppt/slides/_rels/slide" + (i + 1) + ".xml.rels"] = Encoding.UTF8.GetBytes(ssb.ToString());

                var nsb = new StringBuilder(384);
                nsb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
                nsb.Append("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster\" Target=\"../notesMasters/notesMaster1.xml\"/>");
                nsb.Append("<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide\" Target=\"../slides/slide")
                    .Append(i + 1).Append(".xml\"/>");
                nsb.Append("</Relationships>");
                parts["/ppt/notesSlides/_rels/notesSlide" + (i + 1) + ".xml.rels"] = Encoding.UTF8.GetBytes(nsb.ToString());
            }

            var psb = new StringBuilder(1024);
            psb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
            psb.Append("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster\" Target=\"slideMasters/slideMaster1.xml\"/>");
            psb.Append("<Relationship Id=\"rIdNotesMaster\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster\" Target=\"notesMasters/notesMaster1.xml\"/>");
            for (var i = 0; i < deck.Slides.Count; i++)
                psb.Append("<Relationship Id=\"rId").Append(i + 2)
                    .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide\" Target=\"slides/slide")
                    .Append(i + 1).Append(".xml\"/>");
            if (parts.ContainsKey(SlidePartWriter.TableStylesPart))
                psb.Append("<Relationship Id=\"rIdTableStyles\" Type=\"").Append(SlidePartWriter.TableStylesRelType).Append("\" Target=\"tableStyles.xml\"/>");
            psb.Append("</Relationships>");
            parts["/ppt/_rels/presentation.xml.rels"] = Encoding.UTF8.GetBytes(psb.ToString());

            var msb = new StringBuilder(512);
            msb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
            // 版式关系与母版 sldLayoutIdLst 同源（同一个 LayoutCount），rId1..rIdN 逐一对应。
            for (var i = 0; i < SlidePartWriter.LayoutCount; i++)
                msb.Append("<Relationship Id=\"rId").Append(i + 1)
                    .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout\" Target=\"../slideLayouts/slideLayout")
                    .Append(i + 1).Append(".xml\"/>");
            msb.Append("<Relationship Id=\"rId5\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme\" Target=\"../theme/theme1.xml\"/>");
            msb.Append("</Relationships>");
            parts["/ppt/slideMasters/_rels/slideMaster1.xml.rels"] = Encoding.UTF8.GetBytes(msb.ToString());

            var nmb = new StringBuilder(384);
            nmb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
            nmb.Append("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme\" Target=\"../theme/theme1.xml\"/>");
            nmb.Append("</Relationships>");
            parts["/ppt/notesMasters/_rels/notesMaster1.xml.rels"] = Encoding.UTF8.GetBytes(nmb.ToString());

            for (var i = 0; i < SlidePartWriter.LayoutCount; i++)
            {
                var lsb = new StringBuilder(384);
                lsb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"").Append(RelNs).Append("\">");
                lsb.Append("<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster\" Target=\"../slideMasters/slideMaster1.xml\"/>");
                lsb.Append("</Relationships>");
                parts["/ppt/slideLayouts/_rels/slideLayout" + (i + 1) + ".xml.rels"] = Encoding.UTF8.GetBytes(lsb.ToString());
            }
        }

        private static void WriteEntry(ZipArchive zip, string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var s = entry.Open()) s.Write(bytes, 0, bytes.Length);
        }

        /// <summary>图片字节随包放入模型：任何存储实例保存该模型都不会丢图片。</summary>
        private static void ApplyMediaSources(SlideDeck deck, ZipArchive zip)
        {
            foreach (var slide in deck.Slides)
            {
                foreach (var obj in slide.Objects)
                {
                    if (obj.Kind != SlideObjectKind.Picture || string.IsNullOrEmpty(obj.MediaPartName)) continue;
                    var entry = zip.GetEntry(obj.MediaPartName.TrimStart('/'));
                    if (entry != null) deck.MediaBlobs[obj.MediaPartName] = ReadBytes(entry);
                }
                // 组合里的图片、背景图、母版与版式上的图片只用于显示，同样要带上字节。
                var names = new List<string>();
                foreach (var visual in slide.Visuals) names.Add(visual.Shape?.MediaPartName);
                if (slide.Backdrop != null)
                {
                    names.Add(slide.Backdrop.MediaPartName);
                    foreach (var visual in slide.Backdrop.Visuals) names.Add(visual.Shape?.MediaPartName);
                }
                foreach (var name in names)
                {
                    if (string.IsNullOrEmpty(name) || deck.MediaBlobs.ContainsKey(name)) continue;
                    var entry = zip.GetEntry(name.TrimStart('/'));
                    if (entry != null) deck.MediaBlobs[name] = ReadBytes(entry);
                }
            }
        }

        /// <summary>读母版的标题 / 正文一级字号与配色映射（基线 B-F14：母版只管这三项）。读不到时保持默认值。</summary>
        private static void ReadMasterStyle(ZipArchive zip, Theme theme)
        {
            var entry = zip.GetEntry("ppt/slideMasters/slideMaster1.xml");
            if (entry == null) return;
            XmlDocument master;
            try { master = LoadXml(Encoding.UTF8.GetString(ReadBytes(entry))); }
            catch (XmlException) { return; }
            var title = MasterLevelSize(master, "titleStyle");
            var body = MasterLevelSize(master, "bodyStyle");
            if (title >= 8 && title <= 400) theme.MasterTitleSizePt = title;
            if (body >= 8 && body <= 400) theme.MasterBodySizePt = body;
            var maps = master.GetElementsByTagName("clrMap", P);
            if (maps.Count > 0 && maps[0] is XmlElement map)
                theme.DarkBackground = map.GetAttribute("bg1") == "dk1" || map.GetAttribute("bg1") == "dk2";
        }

        private static double MasterLevelSize(XmlDocument master, string styleName)
        {
            var styles = master.GetElementsByTagName(styleName, P);
            if (styles.Count == 0) return 0;
            foreach (XmlNode level in styles[0].ChildNodes)
            {
                if (level.LocalName != "lvl1pPr") continue;
                foreach (XmlNode child in level.ChildNodes)
                    if (child is XmlElement def && def.LocalName == "defRPr"
                        && int.TryParse(def.GetAttribute("sz"), out var hundredth) && hundredth > 0)
                        return hundredth / 100.0;
            }
            return 0;
        }

        private static string ReadColor(XmlDocument themeDoc, string schemeSlot)
        {
            // 主题部件的元素都在 DrawingML 命名空间里（写作 a:accent1）：必须按命名空间找，按裸名字找不到。
            foreach (XmlNode slot in themeDoc.GetElementsByTagName(schemeSlot, SlidePartWriter.DrawingNs))
            {
                foreach (XmlNode child in slot.ChildNodes)
                {
                    var el = child as XmlElement;
                    if (el != null && el.LocalName == "srgbClr") return el.GetAttribute("val").ToUpperInvariant();
                }
            }
            return null;
        }

        private static string ReadFont(XmlDocument themeDoc, string fontKind)
        {
            foreach (XmlNode font in themeDoc.GetElementsByTagName(fontKind, SlidePartWriter.DrawingNs))
            {
                foreach (XmlNode child in font.ChildNodes)
                {
                    var el = child as XmlElement;
                    if (el != null && el.LocalName == "latin") return el.GetAttribute("typeface");
                }
            }
            return null;
        }

        private static string ReadText(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name) ?? throw new FormatException("包内缺少部件：" + name);
            return Encoding.UTF8.GetString(ReadBytes(entry));
        }

        private static byte[] ReadBytes(ZipArchiveEntry entry)
        {
            if (entry == null) throw new FormatException("包内缺少部件");
            using (var s = entry.Open())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        private static XmlDocument LoadXml(string text)
        {
            var doc = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(text), settings)) doc.Load(reader);
            return doc;
        }

        private static string Escape(string value) =>
            (value ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    /// <summary>图片字节的取用入口：由编辑会话实现，供文件读写模块在保存时取用。</summary>
    public interface ISessionMediaSource
    {
        bool TryGetMedia(string partName, out byte[] bytes);
    }
}