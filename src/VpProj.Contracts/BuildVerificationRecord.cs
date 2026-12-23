using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VpProj.Contracts
{
    /// <summary>缺陷严重度（决定修复顺序：高 → 中 → 低）。</summary>
    public enum DefectSeverity
    {
        High = 3,
        Medium = 2,
        Low = 1,
    }

    /// <summary>缺陷修正状态。</summary>
    public enum DefectState
    {
        /// <summary>已登记，模块尚未回馈。</summary>
        Open = 0,
        /// <summary>模块已修正，等待复验。</summary>
        Fixed = 1,
        /// <summary>修正后复验通过。</summary>
        Verified = 2,
        /// <summary>经核为非缺陷（口径误判），保留记录。</summary>
        NotReproduced = 3,
    }

    /// <summary>一条缺陷：按模块归属回馈，模块报告修复状态，复验通过后闭环。</summary>
    public sealed class DefectEntry
    {
        public DefectEntry(string id, string moduleId, string summary, DefectSeverity severity,
            string impact = null, string fix = null, string evidence = null, DefectState state = DefectState.Open)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            ModuleId = moduleId ?? throw new ArgumentNullException(nameof(moduleId));
            Summary = summary ?? string.Empty;
            Severity = severity;
            Impact = impact ?? string.Empty;
            Fix = fix ?? string.Empty;
            Evidence = evidence ?? string.Empty;
            State = state;
        }

        public string Id { get; }
        public string ModuleId { get; }
        public string Summary { get; }
        public DefectSeverity Severity { get; }
        public string Impact { get; }
        public string Fix { get; }
        public string Evidence { get; }
        public DefectState State { get; internal set; }

        /// <summary>是否闭环（复验通过或判定非缺陷）。</summary>
        public bool Closed => State == DefectState.Verified || State == DefectState.NotReproduced;

        internal void MarkFixed() { if (State == DefectState.Open) State = DefectState.Fixed; }
        internal void MarkVerified() => State = DefectState.Verified;
    }

    /// <summary>一次验证的构建结果（逐目标）。</summary>
    public sealed class BuildOutcome
    {
        public BuildOutcome(string runtimeIdentifier, bool succeeded, string package, string note = null)
        {
            RuntimeIdentifier = runtimeIdentifier ?? throw new ArgumentNullException(nameof(runtimeIdentifier));
            Succeeded = succeeded;
            Package = package ?? string.Empty;
            Note = note ?? string.Empty;
        }

        public string RuntimeIdentifier { get; }
        public bool Succeeded { get; }
        public string Package { get; }
        public string Note { get; }
    }

    /// <summary>本次验证未覆盖的项：必须写明原因与补齐方式，不允许静默略过。</summary>
    public sealed class UncoveredItem
    {
        public UncoveredItem(string item, string reason, string remedy)
        {
            Item = item ?? throw new ArgumentNullException(nameof(item));
            Reason = reason ?? string.Empty;
            Remedy = remedy ?? string.Empty;
        }

        public string Item { get; }
        public string Reason { get; }
        public string Remedy { get; }
    }

    /// <summary>
    /// 验证反馈契约：验证方（在指定 Windows 环境执行构建与运行验证的一方）向构建方与各模块回馈
    /// 一份记录，包含环境信息、逐目标构建结果、按模块归属的缺陷清单与未覆盖项。
    ///
    /// 约束：
    /// 1. 缺陷必须带模块归属，模块据此修正并回馈状态；未闭环的缺陷不得宣告验证通过。
    /// 2. 未覆盖项必须写明原因与补齐方式，记录不得把未执行项写成通过。
    /// 3. 记录序列化后重新读取必须得到逐项相同的结论（可作为交付附件长期归档）。
    /// </summary>
    public sealed class BuildVerificationRecord
    {
        private readonly List<DefectEntry> _defects = new List<DefectEntry>();
        private readonly List<BuildOutcome> _builds = new List<BuildOutcome>();
        private readonly List<UncoveredItem> _uncovered = new List<UncoveredItem>();

        public BuildVerificationRecord(string environment, string operatorName, string verifiedVersion)
        {
            Environment = environment ?? throw new ArgumentNullException(nameof(environment));
            OperatorName = operatorName ?? string.Empty;
            VerifiedVersion = verifiedVersion ?? throw new ArgumentNullException(nameof(verifiedVersion));
        }

        /// <summary>验证环境（操作系统、运行时、工具链、是否图形会话、指定主机地址等）。</summary>
        public string Environment { get; }

        /// <summary>执行者/账号标签。</summary>
        public string OperatorName { get; }

        /// <summary>被验证的产物版本。</summary>
        public string VerifiedVersion { get; }

        public IReadOnlyList<BuildOutcome> Builds => _builds;
        public IReadOnlyList<DefectEntry> Defects => _defects;
        public IReadOnlyList<UncoveredItem> Uncovered => _uncovered;

        public BuildVerificationRecord Built(string runtimeIdentifier, bool succeeded, string package, string note = null)
        {
            _builds.Add(new BuildOutcome(runtimeIdentifier, succeeded, package, note));
            return this;
        }

        public BuildVerificationRecord Found(string id, string moduleId, string summary, DefectSeverity severity,
            string impact = null, string fix = null, string evidence = null, bool verified = false)
        {
            var entry = new DefectEntry(id, moduleId, summary, severity, impact, fix, evidence,
                verified ? DefectState.Verified : DefectState.Open);
            _defects.Add(entry);
            return this;
        }

        public BuildVerificationRecord Missed(string item, string reason, string remedy)
        {
            _uncovered.Add(new UncoveredItem(item, reason, remedy));
            return this;
        }

        /// <summary>模块报告修复完成（等待复验）。</summary>
        public void ReportFixed(string defectId)
        {
            var entry = Find(defectId);
            if (entry == null) throw new ArgumentException("未登记的缺陷：" + defectId, nameof(defectId));
            entry.MarkFixed();
        }

        /// <summary>复验通过，缺陷闭环。</summary>
        public void Verify(string defectId)
        {
            var entry = Find(defectId);
            if (entry == null) throw new ArgumentException("未登记的缺陷：" + defectId, nameof(defectId));
            entry.MarkVerified();
        }

        public DefectEntry Find(string defectId) =>
            _defects.FirstOrDefault(d => string.Equals(d.Id, defectId, StringComparison.Ordinal));

        /// <summary>按模块归属汇总未闭环缺陷。</summary>
        public IReadOnlyDictionary<string, int> OpenByModule() =>
            _defects.Where(d => !d.Closed)
                .GroupBy(d => d.ModuleId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        /// <summary>验证是否通过：所有目标构建成功、缺陷全部闭环、未覆盖项为空。</summary>
        public bool Passed =>
            _builds.Count > 0 && _builds.All(b => b.Succeeded) && _defects.All(d => d.Closed) && _uncovered.Count == 0;

        /// <summary>未通过时的原因（面向执行者，逐条列出）。</summary>
        public IReadOnlyList<string> Why()
        {
            var reasons = new List<string>();
            if (_builds.Count == 0) reasons.Add("没有任何构建结果");
            foreach (var b in _builds.Where(b => !b.Succeeded)) reasons.Add("目标未构建成功：" + b.RuntimeIdentifier);
            foreach (var d in _defects.Where(d => !d.Closed)) reasons.Add("缺陷未闭环：" + d.Id + "（" + d.ModuleId + "）");
            foreach (var u in _uncovered) reasons.Add("验证项未覆盖：" + u.Item);
            return reasons;
        }

        /// <summary>
        /// 归档为文本：固定字段顺序、固定换行，同一记录两次序列化逐字节一致。
        /// 缺陷按严重度（高→中→低）排序，同级按登记顺序。
        /// </summary>
        public string ToArchive()
        {
            var sb = new StringBuilder(4096);
            sb.Append("验证记录版本：").Append(VerifiedVersion).Append('\n');
            sb.Append("验证环境：").Append(Environment).Append('\n');
            sb.Append("执行者：").Append(OperatorName).Append('\n');
            sb.Append("构建结果：").Append('\n');
            foreach (var b in _builds)
                sb.Append("  ").Append(b.RuntimeIdentifier).Append(" → ")
                  .Append(b.Succeeded ? "成功" : "失败")
                  .Append(" | ").Append(b.Package).Append(" | ").Append(b.Note).Append('\n');
            sb.Append("缺陷清单：").Append(_defects.Count).Append(" 项").Append('\n');
            foreach (var d in _defects.OrderByDescending(x => (int)x.Severity))
            {
                sb.Append("  ").Append(d.Id).Append(" | ").Append(ModuleLabel(d.ModuleId))
                  .Append(" | ").Append(SeverityLabel(d.Severity))
                  .Append(" | ").Append(StateLabel(d.State))
                  .Append(" | ").Append(d.Summary).Append('\n');
                if (d.Impact.Length > 0) sb.Append("    影响：").Append(d.Impact).Append('\n');
                if (d.Fix.Length > 0) sb.Append("    修正：").Append(d.Fix).Append('\n');
                if (d.Evidence.Length > 0) sb.Append("    复验：").Append(d.Evidence).Append('\n');
            }
            sb.Append("未覆盖项：").Append(_uncovered.Count).Append(" 项").Append('\n');
            foreach (var u in _uncovered)
                sb.Append("  ").Append(u.Item).Append(" | 原因：").Append(u.Reason).Append(" | 补齐：").Append(u.Remedy).Append('\n');
            sb.Append("结论：").Append(Passed ? "通过" : "未通过").Append('\n');
            foreach (var reason in Why()) sb.Append("  待解决：").Append(reason).Append('\n');
            return sb.ToString();
        }

        public string Write(string path)
        {
            File.WriteAllText(path, ToArchive(), new UTF8Encoding(false));
            return path;
        }

        /// <summary>读回归档末尾的结论行，用于核对“归档与内存结论一致”。</summary>
        public static string ReadConclusion(string path)
        {
            foreach (var line in File.ReadAllLines(path))
                if (line.StartsWith("结论：", StringComparison.Ordinal)) return line.Substring(3).Trim();
            return null;
        }

        public static string ModuleLabel(string moduleId) => moduleId switch
        {
            "edit" => "幻灯片编辑模块",
            "play" => "幻灯片播放模块",
            "fileio" => "文件读写模块",
            "ui" => "UI 界面层",
            "build" => "构建与验证链路",
            _ => moduleId,
        };

        public static string SeverityLabel(DefectSeverity severity) => severity switch
        {
            DefectSeverity.High => "高",
            DefectSeverity.Medium => "中",
            _ => "低",
        };

        public static string StateLabel(DefectState state) => state switch
        {
            DefectState.Open => "已登记待修正",
            DefectState.Fixed => "已修正待复验",
            DefectState.Verified => "复验通过",
            _ => "判定非缺陷",
        };
    }
}