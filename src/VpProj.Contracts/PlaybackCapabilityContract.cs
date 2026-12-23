using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Contracts
{
    /// <summary>
    /// 播放能力公共接口契约（放映模块对外）。
    ///
    /// 约束：放映模块独立管理放映状态，不直接修改文稿模型结构；启动顺序固定为
    /// “先算窗口方案 → 再进入全屏 → 最后开始计时”，因此两端开始画面与计时零点不随平台漂移。
    /// 平台差异只在平台层出现：主屏认定、全屏实现方式、标题栏按钮位置、快捷键修饰键、数字格式化口径。
    /// </summary>
    public static class PlaybackCapabilityContract
    {
        public const string InterfaceName = "ShowRunner";

        /// <summary>对外指令面（方法名 → 语义），供集成方与核对用例逐项比对。</summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> Surface = new[]
        {
            new KeyValuePair<string, string>("start", "开始放映（起点页 + 屏幕表），返回放映会话"),
            new KeyValuePair<string, string>("next", "前进一页（末页保持，不越界）"),
            new KeyValuePair<string, string>("previous", "后退一页（首页保持；反向立即生效，不受同向连按保护影响）"),
            new KeyValuePair<string, string>("goTo", "跳到指定页"),
            new KeyValuePair<string, string>("pause", "暂停计时与切换推进"),
            new KeyValuePair<string, string>("resume", "恢复计时，暂停期间不计入放映时长"),
            new KeyValuePair<string, string>("stop", "退出放映：计时冻结在退出时刻，窗口恢复"),
            new KeyValuePair<string, string>("tick", "按帧推进切换动画与自动换页"),
            new KeyValuePair<string, string>("triggerAnimation", "进入下一动效；无动效时前进一页"),
            new KeyValuePair<string, string>("finishTransition", "立即结束当前切换"),
            new KeyValuePair<string, string>("skipAnimation", "跳过当前动效并直接呈现完成态"),
            new KeyValuePair<string, string>("handleScreensChanged", "投屏插拔/分辨率变化后重算窗口方案"),
        };

        /// <summary>对文稿模型的只读要求：放映只消费放映视图快照，不回写文稿结构。</summary>
        public static readonly IReadOnlyList<string> ReadOnlyGuarantees = new[]
        {
            "放映启动即对文稿取快照，之后编辑不改变本次放映画面",
            "放映不修改页面、对象、顺序、主题与备注等文稿结构",
            "讲者屏只读页面备注，备注不参与页面内容",
        };

        /// <summary>
        /// 两端必须相同的计时与切换口径：数值相同才能保证“同一操作在两端看到同一进度”。
        /// </summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> SharedConstants = new[]
        {
            new KeyValuePair<string, string>("切换动画总时长", "320 毫秒（不读系统动画速度设置）"),
            new KeyValuePair<string, string>("翻页最短间隔保护", "40 毫秒，且只拦同方向连按"),
            new KeyValuePair<string, string>("控制条自动收起阈值", "1.5 秒无输入"),
            new KeyValuePair<string, string>("单次放映页数上限", "10000 页"),
        };

        /// <summary>允许两端不同的差异点（除此之外逐条指令必须一致）。</summary>
        public static readonly IReadOnlyList<string> AllowedPlatformDifferences = new[]
        {
            "全屏实现方式（Windows 无边框铺满，Linux 向窗口管理器申请全屏、没有窗口管理器时铺满屏幕）",
            "文件对话框外观（Windows 用系统对话框，Linux 用桌面的 zenity / kdialog 或内置对话框）",
            "输入法接入方式（Windows 走 IMM，Linux 走 XIM）",
            "系统提示音（Windows 用系统提示音，Linux 未接入）",
        };

        /// <summary>核对对外指令面是否齐全。</summary>
        public static bool Covers(IEnumerable<string> implementedMembers)
        {
            if (implementedMembers == null) return false;
            var set = new HashSet<string>(implementedMembers, StringComparer.Ordinal);
            return Surface.All(kv => set.Contains(kv.Key));
        }
    }
}