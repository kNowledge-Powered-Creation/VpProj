using System;
using System.Collections.Generic;

namespace VpProj.Contracts
{
    /// <summary>
    /// 编辑能力公共接口契约（编辑模块对外，界面层与协作方只经由此面操作文稿）。
    ///
    /// 约束：编辑模块仅通过这些接口对外提供服务，内部平台差异隔离；
    /// 撤销合并窗口、文件名与扩展名判定、覆盖保存的替换方式、包内条目与属性排序/格式化四类差异
    /// 均收在模块内部，不改变本契约的成员签名与失败语义。
    /// </summary>
    public static class EditingCapabilityContract
    {
        /// <summary>接口名（与实现方 ISlideEditor 一一对应）。</summary>
        public const string InterfaceName = "ISlideEditor";

        /// <summary>创建入口：界面层只拿到接口，不依赖实现类型。</summary>
        public const string FactorySignature = "ISlideEditor SlideEditorFactory.Create(IPresentationStore store)";

        /// <summary>指令面：方法签名（与实现方逐字一致）。</summary>
        public static readonly IReadOnlyList<string> Members = new[]
        {
            "edit:deck",
            "edit:addSlide",
            "edit:deleteSlide",
            "edit:moveSlide",
            "edit:duplicateSlide",
            "edit:setText",
            "edit:insertObject",
            "edit:insertPicture",
            "edit:setObjectStyle",
            "edit:deleteObject",
            "edit:applyLayout",
            "edit:applyTheme",
            "edit:applyPageSetup",
            "edit:setTransition",
            "edit:setNotes",
            "edit:find",
            "edit:replaceAll",
            "edit:undo",
            "edit:redo",
            "edit:open",
            "edit:save",
        };

        /// <summary>
        /// 平台差异不得外溢的检查点：接口与数据结构中不得出现平台专属类型名，
        /// 编辑结果中的提示语、失败码、版本号、页面顺序与占位符变更列表在两端取同一套口径。
        /// </summary>
        public static readonly IReadOnlyList<string> PlatformNeutralRequirements = new[]
        {
            "公共接口成员与参数类型不含平台专属窗口/文件对话框类型",
            "失败以失败码与面向用户的提示语返回，同一操作在两端给同一失败码",
            "页面顺序、版本号、占位符变更列表在两端取同一组数值",
            "演讲者备注为空字符串表示清除，超出单页上限时直接拒绝而不是静默截断",
        };

        /// <summary>核对实现方是否覆盖全部指令（方法名集合一致）。</summary>
        public static bool Covers(IEnumerable<string> implementedMembers)
        {
            if (implementedMembers == null) return false;
            var set = new HashSet<string>(implementedMembers, StringComparer.Ordinal);
            return set.SetEquals(Members);
        }
    }
}