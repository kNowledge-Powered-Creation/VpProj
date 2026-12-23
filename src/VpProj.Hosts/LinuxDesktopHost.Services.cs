using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using VpProj.Ui.Core;

namespace VpProj.Hosts
{
    /// <summary>Linux 桌面宿主的系统服务：剪贴板（CLIPBOARD 选区）、指针形状、图片解码、文件对话框。</summary>
    public sealed unsafe partial class LinuxDesktopHost
    {
        private bool _servicesInstalled;

        private void InstallSystemServices()
        {
            if (_servicesInstalled) return;
            _servicesInstalled = true;
            SystemClipboard.Reader = ReadClipboardText;
            SystemClipboard.Writer = WriteClipboardText;
            SystemClipboard.ImageProbe = ClipboardHasImage;
            SystemClipboard.ImageReader = ReadClipboardImage;
            VpProj.Ui.Rendering.SlideImages.SystemDecoder = DecodeImage;
        }

        // ---------------------------------------------------------------- 剪贴板

        private bool _ownsClipboard;
        private string _clipText = string.Empty;
        private string _clipCache = string.Empty;
        private long _clipCacheTick = -100000;

        /// <summary>
        /// X11 的剪贴板是“谁复制谁保管”：本窗口声明自己是 CLIPBOARD 的属主，别的程序粘贴时来要，这里再把文字交出去。
        /// </summary>
        private void WriteClipboardText(string text)
        {
            _clipText = text ?? string.Empty;
            _clipCache = _clipText; _clipCacheTick = Environment.TickCount64;
            if (_window == IntPtr.Zero) return;
            XSetSelectionOwner(_display, _clipboardAtom, _window, IntPtr.Zero);
            _ownsClipboard = XGetSelectionOwner(_display, _clipboardAtom) == _window;
            XFlush(_display);
        }

        private string ReadClipboardText()
        {
            if (_window == IntPtr.Zero || _ownsClipboard) return _clipText;
            // 界面每帧都会问一次“剪贴板里有没有东西”（决定“粘贴”按钮是否可用）：短时间内复用上次结果，不反复打扰属主程序。
            var now = Environment.TickCount64;
            if (now - _clipCacheTick < 400) return _clipCache;
            _clipCacheTick = now;
            _clipCache = string.Empty;
            if (XGetSelectionOwner(_display, _clipboardAtom) == IntPtr.Zero) return _clipCache;
            var bytes = RequestSelection(_utf8String);
            if (bytes != null) _clipCache = Encoding.UTF8.GetString(bytes);
            else
            {
                bytes = RequestSelection(_stringAtom);
                if (bytes != null) _clipCache = Encoding.Latin1.GetString(bytes);
            }
            _clipCache = _clipCache.Replace("\0", string.Empty);
            return _clipCache;
        }

        private static readonly string[] ImageTargets = { "image/png", "image/jpeg", "image/jpg", "image/gif", "image/bmp", "image/x-bmp", "image/x-MS-bmp" };
        private bool _imageProbeCache;
        private long _imageProbeTick = -100000;

        /// <summary>属主能给哪些格式（TARGETS）：返回格式名的原子；问不到返回空表。</summary>
        private List<IntPtr> ClipboardTargets()
        {
            var result = new List<IntPtr>(16);
            if (_window == IntPtr.Zero || _ownsClipboard || XGetSelectionOwner(_display, _clipboardAtom) == IntPtr.Zero) return result;
            var bytes = RequestSelection(_targetsAtom);
            if (bytes == null) return result;
            for (var i = 0; i + 8 <= bytes.Length; i += 8) result.Add(new IntPtr(BitConverter.ToInt64(bytes, i)));
            return result;
        }

        /// <summary>剪贴板里有没有图片：属主能给图片格式，或给的是文件列表且其中有图片文件。结果短时间内复用。</summary>
        private bool ClipboardHasImage()
        {
            var now = Environment.TickCount64;
            if (now - _imageProbeTick < 400) return _imageProbeCache;
            _imageProbeTick = now;
            _imageProbeCache = false;
            var targets = ClipboardTargets();
            if (targets.Count == 0) return false;
            foreach (var name in ImageTargets)
                if (targets.Contains(Atom(name))) { _imageProbeCache = true; return true; }
            if (targets.Contains(Atom("text/uri-list"))) _imageProbeCache = ClipboardImageFile() != null;
            return _imageProbeCache;
        }

        /// <summary>取剪贴板图片的文件字节：按 PNG、JPEG、GIF、BMP 的次序要；都没有时看是不是复制的图片文件。</summary>
        private byte[] ReadClipboardImage()
        {
            var targets = ClipboardTargets();
            foreach (var name in ImageTargets)
            {
                var atom = Atom(name);
                if (!targets.Contains(atom)) continue;
                var bytes = RequestSelection(atom);
                if (bytes != null && bytes.Length > 8) return bytes;
            }
            if (!targets.Contains(Atom("text/uri-list"))) return null;
            var path = ClipboardImageFile();
            if (path == null) return null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0 || info.Length > 256L * 1024 * 1024) return null;
                return File.ReadAllBytes(path);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>文件管理器里复制的文件以 file:// 地址列表给出：取第一个图片文件的本地路径。</summary>
        private string ClipboardImageFile()
        {
            var bytes = RequestSelection(Atom("text/uri-list"));
            if (bytes == null) return null;
            foreach (var raw in Encoding.UTF8.GetString(bytes).Split('\n'))
            {
                var line = raw.Trim('\r', ' ', '\0');
                if (line.Length == 0 || line[0] == '#' || !line.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) continue;
                string path;
                try { path = new Uri(line).LocalPath; }
                catch (UriFormatException) { continue; }
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".bmp") return path;
            }
            return null;
        }

        /// <summary>向剪贴板属主要一种格式的内容；等不到（对方无响应或不支持该格式）返回 null。</summary>
        private byte[] RequestSelection(IntPtr target)
        {
            XDeleteProperty(_display, _window, _clipProperty);
            XConvertSelection(_display, _clipboardAtom, target, _clipProperty, _window, IntPtr.Zero);
            XFlush(_display);
            var deadline = Environment.TickCount64 + 500;
            while (XCheckTypedWindowEvent(_display, _window, SelectionNotifyEvent, _scratch) == 0)
            {
                if (Environment.TickCount64 > deadline) return null;
                WaitForEvents(10);
            }
            if (Marshal.ReadIntPtr(_scratch, 56) == IntPtr.Zero) return null;   // 对方拒绝（不支持该格式）
            var first = ReadProperty(out var type);
            if (type != _incrAtom) return first;
            // 大段内容分块送达：每删一次属性，对方再写下一块，写入空块表示结束。
            var all = new MemoryStream();
            deadline = Environment.TickCount64 + 3000;
            while (Environment.TickCount64 <= deadline)
            {
                if (XCheckTypedWindowEvent(_display, _window, PropertyNotifyEvent, _scratch) == 0) { WaitForEvents(10); continue; }
                if (Marshal.ReadIntPtr(_scratch, 40) != _clipProperty || Marshal.ReadInt32(_scratch, 56) != 0 /*新值*/) continue;
                var chunk = ReadProperty(out _);
                if (chunk == null || chunk.Length == 0) return all.ToArray();
                all.Write(chunk, 0, chunk.Length);
                // 每收到一块就把期限往后推：大图片要分很多块，只要对方还在送就继续等。
                deadline = Environment.TickCount64 + 3000;
            }
            return null;
        }

        private byte[] ReadProperty(out IntPtr type)
        {
            type = IntPtr.Zero;
            if (XGetWindowProperty(_display, _window, _clipProperty, IntPtr.Zero, new IntPtr(0x1FFFFFFF), 1, IntPtr.Zero,
                    out type, out var format, out var count, out _, out var data) != 0) return null;
            byte[] bytes = null;
            if (data != IntPtr.Zero)
            {
                if (format == 8)
                {
                    bytes = new byte[(int)count.ToInt64()];
                    Marshal.Copy(data, bytes, 0, bytes.Length);
                }
                else if (format == 32)
                {
                    // 32 位格式的属性（格式名列表）在 64 位系统上每项占 8 字节。
                    bytes = new byte[(int)count.ToInt64() * IntPtr.Size];
                    Marshal.Copy(data, bytes, 0, bytes.Length);
                }
                XFree(data);
            }
            return bytes ?? new byte[0];
        }

        /// <summary>别的程序来要剪贴板内容：按它要的格式写到它指定的属性上，再回一个“已备好 / 给不了”。</summary>
        private void AnswerSelectionRequest()
        {
            var requestor = EventPtr(40);
            var selection = EventPtr(48);
            var target = EventPtr(56);
            var property = EventPtr(64);
            var time = EventPtr(72);
            if (property == IntPtr.Zero) property = target;   // 老式客户端不给属性名：约定用格式名
            var ok = false;
            if (selection == _clipboardAtom && _ownsClipboard)
            {
                if (target == _targetsAtom)
                {
                    var targets = new[] { (long)_targetsAtom, (long)_utf8String, (long)_textPlainUtf8Atom, (long)_textAtom, (long)_stringAtom };
                    XChangeProperty(_display, requestor, property, _atomAtom, 32, 0, targets, targets.Length);
                    ok = true;
                }
                else if (target == _utf8String || target == _textPlainUtf8Atom || target == _textAtom)
                {
                    var utf8 = Encoding.UTF8.GetBytes(_clipText);
                    XChangeProperty(_display, requestor, property, target == _textAtom ? _utf8String : target, 8, 0, utf8, utf8.Length);
                    ok = true;
                }
                else if (target == _stringAtom)
                {
                    var latin = new byte[_clipText.Length];
                    for (var i = 0; i < latin.Length; i++) latin[i] = _clipText[i] < 256 ? (byte)_clipText[i] : (byte)'?';
                    XChangeProperty(_display, requestor, property, _stringAtom, 8, 0, latin, latin.Length);
                    ok = true;
                }
            }
            var e = (long*)_scratch;
            new Span<byte>((void*)_scratch, 192).Clear();
            *(int*)_scratch = SelectionNotifyEvent;
            e[2] = 1;
            e[3] = (long)_display;
            e[4] = (long)requestor;
            e[5] = (long)selection;
            e[6] = (long)target;
            e[7] = ok ? (long)property : 0;
            e[8] = (long)time;
            XSendEvent(_display, requestor, 0, IntPtr.Zero, _scratch);
            XFlush(_display);
        }

        // ---------------------------------------------------------------- 指针形状

        private readonly Dictionary<string, IntPtr> _cursors = new Dictionary<string, IntPtr>(8);
        private string _cursorName;
        private bool _cursorThemeUnavailable;

        /// <summary>按页面给出的指针形状设置窗口光标：优先用桌面的光标主题，没有主题库时用 X 自带的字体光标。</summary>
        private void ApplyCursor()
        {
            if (_window == IntPtr.Zero) return;
            var name = _modalDepth > 0 ? Cursors.Arrow : CursorSource?.Invoke() ?? Cursors.Arrow;
            if (name == _cursorName) return;
            _cursorName = name;
            if (!_cursors.TryGetValue(name, out var cursor))
            {
                string theme; uint shape;
                switch (name)
                {
                    case Cursors.IBeam: theme = "text"; shape = 152; break;
                    case Cursors.Cross: theme = "crosshair"; shape = 34; break;
                    case Cursors.Move: theme = "move"; shape = 52; break;
                    case Cursors.SizeNWSE: theme = "nwse-resize"; shape = 14; break;
                    case Cursors.SizeNESW: theme = "nesw-resize"; shape = 12; break;
                    case Cursors.SizeWE: theme = "ew-resize"; shape = 108; break;
                    case Cursors.SizeNS: theme = "ns-resize"; shape = 116; break;
                    case Cursors.Hand: theme = "pointer"; shape = 60; break;
                    default: theme = "default"; shape = 68; break;
                }
                cursor = IntPtr.Zero;
                if (!_cursorThemeUnavailable)
                {
                    try { cursor = XcursorLibraryLoadCursor(_display, theme); }
                    catch (DllNotFoundException) { _cursorThemeUnavailable = true; }
                    catch (EntryPointNotFoundException) { _cursorThemeUnavailable = true; }
                }
                if (cursor == IntPtr.Zero) cursor = XCreateFontCursor(_display, shape);
                _cursors[name] = cursor;
            }
            if (cursor != IntPtr.Zero) XDefineCursor(_display, _window, cursor);
            XFlush(_display);
        }

        // ---------------------------------------------------------------- 图片解码

        private static bool _pixbufUnavailable;

        /// <summary>
        /// JPEG / GIF / BMP 交给桌面自带的 gdk-pixbuf 解码（GNOME、KDE、Xfce 等桌面都带）；PNG 由界面层自己解码，不经这里。
        /// 没有这个库时返回 null：图片在画布上显示为占位框，文件里的图片字节不受影响。
        /// </summary>
        private static ImageBitmap DecodeImage(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || _pixbufUnavailable) return null;
            var loader = IntPtr.Zero;
            try
            {
                loader = gdk_pixbuf_loader_new();
                if (loader == IntPtr.Zero) return null;
                var written = gdk_pixbuf_loader_write(loader, bytes, new UIntPtr((uint)bytes.Length), IntPtr.Zero) != 0;
                var closed = gdk_pixbuf_loader_close(loader, IntPtr.Zero) != 0;
                if (!written || !closed) return null;
                var pixbuf = gdk_pixbuf_loader_get_pixbuf(loader);
                if (pixbuf == IntPtr.Zero) return null;
                var w = gdk_pixbuf_get_width(pixbuf); var h = gdk_pixbuf_get_height(pixbuf);
                var stride = gdk_pixbuf_get_rowstride(pixbuf); var channels = gdk_pixbuf_get_n_channels(pixbuf);
                var pixels = gdk_pixbuf_get_pixels(pixbuf);
                if (w <= 0 || h <= 0 || w > 30000 || h > 30000 || pixels == IntPtr.Zero || (channels != 3 && channels != 4)) return null;
                // 大图按步长抽样到长边不超过 2400 像素（与 Windows 宿主同一规则）。
                var step = Math.Max(1, (int)Math.Ceiling(Math.Max(w, h) / 2400.0));
                var ow = w / step; var oh = h / step;
                var bgra = new byte[ow * oh * 4];
                var opaque = true;
                var src = (byte*)pixels;
                for (var y = 0; y < oh; y++)
                {
                    var row = src + (long)y * step * stride;
                    for (var x = 0; x < ow; x++)
                    {
                        var p = row + x * step * channels;
                        var di = (y * ow + x) * 4;
                        bgra[di] = p[2]; bgra[di + 1] = p[1]; bgra[di + 2] = p[0];
                        var a = channels == 4 ? p[3] : (byte)255;
                        bgra[di + 3] = a;
                        if (a != 255) opaque = false;
                    }
                }
                return new ImageBitmap(ow, oh, bgra) { Opaque = opaque };
            }
            catch (DllNotFoundException) { _pixbufUnavailable = true; return null; }
            catch (EntryPointNotFoundException) { _pixbufUnavailable = true; return null; }
            finally
            {
                if (loader != IntPtr.Zero)
                {
                    try { g_object_unref(loader); }
                    catch (DllNotFoundException) { }
                    catch (EntryPointNotFoundException) { }
                }
            }
        }

        // ---------------------------------------------------------------- 文件对话框

        private int _modalDepth;
        private bool _modalCloseRequested;
        private Action<InputEvent> _modalInput;
        private static string _lastDirectory;

        /// <summary>
        /// 打开 / 保存对话框。桌面带有 zenity（GNOME 系）或 kdialog（KDE）时用它弹系统对话框；
        /// 都没有或它启动失败时用内置对话框，所以“打开”“保存”在任何 Linux 桌面上都可用。
        /// 环境变量 VP_FILE_DIALOG=builtin 可强制用内置对话框。
        /// </summary>
        /// <summary>打印：有 CUPS 的 lp 命令就直接送默认打印机；没有时用默认程序打开文件，由用户在查看器里打印。</summary>
        public override string HandOver(string path, bool print)
        {
            if (!HasNativeWindow || string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (print && RunTool("lp", path, true)) return "printed";
            return RunTool("xdg-open", path, false) ? "opened" : null;
        }

        private static bool RunTool(string tool, string argument, bool waitForExit)
        {
            try
            {
                var start = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add(argument);
                using (var process = Process.Start(start))
                {
                    if (process == null) return false;
                    if (!waitForExit) return true;
                    if (!process.WaitForExit(15000)) { try { process.Kill(); } catch (Exception) { } return false; }
                    return process.ExitCode == 0;
                }
            }
            catch (Exception)
            {
                // 命令不存在或无法启动。
                return false;
            }
        }

        public override (string Path, bool Canceled) PickFile(string action, string suggestedPath)
        {
            var spec = new FileDialogSpec(action, suggestedPath);
            if (!HasNativeWindow)
                return (Path.Combine(spec.InitialDirectory ?? string.Empty, spec.SuggestedName ?? string.Empty), spec.SuggestedName == null);
            if (_modalDepth > 0) return (null, true);
            var image = string.Equals(action, "openImage", StringComparison.OrdinalIgnoreCase);
            var extensions = image ? new[] { "png", "jpg", "jpeg", "gif", "bmp" } : spec.IsOpen ? new[] { "pptx", "ppsx", "potx" } : new[] { spec.Extension };
            var directory = spec.InitialDirectory;
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) directory = _lastDirectory;
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) directory = LinuxFileDialog.DefaultDirectory();

            (string Path, bool Canceled) result;
            _modalDepth++;
            _modalCloseRequested = false;
            try
            {
                if (Environment.GetEnvironmentVariable("VP_FILE_DIALOG") == "builtin"
                    || !TrySystemDialog(spec, directory, extensions, image, out result))
                    result = RunBuiltinDialog(spec, directory, extensions, image);
            }
            finally
            {
                _modalDepth--;
                _modalInput = null;
                // 对话框期间的按键 / 鼠标状态不属于页面：回来后从干净状态开始。
                _buttonsDown = 0;
                _lastClickTime = 0;
                _motionPending = false;
                _needsPaint = true;
            }
            if (!result.Canceled && !string.IsNullOrEmpty(result.Path))
            {
                if (!spec.IsOpen && !result.Path.EndsWith("." + spec.Extension, StringComparison.OrdinalIgnoreCase)) result.Path += "." + spec.Extension;
                var dir = Path.GetDirectoryName(result.Path);
                if (!string.IsNullOrEmpty(dir)) _lastDirectory = dir;
            }
            return result;
        }

        /// <summary>对话框开着的时候窗口照常重绘、响应尺寸变化，只是不把输入交给页面。</summary>
        private void PumpWhileModal(int milliseconds)
        {
            DrainEvents();
            if (_closed) return;
            if (_needsPaint || _needsBlit) Paint();
            ApplyCursor();
            if (XPending(_display) == 0) WaitForEvents(milliseconds);
        }

        private bool TrySystemDialog(FileDialogSpec spec, string directory, string[] extensions, bool image, out (string Path, bool Canceled) result)
        {
            result = (null, true);
            var start = new ProcessStartInfo { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            var suggested = Path.Combine(directory, spec.SuggestedName ?? string.Empty);
            if (!suggested.EndsWith("/", StringComparison.Ordinal) && spec.SuggestedName == null) suggested += "/";
            var label = spec.FilterLabel;
            var zenity = FindProgram("zenity");
            var kdialog = zenity == null ? FindProgram("kdialog") : null;
            if (zenity != null)
            {
                start.FileName = zenity;
                start.ArgumentList.Add("--file-selection");
                start.ArgumentList.Add("--title=" + spec.Title);
                start.ArgumentList.Add("--filename=" + suggested);
                if (!spec.IsOpen) { start.ArgumentList.Add("--save"); start.ArgumentList.Add("--confirm-overwrite"); }
                var patterns = new StringBuilder();
                foreach (var ext in extensions) patterns.Append(" *.").Append(ext).Append(" *.").Append(ext.ToUpperInvariant());
                start.ArgumentList.Add("--file-filter=" + label + " |" + patterns);
                start.ArgumentList.Add("--file-filter=所有文件 | *");
            }
            else if (kdialog != null)
            {
                start.FileName = kdialog;
                start.ArgumentList.Add("--title");
                start.ArgumentList.Add(spec.Title);
                start.ArgumentList.Add(spec.IsOpen ? "--getopenfilename" : "--getsavefilename");
                start.ArgumentList.Add(suggested);
                var patterns = new StringBuilder();
                foreach (var ext in extensions) patterns.Append(patterns.Length == 0 ? "*." : " *.").Append(ext);
                start.ArgumentList.Add(label + " (" + patterns + ")");
            }
            else return false;

            Process process;
            try { process = Process.Start(start); }
            catch (Exception) { return false; }
            if (process == null) return false;
            using (process)
            {
                var output = new StringBuilder();
                process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Append(e.Data).Append('\n'); };
                process.ErrorDataReceived += (_, __) => { };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                _modalInput = _ => { };
                while (!process.HasExited && !_closed) PumpWhileModal(30);
                if (_closed) { try { process.Kill(); } catch (Exception) { } return true; }
                process.WaitForExit();
                string picked;
                lock (output) picked = output.ToString().Trim('\n', '\r');
                if (process.ExitCode == 0 && picked.Length > 0) { result = (picked, false); return true; }
                // 退出码 1 是用户取消；其它退出码（连不上显示、缺组件）说明系统对话框没弹出来，改用内置对话框。
                return process.ExitCode == 1;
            }
        }

        private static string FindProgram(string name)
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
            foreach (var dir in path.Split(':'))
            {
                if (dir.Length == 0) continue;
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private (string Path, bool Canceled) RunBuiltinDialog(FileDialogSpec spec, string directory, string[] extensions, bool image)
        {
            var dialog = new LinuxFileDialog(spec.Title, !spec.IsOpen, directory, spec.SuggestedName, extensions,
                spec.FilterLabel)
            {
                Paste = ReadClipboardText,
            };
            var page = FrameSource;
            FrameSource = () =>
            {
                var surface = page != null ? page() : new Surface();
                dialog.Build(surface, new Rect(0, 0, _metrics.Width, _metrics.Height));
                return surface;
            };
            _modalInput = e => { dialog.Handle(e); _needsPaint = true; };
            _needsPaint = true;
            var blink = Environment.TickCount64;
            try
            {
                while (!dialog.Done && !_closed && !_modalCloseRequested)
                {
                    PumpWhileModal(50);
                    var now = Environment.TickCount64;
                    if (now - blink >= 500) { blink = now; dialog.CaretOn = !dialog.CaretOn; _needsPaint = true; }
                }
            }
            finally { FrameSource = page; }
            return dialog.Done && dialog.Result != null ? (dialog.Result, false) : (null, true);
        }

        [DllImport(X11)] private static extern int XSetSelectionOwner(IntPtr display, IntPtr selection, IntPtr owner, IntPtr time);
        [DllImport(X11)] private static extern IntPtr XGetSelectionOwner(IntPtr display, IntPtr selection);
        [DllImport(X11)] private static extern int XConvertSelection(IntPtr display, IntPtr selection, IntPtr target,
            IntPtr property, IntPtr requestor, IntPtr time);
        [DllImport(X11)] private static extern IntPtr XCreateFontCursor(IntPtr display, uint shape);
        [DllImport(X11)] private static extern int XDefineCursor(IntPtr display, IntPtr window, IntPtr cursor);
        [DllImport("libXcursor.so.1")] private static extern IntPtr XcursorLibraryLoadCursor(IntPtr display, string name);

        private const string Pixbuf = "libgdk_pixbuf-2.0.so.0";
        [DllImport(Pixbuf)] private static extern IntPtr gdk_pixbuf_loader_new();
        [DllImport(Pixbuf)] private static extern int gdk_pixbuf_loader_write(IntPtr loader, byte[] data, UIntPtr count, IntPtr error);
        [DllImport(Pixbuf)] private static extern int gdk_pixbuf_loader_close(IntPtr loader, IntPtr error);
        [DllImport(Pixbuf)] private static extern IntPtr gdk_pixbuf_loader_get_pixbuf(IntPtr loader);
        [DllImport(Pixbuf)] private static extern int gdk_pixbuf_get_width(IntPtr pixbuf);
        [DllImport(Pixbuf)] private static extern int gdk_pixbuf_get_height(IntPtr pixbuf);
        [DllImport(Pixbuf)] private static extern int gdk_pixbuf_get_rowstride(IntPtr pixbuf);
        [DllImport(Pixbuf)] private static extern int gdk_pixbuf_get_n_channels(IntPtr pixbuf);
        [DllImport(Pixbuf)] private static extern IntPtr gdk_pixbuf_get_pixels(IntPtr pixbuf);
        [DllImport("libgobject-2.0.so.0")] private static extern void g_object_unref(IntPtr instance);
    }
}
