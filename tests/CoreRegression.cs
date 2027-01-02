using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace unicher
{
    internal static class CoreRegression
    {
        private static int passed;
        private static int failed;
        private static int jsonSequence;
        private static string caseDirectory;
        private static string probePath;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--probe")
            {
                return RunProbe(args);
            }

            string binaryDirectory = Path.GetDirectoryName(
                Assembly.GetExecutingAssembly().Location);
            caseDirectory = Path.Combine(
                binaryDirectory,
                "cases-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(caseDirectory);
            probePath = Assembly.GetExecutingAssembly().Location;

            try
            {
                RunConfigurationBaseline();
                RunToolMetadata();
                RunTargetBaseline();
                RunDirectoryOpening();
                RunDiagnostics();
                RunLaunchErrorClassification();
                RunConfigurationSources();
                RunConfigurationSave();
                RunUnknownFieldScan();
                RunLnkImport();
            }
            finally
            {
                DeleteCaseDirectory();
            }

            Console.WriteLine();
            Console.WriteLine("Core regression: " + passed + " passed, " + failed + " failed.");
            return failed == 0 ? 0 : 1;
        }

        private static int RunProbe(string[] args)
        {
            string extra = args.Length > 2
                ? string.Join("|", args, 2, args.Length - 2)
                : string.Empty;
            File.WriteAllText(
                args[1],
                Directory.GetCurrentDirectory() + "\r\n" + extra,
                new UTF8Encoding(false));
            return 0;
        }

        private static void RunConfigurationBaseline()
        {
            Run("C01", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"旧\",\"tools\":[" +
                    "{\"name\":\"工具\",\"path\":\"tool.exe\"}]}]}");
                Equal("auto", config.Categories[0].Tools[0].Type, "缺省 type");
                Equal(0, ToolboxDiagnostics.Analyze(config, caseDirectory).Count, "旧配置无警告");
            });

            Run("C02", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"type\":\"auto\",\"path\":\"tool.exe\"}]}]}");
                Equal("auto", config.Categories[0].Tools[0].Type, "显式 auto");
            });

            Run("C03", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"type\":\" FiLe \",\"path\":\"tool.exe\"}]}]}");
                Equal("file", config.Categories[0].Tools[0].Type, "类型规范化");
            });

            Run("C04", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"type\":\"bad\",\"path\":\"tool.exe\"}]}]}");
                Equal(ConfigErrorKind.Validation, ex.Kind, "非法类型分类");
                Equal("type", ex.Field, "非法类型字段");
            });

            Run("C05", delegate
            {
                ToolboxConfigException ex = ExpectConfigError("{}");
                Equal("categories", ex.Field, "缺少 categories 字段");
            });

            Run("C06", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\"}]}");
                Equal(0, config.Categories[0].Tools.Count, "缺省 tools");
            });

            Run("C07", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\" \",\"path\":\"tool.exe\"}]}]}");
                Equal("name", ex.Field, "空工具名字段");
            });

            Run("C08", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\" \"}]}]}");
                Equal("path", ex.Field, "空路径字段");
            });

            Run("C09", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[],}]}");
                Equal(ConfigErrorKind.JsonSyntax, ex.Kind, "尾随逗号分类");
            });

            Run("C10", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{// comment\r\n\"categories\":[]}");
                Equal(ConfigErrorKind.JsonSyntax, ex.Kind, "注释分类");
            });

            Run("C11-CORE", delegate
            {
                string path = NewJsonPath();
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\"tool.exe\",\"note\":\"一\"}]}]}",
                    false);
                Equal("一", ToolboxConfig.Load(path).Categories[0].Tools[0].Note, "首次读取");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\"tool.exe\",\"note\":\"二\"}]}]}",
                    false);
                Equal("二", ToolboxConfig.Load(path).Categories[0].Tools[0].Note, "再次读取");
            });

            Run("C13", delegate
            {
                string path = NewJsonPath();
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"BOM\",\"tools\":[]}]}",
                    true);
                Equal("BOM", ToolboxConfig.Load(path).Categories[0].Name, "BOM 配置");
            });
        }

        private static void RunToolMetadata()
        {
            Run("M01", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"旧\",\"tools\":[" +
                    "{\"name\":\"工具\",\"path\":\"tool.exe\"}]}]}");
                ToolItem tool = config.Categories[0].Tools[0];
                Equal(string.Empty, tool.Version, "缺省 version");
                Equal(string.Empty, tool.Source, "缺省 source");
                Equal(string.Empty, tool.Sha256, "缺省 sha256");
                Equal(0, tool.Tags.Count, "缺省 tags");
            });

            Run("M02", delegate
            {
                string hash = new string('A', 64);
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\"tool.exe\"," +
                    "\"version\":\"1.2.3\",\"source\":\"官网 手动下载\"," +
                    "\"sha256\":\"" + hash + "\"," +
                    "\"tags\":[\" 硬件 \",\"CPU\",\"cpu\",\"\",\"  \"]}]}]}");
                ToolItem tool = config.Categories[0].Tools[0];
                Equal("1.2.3", tool.Version, "version 保留");
                Equal("官网 手动下载", tool.Source, "source 保留");
                Equal(hash, tool.Sha256, "sha256 保留");
                Equal(2, tool.Tags.Count, "tags 去空去重");
                Equal("硬件", tool.Tags[0], "tags 首项去除空白");
                Equal("CPU", tool.Tags[1], "tags 保留首次写法");
            });

            Run("M03", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\"tool.exe\",\"sha256\":\"abc\"}]}]}");
                Equal("sha256", ex.Field, "非法 sha256 字段");
                Equal(1, ex.CategoryIndex, "非法 sha256 分类序号");
                Equal(1, ex.ToolIndex, "非法 sha256 工具序号");
            });

            Run("M04", delegate
            {
                ToolItem tool = Tool("CPU 工具", "file", "tool.exe");
                tool.Version = "9.9.9";
                tool.Source = "内部来源";
                tool.Tags = new List<string> { "硬件", "CPU", "Benchmark" };
                True(ToolboxSearch.MatchesQuery(tool, "cpu"), "tags 忽略大小写搜索");
                True(ToolboxSearch.MatchesQuery(tool, "硬件"), "tags 中文搜索");
                True(!ToolboxSearch.MatchesQuery(tool, "显卡"), "tags 不命中");
                True(!ToolboxSearch.MatchesQuery(tool, "9.9.9"), "version 不参与搜索");
                True(!ToolboxSearch.MatchesQuery(tool, "内部来源"), "source 不参与搜索");
            });

            Run("M05", delegate
            {
                string file = CasePath("hash-known.txt");
                File.WriteAllText(file, "hello", new UTF8Encoding(false));
                string expected = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
                ToolItem tool = Tool("哈希工具", "file", file);
                tool.Sha256 = expected;

                ToolHashVerificationResult match = ToolHashVerifier.Verify(tool, caseDirectory);
                Equal(ToolHashVerificationStatus.Match, match.Status, "SHA-256 匹配状态");
                Equal(expected.ToUpperInvariant(), match.ActualSha256, "SHA-256 实际值");

                tool.Sha256 = new string('0', 64);
                ToolHashVerificationResult mismatch = ToolHashVerifier.Verify(tool, caseDirectory);
                Equal(ToolHashVerificationStatus.Mismatch, mismatch.Status, "SHA-256 不匹配状态");
                Equal(expected.ToUpperInvariant(), mismatch.ActualSha256, "不匹配仍返回实际值");

                tool.Sha256 = string.Empty;
                ToolHashVerificationResult missingExpected = ToolHashVerifier.Verify(tool, caseDirectory);
                Equal(
                    ToolHashVerificationStatus.MissingExpectedHash,
                    missingExpected.Status,
                    "未填预期哈希不读取目标");

                tool.Sha256 = "not-a-hash";
                ToolHashVerificationResult invalidExpected = ToolHashVerifier.Verify(tool, caseDirectory);
                Equal(
                    ToolHashVerificationStatus.InvalidExpectedHash,
                    invalidExpected.Status,
                    "非法预期哈希");

                ToolItem missingFile = Tool("缺失哈希", "file", CasePath("hash-missing.exe"));
                missingFile.Sha256 = expected;
                Equal(
                    ToolHashVerificationStatus.FileNotFound,
                    ToolHashVerifier.Verify(missingFile, caseDirectory).Status,
                    "缺失文件哈希状态");

                ToolItem folder = Tool("目录哈希", "folder", ".");
                folder.Sha256 = expected;
                Equal(
                    ToolHashVerificationStatus.UnsupportedTarget,
                    ToolHashVerifier.Verify(folder, caseDirectory).Status,
                    "目录不支持哈希核对");

                ToolItem uri = Tool("URI 哈希", "uri", "ms-settings:display");
                uri.Sha256 = expected;
                Equal(
                    ToolHashVerificationStatus.UnsupportedTarget,
                    ToolHashVerifier.Verify(uri, caseDirectory).Status,
                    "URI 不支持哈希核对");
            });

            Run("M06", delegate
            {
                string file = CasePath("hash-read-failed.txt");
                File.WriteAllText(file, "locked", new UTF8Encoding(false));
                ToolItem tool = Tool("占用哈希", "file", file);
                tool.Sha256 = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
                using (FileStream stream = new FileStream(
                    file, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Equal(
                        ToolHashVerificationStatus.ReadFailed,
                        ToolHashVerifier.Verify(tool, caseDirectory).Status,
                        "占用文件读取失败");
                }
            });

            Run("M07", delegate
            {
                string missing = CasePath("hash-not-read-at-load.exe");
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\"" + JsonPath(missing) + "\"," +
                    "\"sha256\":\"" + new string('1', 64) + "\"}]}]}");
                Equal(64, config.Categories[0].Tools[0].Sha256.Length, "加载配置不计算哈希");
                True(!File.Exists(missing), "加载配置不创建目标文件");
            });
        }

        private static void RunTargetBaseline()
        {
            Run("F01", delegate
            {
                string result = CasePath("f01.txt");
                ToolItem tool = Tool("探针", "file", probePath);
                tool.Arguments = "--probe " + Quote(result);
                Equal(LaunchOutcome.Started, ToolLauncher.Launch(tool, caseDirectory, false), "启动探针");
                string[] output = ReadProbe(result);
                EqualIgnoreCase(Path.GetDirectoryName(probePath), output[0], "工作目录");
            });

            Run("F02", delegate
            {
                string directory = Path.Combine(caseDirectory, "中文 空格");
                Directory.CreateDirectory(directory);
                string copy = Path.Combine(directory, "probe tool.exe");
                File.Copy(probePath, copy);
                string result = CasePath("f02.txt");
                ToolItem tool = Tool("中文探针", "file", copy);
                tool.Arguments = "--probe " + Quote(result);
                Equal(LaunchOutcome.Started, ToolLauncher.Launch(tool, caseDirectory, false), "中文路径启动");
                EqualIgnoreCase(directory, ReadProbe(result)[0], "中文工作目录");
            });

            Run("F03", delegate
            {
                string result = CasePath("f03.txt");
                ToolItem tool = Tool("参数探针", "file", probePath);
                tool.Arguments = "--probe " + Quote(result) + " \"hello world\" plain";
                ToolLauncher.Launch(tool, caseDirectory, false);
                Equal("hello world|plain", ReadProbe(result)[1], "原始参数");
            });

            Run("F04", delegate
            {
                string result = CasePath("f04.txt");
                string link = CasePath("probe.lnk");
                CreateShortcut(link, probePath, "--probe " + Quote(result));
                ToolItem tool = Tool("快捷方式", "file", link);
                Equal(LaunchOutcome.Started, ToolLauncher.Launch(tool, caseDirectory, false), "LNK 启动");
                True(ReadProbe(result).Length > 0, "LNK 探针结果");
            });

            Run("F07", delegate
            {
                ToolLaunchException ex = ExpectLaunchError(
                    Tool("缺失", "file", CasePath("missing.exe")),
                    caseDirectory,
                    false);
                Equal(ToolLaunchErrorKind.FileNotFound, ex.Kind, "缺失文件分类");
                Equal("path", ex.Field, "缺失文件字段");
            });

            Run("F08-CORE", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("缺失", "file", CasePath("missing.exe")),
                    caseDirectory);
                True(!ToolLauncher.TargetExists(target), "文件缺失");
                True(Directory.Exists(Path.GetDirectoryName(target.Location)), "父目录存在");
            });

            Run("D01", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("当前", "folder", "."),
                    caseDirectory);
                EqualIgnoreCase(Path.GetFullPath(caseDirectory), target.Location, "当前目录");
                True(ToolLauncher.TargetExists(target), "当前目录存在");
            });

            Run("D02", delegate
            {
                string directory = CasePath("existing");
                Directory.CreateDirectory(directory);
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("目录", "auto", directory),
                    caseDirectory);
                Equal(ToolTargetType.Folder, target.Type, "自动识别目录");
            });

            Run("D03", delegate
            {
                ToolLaunchException ex = ExpectLaunchError(
                    Tool("缺失目录", "folder", CasePath("missing-directory")),
                    caseDirectory,
                    false);
                Equal(ToolLaunchErrorKind.DirectoryNotFound, ex.Kind, "缺失目录分类");
            });

            Run("D04-CORE", delegate
            {
                string directory = Path.Combine(caseDirectory, "目录 空格");
                Directory.CreateDirectory(directory);
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("中文目录", "folder", directory),
                    caseDirectory);
                True(ToolLauncher.TargetExists(target), "中文目录存在");
            });

            Run("D05", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("用户目录", "folder", "%USERPROFILE%"),
                    caseDirectory);
                EqualIgnoreCase(
                    Path.GetFullPath(Environment.ExpandEnvironmentVariables("%USERPROFILE%")),
                    target.Location,
                    "环境变量");
            });

            Run("D07", delegate
            {
                ToolItem tool = Tool("目录参数", "folder", ".");
                tool.Arguments = "/x";
                ToolLaunchException ex = ExpectLaunchError(tool, caseDirectory, false);
                Equal(ToolLaunchErrorKind.UnsupportedOption, ex.Kind, "目录参数分类");
                Equal("arguments", ex.Field, "目录参数字段");
            });

            Run("U01-CORE", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("设置", "uri", "ms-settings:display"),
                    caseDirectory);
                Equal(ToolTargetType.Uri, target.Type, "系统 URI");
                True(ToolLauncher.TargetExists(target), "URI 不做本地存在检查");
            });

            Run("U03", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("设置", "auto", "ms-settings:display"),
                    caseDirectory);
                Equal(ToolTargetType.Uri, target.Type, "自动 URI");
            });

            Run("U04", delegate
            {
                ToolLaunchException ex = ExpectLaunchError(
                    Tool("坏 URI", "uri", "display"),
                    caseDirectory,
                    false);
                Equal(ToolLaunchErrorKind.InvalidUri, ex.Kind, "非法 URI 分类");
            });

            Run("U05-CORE", delegate
            {
                ToolLaunchException ex = ExpectDirectoryError(
                    Tool("设置", "uri", "ms-settings:display"),
                    caseDirectory);
                Equal(ToolLaunchErrorKind.UnsupportedOption, ex.Kind, "URI 无目录");
            });

            Run("U06", delegate
            {
                ToolItem tool = Tool("URI 参数", "uri", "ms-settings:display");
                tool.Arguments = "/x";
                ToolLaunchException ex = ExpectLaunchError(tool, caseDirectory, false);
                Equal(ToolLaunchErrorKind.UnsupportedOption, ex.Kind, "URI 参数分类");
                Equal("arguments", ex.Field, "URI 参数字段");
            });

            Run("P01", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("盘符", "auto", "C:/Windows/explorer.exe"),
                    caseDirectory);
                Equal(ToolTargetType.File, target.Type, "盘符不是 URI");
            });

            Run("P02", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("D 盘", "auto", "D:/some-folder"),
                    caseDirectory);
                True(target.Type != ToolTargetType.Uri, "本地路径不是 URI");
            });

            Run("P03", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("协议", "auto", "ms-settings:display"),
                    caseDirectory);
                Equal(ToolTargetType.Uri, target.Type, "协议识别");
            });

            Run("P04", delegate
            {
                ToolTarget target = ToolLauncher.ResolveTarget(
                    Tool("相对", "file", "tools/example.exe"),
                    caseDirectory);
                EqualIgnoreCase(
                    Path.GetFullPath(Path.Combine(caseDirectory, "tools/example.exe")),
                    target.Location,
                    "相对路径基准");
            });
        }

        private static void RunDirectoryOpening()
        {
            Run("O01", delegate
            {
                string root = Path.GetPathRoot(Path.GetFullPath(caseDirectory));
                ToolItem tool = Tool("根目录", "folder", root);
                System.Diagnostics.ProcessStartInfo startInfo =
                    ToolLauncher.CreateOpenDirectoryStartInfo(tool, caseDirectory);
                EqualIgnoreCase(Path.GetFullPath(root), startInfo.FileName, "根目录打开目标");
                True(startInfo.UseShellExecute, "根目录交给系统默认方式打开");
                Equal(string.Empty, startInfo.Arguments ?? string.Empty, "根目录不拼接 explorer 参数");
            });

            Run("O02", delegate
            {
                string directory = CasePath("打开目录,含逗号");
                Directory.CreateDirectory(directory);
                ToolItem fileTool = Tool("逗号文件", "file", Path.Combine(directory, "tool.exe"));
                System.Diagnostics.ProcessStartInfo fileInfo =
                    ToolLauncher.CreateOpenDirectoryStartInfo(fileTool, caseDirectory);
                EqualIgnoreCase(directory, fileInfo.FileName, "含逗号文件的父目录");
                True(fileInfo.UseShellExecute, "含逗号文件目录交给系统默认方式打开");
                Equal(string.Empty, fileInfo.Arguments ?? string.Empty, "含逗号文件不拼接 explorer 参数");

                ToolItem folderTool = Tool("逗号目录", "folder", directory);
                System.Diagnostics.ProcessStartInfo folderInfo =
                    ToolLauncher.CreateOpenDirectoryStartInfo(folderTool, caseDirectory);
                EqualIgnoreCase(directory, folderInfo.FileName, "含逗号文件夹自身");
                True(folderInfo.UseShellExecute, "含逗号文件夹交给系统默认方式打开");
                Equal(string.Empty, folderInfo.Arguments ?? string.Empty, "含逗号文件夹不拼接 explorer 参数");
            });

            Run("O03", delegate
            {
                ToolItem missingFile = Tool("缺失文件", "file", CasePath("open-missing.exe"));
                System.Diagnostics.ProcessStartInfo fileInfo =
                    ToolLauncher.CreateOpenDirectoryStartInfo(missingFile, caseDirectory);
                EqualIgnoreCase(
                    Path.GetFullPath(caseDirectory),
                    fileInfo.FileName,
                    "文件缺失仍打开父目录");

                ToolItem missingFolder = Tool("缺失目录", "folder", CasePath("open-missing-folder"));
                ToolLaunchException ex = null;
                try
                {
                    ToolLauncher.CreateOpenDirectoryStartInfo(missingFolder, caseDirectory);
                }
                catch (ToolLaunchException caught)
                {
                    ex = caught;
                }
                True(ex != null, "缺失目录报错");
                Equal(ToolLaunchErrorKind.DirectoryNotFound, ex.Kind, "缺失目录错误分类");
                Equal("path", ex.Field, "缺失目录错误字段");
            });
        }

        private static void RunDiagnostics()
        {
            Run("C14", delegate
            {
                ToolboxConfigException ex = ExpectConfigError("{\"categories\":[null]}");
                Equal(1, ex.CategoryIndex, "空分类序号");
                Equal(ConfigErrorKind.Validation, ex.Kind, "空分类错误类型");
            });

            Run("C15", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[null]}]}");
                Equal(1, ex.CategoryIndex, "空工具分类序号");
                Equal(1, ex.ToolIndex, "空工具序号");
            });

            Run("C16", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\" \",\"tools\":[]}]}");
                Equal(1, ex.CategoryIndex, "空分类名序号");
                Equal("name", ex.Field, "空分类名字段");
            });

            Run("C17", delegate
            {
                ToolboxConfigException ex = ExpectConfigError(
                    "{\"categories\":[{\"name\":\"一\",\"tools\":[]}," +
                    "{\"name\":\"二\",\"tools\":[" +
                    "{\"name\":\"甲\",\"path\":\"a.exe\"}," +
                    "{\"name\":\"乙\",\"type\":\"bad\",\"path\":\"b.exe\"}]}]}");
                Equal(2, ex.CategoryIndex, "非法类型分类序号");
                Equal(2, ex.ToolIndex, "非法类型工具序号");
                Equal("type", ex.Field, "非法类型字段");
                Contains("分类 2", ex.GetUserMessage(), "格式化分类位置");
                Contains("工具 2", ex.GetUserMessage(), "格式化工具位置");
            });

            Run("C18", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"同名\",\"path\":\"a.exe\"}," +
                    "{\"name\":\"同名\",\"path\":\"b.exe\"}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                Equal(1, WarningCount(warnings, ToolboxDiagnosticCode.DuplicateToolName), "重名警告");
                Equal(2, config.FlattenTools().Count, "重名工具保留");
                Equal(2, warnings[0].ToolIndex, "重名位置");
            });

            Run("C19", delegate
            {
                string absolute = JsonPath(CasePath("same.exe"));
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"相对\",\"type\":\"file\",\"path\":\"same.exe\"}," +
                    "{\"name\":\"绝对\",\"type\":\"file\",\"path\":\"" + absolute + "\"}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                Equal(1, WarningCount(warnings, ToolboxDiagnosticCode.DuplicateToolPath), "重复路径警告");
            });

            Run("C20", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"一\",\"type\":\"uri\",\"path\":\"ms-settings:display\"}," +
                    "{\"name\":\"二\",\"type\":\"uri\",\"path\":\"ms-settings:display\"}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                Equal(1, WarningCount(warnings, ToolboxDiagnosticCode.DuplicateToolPath), "重复 URI 警告");
            });

            Run("C21", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"目录\",\"type\":\"folder\",\"path\":\".\",\"admin\":true}," +
                    "{\"name\":\"URI\",\"type\":\"uri\",\"path\":\"ms-settings:display\",\"admin\":true}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                Equal(2, WarningCount(warnings, ToolboxDiagnosticCode.UnsupportedAdmin), "admin 警告");
                True(config.Categories[0].Tools[0].Admin, "admin 不被修改");
            });

            Run("C22", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"目录\",\"type\":\"folder\",\"path\":\".\",\"arguments\":\"/x\"}," +
                    "{\"name\":\"URI\",\"type\":\"uri\",\"path\":\"ms-settings:display\",\"arguments\":\"/y\"}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                Equal(2, WarningCount(warnings, ToolboxDiagnosticCode.UnsupportedArguments), "arguments 警告");
                Equal("/x", config.Categories[0].Tools[0].Arguments, "arguments 不被修改");
            });

            Run("C23", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"目录\",\"path\":\".\",\"admin\":true}," +
                    "{\"name\":\"URI\",\"path\":\"ms-settings:display\",\"arguments\":\"/y\"}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                Equal(1, WarningCount(warnings, ToolboxDiagnosticCode.UnsupportedAdmin), "auto admin 警告");
                Equal(1, WarningCount(warnings, ToolboxDiagnosticCode.UnsupportedArguments), "auto arguments 警告");
            });

            Run("C24", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"一\",\"tools\":[" +
                    "{\"name\":\"同名\",\"type\":\"folder\",\"path\":\".\"}]}," +
                    "{\"name\":\"二\",\"tools\":[" +
                    "{\"name\":\"同名\",\"type\":\"uri\",\"path\":\"ms-settings:display\"}]}]}");
                Equal(0, ToolboxDiagnostics.Analyze(config, caseDirectory).Count, "有效配置无警告");
            });

            RunReadOnlyAnalysis();
        }

        private static void RunReadOnlyAnalysis()
        {
            Run("A01", delegate
            {
                string existing = CasePath("analysis-existing.exe");
                File.WriteAllText(existing, "probe");
                string existingJson = JsonPath(existing);
                string missingJson = JsonPath(CasePath("analysis-missing-folder"));
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"一\",\"tools\":[" +
                    "{\"name\":\"存在\",\"type\":\"file\",\"path\":\"" + existingJson + "\"}," +
                    "{\"name\":\"缺失\",\"type\":\"folder\",\"path\":\"" + missingJson + "\"}]}," +
                    "{\"name\":\"二\",\"tools\":[" +
                    "{\"name\":\"再次存在\",\"type\":\"file\",\"path\":\"" + existingJson + "\"}]}]}");
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                Equal(3, result.TotalTargets, "分析目标总数");
                Equal(1, result.MissingCount, "分析缺失数");
                Equal(ToolAnalysisStatus.Present, result.Items[0].Status, "存在文件状态");
                Equal(ToolAnalysisStatus.Missing, result.Items[1].Status, "缺失目录状态");
                Equal(2, result.Items[2].Tool.CategoryIndex, "分析分类来源");
                Equal("二", result.Items[2].Tool.Category, "分析分类名称");
            });

            Run("A02", delegate
            {
                string directory = CasePath("analysis-auto-directory");
                Directory.CreateDirectory(directory);
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"目录\",\"path\":\"" + JsonPath(directory) + "\"}," +
                    "{\"name\":\"缺失\",\"path\":\"analysis-auto-missing.exe\"}," +
                    "{\"name\":\"URI\",\"path\":\"ms-settings:display\"}]}]}");
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                Equal(ToolTargetType.Folder, result.Items[0].Target.Type, "auto 存在目录");
                Equal(ToolTargetType.File, result.Items[1].Target.Type, "auto 缺失路径");
                Equal(ToolAnalysisStatus.UriNotChecked, result.Items[2].Status, "URI 状态");
                Equal(1, result.MissingCount, "URI 不计缺失");
            });

            Run("A03", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"坏路径\",\"type\":\"file\",\"path\":\"bad\\u0000path\"}," +
                    "{\"name\":\"URI\",\"type\":\"uri\",\"path\":\"ms-settings:display\"}]}]}");
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                Equal(ToolAnalysisStatus.InvalidTarget, result.Items[0].Status, "无效目标状态");
                Equal(ToolAnalysisStatus.UriNotChecked, result.Items[1].Status, "后续目标继续分析");
                Equal(0, result.MissingCount, "无效目标不计缺失");
                Contains("本地路径无效", result.Items[0].ErrorMessage, "无效目标原因");
            });

            Run("A04", delegate
            {
                string suffix = Guid.NewGuid().ToString("N");
                string first = "UNICHER_MISSING_A_" + suffix;
                string second = "UNICHER_MISSING_B_" + suffix;
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"一个变量\",\"path\":\"%" + first + "%/missing.exe\"}," +
                    "{\"name\":\"多个变量\",\"path\":\"%" + first + "%/%" + second +
                    "%/%" + first.ToLowerInvariant() + "%/missing.exe\"}]}]}");
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                Equal(2, result.EnvironmentVariableIssueCount, "环境变量问题按工具计数");
                Equal(0, result.MissingCount, "未展开目标不计缺失");
                Equal(ToolAnalysisStatus.UndefinedEnvironmentVariable, result.Items[0].Status, "未定义变量状态");
                Equal(1, result.Items[0].MissingEnvironmentVariables.Count, "单个变量名");
                Equal(2, result.Items[1].MissingEnvironmentVariables.Count, "变量名忽略大小写去重");
                Equal(first, result.Items[0].MissingEnvironmentVariables[0], "未定义变量名称");
            });

            Run("A05", delegate
            {
                string name = "UNICHER_DEFINED_" + Guid.NewGuid().ToString("N");
                string previous = Environment.GetEnvironmentVariable(name);
                try
                {
                    Environment.SetEnvironmentVariable(name, caseDirectory);
                    ToolboxConfig config = LoadJson(
                        "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                        "{\"name\":\"目录\",\"type\":\"folder\",\"path\":\"%" + name + "%\"}]}]}");
                    ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                    Equal(ToolAnalysisStatus.Present, result.Items[0].Status, "已定义变量状态");
                    Equal(0, result.EnvironmentVariableIssueCount, "已定义变量无问题");
                }
                finally
                {
                    Environment.SetEnvironmentVariable(name, previous);
                }
            });

            Run("A06", delegate
            {
                string suffix = Guid.NewGuid().ToString("N");
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"URI\",\"type\":\"uri\"," +
                    "\"path\":\"custom-tool://localhost/%UNICHER_URI_" + suffix + "%\"}," +
                    "{\"name\":\"目录\",\"type\":\"folder\",\"path\":\".\"," +
                    "\"arguments\":\"%UNICHER_ARGUMENT_" + suffix + "%\"}]}]}");
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                Equal(ToolAnalysisStatus.UriNotChecked, result.Items[0].Status, "URI 不检查变量");
                Equal(ToolAnalysisStatus.Present, result.Items[1].Status, "参数不检查变量");
                Equal(0, result.EnvironmentVariableIssueCount, "URI 与参数变量跳过");
            });

            Run("A07", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"一\",\"path\":\"analysis-duplicate-missing.exe\"}," +
                    "{\"name\":\"二\",\"path\":\"analysis-duplicate-missing.exe\"}]}]}");
                List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                Equal(1, WarningCount(warnings, ToolboxDiagnosticCode.DuplicateToolPath), "重复诊断保持原规则");
                Equal(2, result.TotalTargets, "重复工具均保留");
                Equal(2, result.MissingCount, "缺失统计按工具项计数");
            });

            Run("A08", delegate
            {
                ToolboxConfig config = LoadJson(
                    "{\"categories\":[{\"name\":\"旧\",\"tools\":[" +
                    "{\"name\":\"工具\",\"path\":\"tool.exe\"}]}]}");
                ToolItem original = config.FlattenTools()[0];
                string snippet = ToolJsonSnippet.Serialize(original);
                ToolItem copy = LoadJson(
                    "{\"categories\":[{\"name\":\"副本\",\"tools\":[" + snippet + "]}]}")
                    .FlattenTools()[0];
                Equal(original.Name, copy.Name, "JSON 名称往返");
                Equal(original.Path, copy.Path, "JSON 路径往返");
                Equal("auto", copy.Type, "JSON 保留规范化类型");
                Equal(false, copy.Admin, "JSON 默认 admin");
                Equal(string.Empty, copy.Arguments, "JSON 默认 arguments");
                Equal(string.Empty, copy.Note, "JSON 默认 note");
                True(snippet.IndexOf("Category", StringComparison.Ordinal) < 0, "JSON 不含界面分类属性");
            });

            Run("A09", delegate
            {
                ToolItem original = Tool("中文 \"名称\"", "file", "D:/目录/tool.exe");
                original.Note = "第一行\r\n第二行 \\ \"引号\"";
                original.Arguments = "/c \"hello world\"";
                string snippet = ToolJsonSnippet.Serialize(original);
                ToolItem copy = LoadJson(
                    "{\"categories\":[{\"name\":\"副本\",\"tools\":[" + snippet + "]}]}")
                    .FlattenTools()[0];
                Equal(original.Name, copy.Name, "JSON 中文引号往返");
                Equal(original.Path, copy.Path, "JSON 中文路径往返");
                Equal(original.Note, copy.Note, "JSON 换行转义往返");
                Equal(original.Arguments, copy.Arguments, "JSON 参数转义往返");
            });

            Run("A10", delegate
            {
                string path = NewJsonPath();
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"目录\",\"type\":\"folder\",\"path\":\".\"}]}]}",
                    false);
                byte[] before = File.ReadAllBytes(path);
                int fileCount = Directory.GetFiles(caseDirectory).Length;
                ToolboxConfig config = ToolboxConfig.Load(path);
                ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, caseDirectory);
                string snippet = ToolJsonSnippet.Serialize(result.Items[0].Tool);
                byte[] after = File.ReadAllBytes(path);
                Equal(before.Length, after.Length, "分析配置字节长度不变");
                for (int index = 0; index < before.Length; index++)
                {
                    Equal(before[index], after[index], "分析配置字节不变");
                }
                Equal(fileCount, Directory.GetFiles(caseDirectory).Length, "分析不生成文件");
                True(snippet.Length > 0, "内存 JSON 已生成");
            });

            Run("A11", delegate
            {
                ToolItem tool = Tool("启动器目录", "folder", ".");
                string snippet = ToolJsonSnippet.Serialize(tool);
                Contains("\r\n  \"admin\": false,", snippet, "复制片段为缩进 JSON");
                Contains("\"tags\": [ ]", snippet, "复制片段空数组缩进格式");
                True(snippet.Replace("\r\n", string.Empty).IndexOf('\n') < 0,
                    "复制片段换行全部使用 CRLF");
                True(snippet.IndexOf("categories", StringComparison.Ordinal) < 0,
                    "复制片段不含外层 categories");
                ToolItem copy = LoadJson(
                    "{\"categories\":[{\"name\":\"副本\",\"tools\":[" + snippet + "]}]}")
                    .FlattenTools()[0];
                Equal("启动器目录", copy.Name, "缩进片段可解析");
                Equal("folder", copy.Type, "缩进片段保留类型");
            });
        }

        private static void RunLaunchErrorClassification()
        {
            Run("E01", delegate
            {
                ToolLaunchException ex = ExpectResolveError(
                    Tool("坏路径", "file", "bad\0path"),
                    caseDirectory);
                Equal(ToolLaunchErrorKind.InvalidPath, ex.Kind, "无效路径分类");
                Equal("path", ex.Field, "无效路径字段");
            });

            Run("E02-CORE", delegate
            {
                ToolLaunchException ex = ToolLauncher.ClassifyShellException(
                    new Win32Exception(1155));
                Equal(ToolLaunchErrorKind.NoShellAssociation, ex.Kind, "无 Shell 关联");
            });

            Run("E03-CORE", delegate
            {
                ToolLaunchException ex = ToolLauncher.ClassifyShellException(
                    new Win32Exception(193));
                Equal(ToolLaunchErrorKind.StartFailed, ex.Kind, "第三方启动失败");
            });

            Run("E04-CORE", delegate
            {
                ToolLaunchException ex = ToolLauncher.ClassifyShellException(
                    new Win32Exception(2));
                Equal(ToolLaunchErrorKind.FileNotFound, ex.Kind, "Shell 文件竞争缺失");
            });

            Run("E05-CORE", delegate
            {
                ToolLaunchException ex = ToolLauncher.ClassifyShellException(
                    new Win32Exception(3));
                Equal(ToolLaunchErrorKind.DirectoryNotFound, ex.Kind, "Shell 目录竞争缺失");
            });

            Run("E06", delegate
            {
                ToolLaunchException ex = ExpectLaunchError(
                    Tool("目录提权", "folder", "."),
                    caseDirectory,
                    true);
                Equal(ToolLaunchErrorKind.UnsupportedOption, ex.Kind, "目录提权分类");
                Equal("admin", ex.Field, "目录提权字段");
            });
        }

        private static void RunConfigurationSources()
        {
            Run("S01", delegate
            {
                string dir = NewCaseDirectory("s01");
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                Equal(ToolboxConfigSource.EmbeddedTemplate, snapshot.Source, "模板来源");
                True(!snapshot.ExternalFileExists, "无外部文件标记");
                True(snapshot.Config.Categories.Count > 0, "模板含分类");
                Equal(0, Directory.GetFiles(dir).Length, "模板加载不生成文件");
            });

            Run("S02", delegate
            {
                string dir = NewCaseDirectory("s02");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path, "{\"categories\":[{\"name\":\"自定义\",\"tools\":[]}]}", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                Equal(ToolboxConfigSource.ExternalFile, snapshot.Source, "外置优先");
                Equal("自定义", snapshot.Config.Categories[0].Name, "读取外置内容");
                True(snapshot.ExternalFileExists, "外部文件标记");
                Equal(File.ReadAllBytes(path).Length, snapshot.Bytes.Length, "快照字节长度");
            });

            Run("S03", delegate
            {
                string dir = NewCaseDirectory("s03");
                WriteJson(Path.Combine(dir, "unicher-config.json"),
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[],}]}", false);
                ToolboxConfigException ex = ExpectStoreLoadError(dir);
                Equal(ConfigErrorKind.JsonSyntax, ex.Kind, "损坏外置报错不回退");
            });

            Run("S04", delegate
            {
                string dir = NewCaseDirectory("s04");
                Directory.CreateDirectory(Path.Combine(dir, "unicher-config.json"));
                ToolboxConfigException ex = ExpectStoreLoadError(dir);
                Equal(ConfigErrorKind.Read, ex.Kind, "不可读外置报错");
            });

            Run("S05", delegate
            {
                string dir = NewCaseDirectory("s05");
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                Equal(4, snapshot.Config.Categories.Count, "模板分类数");
                Equal("CPU", snapshot.Config.Categories[0].Name, "模板首分类");
                Equal("CPU-Z", snapshot.Config.Categories[0].Tools[0].Name, "模板首工具");
                Equal(5, snapshot.Config.FlattenTools().Count, "模板工具数");
            });

            Run("S06", delegate
            {
                string dir = NewCaseDirectory("s06");
                string legacyPath = Path.Combine(
                    dir, ToolboxConfigStore.LegacyConfigFileName);
                byte[] legacyBytes = new UTF8Encoding(false).GetBytes(
                    "{\"categories\":[{\"name\":\"旧配置\",\"tools\":[]}]}");
                File.WriteAllBytes(legacyPath, legacyBytes);
                DateTime legacyTime = File.GetLastWriteTimeUtc(legacyPath);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                Equal(ToolboxConfigSource.EmbeddedTemplate, snapshot.Source, "仅旧文件使用模板");
                True(!snapshot.ExternalFileExists, "旧文件不算外置配置");
                True(snapshot.Config.Categories[0].Name != "旧配置", "不读取旧文件内容");
                AssertFileBytes(legacyBytes, legacyPath, "仅旧文件加载后字节不变");
                Equal(legacyTime, File.GetLastWriteTimeUtc(legacyPath), "仅旧文件加载后时间戳不变");
                Equal(1, Directory.GetFiles(dir).Length, "加载不生成其他文件");
            });

            Run("S07", delegate
            {
                string dir = NewCaseDirectory("s07");
                string path = Path.Combine(dir, ToolboxConfigStore.ConfigFileName);
                WriteJson(path, "{\"categories\":[{\"name\":\"新配置\",\"tools\":[]}]}", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                Equal(ToolboxConfigSource.ExternalFile, snapshot.Source, "仅新文件读取外置");
                Equal("新配置", snapshot.Config.Categories[0].Name, "读取新文件内容");
                True(snapshot.ExternalFileExists, "新文件标记外置");
            });

            Run("S08", delegate
            {
                string dir = NewCaseDirectory("s08");
                WriteJson(
                    Path.Combine(dir, ToolboxConfigStore.LegacyConfigFileName),
                    "{\"categories\":[{\"name\":\"旧配置\",\"tools\":[]}]}",
                    false);
                WriteJson(
                    Path.Combine(dir, ToolboxConfigStore.ConfigFileName),
                    "{\"categories\":[{\"name\":\"新配置\",\"tools\":[]}]}",
                    false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                Equal(ToolboxConfigSource.ExternalFile, snapshot.Source, "两者都在读取外置");
                Equal("新配置", snapshot.Config.Categories[0].Name, "新文件优先");
                Equal(2, Directory.GetFiles(dir).Length, "加载不删除旧文件");
            });
        }

        private static void RunConfigurationSave()
        {
            Run("W01", delegate
            {
                string dir = NewCaseDirectory("w01");
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfigSnapshot saved = ToolboxConfigStore.Save(
                    SingleCategoryConfig("编辑", Tool("工具A", "folder", ".")),
                    snapshot);
                string path = Path.Combine(dir, "unicher-config.json");
                True(File.Exists(path), "首次保存生成配置");
                Equal(ToolboxConfigSource.ExternalFile, saved.Source, "保存后外置来源");
                Equal("编辑", ToolboxConfig.Load(path).Categories[0].Name, "磁盘内容");
                Equal(1, Directory.GetFiles(dir).Length, "目录只有配置文件");
            });

            Run("W02", delegate
            {
                string dir = NewCaseDirectory("w02");
                ToolboxConfigSnapshot first = ToolboxConfigStore.Save(
                    SingleCategoryConfig("一", Tool("工具A", "folder", ".")),
                    ToolboxConfigStore.Load(dir));
                ToolboxConfig second = SingleCategoryConfig("一", Tool("工具A", "folder", "."));
                ToolCategory extra = new ToolCategory();
                extra.Name = "二";
                extra.Tools = new List<ToolItem>();
                second.Categories.Add(extra);
                ToolboxConfigStore.Save(second, first);
                string dir2 = Path.Combine(dir, "unicher-config.json");
                Equal(1, Directory.GetFiles(dir).Length, "二次保存不产生额外文件");
                True(!File.Exists(dir + "\\unicher-config.json.bak"), "无备份文件");
                True(!File.Exists(dir + "\\unicher-config.json.tmp"), "无临时文件残留");
                Equal(2, ToolboxConfig.Load(dir2).Categories.Count, "内容已更新");
            });

            Run("W03", delegate
            {
                string dir = NewCaseDirectory("w03");
                ToolboxConfig edited = SingleCategoryConfig(
                    "分类", Tool("占位", "folder", "."));
                ToolItem tool = edited.Categories[0].Tools[0];
                tool.Name = "中文 \"名称\"";
                tool.Type = "file";
                tool.Path = "D:/目录/tool.exe";
                tool.Admin = true;
                tool.Arguments = "/c \"hello world\"";
                tool.Note = "第一行\r\n第二行 \\ \"引号\"";
                tool.Version = "2.0.1";
                tool.Source = "内部 来源";
                tool.Sha256 = new string('B', 64);
                tool.Tags = new List<string> { "硬件", "CPU" };
                ToolboxConfigStore.Save(edited, ToolboxConfigStore.Load(dir));
                ToolItem loaded = ToolboxConfig.Load(
                    Path.Combine(dir, "unicher-config.json")).FlattenTools()[0];
                Equal("中文 \"名称\"", loaded.Name, "名称往返");
                Equal("file", loaded.Type, "类型往返");
                Equal("D:/目录/tool.exe", loaded.Path, "路径往返");
                Equal(true, loaded.Admin, "admin 往返");
                Equal("/c \"hello world\"", loaded.Arguments, "参数往返");
                Equal("第一行\r\n第二行 \\ \"引号\"", loaded.Note, "说明往返");
                Equal("2.0.1", loaded.Version, "version 往返");
                Equal("内部 来源", loaded.Source, "source 往返");
                Equal(new string('B', 64), loaded.Sha256, "sha256 往返");
                Equal(2, loaded.Tags.Count, "tags 数量往返");
                Equal("硬件", loaded.Tags[0], "tags 首项往返");
                Equal("CPU", loaded.Tags[1], "tags 次项往返");
            });

            Run("W04", delegate
            {
                string dir = NewCaseDirectory("w04");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\"}]}]}", false);
                byte[] before = File.ReadAllBytes(path);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxSaveException ex = ExpectSaveError(
                    SingleCategoryConfig("A", Tool(" ", "folder", ".")), snapshot);
                Equal(ToolboxSaveErrorKind.Validation, ex.Kind, "校验失败分类");
                True(ex.InnerException is ToolboxConfigException, "保留定位异常");
                AssertFileBytes(before, path, "校验失败原配置不变");
                True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "校验失败无临时文件");
            });

            Run("W05", delegate
            {
                string dir = NewCaseDirectory("w05");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path, "{\"categories\":[{\"name\":\"A\",\"tools\":[]}]}", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                WriteJson(path, "{\"categories\":[{\"name\":\"B\",\"tools\":[]}]}", false);
                ToolboxSaveException ex = ExpectSaveError(
                    SingleCategoryConfig("C", Tool("T", "folder", ".")), snapshot);
                Equal(ToolboxSaveErrorKind.ExternalModified, ex.Kind, "外部修改阻断");
                AssertFileBytes(
                    new UTF8Encoding(false).GetBytes("{\"categories\":[{\"name\":\"B\",\"tools\":[]}]}"),
                    path, "保持外部内容");
            });

            Run("W06", delegate
            {
                string dir = NewCaseDirectory("w06");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path, "{\"categories\":[{\"name\":\"A\",\"tools\":[]}]}", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                File.Delete(path);
                ToolboxSaveException ex = ExpectSaveError(
                    SingleCategoryConfig("A", Tool("T", "folder", ".")), snapshot);
                Equal(ToolboxSaveErrorKind.ExternalModified, ex.Kind, "外部删除阻断");
                True(!File.Exists(path), "未重新创建文件");
            });

            Run("W07", delegate
            {
                string dir = NewCaseDirectory("w07");
                string path = Path.Combine(dir, "unicher-config.json");
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                WriteJson(path, "{\"categories\":[{\"name\":\"A\",\"tools\":[]}]}", false);
                ToolboxSaveException ex = ExpectSaveError(
                    SingleCategoryConfig("C", Tool("T", "folder", ".")), snapshot);
                Equal(ToolboxSaveErrorKind.ExternalModified, ex.Kind, "外部创建阻断");
                Equal("A", ToolboxConfig.Load(path).Categories[0].Name, "保留外部内容");
            });

            Run("W08", delegate
            {
                string dir = NewCaseDirectory("w08");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\",\"futureField\":[\"x\"]}]}]}", false);
                byte[] before = File.ReadAllBytes(path);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxSaveException ex = ExpectSaveError(
                    SingleCategoryConfig("A", Tool("T", "folder", ".")), snapshot);
                Equal(ToolboxSaveErrorKind.UnknownField, ex.Kind, "未知字段阻断");
                Equal(1, ex.UnknownFields.Count, "未知字段数量");
                Equal("categories[1].tools[1].futureField", ex.UnknownFields[0], "未知字段位置");
                AssertFileBytes(before, path, "未知字段原配置不变");
            });

            Run("W09", delegate
            {
                string dir = NewCaseDirectory("w09");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\"}]}]}", false);
                byte[] before = File.ReadAllBytes(path);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                using (FileStream stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    ToolboxSaveException ex = ExpectSaveError(
                        SingleCategoryConfig("A", Tool("新", "folder", ".")), snapshot);
                    Equal(ToolboxSaveErrorKind.ReplaceFailed, ex.Kind, "占用时替换失败");
                }
                AssertFileBytes(before, path, "占用时原配置不变");
                True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "占用时无临时残留");
            });

            Run("W10", delegate
            {
                string dir = NewCaseDirectory("w10");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\"}]}]}", false);
                byte[] before = File.ReadAllBytes(path);
                File.SetAttributes(path, FileAttributes.ReadOnly);
                try
                {
                    ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                    ToolboxSaveException ex = ExpectSaveError(
                        SingleCategoryConfig("A", Tool("新", "folder", ".")), snapshot);
                    Equal(ToolboxSaveErrorKind.ReplaceFailed, ex.Kind, "只读目标替换失败");
                }
                finally
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                }
                AssertFileBytes(before, path, "只读时原配置不变");
                True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "只读时无临时残留");
            });

            Run("W11", delegate
            {
                string dir = NewCaseDirectory("w11");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T1\",\"path\":\"tools/a.exe\"}," +
                    "{\"name\":\"T2\",\"path\":\"%NO_SUCH_ENV%/b.exe\"}]}]}", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfig edited = ToolboxConfig.Load(path);
                edited.Categories[0].Name = "B";
                ToolboxConfigStore.Save(edited, snapshot);
                List<ToolItem> loaded = ToolboxConfig.Load(path).FlattenTools();
                Equal("B", loaded[0].Category, "修改后保存内容已更新");
                Equal("tools/a.exe", loaded[0].Path, "相对路径原文保留");
                Equal("%NO_SUCH_ENV%/b.exe", loaded[1].Path, "环境变量原文保留");
            });

            Run("W12", delegate
            {
                string dir = NewCaseDirectory("w12");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\"}]}]}", false);
                WriteJson(Path.Combine(dir, "unicher-config.json.tmp"), "垃圾", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfigStore.Save(
                    SingleCategoryConfig("A", Tool("新", "folder", ".")), snapshot);
                True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "临时文件已清理");
                Equal("新", ToolboxConfig.Load(path).Categories[0].Tools[0].Name, "保存内容正确");
            });

            Run("W13", delegate
            {
                string dir = NewCaseDirectory("w13");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\"}]}]}", false);
                DateTime fixedTime = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(path, fixedTime);
                DateTime expectedTime = File.GetLastWriteTimeUtc(path);
                byte[] before = File.ReadAllBytes(path);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfigSnapshot saved = ToolboxConfigStore.Save(
                    ToolboxConfig.Load(path), snapshot);
                AssertFileBytes(before, path, "无改动保存原字节不变");
                Equal(expectedTime, File.GetLastWriteTimeUtc(path), "无改动保存时间戳不变");
                Equal(ToolboxConfigSource.ExternalFile, saved.Source, "无改动返回外置快照");
                True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "无改动保存无临时文件");
                Equal(1, Directory.GetFiles(dir).Length, "无改动保存目录不变");
            });

            Run("W14", delegate
            {
                string dir = NewCaseDirectory("w14");
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfigSnapshot saved = ToolboxConfigStore.Save(
                    ToolboxConfigStore.Load(dir).Config, snapshot);
                string path = Path.Combine(dir, "unicher-config.json");
                Equal(ToolboxConfigSource.EmbeddedTemplate, saved.Source, "模板无改动仍为内嵌来源");
                True(!saved.ExternalFileExists, "模板无改动未标记外置文件");
                True(!File.Exists(path), "模板无改动不新建配置");
                Equal(0, Directory.GetFiles(dir).Length, "模板无改动目录为空");
            });

            Run("W15", delegate
            {
                string dir = NewCaseDirectory("w15");
                string path = Path.Combine(dir, "unicher-config.json");
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfigStore.Save(
                    SingleCategoryConfig("A", Tool("T", "folder", ".")), snapshot);
                byte[] bytes = File.ReadAllBytes(path);
                True(!(bytes.Length >= 3 && bytes[0] == 0xEF &&
                    bytes[1] == 0xBB && bytes[2] == 0xBF), "缩进输出无 BOM");
                string text = new UTF8Encoding(false).GetString(bytes);
                Contains("\r\n  \"categories\": [\r\n", text, "输出为 2 空格缩进 JSON");
                Contains("\"tags\": [ ]", text, "空数组按缩进序列化器输出");
                True(text.Replace("\r\n", string.Empty).IndexOf('\n') < 0,
                    "换行全部使用 CRLF");
                int adminIndex = text.IndexOf("\"admin\"", StringComparison.Ordinal);
                int argumentsIndex = text.IndexOf("\"arguments\"", StringComparison.Ordinal);
                True(adminIndex >= 0 && argumentsIndex > adminIndex, "字段仍按字母序输出");
                ToolboxConfig loaded = ToolboxConfig.Load(path);
                Equal("A", loaded.Categories[0].Name, "缩进输出可重新加载");
                Equal(1, Directory.GetFiles(dir).Length, "缩进保存无额外文件");
            });

            Run("W16", delegate
            {
                string dir = NewCaseDirectory("w16");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path, "{\"categories\":[{\"name\":\"A\",\"tools\":[]}]}", false);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfig unchanged = ToolboxConfig.Load(path);
                WriteJson(path, "{\"categories\":[{\"name\":\"B\",\"tools\":[]}]}", false);
                ToolboxSaveException ex = ExpectSaveError(unchanged, snapshot);
                Equal(ToolboxSaveErrorKind.ExternalModified, ex.Kind, "无改动仍阻断外部修改");
                AssertFileBytes(
                    new UTF8Encoding(false).GetBytes(
                        "{\"categories\":[{\"name\":\"B\",\"tools\":[]}]}"),
                    path, "外部内容保留");
            });

            Run("W17", delegate
            {
                string dir = NewCaseDirectory("w17");
                string path = Path.Combine(dir, "unicher-config.json");
                WriteJson(path,
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\",\"futureField\":[\"x\"]}]}]}", false);
                byte[] before = File.ReadAllBytes(path);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxSaveException ex = ExpectSaveError(
                    ToolboxConfig.Load(path), snapshot);
                Equal(ToolboxSaveErrorKind.UnknownField, ex.Kind, "无改动仍阻断未知字段");
                Equal(1, ex.UnknownFields.Count, "未知字段数量");
                AssertFileBytes(before, path, "未知字段原配置不变");
            });

            Run("W18", delegate
            {
                string dir = NewCaseDirectory("w18");
                string legacyPath = Path.Combine(
                    dir, ToolboxConfigStore.LegacyConfigFileName);
                byte[] legacyBytes = new UTF8Encoding(false).GetBytes(
                    "{\"categories\":[{\"name\":\"旧配置\",\"tools\":[]}]}");
                File.WriteAllBytes(legacyPath, legacyBytes);
                DateTime legacyTime = File.GetLastWriteTimeUtc(legacyPath);
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(dir);
                ToolboxConfigSnapshot saved = ToolboxConfigStore.Save(
                    SingleCategoryConfig("新配置", Tool("T", "folder", ".")), snapshot);
                string path = Path.Combine(dir, ToolboxConfigStore.ConfigFileName);
                True(File.Exists(path), "保存生成新配置文件");
                Equal(ToolboxConfigSource.ExternalFile, saved.Source, "保存后读新文件");
                Equal("新配置", ToolboxConfig.Load(path).Categories[0].Name, "新文件内容");
                AssertFileBytes(legacyBytes, legacyPath, "保存不修改旧文件");
                Equal(legacyTime, File.GetLastWriteTimeUtc(legacyPath), "保存不改旧文件时间戳");
                Equal(2, Directory.GetFiles(dir).Length, "保存不删除旧文件");
            });
        }

        private static void RunUnknownFieldScan()
        {
            Run("UF01", delegate
            {
                List<string> unknown = ScanFields(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\",\"extra\":1,\"futureTags\":[\"x\",\"y\"]}]}]}");
                Equal(2, unknown.Count, "工具级未知字段数");
                Equal("categories[1].tools[1].extra", unknown[0], "extra 位置");
                Equal("categories[1].tools[1].futureTags", unknown[1], "futureTags 位置");
            });

            Run("UF02", delegate
            {
                List<string> unknown = ScanFields(
                    "{\"comment\":\"c\",\"categories\":[{\"name\":\"A\",\"zzz\":true,\"tools\":[]}]}");
                Equal(2, unknown.Count, "根与分类未知字段数");
                Equal("comment", unknown[0], "根级位置");
                Equal("categories[1].zzz", unknown[1], "分类级位置");
            });

            Run("UF03", delegate
            {
                List<string> unknown = ScanFields(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\",\"note\":\"{\\\"tags\\\":[1]}\"," +
                    "\"meta\":{\"a\":{\"b\":1}}}]}]}");
                Equal(1, unknown.Count, "嵌套未知只报一次");
                Equal("categories[1].tools[1].meta", unknown[0], "嵌套未知位置");
            });

            Run("UF04", delegate
            {
                List<string> unknown = ScanFields(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                    "{\"name\":\"T\",\"path\":\".\",\"type\":\"folder\",\"admin\":false," +
                    "\"arguments\":\"\",\"note\":\"\",\"version\":\"1.0\"," +
                    "\"source\":\"来源\",\"sha256\":\"\",\"tags\":[\"x\"]}]}]}");
                Equal(0, unknown.Count, "已知字段不误报");
            });

            Run("UF05", delegate
            {
                byte[] json = new UTF8Encoding(true).GetBytes(
                    "{\"categories\":[{\"name\":\"A\",\"tools\":[]}]}");
                Equal(0, ToolboxJsonFields.FindUnknownFields(json).Count, "BOM 配置不误报");
            });
        }

        private static void RunLnkImport()
        {
            Run("L01", delegate
            {
                string directory = Path.Combine(caseDirectory, "lnk 中文 空格");
                Directory.CreateDirectory(directory);
                string target = Path.Combine(directory, "probe tool.exe");
                File.Copy(probePath, target);
                string link = Path.Combine(directory, "中文 工具.lnk");
                string result = CasePath("l01-should-not-run.txt");
                CreateShortcut(link, target, "--probe " + Quote(result), directory);

                LnkImportSuggestion suggestion = LnkShortcutReader.Read(link);
                Equal("中文 工具", suggestion.Name, "建议名称");
                Equal(target, suggestion.TargetPath, "建议路径");
                Equal("--probe " + Quote(result), suggestion.Arguments, "建议参数");
                True(!suggestion.WorkingDirectoryDiffers, "工作目录一致");
                True(suggestion.TargetExistenceKnown, "可以判断存在性");
                True(suggestion.TargetExists, "目标存在");
                True(!File.Exists(result), "读取不启动目标");

                ToolItem tool = suggestion.ToToolItem();
                Equal("auto", tool.Type, "建议类型");
                Equal(false, tool.Admin, "建议权限");
                Equal(string.Empty, tool.Note, "建议说明为空");
                Equal(suggestion.Name, tool.Name, "建议名称写入工具项");
                Equal(suggestion.TargetPath, tool.Path, "建议路径写入工具项");
            });

            Run("L02", delegate
            {
                string link = CasePath("l02.lnk");
                string arguments = "--probe \"a b\" plain";
                CreateShortcut(link, probePath, arguments, Path.GetDirectoryName(probePath));

                LnkImportSuggestion suggestion = LnkShortcutReader.Read(link);
                Equal(arguments, suggestion.Arguments, "参数原样保留");
                Equal(probePath, suggestion.TargetPath, "目标路径");
            });

            Run("L03", delegate
            {
                string folder = Path.Combine(caseDirectory, "lnk-folder");
                Directory.CreateDirectory(folder);
                string link = CasePath("l03.lnk");
                CreateShortcut(link, folder, string.Empty, folder);

                LnkImportSuggestion suggestion = LnkShortcutReader.Read(link);
                Equal(folder, suggestion.TargetPath, "目录目标路径");
                Equal("auto", suggestion.ToToolItem().Type, "目录目标仍为 auto");
                True(suggestion.TargetExistenceKnown, "可以判断存在性");
                True(suggestion.TargetExists, "目录目标存在");
                True(!suggestion.WorkingDirectoryDiffers, "目录工作目录一致");
            });

            Run("L04", delegate
            {
                string missing = CasePath("l04-missing.exe");
                string link = CasePath("l04.lnk");
                CreateShortcut(link, missing, string.Empty, caseDirectory);

                LnkImportSuggestion suggestion = LnkShortcutReader.Read(link);
                Equal(missing, suggestion.TargetPath, "缺失目标路径");
                True(suggestion.TargetExistenceKnown, "可以判断存在性");
                True(!suggestion.TargetExists, "目标缺失");
            });

            Run("L05", delegate
            {
                string dir = NewCaseDirectory("l05");
                string fake = Path.Combine(dir, "fake.lnk");
                File.WriteAllText(fake, "not a shortcut", new UTF8Encoding(false));
                string notLink = Path.Combine(dir, "note.txt");
                File.WriteAllText(notLink, "x", new UTF8Encoding(false));

                LnkImportException fakeError = ExpectImportError(fake);
                Equal(LnkImportErrorKind.InvalidFormat, fakeError.Kind, "伪造文件分类");
                LnkImportException missingError = ExpectImportError(
                    Path.Combine(dir, "missing.lnk"));
                Equal(LnkImportErrorKind.ReadFailed, missingError.Kind, "缺失文件分类");
                LnkImportException extensionError = ExpectImportError(notLink);
                Equal(LnkImportErrorKind.NotShortcut, extensionError.Kind, "非 lnk 分类");
                Equal(2, Directory.GetFiles(dir).Length, "失败不产生文件");
            });

            Run("L06", delegate
            {
                string dir = NewCaseDirectory("l06");
                string link = Path.Combine(dir, "empty.lnk");
                CreateShortcut(link, string.Empty, string.Empty, string.Empty);

                LnkImportException ex = ExpectImportError(link);
                Equal(LnkImportErrorKind.NoLocalTarget, ex.Kind, "无本地目标分类");

                True(!LnkShortcutReader.IsLocalTargetPath(null), "空目标不支持");
                True(!LnkShortcutReader.IsLocalTargetPath("   "), "空白目标不支持");
                True(
                    !LnkShortcutReader.IsLocalTargetPath(
                        "::{21EC2020-3AEA-1069-A2DD-08002B30309D}"),
                    "命名空间目标不支持");
                True(
                    !LnkShortcutReader.IsLocalTargetPath("https://example.com"),
                    "URI 目标不支持");
                True(
                    LnkShortcutReader.IsLocalTargetPath("C:\\Windows\\notepad.exe"),
                    "盘符路径支持");
                True(
                    LnkShortcutReader.IsLocalTargetPath("%SystemRoot%\\notepad.exe"),
                    "环境变量路径支持");
            });

            Run("L07", delegate
            {
                string dir = NewCaseDirectory("l07");
                string workDirectory = Path.Combine(dir, "work");
                Directory.CreateDirectory(workDirectory);
                string target = Path.Combine(dir, "probe.exe");
                File.Copy(probePath, target);
                string link = Path.Combine(dir, "custom.lnk");
                CreateShortcut(link, target, string.Empty, workDirectory);

                LnkImportSuggestion suggestion = LnkShortcutReader.Read(link);
                Equal(workDirectory, suggestion.WorkingDirectory, "工作目录文本");
                True(suggestion.WorkingDirectoryDiffers, "自定义工作目录标记");
            });

            Run("L08", delegate
            {
                string dir = NewCaseDirectory("l08");
                string target = Path.Combine(dir, "probe.exe");
                File.Copy(probePath, target);
                string link = Path.Combine(dir, "repeat.lnk");
                string result = CasePath("l08-should-not-run.txt");
                CreateShortcut(link, target, "--probe " + Quote(result), dir);
                byte[] before = File.ReadAllBytes(link);
                int filesBefore = Directory.GetFiles(dir).Length;

                LnkImportSuggestion first = null;
                for (int attempt = 0; attempt < 100; attempt++)
                {
                    LnkImportSuggestion current = LnkShortcutReader.Read(link);
                    if (first == null)
                    {
                        first = current;
                    }
                    Equal(first.TargetPath, current.TargetPath, "重复读取路径一致");
                    Equal(first.Arguments, current.Arguments, "重复读取参数一致");
                    Equal(first.Name, current.Name, "重复读取名称一致");
                }

                True(!File.Exists(result), "重复读取不启动目标");
                AssertFileBytes(before, link, "读取不修改快捷方式");
                Equal(filesBefore, Directory.GetFiles(dir).Length, "读取不产生文件");
            });
        }

        private static LnkImportException ExpectImportError(string linkPath)
        {
            try
            {
                LnkShortcutReader.Read(linkPath);
            }
            catch (LnkImportException ex)
            {
                return ex;
            }
            throw new Exception("预期导入错误，但读取成功：" + linkPath);
        }

        private static string NewCaseDirectory(string name)
        {
            string dir = Path.Combine(caseDirectory, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static ToolboxConfig SingleCategoryConfig(string categoryName, ToolItem tool)
        {
            ToolboxConfig config = new ToolboxConfig();
            config.Categories = new List<ToolCategory>();
            ToolCategory category = new ToolCategory();
            category.Name = categoryName;
            category.Tools = new List<ToolItem>();
            category.Tools.Add(tool);
            config.Categories.Add(category);
            return config;
        }

        private static ToolboxConfigException ExpectStoreLoadError(string directory)
        {
            try
            {
                ToolboxConfigStore.Load(directory);
            }
            catch (ToolboxConfigException ex)
            {
                return ex;
            }
            throw new Exception("预期加载错误，但加载成功。");
        }

        private static ToolboxSaveException ExpectSaveError(
            ToolboxConfig edited,
            ToolboxConfigSnapshot snapshot)
        {
            try
            {
                ToolboxConfigStore.Save(edited, snapshot);
            }
            catch (ToolboxSaveException ex)
            {
                return ex;
            }
            throw new Exception("预期保存失败，但保存成功。");
        }

        private static void AssertFileBytes(byte[] expected, string path, string label)
        {
            byte[] actual = File.ReadAllBytes(path);
            Equal(expected.Length, actual.Length, label + "（长度）");
            for (int index = 0; index < expected.Length; index++)
            {
                if (expected[index] != actual[index])
                {
                    True(false, label + "（第 " + index + " 字节）");
                    return;
                }
            }
        }

        private static List<string> ScanFields(string json)
        {
            return ToolboxJsonFields.FindUnknownFields(
                new UTF8Encoding(false).GetBytes(json));
        }

        private static ToolItem Tool(string name, string type, string path)
        {
            ToolItem tool = new ToolItem();
            tool.Name = name;
            tool.Type = type;
            tool.Path = path;
            tool.Arguments = string.Empty;
            tool.Note = string.Empty;
            tool.Version = string.Empty;
            tool.Source = string.Empty;
            tool.Sha256 = string.Empty;
            tool.Tags = new List<string>();
            return tool;
        }

        private static ToolboxConfig LoadJson(string json)
        {
            string path = NewJsonPath();
            WriteJson(path, json, false);
            return ToolboxConfig.Load(path);
        }

        private static string NewJsonPath()
        {
            jsonSequence++;
            return CasePath("config-" + jsonSequence + ".json");
        }

        private static void WriteJson(string path, string json, bool bom)
        {
            File.WriteAllText(path, json, new UTF8Encoding(bom));
        }

        private static string CasePath(string name)
        {
            return Path.Combine(caseDirectory, name);
        }

        private static string JsonPath(string path)
        {
            return path.Replace("\\", "/");
        }

        private static string Quote(string value)
        {
            return "\"" + value + "\"";
        }

        private static ToolboxConfigException ExpectConfigError(string json)
        {
            try
            {
                LoadJson(json);
            }
            catch (ToolboxConfigException ex)
            {
                return ex;
            }
            throw new Exception("预期配置错误，但加载成功。");
        }

        private static ToolLaunchException ExpectLaunchError(
            ToolItem tool,
            string baseDirectory,
            bool admin)
        {
            try
            {
                ToolLauncher.Launch(tool, baseDirectory, admin);
            }
            catch (ToolLaunchException ex)
            {
                return ex;
            }
            throw new Exception("预期启动错误，但启动成功。");
        }

        private static ToolLaunchException ExpectResolveError(
            ToolItem tool,
            string baseDirectory)
        {
            try
            {
                ToolLauncher.ResolveTarget(tool, baseDirectory);
            }
            catch (ToolLaunchException ex)
            {
                return ex;
            }
            throw new Exception("预期路径错误，但解析成功。");
        }

        private static ToolLaunchException ExpectDirectoryError(
            ToolItem tool,
            string baseDirectory)
        {
            try
            {
                ToolLauncher.OpenDirectory(tool, baseDirectory);
            }
            catch (ToolLaunchException ex)
            {
                return ex;
            }
            throw new Exception("预期目录错误，但操作成功。");
        }

        private static int WarningCount(
            List<ToolboxDiagnostic> warnings,
            ToolboxDiagnosticCode code)
        {
            int count = 0;
            foreach (ToolboxDiagnostic warning in warnings)
            {
                if (warning.Code == code)
                {
                    count++;
                }
            }
            return count;
        }

        private static string[] ReadProbe(string path)
        {
            Exception lastError = null;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        return File.ReadAllText(path)
                            .Replace("\r\n", "\n")
                            .Split(new char[] { '\n' });
                    }
                    catch (IOException ex)
                    {
                        lastError = ex;
                    }
                }
                Thread.Sleep(50);
            }
            throw new Exception("等待探针结果超时：" + path, lastError);
        }

        private static void CreateShortcut(
            string linkPath,
            string targetPath,
            string arguments)
        {
            CreateShortcut(linkPath, targetPath, arguments, caseDirectory);
        }

        private static void CreateShortcut(
            string linkPath,
            string targetPath,
            string arguments,
            string workingDirectory)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new Exception("当前 Windows 不支持 WScript.Shell。");
            }

            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { linkPath });
                Type shortcutType = shortcut.GetType();
                SetComProperty(shortcutType, shortcut, "TargetPath", targetPath);
                SetComProperty(shortcutType, shortcut, "Arguments", arguments);
                SetComProperty(shortcutType, shortcut, "WorkingDirectory", workingDirectory);
                shortcutType.InvokeMember(
                    "Save",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.InvokeMethod,
                    null,
                    shortcut,
                    null);
            }
            finally
            {
                if (shortcut != null)
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
                if (shell != null)
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }
        }

        private static void SetComProperty(
            Type type,
            object instance,
            string name,
            object value)
        {
            type.InvokeMember(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.SetProperty,
                null,
                instance,
                new object[] { value });
        }

        private static void DeleteCaseDirectory()
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    if (Directory.Exists(caseDirectory))
                    {
                        Directory.Delete(caseDirectory, true);
                    }
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(100);
                }
                catch (UnauthorizedAccessException)
                {
                    Thread.Sleep(100);
                }
            }
        }

        private static void Run(string id, Action action)
        {
            try
            {
                action();
                passed++;
                Console.WriteLine("PASS " + id);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL " + id + ": " + ex.Message);
                Console.WriteLine(ex.StackTrace);
            }
        }

        private static void True(bool condition, string label)
        {
            if (!condition)
            {
                throw new Exception(label + "：条件不成立。");
            }
        }

        private static void Equal<T>(T expected, T actual, string label)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception(
                    label + "：预期“" + expected + "”，实际“" + actual + "”。");
            }
        }

        private static void EqualIgnoreCase(string expected, string actual, string label)
        {
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception(
                    label + "：预期“" + expected + "”，实际“" + actual + "”。");
            }
        }

        private static void Contains(string expectedPart, string actual, string label)
        {
            if (actual == null || actual.IndexOf(expectedPart, StringComparison.Ordinal) < 0)
            {
                throw new Exception(label + "：未找到“" + expectedPart + "”。");
            }
        }
    }
}
