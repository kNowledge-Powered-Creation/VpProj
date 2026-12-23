using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using VpProj.Edit.Model;
using VpProj.Ui.Core;

namespace VpProj.Ui.Rendering
{
    /// <summary>
    /// 导出 PDF：每张幻灯片用与画布、放映相同的绘制流程渲染成一幅图，一页一幅写进 PDF（PDF 1.4，图像用 Flate 压缩）。
    /// 不依赖任何系统组件，各平台产物一致。页面尺寸等于幻灯片尺寸（1 英寸 = 72 点）。
    /// 页面内容是图像：文字不可选中、不可搜索。
    /// </summary>
    public static class PdfExporter
    {
        /// <summary>每点对应的像素数：2 即 144 DPI（16:9 页面为 1920×1080）。</summary>
        public const double DefaultScale = 2.0;

        public static void Write(Stream output, SlideDeck deck, IReadOnlyDictionary<string, byte[]> media,
            bool includeHidden = true, double scale = DefaultScale, Action<int, int> progress = null)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (deck == null) throw new ArgumentNullException(nameof(deck));
            var slides = new List<Slide>();
            foreach (var s in deck.Slides) if (includeHidden || !s.Hidden) slides.Add(s);
            if (slides.Count == 0) throw new InvalidOperationException("没有可导出的幻灯片");

            double wPt = deck.Size.Cx / 12700.0, hPt = deck.Size.Cy / 12700.0;
            int wPx = Math.Max(1, (int)Math.Round(wPt * scale)), hPx = Math.Max(1, (int)Math.Round(hPt * scale));
            var offsets = new List<long> { 0 };   // 对象号从 1 开始
            long position = 0;
            void Raw(byte[] bytes) { output.Write(bytes, 0, bytes.Length); position += bytes.Length; }
            void Text(string text) => Raw(Encoding.ASCII.GetBytes(text));
            void BeginObject(int number)
            {
                while (offsets.Count <= number) offsets.Add(0);
                offsets[number] = position;
                Text(number.ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
            }
            string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

            Text("%PDF-1.4\n");
            Raw(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });
            // 对象编号：1 目录，2 页树，3 文档信息；之后每页三个对象——页、内容流、图像。
            const int first = 4;
            var total = first + slides.Count * 3 - 1;
            BeginObject(1);
            Text("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            BeginObject(2);
            var kids = new StringBuilder();
            for (var i = 0; i < slides.Count; i++) kids.Append(first + i * 3).Append(" 0 R ");
            Text("<< /Type /Pages /Count " + slides.Count + " /Kids [ " + kids + "] >>\nendobj\n");
            BeginObject(3);
            Text("<< /Title " + HexString(deck.Title ?? string.Empty) + " /Producer " + HexString("VP Proj") + " /CreationDate (D:"
                + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z) >>\nendobj\n");

            for (var i = 0; i < slides.Count; i++)
            {
                progress?.Invoke(i, slides.Count);
                int pageObj = first + i * 3, contentObj = pageObj + 1, imageObj = pageObj + 2;
                BeginObject(pageObj);
                Text("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + Num(wPt) + " " + Num(hPt) + "] /Resources << /XObject << /Im0 "
                    + imageObj + " 0 R >> >> /Contents " + contentObj + " 0 R >>\nendobj\n");
                var content = "q " + Num(wPt) + " 0 0 " + Num(hPt) + " 0 0 cm /Im0 Do Q\n";
                BeginObject(contentObj);
                Text("<< /Length " + content.Length + " >>\nstream\n" + content + "endstream\nendobj\n");

                var data = Deflate(RenderRgb(deck, slides[i], media, wPt, hPt, wPx, hPx, scale));
                BeginObject(imageObj);
                Text("<< /Type /XObject /Subtype /Image /Width " + wPx + " /Height " + hPx
                    + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length " + data.Length + " >>\nstream\n");
                Raw(data);
                Text("\nendstream\nendobj\n");
            }
            progress?.Invoke(slides.Count, slides.Count);

            var xref = position;
            Text("xref\n0 " + (total + 1) + "\n0000000000 65535 f \n");
            for (var n = 1; n <= total; n++) Text(offsets[n].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
            Text("trailer\n<< /Size " + (total + 1) + " /Root 1 0 R /Info 3 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        }

        /// <summary>先写到同目录的临时文件，成功后再换名：写到一半失败不会留下半个 PDF，也不会破坏已有文件。</summary>
        public static void WriteFile(string path, SlideDeck deck, IReadOnlyDictionary<string, byte[]> media, bool includeHidden = true, double scale = DefaultScale)
        {
            var temp = path + ".tmp" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write)) Write(stream, deck, media, includeHidden, scale);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static byte[] RenderRgb(SlideDeck deck, Slide slide, IReadOnlyDictionary<string, byte[]> media,
            double wPt, double hPt, int wPx, int hPx, double scale)
        {
            var surface = new Surface();
            SlideRenderer.PaintSlide(surface, new CanvasTransform(deck.Size, new Rect(0, 0, wPt, hPt)), slide, deck.Theme, media);
            var raster = new Rasterizer(wPx, hPx, scale);
            raster.Render(surface);
            var bgra = raster.Pixels;
            var rgb = new byte[wPx * hPx * 3];
            for (int s = 0, d = 0; d < rgb.Length; s += 4, d += 3)
            {
                rgb[d] = bgra[s + 2]; rgb[d + 1] = bgra[s + 1]; rgb[d + 2] = bgra[s];
            }
            return rgb;
        }

        private static byte[] Deflate(byte[] data)
        {
            using (var buffer = new MemoryStream())
            {
                using (var z = new ZLibStream(buffer, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
                return buffer.ToArray();
            }
        }

        /// <summary>文字写成 UTF-16BE 十六进制串（带 BOM），中文标题不乱码。</summary>
        private static string HexString(string text)
        {
            var sb = new StringBuilder("<FEFF");
            foreach (var b in Encoding.BigEndianUnicode.GetBytes(text)) sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            return sb.Append('>').ToString();
        }
    }
}
