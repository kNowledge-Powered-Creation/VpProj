using System;
using System.Collections.Generic;
using VpProj.Edit.Model;

namespace VpProj.Edit.Session
{
    /// <summary>
    /// 版式切换的占位符对账。规则来自编辑基线：只重排占位符，普通对象（形状/图片/文本框）位置与内容不变；
    /// 目标版式无对应占位符时内容转普通文本框，不丢文本；目标版式需要但旧版式没有时按新版式插入空占位符。
    /// </summary>
    public static class PlaceholderReconciler
    {
        public static IReadOnlyList<PlaceholderChange> Apply(
            Slide slide, SlideLayoutKind layout, IReadOnlyList<PlaceholderCapability> targetPlaceholders, string layoutPartName,
            SlideSize? size = null)
        {
            var changes = new List<PlaceholderChange>(4);
            var previous = slide.Layout;
            slide.Layout = layout;
            slide.LayoutPartName = layoutPartName;

            var remaining = new List<PlaceholderCapability>(targetPlaceholders);
            var materialize = new List<(int Index, SlideObject Object)>();

            for (var i = 0; i < slide.Objects.Count; i++)
            {
                var obj = slide.Objects[i];
                if (obj.Kind != SlideObjectKind.Placeholder) continue;

                var match = remaining.IndexOf(obj.Placeholder);
                if (match >= 0)
                {
                    remaining.RemoveAt(match);
                    obj.Bounds = DefaultBounds(layout, obj.Placeholder, size);
                    changes.Add(new PlaceholderChange
                    {
                        ObjectId = obj.Id,
                        From = obj.Placeholder,
                        To = obj.Placeholder,
                        Outcome = PlaceholderReconcile.Reused,
                    });
                    continue;
                }

                materialize.Add((i, obj));
            }

            // 无对应占位符：有内容则转普通文本框（原位保留），无内容则移除。
            foreach (var (_, obj) in materialize)
            {
                if (obj.PlainText.Length == 0)
                {
                    slide.Objects.Remove(obj);
                    changes.Add(new PlaceholderChange
                    {
                        ObjectId = obj.Id,
                        From = obj.Placeholder,
                        To = PlaceholderCapability.None,
                        Outcome = previous == SlideLayoutKind.Blank ? PlaceholderReconcile.Removed : PlaceholderReconcile.Removed,
                    });
                    continue;
                }

                obj.Kind = SlideObjectKind.TextBox;
                changes.Add(new PlaceholderChange
                {
                    ObjectId = obj.Id,
                    From = obj.Placeholder,
                    To = PlaceholderCapability.None,
                    Outcome = PlaceholderReconcile.MaterializedAsTextBox,
                });
                obj.Placeholder = PlaceholderCapability.None;
            }

            // 新版式需要、旧版式没有：按版式插入空占位符。
            foreach (var ph in remaining)
            {
                var inserted = new SlideObject(Guid.NewGuid(), SlideObjectKind.Placeholder)
                {
                    Placeholder = ph,
                    Bounds = DefaultBounds(layout, ph, size),
                };
                slide.Objects.Add(inserted);
                changes.Add(new PlaceholderChange
                {
                    ObjectId = inserted.Id,
                    From = PlaceholderCapability.None,
                    To = ph,
                    Outcome = PlaceholderReconcile.Inserted,
                });
            }

            return changes;
        }

        /// <summary>占位符默认位置按幻灯片大小折算：版式以 16:9（12192000×6858000）为基准，其他尺寸按宽、高比例伸缩。</summary>
        public static SlideRect DefaultBounds(SlideLayoutKind layout, PlaceholderCapability ph, SlideSize? size)
        {
            var b = DefaultBounds(layout, ph);
            if (size == null || size.Value.Cx <= 0 || size.Value.Cy <= 0
                || (size.Value.Cx == SlideDeck.DefaultSlideCx && size.Value.Cy == SlideDeck.DefaultSlideCy)) return b;
            var sx = (double)size.Value.Cx / SlideDeck.DefaultSlideCx;
            var sy = (double)size.Value.Cy / SlideDeck.DefaultSlideCy;
            return new SlideRect((long)Math.Round(b.X * sx), (long)Math.Round(b.Y * sy), (long)Math.Round(b.Cx * sx), (long)Math.Round(b.Cy * sy));
        }

        /// <summary>占位符在版式中的默认位置（与版式部件中的 xfrm 一致）。</summary>
        public static SlideRect DefaultBounds(SlideLayoutKind layout, PlaceholderCapability ph) => ph switch
        {
            PlaceholderCapability.SubTitle => new SlideRect(1524000, 3429000, 9144000, 1655762),
            PlaceholderCapability.Title => layout == SlideLayoutKind.TitleLayout
                ? new SlideRect(1524000, 1739900, 9144000, 1470025)
                : new SlideRect(838200, 365125, 10515600, 1325563),
            _ => new SlideRect(838200, 1825625, 10515600, 4351338),
        };
    }
}