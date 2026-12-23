using System;
using System.IO;
using System.IO.Compression;
using VpProj.Ui.Core;

namespace VpProj.Ui.Rendering
{
    /// <summary>
    /// 把位图编码成 PNG（8 位 RGBA，不隔行）。用途：从系统剪贴板拿到的是未压缩位图时，存进文稿前转成 PNG，
    /// 文件更小，别的软件也都认。
    /// </summary>
    public static class PngEncoder
    {
        public static byte[] Encode(ImageBitmap bitmap)
        {
            if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0 || bitmap.Bgra == null
                || bitmap.Bgra.Length < (long)bitmap.Width * bitmap.Height * 4) return null;
            int w = bitmap.Width, h = bitmap.Height;
            var src = bitmap.Bgra;
            // 剪贴板位图常见“32 位但透明度全为 0”：那不是全透明，而是没有透明度信息，按不透明处理。
            var opaque = bitmap.Opaque;
            if (!opaque)
            {
                var anyAlpha = false;
                for (var i = 3; i < w * h * 4 && !anyAlpha; i += 4) anyAlpha = src[i] != 0;
                opaque = !anyAlpha;
            }

            var raw = new byte[(w * 4 + 1) * h];
            var o = 0;
            for (var y = 0; y < h; y++)
            {
                raw[o++] = 0;   // 每行的过滤方式：不过滤
                var i = y * w * 4;
                for (var x = 0; x < w; x++, i += 4)
                {
                    raw[o++] = src[i + 2]; raw[o++] = src[i + 1]; raw[o++] = src[i];
                    raw[o++] = opaque ? (byte)255 : src[i + 3];
                }
            }

            using var output = new MemoryStream();
            output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var header = new byte[13];
            WriteInt(header, 0, w); WriteInt(header, 4, h);
            header[8] = 8; header[9] = 6;   // 8 位、RGBA
            WriteChunk(output, "IHDR", header);
            using (var packed = new MemoryStream())
            {
                using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
                WriteChunk(output, "IDAT", packed.ToArray());
            }
            WriteChunk(output, "IEND", Array.Empty<byte>());
            return output.ToArray();
        }

        private static void WriteInt(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24); buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8); buffer[offset + 3] = (byte)value;
        }

        private static void WriteChunk(Stream output, string type, byte[] data)
        {
            var head = new byte[8];
            WriteInt(head, 0, data.Length);
            for (var i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
            output.Write(head, 0, 8);
            output.Write(data, 0, data.Length);
            var crc = 0xFFFFFFFFu;
            for (var i = 4; i < 8; i++) crc = Step(crc, head[i]);
            for (var i = 0; i < data.Length; i++) crc = Step(crc, data[i]);
            var tail = new byte[4];
            WriteInt(tail, 0, (int)(crc ^ 0xFFFFFFFFu));
            output.Write(tail, 0, 4);
        }

        private static readonly uint[] Table = BuildTable();

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        private static uint Step(uint crc, byte value) => Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
    }
}
