using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace unicher
{
    public enum ToolAnalysisStatus
    {
        Present,
        Missing,
        UriNotChecked,
        UndefinedEnvironmentVariable,
        InvalidTarget
    }

    public sealed class ToolAnalysisItem
    {
        internal ToolAnalysisItem(ToolItem tool)
        {
            Tool = tool;
            MissingEnvironmentVariables = new List<string>();
            ErrorMessage = string.Empty;
            Status = ToolAnalysisStatus.InvalidTarget;
        }

        public ToolItem Tool { get; private set; }
        public ToolTarget Target { get; internal set; }
        public ToolAnalysisStatus Status { get; internal set; }
        public List<string> MissingEnvironmentVariables { get; private set; }
        public string ErrorMessage { get; internal set; }

        public string GetStatusDescription()
        {
            switch (Status)
            {
                case ToolAnalysisStatus.Present:
                    return "本地存在";
                case ToolAnalysisStatus.Missing:
                    return "本地缺失";
                case ToolAnalysisStatus.UriNotChecked:
                    return "URI 不检查";
                case ToolAnalysisStatus.UndefinedEnvironmentVariable:
                    return "环境变量未定义";
                default:
                    return "目标无效";
            }
        }
    }

    public sealed class ToolboxAnalysisResult
    {
        internal ToolboxAnalysisResult()
        {
            Items = new List<ToolAnalysisItem>();
        }

        public List<ToolAnalysisItem> Items { get; private set; }
        public int TotalTargets { get { return Items.Count; } }
        public int MissingCount { get; internal set; }
        public int EnvironmentVariableIssueCount { get; internal set; }
    }

    public static class ToolboxAnalysis
    {
        public static ToolboxAnalysisResult Analyze(
            ToolboxConfig config,
            string baseDirectory)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }

            ToolboxAnalysisResult result = new ToolboxAnalysisResult();
            foreach (ToolItem tool in config.FlattenTools())
            {
                ToolAnalysisItem item = new ToolAnalysisItem(tool);
                result.Items.Add(item);

                ToolTarget target;
                try
                {
                    target = ToolLauncher.ResolveTarget(tool, baseDirectory);
                }
                catch (ToolLaunchException ex)
                {
                    item.Status = ToolAnalysisStatus.InvalidTarget;
                    item.ErrorMessage = ex.Message;
                    continue;
                }

                item.Target = target;
                if (target.Type == ToolTargetType.Uri)
                {
                    item.Status = ToolAnalysisStatus.UriNotChecked;
                    continue;
                }

                List<string> missingVariables = FindUndefinedEnvironmentVariables(tool.Path);
                item.MissingEnvironmentVariables.AddRange(missingVariables);
                if (missingVariables.Count > 0)
                {
                    item.Status = ToolAnalysisStatus.UndefinedEnvironmentVariable;
                    result.EnvironmentVariableIssueCount++;
                    continue;
                }

                if (ToolLauncher.TargetExists(target))
                {
                    item.Status = ToolAnalysisStatus.Present;
                }
                else
                {
                    item.Status = ToolAnalysisStatus.Missing;
                    result.MissingCount++;
                }
            }
            return result;
        }

        private static List<string> FindUndefinedEnvironmentVariables(string path)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(path))
            {
                return result;
            }

            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int position = 0;
            while (position < path.Length)
            {
                int start = path.IndexOf('%', position);
                if (start < 0)
                {
                    break;
                }
                int end = path.IndexOf('%', start + 1);
                if (end < 0)
                {
                    break;
                }

                if (end > start + 1)
                {
                    string name = path.Substring(start + 1, end - start - 1);
                    if (!IsEnvironmentVariableDefined(name) && names.Add(name))
                    {
                        result.Add(name);
                    }
                }
                position = end + 1;
            }
            return result;
        }

        private static bool IsEnvironmentVariableDefined(string name)
        {
            try
            {
                return Environment.GetEnvironmentVariable(name) != null;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }

    public static class ToolJsonSnippet
    {
        public static string Serialize(ToolItem tool)
        {
            if (tool == null)
            {
                throw new ArgumentNullException("tool");
            }

            DataContractJsonSerializer serializer =
                new DataContractJsonSerializer(typeof(ToolItem));
            using (MemoryStream stream = new MemoryStream())
            {
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(
                    stream, new UTF8Encoding(false), false, true))
                {
                    serializer.WriteObject(writer, tool);
                    writer.Flush();
                }
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }

    public static class ToolboxSearch
    {
        public static bool MatchesQuery(ToolItem tool, string query)
        {
            if (string.IsNullOrEmpty(query))
            {
                return true;
            }

            return ContainsIgnoreCase(tool.Name, query) ||
                   ContainsIgnoreCase(tool.Category, query) ||
                   ContainsIgnoreCase(tool.Note, query) ||
                   ContainsIgnoreCase(tool.Path, query) ||
                   ContainsIgnoreCase(tool.Type, query) ||
                   MatchesTagsQuery(tool.Tags, query);
        }

        private static bool MatchesTagsQuery(List<string> tags, string query)
        {
            if (tags == null)
            {
                return false;
            }
            foreach (string tag in tags)
            {
                if (ContainsIgnoreCase(tag, query))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsIgnoreCase(string text, string query)
        {
            return text != null &&
                   text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
