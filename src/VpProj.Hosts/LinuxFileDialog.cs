using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Hosts
{
    /// <summary>
    /// 内置的打开 / 保存对话框：桌面没有可用的系统文件对话框程序时，由窗口层把它画在页面之上。
    /// 只用界面层的绘制指令与输入事件，不依赖任何系统控件，因此在任何 X11 会话里都能用。
    /// 布局：左侧常用位置，右侧当前目录的文件夹与匹配文件，底部文件名与确定 / 取消。
    /// </summary>
    public sealed class LinuxFileDialog
    {
        private const double PanelWidth = 680, PanelHeight = 480, RowHeight = 28, PlacesWidth = 150;

        private readonly string _title;
        private readonly bool _save;
        private readonly string[] _extensions;
        private readonly string _filterLabel;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<(string Label, string Path)> _places = new List<(string, string)>();
        private readonly List<(Rect Area, Action Run, Action DoubleRun)> _targets = new List<(Rect, Action, Action)>();
        private string _directory;
        private string _name;
        private string _message;
        private string _confirmPath;
        private int _selected = -1;
        private double _scroll;
        private double _listHeight = 300;
        private bool _showAll;

        private readonly struct Entry
        {
            public Entry(string name, bool isDirectory) { Name = name; IsDirectory = isDirectory; }
            public string Name { get; }
            public bool IsDirectory { get; }
        }

        public LinuxFileDialog(string title, bool save, string directory, string suggestedName, string[] extensions, string filterLabel)
        {
            _title = title ?? (save ? "保存" : "打开");
            _save = save;
            _extensions = extensions ?? new string[0];
            _filterLabel = filterLabel ?? "文件";
            _name = suggestedName ?? string.Empty;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            AddPlace("主目录", home);
            AddPlace("桌面", FirstExisting(Path.Combine(home, "Desktop"), Path.Combine(home, "桌面")));
            AddPlace("文档", FirstExisting(Path.Combine(home, "Documents"), Path.Combine(home, "文档")));
            AddPlace("下载", FirstExisting(Path.Combine(home, "Downloads"), Path.Combine(home, "下载")));
            AddPlace("图片", FirstExisting(Path.Combine(home, "Pictures"), Path.Combine(home, "图片")));
            AddPlace("计算机", "/");
            Navigate(string.IsNullOrEmpty(directory) ? DefaultDirectory() : directory);
        }

        /// <summary>选定的完整路径（取消时为 null）。</summary>
        public string Result { get; private set; }

        /// <summary>对话框是否已结束（确定或取消）。</summary>
        public bool Done { get; private set; }

        /// <summary>文件名输入框的光标当前是否显示（由窗口层按 0.5 秒翻转）。</summary>
        public bool CaretOn { get; set; } = true;

        /// <summary>取系统剪贴板文字（Ctrl+V 粘贴路径用）。</summary>
        public Func<string> Paste { get; set; }

        public string CurrentDirectory => _directory;

        public string FileName => _name;

        public IReadOnlyList<string> VisibleNames => _entries.Select(e => e.Name).ToList();

        public string Message => _message;

        public static string DefaultDirectory()
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var documents = FirstExisting(Path.Combine(home, "Documents"), Path.Combine(home, "文档"));
            if (documents != null) return documents;
            return string.IsNullOrEmpty(home) || !Directory.Exists(home) ? "/" : home;
        }

        private static string FirstExisting(params string[] candidates)
        {
            foreach (var c in candidates) if (!string.IsNullOrEmpty(c) && Directory.Exists(c)) return c;
            return null;
        }

        private void AddPlace(string label, string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            if (_places.Any(p => p.Path == path)) return;
            _places.Add((label, path));
        }

        /// <summary>进入目录并读出其中的文件夹与匹配文件；读不了（无权限、已删除）时留在原处并给出原因。</summary>
        public bool Navigate(string directory)
        {
            try
            {
                var full = Path.GetFullPath(string.IsNullOrEmpty(directory) ? "/" : directory);
                var list = new List<Entry>();
                foreach (var d in Directory.GetDirectories(full))
                {
                    var n = Path.GetFileName(d);
                    if (!string.IsNullOrEmpty(n) && !n.StartsWith(".", StringComparison.Ordinal)) list.Add(new Entry(n, true));
                }
                foreach (var f in Directory.GetFiles(full))
                {
                    var n = Path.GetFileName(f);
                    if (string.IsNullOrEmpty(n) || n.StartsWith(".", StringComparison.Ordinal)) continue;
                    if (_showAll || Matches(n)) list.Add(new Entry(n, false));
                }
                list.Sort((a, b) => a.IsDirectory != b.IsDirectory
                    ? (a.IsDirectory ? -1 : 1)
                    : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                _entries.Clear();
                _entries.AddRange(list);
                _directory = full;
                _selected = -1;
                _scroll = 0;
                _message = null;
                _confirmPath = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
                                       || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                _message = "无法打开该文件夹：" + ex.Message;
                if (_directory == null) { _directory = "/"; _entries.Clear(); }
                return false;
            }
        }

        private bool Matches(string name)
        {
            if (_extensions.Length == 0) return true;
            foreach (var ext in _extensions)
                if (name.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---------------------------------------------------------------- 绘制

        public void Build(Surface surface, Rect window)
        {
            _targets.Clear();
            var ink = Tokens.Parse(Tokens.TextPrimary);
            var muted = Tokens.Parse(Tokens.TextCaption);
            var border = Tokens.Parse(Tokens.Border);
            var brand = Tokens.Parse(Tokens.Action);
            var white = Tokens.Parse(Tokens.Surface);

            surface.Fill(window, Argb.WithAlpha(Tokens.Parse("#000000"), 0.35));
            var w = Math.Min(PanelWidth, window.W - 24); var h = Math.Min(PanelHeight, window.H - 24);
            var panel = new Rect(window.X + (window.W - w) / 2, window.Y + (window.H - h) / 2, w, h);
            surface.Fill(panel, white, Tokens.RadiusDialog);
            surface.Stroke(panel, border, 1, Tokens.RadiusDialog);
            surface.Label(_title, new Rect(panel.X + 20, panel.Y + 10, panel.W - 40, 32), TextStyle.DialogTitle);

            // 路径行：上一级 + 当前目录
            var pathRow = new Rect(panel.X + 20, panel.Y + 48, panel.W - 40, 30);
            var up = new Rect(pathRow.X, pathRow.Y, 30, 30);
            surface.Fill(up, Tokens.Parse(Tokens.HoverNeutral), Tokens.RadiusButton);
            surface.Icon("arrow-up", new Rect(up.X + 7, up.Y + 7, 16, 16), ink);
            Target(up, GoUp);
            var pathBox = new Rect(up.Right + 8, pathRow.Y, pathRow.W - 38, 30);
            surface.Fill(pathBox, Tokens.Parse(Tokens.Workspace), Tokens.RadiusInput);
            surface.Label(TailFit(_directory, TextStyle.Body, pathBox.W - 20), new Rect(pathBox.X + 10, pathBox.Y, pathBox.W - 20, 30), TextStyle.Body);

            // 左侧常用位置
            var top = pathRow.Bottom + 10;
            var bottomArea = 96.0;
            var listHeight = Math.Max(RowHeight * 3, panel.Bottom - bottomArea - top);
            _listHeight = listHeight;
            var y = top;
            foreach (var place in _places)
            {
                var row = new Rect(panel.X + 20, y, PlacesWidth - 10, RowHeight);
                if (place.Path == _directory) surface.Fill(row, Tokens.Parse(Tokens.BrandTint), Tokens.RadiusButton);
                surface.Label(place.Label, new Rect(row.X + 10, row.Y, row.W - 14, row.H), TextStyle.Body);
                var target = place.Path;
                Target(row, () => Navigate(target));
                y += RowHeight;
                if (y + RowHeight > top + listHeight) break;
            }

            // 右侧文件列表
            var list = new Rect(panel.X + 20 + PlacesWidth, top, panel.W - 40 - PlacesWidth, listHeight);
            surface.Stroke(list, border, 1, Tokens.RadiusInput);
            var maxScroll = Math.Max(0, _entries.Count * RowHeight - (list.H - 4));
            _scroll = Math.Max(0, Math.Min(maxScroll, _scroll));
            surface.ClipPush(new Rect(list.X + 1, list.Y + 1, list.W - 2, list.H - 2));
            for (var i = 0; i < _entries.Count; i++)
            {
                var row = new Rect(list.X + 2, list.Y + 2 + i * RowHeight - _scroll, list.W - 4, RowHeight);
                if (row.Bottom < list.Y || row.Y > list.Bottom) continue;
                var entry = _entries[i];
                if (i == _selected) surface.Fill(row, Tokens.Parse(Tokens.BrandTint), Tokens.RadiusTag);
                surface.Icon(entry.IsDirectory ? "folder-open" : (_extensions.Contains("png") ? "image" : "presentation"),
                    new Rect(row.X + 8, row.Y + 6, 16, 16), entry.IsDirectory ? brand : muted);
                surface.Label(entry.Name, new Rect(row.X + 32, row.Y, row.W - 40, row.H), TextStyle.Body);
            }
            if (_entries.Count == 0)
                surface.Label(_message ?? "此文件夹中没有" + (_showAll ? "文件" : _filterLabel), new Rect(list.X + 16, list.Y + 12, list.W - 32, 24), TextStyle.Secondary);
            surface.ClipPop();
            if (maxScroll > 0)
            {
                var thumbH = Math.Max(24, list.H * list.H / (_entries.Count * RowHeight));
                var thumbY = list.Y + 2 + (list.H - 4 - thumbH) * (_scroll / maxScroll);
                surface.Fill(new Rect(list.Right - 7, thumbY, 4, thumbH), Tokens.Parse(Tokens.StatusGray), 2);
            }
            Target(list, () =>
            {
                var index = RowAt(list, _lastY);
                if (index >= 0) Select(index);
            }, () =>
            {
                var index = RowAt(list, _lastY);
                if (index >= 0) Activate(index);
            });

            // 底部：文件名 + 过滤切换 + 按钮
            var nameY = list.Bottom + 12;
            surface.Label("文件名", new Rect(panel.X + 20, nameY, 52, 30), TextStyle.Body);
            var field = new Rect(panel.X + 76, nameY, panel.W - 96, 30);
            surface.Fill(field, white, Tokens.RadiusInput);
            surface.Stroke(field, brand, 1, Tokens.RadiusInput);
            var shown = TailFit(_name, TextStyle.Body, field.W - 22);
            surface.Label(shown, new Rect(field.X + 10, field.Y, field.W - 20, 30), TextStyle.Body);
            if (CaretOn)
                surface.Fill(new Rect(field.X + 10 + TextMeasure.Width(shown, TextStyle.Body) + 1, field.Y + 7, 1, 16), ink);

            var buttonY = nameY + 40;
            var toggle = new Rect(panel.X + 20, buttonY, 210, 30);
            var box = new Rect(toggle.X, toggle.Y + 7, 16, 16);
            surface.Fill(box, _showAll ? brand : white, 3);
            surface.Stroke(box, _showAll ? brand : Tokens.Parse(Tokens.StatusGray), 1, 3);
            if (_showAll) surface.Icon("check", new Rect(box.X + 2, box.Y + 2, 12, 12), white);
            surface.Label("显示所有文件", new Rect(box.Right + 8, toggle.Y, toggle.W - 24, 30), TextStyle.Body);
            Target(toggle, () => { _showAll = !_showAll; Navigate(_directory); });

            var cancel = new Rect(panel.Right - 20 - 88, buttonY, 88, 32);
            var ok = new Rect(cancel.X - 10 - 88, buttonY, 88, 32);
            if (_confirmPath != null)
            {
                surface.Label("“" + Path.GetFileName(_confirmPath) + "”已存在，要替换它吗？",
                    new Rect(toggle.Right + 4, buttonY, ok.X - toggle.Right - 12, 32), TextStyle.Body.WithColor(Tokens.Parse(Tokens.StatusRed)));
            }
            else if (_message != null && _entries.Count > 0)
            {
                surface.Label(_message, new Rect(toggle.Right + 4, buttonY, ok.X - toggle.Right - 12, 32),
                    TextStyle.Body.WithColor(Tokens.Parse(Tokens.StatusRed)));
            }
            surface.Fill(ok, brand, Tokens.RadiusButton);
            surface.Label(_confirmPath != null ? "替换" : _save ? "保存" : "打开", ok, TextStyle.Body.WithColor(white), TextAlign.Center);
            Target(ok, Accept);
            surface.Fill(cancel, white, Tokens.RadiusButton);
            surface.Stroke(cancel, border, 1, Tokens.RadiusButton);
            surface.Label("取消", cancel, TextStyle.Body, TextAlign.Center);
            Target(cancel, Cancel);
        }

        private double _lastY;

        private void Target(Rect area, Action run, Action doubleRun = null) => _targets.Add((area, run, doubleRun));

        private int RowAt(Rect list, double y)
        {
            var index = (int)Math.Floor((y - list.Y - 2 + _scroll) / RowHeight);
            return index >= 0 && index < _entries.Count ? index : -1;
        }

        /// <summary>过长的路径 / 文件名只显示末尾（正在输入的那一端）。</summary>
        private static string TailFit(string text, TextStyle style, double width)
        {
            if (string.IsNullOrEmpty(text) || TextMeasure.Width(text, style) <= width) return text ?? string.Empty;
            var start = 1;
            while (start < text.Length && TextMeasure.Width("…" + text.Substring(start), style) > width) start++;
            return "…" + text.Substring(start);
        }

        // ---------------------------------------------------------------- 输入

        public void Handle(InputEvent e)
        {
            if (Done || e == null) return;
            switch (e.Kind)
            {
                case InputEventKind.PointerDown:
                    if (e.Button != 0) return;
                    _lastY = e.Y;
                    for (var i = _targets.Count - 1; i >= 0; i--)
                    {
                        var t = _targets[i];
                        if (e.X < t.Area.X || e.X >= t.Area.Right || e.Y < t.Area.Y || e.Y >= t.Area.Bottom) continue;
                        if (e.IsDoubleClick && t.DoubleRun != null) t.DoubleRun();
                        else t.Run?.Invoke();
                        return;
                    }
                    return;
                case InputEventKind.Scroll:
                    _scroll -= e.DeltaY / 360.0 * RowHeight * 3;
                    return;
                case InputEventKind.Key:
                    HandleKey(e);
                    return;
            }
        }

        private void HandleKey(InputEvent e)
        {
            var key = e.Key ?? string.Empty;
            if (e.PrimaryModifier)
            {
                if (key == "v" && Paste != null)
                {
                    var text = (Paste() ?? string.Empty).Replace("\r", string.Empty);
                    var line = text.Split('\n')[0].Trim();
                    if (line.Length > 0) { _name += line; _confirmPath = null; }
                }
                return;
            }
            switch (key)
            {
                case "Escape":
                    if (_confirmPath != null) { _confirmPath = null; return; }
                    Cancel();
                    return;
                case "Enter": Accept(); return;
                case "Backspace":
                    if (_name.Length > 0)
                    {
                        var cut = _name.Length > 1 && char.IsLowSurrogate(_name[_name.Length - 1]) ? 2 : 1;
                        _name = _name.Substring(0, _name.Length - cut);
                    }
                    // 文件名已空时退格不做任何事：按住退格清空文件名不应该顺带跳到上级目录。
                    _confirmPath = null;
                    return;
                case "ArrowDown": Select(Math.Min(_entries.Count - 1, _selected + 1)); return;
                case "ArrowUp": Select(Math.Max(0, _selected - 1)); return;
                case "PageDown": Select(Math.Min(_entries.Count - 1, _selected + 8)); return;
                case "PageUp": Select(Math.Max(0, _selected - 8)); return;
                case "Home": Select(0); return;
                case "End": Select(_entries.Count - 1); return;
            }
            // 其余的具名键（方向键、功能键等）不是文字。
            if (key.Length == 0 || key.Length > 2) return;
            if (key.Length == 2 && !char.IsHighSurrogate(key[0])) return;
            if (char.IsControl(key[0])) return;
            _name += key;
            _confirmPath = null;
            _message = null;
        }

        private void Select(int index)
        {
            if (index < 0 || index >= _entries.Count) return;
            _selected = index;
            _confirmPath = null;
            var entry = _entries[index];
            if (!entry.IsDirectory) _name = entry.Name;
            // 让选中行留在可见范围内。
            var top = index * RowHeight; var visible = Math.Max(RowHeight, _listHeight - 4);
            if (top < _scroll) _scroll = top;
            else if (top + RowHeight > _scroll + visible) _scroll = top + RowHeight - visible;
        }

        private void Activate(int index)
        {
            if (index < 0 || index >= _entries.Count) return;
            var entry = _entries[index];
            if (entry.IsDirectory) { Navigate(Path.Combine(_directory, entry.Name)); return; }
            _name = entry.Name;
            Accept();
        }

        private void GoUp()
        {
            var parent = Path.GetDirectoryName(_directory.TrimEnd('/'));
            Navigate(string.IsNullOrEmpty(parent) ? "/" : parent);
        }

        private void Cancel()
        {
            Result = null;
            Done = true;
        }

        /// <summary>
        /// 确定：文件名框里可以是文件名、相对路径或完整路径（支持 ~）。指向文件夹就进入；
        /// 打开时文件必须存在；保存时自动补 .pptx，已有同名文件先问是否替换。
        /// </summary>
        public void Accept()
        {
            var text = (_name ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                // 没填文件名但选中了文件夹：进入它。
                if (_selected >= 0 && _selected < _entries.Count && _entries[_selected].IsDirectory)
                    Navigate(Path.Combine(_directory, _entries[_selected].Name));
                else _message = _save ? "请输入文件名" : "请选择一个文件";
                return;
            }
            if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal))
                text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text.Substring(1);
            string path;
            try { path = Path.GetFullPath(Path.Combine(_directory, text)); }
            catch (Exception) { _message = "文件名无效"; return; }
            if (Directory.Exists(path))
            {
                if (Navigate(path)) _name = string.Empty;
                return;
            }
            if (!_save)
            {
                if (!File.Exists(path)) { _message = "找不到文件：" + Path.GetFileName(path); return; }
                Result = path;
                Done = true;
                return;
            }
            if (_extensions.Length > 0 && !Matches(path)) path += "." + _extensions[0];
            var parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) { _message = "文件夹不存在：" + parent; return; }
            if (File.Exists(path) && _confirmPath != path)
            {
                _confirmPath = path;
                return;
            }
            Result = path;
            Done = true;
        }
    }
}
