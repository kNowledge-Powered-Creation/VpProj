using System;
using System.Collections.Generic;

namespace VpProj.Ui.Design
{
    /// <summary>
    /// 图标按钮的统一登记表：编辑器、设置窗格、状态栏上的纯图标操作都从这里取
    /// 图标名、无障碍名称与悬浮提示，避免出现“有图标无名称”或同组图标尺寸不一。
    /// </summary>
    public static class IconCatalog
    {
        public sealed class Entry
        {
            public Entry(string id, string icon, string accessibleName, string toolTip, int size)
            {
                Id = id; Icon = icon; AccessibleName = accessibleName; ToolTip = toolTip; Size = size;
            }

            public string Id { get; }
            public string Icon { get; }
            public string AccessibleName { get; }
            public string ToolTip { get; }
            /// <summary>图标尺寸（14—20px）：紧凑操作用 14—16，常规用 16—18。</summary>
            public int Size { get; }
        }

        private static readonly Entry[] Entries =
        {
            new Entry("window.close", "x", "关闭窗口", "关闭", 16),
            new Entry("window.minimize", "minus", "最小化窗口", "最小化", 16),
            new Entry("window.maximize", "maximize-2", "最大化窗口", "最大化", 16),
            new Entry("slide.new", "plus", "新建幻灯片", "新建幻灯片", 16),
            new Entry("edit.undo", "undo-2", "撤销", "撤销", 16),
            new Entry("edit.redo", "redo-2", "恢复", "恢复", 16),
            new Entry("file.open", "folder-open", "打开演示文稿", "打开", 18),
            new Entry("file.save", "save", "保存演示文稿", "保存", 18),
            new Entry("insert.text", "type", "插入文本框", "文本框", 18),
            new Entry("insert.rect", "square", "插入矩形", "矩形", 18),
            new Entry("insert.ellipse", "circle", "插入椭圆", "椭圆", 18),
            new Entry("layout.open", "layout-template", "选择版式", "版式", 18),
            new Entry("theme.open", "palette", "主题颜色与字体", "主题", 18),
            new Entry("present.start", "play", "从头开始放映", "从头放映", 18),
            new Entry("present.here", "monitor", "从当前页放映", "从当前放映", 18),
            new Entry("object.delete", "trash-2", "删除所选对象", "删除", 18),
            new Entry("pane.dropdown", "chevron-down", "展开选项", "展开", 16),
            new Entry("picker.checked", "check", "已选中", "已选中", 14),
            new Entry("pane.next", "chevron-right", "下一页", "下一页", 16),
            new Entry("edit.copy", "copy", "复制所选对象", "复制", 18),
            new Entry("edit.paste", "clipboard", "粘贴到当前页", "粘贴", 18),
            new Entry("picture.placeholder", "image", "图片", "图片", 20),
        };

        private static readonly Dictionary<string, Entry> Map = BuildMap();

        private static Dictionary<string, Entry> BuildMap()
        {
            var map = new Dictionary<string, Entry>(Entries.Length, StringComparer.Ordinal);
            foreach (var e in Entries) map[e.Id] = e;
            return map;
        }

        public static IReadOnlyList<Entry> All => Entries;

        public static Entry Get(string id)
        {
            if (!Map.TryGetValue(id, out var e)) throw new ArgumentException("未登记的图标操作：" + id, nameof(id));
            return e;
        }

        /// <summary>标题栏按钮（按平台排列顺序给出），供编辑器标题栏直接取用。</summary>
        public static IReadOnlyList<Entry> TitleBarButtons(PlatformKind platform) => platform == PlatformKind.MacOS
            ? new[] { Get("window.close"), Get("window.minimize"), Get("window.maximize") }
            : new[] { Get("window.maximize"), Get("window.minimize"), Get("window.close") };

        /// <summary>尺寸档位落在规范区间内：常规 16—20，紧凑 14—16。</summary>
        public static bool IsValidSize(int size) => (size >= 16 && size <= 20) || (size >= 14 && size <= 16);
    }
}