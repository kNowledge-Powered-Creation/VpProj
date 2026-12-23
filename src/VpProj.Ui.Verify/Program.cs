using System;

namespace VpProj.Ui.Verify
{
    /// <summary>界面层自检入口：dotnet run --project VpProj.Ui.Verify -c Release -- &lt;输出目录&gt;</summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var outDir = args.Length > 0 ? args[0] : "out";
            Shots.Capture(System.IO.Path.Combine(outDir, "shots"));
            return UiVerification.Run(outDir, takeSnapshots: false);
        }
    }
}
