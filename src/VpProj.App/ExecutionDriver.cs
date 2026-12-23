using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using VpProj.Contracts;
using VpProj.Edit;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Ui.Design;

namespace VpProj.App
{
    /// <summary>
    /// 根工程执行驱动：由根进程真实派生执行子进程，把一条指令交给子进程跑完，再经协议封装回传结果。
    ///
    /// 协议（每条指令一个子进程，子进程退出码 = 指令是否成功）：
    ///   根进程 → 子进程：命令行参数 style / out / payload；子进程取用环境变量中的指令号与参数；
    ///   子进程 → 根进程：标准输出的 RESULT 块（键=值逐行），根进程只采信该块与退出码。
    /// 子进程入口是本程序自身的 --exec-child 模式；包装命令模板由环境变量 VP_PROJ_EXEC_BASE 指定，
    /// 因此既可以在本机直接派生（默认），也可以交给包装器（例如跨机器执行的客户端）。
    /// </summary>
    public static class ExecutionDriver
    {
        public const string ChildFlag = "--exec-child";

        /// <summary>执行环境说明：模板与解析后的可执行文件，供冒烟记录原样引用。</summary>
        public sealed class DriverEnvironment
        {
            /// <summary>包装模板（空表示本机直接派生）。</summary>
            public string BaseTemplate { get; internal set; }

            /// <summary>启动子进程用的可执行文件：原生启动程序，或本机 dotnet。</summary>
            public string Host { get; internal set; }

            /// <summary>交给启动程序的目标：原生启动程序时为空，dotnet 时为程序集路径。</summary>
            public string Target { get; internal set; }

            public bool SelfAppHost { get; internal set; }
            public IReadOnlyList<string> Arguments { get; internal set; }

            public override string ToString() =>
                "包装模板=" + (string.IsNullOrEmpty(BaseTemplate) ? "（未设置，本机直接派生）" : BaseTemplate)
                + " 启动文件=" + Host + (SelfAppHost ? "（原生启动程序）" : "（dotnet 托管启动） " + Target);
        }

        /// <summary>一次执行的完整留痕：命令行、子进程号、原文输出、退出码。</summary>
        public sealed class ExecutionRecord
        {
            public string Command { get; internal set; }
            public IReadOnlyList<string> ArgumentLine { get; internal set; }
            public int ChildProcessId { get; internal set; }
            public string StandardOutput { get; internal set; }
            public string StandardError { get; internal set; }
            public int ExitCode { get; internal set; }
            public double ElapsedMs { get; internal set; }
            public IReadOnlyDictionary<string, string> Result { get; internal set; }
            public bool Ok => ExitCode == 0;
        }

        /// <summary>解析根进程如何派生执行子进程。</summary>
        public static DriverEnvironment Describe()
        {
            var template = Environment.GetEnvironmentVariable("VP_PROJ_EXEC_BASE");
            var location = typeof(ExecutionDriver).Assembly.Location;
            var appHost = Path.Combine(AppContext.BaseDirectory,
                OperatingSystem.IsWindows() ? "VpProj.App.exe" : "VpProj.App");
            var selfAppHost = !string.IsNullOrEmpty(appHost) && File.Exists(appHost);
            // 没有原生启动程序（发布目录里只有程序集）时，必须经 dotnet 启动程序集：
            // 直接启动 .dll 在 Linux/macOS 上没有执行权限，子进程根本建不起来。
            var host = selfAppHost ? appHost : DotnetHostPath();
            return new DriverEnvironment
            {
                BaseTemplate = template,
                Host = host,
                Target = selfAppHost ? string.Empty : location,
                SelfAppHost = selfAppHost,
                Arguments = new[] { "{" + ChildFlag + "}" },
            };
        }

        /// <summary>
        /// 本机 dotnet 的可执行文件：优先用当前进程的宿主路径（dotnet 自己启动自己）、其次用 DOTNET_ROOT、最后用 PATH 中的 dotnet。
        /// </summary>
        private static string DotnetHostPath()
        {
            var current = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(current)
                && string.Equals(Path.GetFileNameWithoutExtension(current), "dotnet", StringComparison.OrdinalIgnoreCase)
                && File.Exists(current))
                return current;
            var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrEmpty(root))
            {
                foreach (var name in new[] { "dotnet", "dotnet.exe" })
                {
                    var candidate = Path.Combine(root, name);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return "dotnet";
        }

        /// <summary>
        /// 派生执行子进程运行一条指令。返回子进程原文输出与退出码；超时或子进程无法派生时 ExitCode 非 0，
        /// 不伪造结果。指令号与参数经环境变量传递，长参数（文档正文）不受命令行长度限制。
        /// </summary>
        public static ExecutionRecord Run(string style, string outPath, string payload, int timeoutMs = 120000)
        {
            var env = Describe();
            var baseTemplate = env.BaseTemplate;
            var commandLine = string.IsNullOrWhiteSpace(baseTemplate) ? env.Host : baseTemplate;
            var args = new List<string>();
            if (!string.IsNullOrWhiteSpace(baseTemplate))
            {
                // 包装模板按空白切分：第一个词是可执行文件，其余是固定参数（如远端执行客户端）。
                var parts = baseTemplate.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                commandLine = parts[0];
                args.AddRange(parts.Skip(1));
            }
            if (!env.SelfAppHost) args.Add(env.Target);
            args.Add(ChildFlag);
            args.Add("--style=" + style);
            args.Add("--out=" + outPath);
            args.Add("--payload=" + (payload ?? string.Empty));

            var startInfo = new ProcessStartInfo
            {
                FileName = commandLine,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in args) startInfo.ArgumentList.Add(a);
            startInfo.Environment["VP_PROJ_EXEC_STYLE"] = style;
            startInfo.Environment["VP_PROJ_EXEC_OUT"] = outPath ?? string.Empty;
            startInfo.Environment["VP_PROJ_EXEC_PAYLOAD"] = payload ?? string.Empty;

            var record = new ExecutionRecord
            {
                Command = commandLine,
                ArgumentLine = args.ToArray(),
                Result = new Dictionary<string, string>(),
            };
            var clock = Stopwatch.StartNew();
            Process child;
            try
            {
                child = Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                record.StandardError = "无法派生执行子进程：" + ex.GetType().Name + " " + ex.Message;
                record.ExitCode = -1;
                record.ElapsedMs = clock.Elapsed.TotalMilliseconds;
                return record;
            }
            if (child == null)
            {
                record.StandardError = "无法派生执行子进程：进程句柄为空";
                record.ExitCode = -1;
                return record;
            }
            using (child)
            {
                record.ChildProcessId = child.Id;
                var stdout = child.StandardOutput.ReadToEndAsync();
                var stderr = child.StandardError.ReadToEndAsync();
                if (!child.WaitForExit(timeoutMs))
                {
                    try { child.Kill(true); } catch { /* 已被系统回收 */ }
                    record.StandardOutput = stdout.Result;
                    record.StandardError = (stderr.Result ?? string.Empty) + "\n执行子进程超时（" + timeoutMs + " ms）已终止";
                    record.ExitCode = -9;
                    record.ElapsedMs = clock.Elapsed.TotalMilliseconds;
                    return record;
                }
                record.StandardOutput = stdout.Result ?? string.Empty;
                record.StandardError = stderr.Result ?? string.Empty;
                record.ExitCode = child.ExitCode;
            }
            record.ElapsedMs = clock.Elapsed.TotalMilliseconds;
            record.Result = ParseResultBlock(record.StandardOutput);
            return record;
        }

        /// <summary>从子进程标准输出里取 RESULT 块（以 RESULT 开头、以 END 结束，逐行 键=值）。</summary>
        public static IReadOnlyDictionary<string, string> ParseResultBlock(string stdout)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(stdout)) return result;
            var inside = false;
            foreach (var raw in stdout.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line == "RESULT") { inside = true; continue; }
                if (line == "END") { inside = false; continue; }
                if (!inside) continue;
                var at = line.IndexOf('=');
                if (at <= 0) continue;
                result[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
            }
            return result;
        }

        /// <summary>
        /// 根进程侧入口：派生执行子进程执行一条指令，把根命令行、子进程号、子进程原文输出与退出码
        /// 原样打印到根进程标准输出（留痕用），并把回传的成果写成 execution.json。
        /// 退出码取子进程退出码：指令成功为 0，失败非 0，失败不被包装成成功。
        /// </summary>
        public static int RunRoot(string style, string[] args)
        {
            var outDir = ArgumentValue(args, "--out");
            if (string.IsNullOrEmpty(outDir)) outDir = "runtime-out";
            var payload = ArgumentValue(args, "--payload");
            var target = Path.GetFullPath(outDir);
            Directory.CreateDirectory(target);

            var env = Describe();
            var record = Run(style, Path.Combine(target, style), payload);
            var rootCommand = env.Host + (string.IsNullOrEmpty(env.Target) ? string.Empty : " " + env.Target) + " " + string.Join(" ", args);
            Console.WriteLine("VP Proj 执行驱动：根进程 pid=" + Environment.ProcessId);
            Console.WriteLine("根命令行：" + rootCommand);
            Console.WriteLine("执行环境：" + env);
            Console.WriteLine("派生子进程：pid=" + record.ChildProcessId + "；命令行 " + record.Command + " "
                + string.Join(" ", record.ArgumentLine));
            Console.WriteLine("子进程标准输出：");
            Console.WriteLine(record.StandardOutput);
            if (!string.IsNullOrEmpty(record.StandardError))
            {
                Console.WriteLine("子进程标准错误：");
                Console.WriteLine(record.StandardError);
            }
            Console.WriteLine("子进程退出码：" + record.ExitCode + "；用时 " + record.ElapsedMs.ToString("0") + " ms");

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"instruction\": \"" + Escape(style) + "\",");
            json.AppendLine("  \"rootProcessId\": " + Environment.ProcessId + ",");
            json.AppendLine("  \"rootCommand\": \"" + Escape(rootCommand) + "\",");
            json.AppendLine("  \"driver\": \"" + Escape(env.ToString()) + "\",");
            json.AppendLine("  \"childProcessId\": " + record.ChildProcessId + ",");
            json.AppendLine("  \"childCommand\": \"" + Escape(record.Command + " " + string.Join(" ", record.ArgumentLine)) + "\",");
            json.AppendLine("  \"exitCode\": " + record.ExitCode + ",");
            json.AppendLine("  \"elapsedMs\": " + record.ElapsedMs.ToString("0") + ",");
            json.AppendLine("  \"result\": {");
            json.Append(string.Join(",\n", record.Result.Select(kv => "    \"" + Escape(kv.Key) + "\": \"" + Escape(kv.Value) + "\"")));
            json.AppendLine();
            json.AppendLine("  },");
            json.AppendLine("  \"stdout\": \"" + Escape(record.StandardOutput) + "\",");
            json.AppendLine("  \"stderr\": \"" + Escape(record.StandardError) + "\"");
            json.AppendLine("}");
            File.WriteAllText(Path.Combine(target, "execution.json"), json.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(target, "child-stdout.txt"), record.StandardOutput ?? string.Empty, Encoding.UTF8);
            return record.ExitCode;
        }

        /// <summary>参数里是否带某个开关（--flag 或 --flag=值），与主入口的判定口径一致。</summary>
        public static bool HasFlag(string[] args, string name)
        {
            if (args == null) return false;
            foreach (var raw in args)
            {
                if (raw == name) return true;
                if (raw != null && raw.StartsWith(name + "=", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(value.Length + 16);
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- 子进程侧

        /// <summary>
        /// 执行子进程入口：按指令号跑一条真实可执行链路（编辑能力与放映能力的公共接口），
        /// 把经过协议封装的成果写到 --out 指定目录，并在标准输出给根进程回一份 RESULT 块。
        /// 返回码 0 表示指令成功，1 表示指令执行失败（附录说明原因），2 表示调用方式错误。
        /// </summary>
        public static int RunChild(string[] args)
        {
            var style = ArgumentValue(args, "--style");
            var outDir = ArgumentValue(args, "--out");
            var payload = ArgumentValue(args, "--payload");
            if (string.IsNullOrEmpty(style))
            {
                Console.Error.WriteLine("执行子进程缺少指令号");
                return 2;
            }
            var target = Path.GetFullPath(string.IsNullOrEmpty(outDir) ? "runtime-out" : outDir);
            Directory.CreateDirectory(target);

            switch (style)
            {
                case "rehearse":
                    return ChildRehearse(target, payload);
                case "capability":
                    return ChildCapability(target);
                case "present-shape":
                    return ChildPresentShape(target);
                case "artifact-check":
                    return ChildArtifactCheck(target);
                case "ui-verify":
                    return ChildUiVerify(target);
                case "contracts":
                    return ChildContracts(target);
                case "skeleton":
                    return ChildSkeleton(target);
                default:
                    Console.Error.WriteLine("未知指令号：" + style);
                    return 2;
            }
        }

        private static int ChildRehearse(string target, string payload)
        {
            var deckPath = Path.Combine(target, "smoke-deck.pptx");
            var controller = new RehearsalController();
            var project = Director.Build(controller, payload);
            var save = controller.Save(deckPath);
            if (!save.Ok)
            {
                Emit("rehearse", new Dictionary<string, string>
                {
                    { "deck", deckPath },
                    { "slides", controller.Editor.Deck.Slides.Count.ToString() },
                    { "save", save.Message },
                    { "ok", "false" },
                });
                return 1;
            }

            var view = DeckPresenter.Project(controller.Editor.Deck);
            var run = Records.RunShow(view, 0, "next", "next", "next", "previous");
            var reread = new RehearsalController();
            var open = reread.Open(deckPath);
            if (!open.Ok)
            {
                Emit("rehearse", new Dictionary<string, string>
                {
                    { "deck", deckPath },
                    { "open", open.Message },
                    { "ok", "false" },
                });
                return 1;
            }

            var reopened = DeckPresenter.Project(reread.Editor.Deck);
            var sameCount = reopened.Slides.Count == view.Slides.Count;
            // 首页标题为空时（指令参数未给标题）不做文字比对，本项按“标题比对不适用”记为空且不影响结论。
            var sameText = reopened.Slides.Count > 0 && view.Slides.Count > 0 && FirstTitle(view).Length > 0
                && string.Equals(FirstTitle(reopened), FirstTitle(view), StringComparison.Ordinal);
            var filename = Path.GetFileName(deckPath);
            Emit("rehearse", new Dictionary<string, string>
            {
                { "deck", deckPath },
                { "slides", view.Slides.Count.ToString() },
                { "paragraphs", TotalParagraphs(view).ToString() },
                { "shapes", view.Slides.Sum(s => s.Objects.Count(o => o.Kind == nameof(SlideObjectKind.Shape))).ToString() },
                { "presentedStart", run.StartIndex.ToString() },
                { "presentedSequence", run.Visited },
                { "presentedEnd", run.EndIndex.ToString() },
                { "transitionFrame", run.TransitionKind ?? "（起始页无入场切换）" },
                { "reopenedSlides", reopened.Slides.Count.ToString() },
                { "reopenedTitleMatch", FirstTitle(view).Length == 0 ? "（首页无标题，不比对）" : (sameText ? "true" : "false") },
                { "filename", controller.FileName },
                { "openMessage", open.Message },
                { "ok", sameCount && (sameText || FirstTitle(view).Length == 0) ? "true" : "false" },
            });
            return sameCount && (sameText || FirstTitle(view).Length == 0) ? 0 : 1;
        }

        private static string FirstTitle(PresentedDeck deck)
        {
            foreach (var slide in deck.Slides)
            foreach (var o in slide.Objects)
                if (o.Placeholder == nameof(PlaceholderCapability.Title) && !string.IsNullOrEmpty(o.Text))
                    return o.Text;
            return string.Empty;
        }

        private static int TotalParagraphs(PresentedDeck deck) =>
            deck.Slides.Sum(s => s.Objects.Sum(o => o.Paragraphs.Count));

        private static int ChildCapability(string target)
        {
            var probe = CapabilityProbe.Run();
            File.WriteAllText(Path.Combine(target, "capability.txt"), probe.Render(), Encoding.UTF8);
            Emit("capability", new Dictionary<string, string>
            {
                { "interfaces", probe.Lines.Count.ToString() },
                { "missing", probe.Missing.Count.ToString() },
                { "pending", probe.Pending.Count.ToString() },
                { "ok", probe.Ok ? "true" : "false" },
            });
            return probe.Ok ? 0 : 1;
        }

        private static int ChildPresentShape(string target)
        {
            var shape = WindowsPresentationShape.Run();
            File.WriteAllText(Path.Combine(target, "presentation-shape.txt"), shape.Render(), Encoding.UTF8);
            // 指令结论只看本机可判定的条目：任何一条 FAIL 即不通过。
            // Pending 是登记在案、只能在真机上确认的复核项（不改变本机结论），单独计数如实上报。
            var failed = shape.Items.Count(i => !i.Pass);
            Emit("present-shape", new Dictionary<string, string>
            {
                { "items", shape.Items.Count.ToString() },
                { "passed", shape.Items.Count(i => i.Pass).ToString() },
                { "failed", failed.ToString() },
                { "pending", shape.Pending.Count.ToString() },
                { "ok", failed == 0 ? "true" : "false" },
            });
            return failed == 0 ? 0 : 1;
        }

        private static int ChildArtifactCheck(string target)
        {
            var outRoot = Path.GetFullPath(target);
            var assetCheck = DependencyAssets.Run();
            File.WriteAllText(Path.Combine(outRoot, "assets.txt"), assetCheck.Render(), Encoding.UTF8);
            var code = assetCheck.Ok ? 0 : 1;
            var folder = Path.Combine(outRoot, "checks");
            Directory.CreateDirectory(folder);
            // 核对对象是“本产物目录自己带的声明”：按构建阶段写在该目录下的 platform-artifact.json 定位，
            // 不按核对机的运行目标推断（核对机与交付平台可能不同）。
            var shippedDeclaration = Path.Combine(AppContext.BaseDirectory, "platform-artifact.json");
            var artifactDir = File.Exists(shippedDeclaration) ? AppContext.BaseDirectory : null;
            if (artifactDir == null)
            {
                Console.Error.WriteLine("缺口：未找到本产物的集成声明 " + shippedDeclaration
                    + "（需先执行构建，构建收尾会写入该文件）");
                code = 1;
            }
            else
            {
                var hostCode = Hosts.ConsistencyCheck.Run(folder, artifactDir);
                if (hostCode != 0) code = hostCode;
            }
            Emit("artifact-check", new Dictionary<string, string>
            {
                { "assets", assetCheck.Lines.Count.ToString() },
                { "assetsMissing", assetCheck.Missing.Count.ToString() },
                { "ok", code == 0 ? "true" : "false" },
            });
            return code;
        }

        private static int ChildSkeleton(string target)
        {
            var result = SkeletonIntegrity.Run();
            var sb = new StringBuilder();
            sb.AppendLine("契约骨架完整性核对");
            foreach (var (item, pass) in result.Lines) sb.AppendLine((pass ? "  PASS  " : "  FAIL  ") + item);
            sb.AppendLine();
            sb.AppendLine("通过 " + result.Lines.Count(l => l.Pass) + "/" + result.Lines.Count);
            File.WriteAllText(Path.Combine(target, "skeleton.txt"), sb.ToString(), Encoding.UTF8);
            Emit("skeleton", new Dictionary<string, string>
            {
                { "items", result.Lines.Count.ToString() },
                { "missing", result.Missing.Count.ToString() },
                { "ok", result.Ok ? "true" : "false" },
            });
            return result.Ok ? 0 : 1;
        }

        private static int ChildUiVerify(string target)
        {
            var folder = Path.Combine(target, "ui");
            var code = RunSelfCheck("VpProj.Ui.Verify", "VpProj.Ui.Verify.UiVerification", "Run", folder);
            Emit("ui-verify", new Dictionary<string, string>
            {
                { "output", folder },
                { "ok", code == 0 ? "true" : "false" },
            });
            return code;
        }

        private static int ChildContracts(string target)
        {
            var folder = Path.Combine(target, "contracts");
            Directory.CreateDirectory(folder);
            var code = RunSelfCheck("VpProj.Contracts.Tests", "VpProj.Contracts.Tests.Program", "Main", folder);
            Emit("contracts", new Dictionary<string, string>
            {
                { "output", folder },
                { "ok", code == 0 ? "true" : "false" },
            });
            return code;
        }

        /// <summary>
        /// 自检程序不随产品发布：产品不引用它们，只在它们恰好放在程序旁边时（开发期）按名字加载运行。
        /// 安装包里没有这两个程序，此时给出独立运行的办法并以退出码 3 返回。
        /// </summary>
        private static int RunSelfCheck(string assemblyName, string typeName, string methodName, string folder)
        {
            var path = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
            if (!File.Exists(path))
            {
                Console.Error.WriteLine("本程序不携带自检程序 " + assemblyName + "。请在源码目录执行：dotnet run --project src/" + assemblyName + " -c Release -- <输出目录>");
                return 3;
            }
            try
            {
                var type = System.Reflection.Assembly.LoadFrom(path).GetType(typeName, throwOnError: true);
                var method = type.GetMethod(methodName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (method == null) throw new MissingMethodException(typeName, methodName);
                var parameter = method.GetParameters()[0].ParameterType;
                var argument = parameter == typeof(string) ? (object)folder : new[] { folder };
                var result = method.Invoke(null, new[] { argument });
                return result is int code ? code : 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("自检程序 " + assemblyName + " 运行失败：" + (ex.InnerException ?? ex).Message);
                return 1;
            }
        }

        private static void Emit(string style, IDictionary<string, string> fields)
        {
            Console.WriteLine("VP Proj 执行子进程 pid=" + Environment.ProcessId + " 指令=" + style);
            Console.WriteLine("RESULT");
            foreach (var kv in fields) Console.WriteLine("  " + kv.Key + "=" + kv.Value);
            Console.WriteLine("END");
        }

        private static string ArgumentValue(string[] args, string name)
        {
            if (args == null) return null;
            foreach (var raw in args)
            {
                if (raw == null) continue;
                if (raw.StartsWith(name + "=", StringComparison.Ordinal)) return raw.Substring(name.Length + 1);
            }
            return null;
        }
    }

    /// <summary>
    /// 放映走查控制器：把编辑能力的公共指令面与放映能力的启动/翻页接到一起，供根进程与执行子进程共用。
    /// 只经公共接口（ISlideEditor / IPresentationStore / DeckPresenter / ShowSession），不触碰模块内部类型。
    /// </summary>
    public sealed class RehearsalController
    {
        public RehearsalController() : this(new Edit.Collaboration.PptxPresentationStore())
        {
        }

        public RehearsalController(IPresentationStore store)
        {
            Editor = SlideEditorFactory.Create(store);
        }

        public ISlideEditor Editor { get; }

        /// <summary>当前文稿的显示名：编辑能力接口不含文件名字段，由本控制器在打开/保存时登记。</summary>
        public string FileName { get; private set; } = "未命名演示文稿.pptx";

        public SaveResult Save(string path)
        {
            var result = Editor.Save(path);
            if (result.Ok) FileName = Path.GetFileName(path);
            return result;
        }

        public OpenResult Open(string path)
        {
            var result = Editor.Open(path);
            if (result.Ok) FileName = Path.GetFileName(path);
            return result;
        }

        /// <summary>登记未落盘时的文稿显示名（建稿走查用；保存成功后由 Save 覆盖为实际文件名）。</summary>
        public void FileNameNotice(string name)
        {
            if (!string.IsNullOrEmpty(name)) FileName = name;
        }
    }

    /// <summary>放映记录：按指令序列启动放映并逐条翻页，留下每一页的真实序号。</summary>
    public static class Records
    {
        public sealed class ShowRun
        {
            public int StartIndex { get; internal set; }
            public int EndIndex { get; internal set; }
            public string Visited { get; internal set; }
            public string TransitionKind { get; internal set; }
            public int SlideCount { get; internal set; }
            public string ExitState { get; internal set; }
        }

        /// <summary>
        /// 按指令序列跑一次真实放映：起点、前进、后退、跳页全部经放映引擎的公开翻页入口，
        /// 每一步之间推进真实耗时（与真机上按键的间隔同量级），因此间隔保护与切换推进都按真实时间生效，
        /// 得到的页序是引擎在该时间轴上的实际输出，不做任何人工修正。
        /// </summary>
        public static ShowRun RunShow(PresentedDeck deck, int startIndex, params string[] steps)
        {
            var clock = new ManualPlaybackClock();
            var session = new ShowSession(deck, clock, startIndex);
            var visited = new List<string> { (session.Index + 1).ToString() };
            var transitions = new List<string>();
            if (!string.IsNullOrEmpty(session.CurrentTransition)) transitions.Add(session.CurrentTransition);
            foreach (var step in steps ?? Array.Empty<string>())
            {
                // 按键间隔 120ms（> 40ms 间隔保护、< 320ms 切换时长：翻页生效且切换仍在播放中）。
                clock.Step(120);
                switch (step)
                {
                    case "next": session.Next(); break;
                    case "previous": session.Previous(); break;
                    case "home": session.First(); break;
                    case "end": session.Last(); break;
                    default:
                        if (step.StartsWith("goto:", StringComparison.Ordinal))
                            session.GoTo(int.Parse(step.Substring(5)));
                        break;
                }
                if (visited[visited.Count - 1] != (session.Index + 1).ToString())
                    visited.Add((session.Index + 1).ToString());
                if (!string.IsNullOrEmpty(session.CurrentTransition)) transitions.Add(session.CurrentTransition);
            }
            var last = session.Index;
            var state = session.State;
            session.Stop();
            return new ShowRun
            {
                StartIndex = startIndex + 1,
                EndIndex = last + 1,
                Visited = string.Join(" → ", visited),
                TransitionKind = transitions.Count > 0 ? transitions[transitions.Count - 1] : null,
                SlideCount = deck.Slides.Count,
                ExitState = state.ToString(),
            };
        }
    }
}