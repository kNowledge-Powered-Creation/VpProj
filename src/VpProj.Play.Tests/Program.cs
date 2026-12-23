using System;

namespace VpProj.Play.Tests
{
    /// <summary>放映模块自检入口：dotnet run --project VpProj.Play.Tests -c Release -- &lt;输出目录&gt;</summary>
    public static class Program
    {
        public static int Main(string[] args) => PlaybackSuite.Run(args.Length > 0 ? args[0] : "out");
    }
}
