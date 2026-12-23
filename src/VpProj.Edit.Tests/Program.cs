using System;

namespace VpProj.Edit.Tests
{
    /// <summary>用例入口：逐个执行编辑接口用例并汇总结果。</summary>
    public static class Program
    {
        public static int Main(string[] args) => TestSuite.RunAll(args);
    }
}