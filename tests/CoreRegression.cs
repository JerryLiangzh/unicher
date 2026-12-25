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
                RunTargetBaseline();
                RunDiagnostics();
                RunLaunchErrorClassification();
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

        private static ToolItem Tool(string name, string type, string path)
        {
            ToolItem tool = new ToolItem();
            tool.Name = name;
            tool.Type = type;
            tool.Path = path;
            tool.Arguments = string.Empty;
            tool.Note = string.Empty;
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
                SetComProperty(shortcutType, shortcut, "WorkingDirectory", caseDirectory);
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
