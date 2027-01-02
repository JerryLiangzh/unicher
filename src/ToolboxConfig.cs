using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace unicher
{
    public enum ConfigErrorKind
    {
        Read,
        JsonSyntax,
        Validation
    }

    public enum ToolboxDiagnosticCode
    {
        DuplicateToolName,
        DuplicateToolPath,
        UnsupportedAdmin,
        UnsupportedArguments
    }

    internal static class ToolboxMessage
    {
        public static string Location(
            int categoryIndex,
            string categoryName,
            int toolIndex,
            string toolName,
            string field)
        {
            string location = string.Empty;
            if (categoryIndex > 0)
            {
                location = "分类 " + categoryIndex;
                if (!string.IsNullOrWhiteSpace(categoryName))
                {
                    location += "「" + categoryName + "」";
                }
            }

            if (toolIndex > 0)
            {
                if (location.Length > 0)
                {
                    location += " / ";
                }
                location += "工具 " + toolIndex;
                if (!string.IsNullOrWhiteSpace(toolName))
                {
                    location += "「" + toolName + "」";
                }
            }

            if (!string.IsNullOrWhiteSpace(field))
            {
                if (location.Length > 0)
                {
                    location += " / ";
                }
                location += "字段 " + field;
            }

            return location.Length == 0 ? string.Empty : location + "：";
        }

        public static string ToolLocation(ToolItem tool, string field)
        {
            return Location(
                tool.CategoryIndex,
                tool.Category,
                tool.ToolIndex,
                tool.Name,
                field);
        }
    }

    public sealed class ToolboxDiagnostic
    {
        public ToolboxDiagnosticCode Code { get; private set; }
        public int CategoryIndex { get; private set; }
        public string CategoryName { get; private set; }
        public int ToolIndex { get; private set; }
        public string ToolName { get; private set; }
        public string Field { get; private set; }
        public string Message { get; private set; }

        internal ToolboxDiagnostic(
            ToolboxDiagnosticCode code,
            ToolCategory category,
            ToolItem tool,
            string field,
            string message)
        {
            Code = code;
            CategoryIndex = tool.CategoryIndex;
            CategoryName = category.Name;
            ToolIndex = tool.ToolIndex;
            ToolName = tool.Name;
            Field = field;
            Message = message;
        }

        public string Format()
        {
            return ToolboxMessage.Location(
                CategoryIndex,
                CategoryName,
                ToolIndex,
                ToolName,
                Field) + Message;
        }
    }

    [DataContract]
    public sealed class ToolboxConfig
    {
        [DataMember(Name = "categories")]
        public List<ToolCategory> Categories { get; set; }

        public static ToolboxConfig Load(string path)
        {
            return Parse(ReadConfigBytes(path));
        }

        internal static byte[] ReadConfigBytes(string path)
        {
            try
            {
                using (FileStream stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (MemoryStream memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    return memory.ToArray();
                }
            }
            catch (IOException ex)
            {
                throw new ToolboxConfigException(
                    ConfigErrorKind.Read,
                    "无法读取配置文件，请确认文件存在且路径正确。",
                    ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new ToolboxConfigException(
                    ConfigErrorKind.Read,
                    "没有权限读取配置文件。",
                    ex);
            }
        }

        public static ToolboxConfig Parse(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            try
            {
                EnsureNoTrailingCommas(bytes);
                DataContractJsonSerializer serializer =
                    new DataContractJsonSerializer(typeof(ToolboxConfig));
                ToolboxConfig config;
                int bomLength = GetUtf8BomLength(bytes);
                using (MemoryStream stream = new MemoryStream(
                    bytes, bomLength, bytes.Length - bomLength, false))
                {
                    config = serializer.ReadObject(stream) as ToolboxConfig;
                }

                if (config == null)
                {
                    throw new ToolboxConfigException(
                        ConfigErrorKind.Validation,
                        "配置文件内容为空。",
                        null);
                }

                config.ValidateAndNormalize();
                return config;
            }
            catch (ToolboxConfigException)
            {
                throw;
            }
            catch (SerializationException ex)
            {
                throw new ToolboxConfigException(
                    ConfigErrorKind.JsonSyntax,
                    "配置 JSON 格式不正确，请检查语法。",
                    ex);
            }
        }

        public static byte[] Serialize(ToolboxConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }

            DataContractJsonSerializer serializer =
                new DataContractJsonSerializer(typeof(ToolboxConfig));
            using (MemoryStream stream = new MemoryStream())
            {
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(
                    stream, new UTF8Encoding(false), false, true))
                {
                    serializer.WriteObject(writer, config);
                    writer.Flush();
                }
                return stream.ToArray();
            }
        }

        public List<ToolItem> FlattenTools()
        {
            List<ToolItem> result = new List<ToolItem>();
            foreach (ToolCategory category in Categories)
            {
                foreach (ToolItem tool in category.Tools)
                {
                    tool.Category = category.Name;
                    result.Add(tool);
                }
            }
            return result;
        }

        private static void EnsureNoTrailingCommas(byte[] bytes)
        {
            bool inString = false;
            bool escaped = false;
            bool afterComma = false;

            for (int index = 0; index < bytes.Length; index++)
            {
                int value = bytes[index];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (value == '\\')
                    {
                        escaped = true;
                    }
                    else if (value == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (afterComma)
                {
                    if (IsJsonWhitespace(value))
                    {
                        continue;
                    }
                    if (value == ']' || value == '}')
                    {
                        throw new ToolboxConfigException(
                            ConfigErrorKind.JsonSyntax,
                            "配置 JSON 格式不正确：不支持尾随逗号。",
                            null);
                    }
                    afterComma = false;
                }

                if (value == '"')
                {
                    inString = true;
                }
                else if (value == ',')
                {
                    afterComma = true;
                }
            }
        }

        private static int GetUtf8BomLength(byte[] bytes)
        {
            if (bytes.Length >= 3 &&
                bytes[0] == 0xEF &&
                bytes[1] == 0xBB &&
                bytes[2] == 0xBF)
            {
                return 3;
            }
            return 0;
        }

        private static bool IsJsonWhitespace(int value)
        {
            return value == ' ' || value == '\t' ||
                   value == '\r' || value == '\n';
        }

        internal void ValidateAndNormalize()
        {
            if (Categories == null)
            {
                throw new ToolboxConfigException(
                    "配置中必须包含 categories 数组。",
                    0,
                    null,
                    0,
                    null,
                    "categories");
            }

            for (int categoryOffset = 0;
                categoryOffset < Categories.Count;
                categoryOffset++)
            {
                int categoryIndex = categoryOffset + 1;
                ToolCategory category = Categories[categoryOffset];
                if (category == null)
                {
                    throw new ToolboxConfigException(
                        "分类不能为 null。",
                        categoryIndex,
                        null,
                        0,
                        null,
                        null);
                }

                category.Name = RequireText(
                    category.Name,
                    "分类名称",
                    categoryIndex,
                    category.Name,
                    0,
                    null,
                    "name");
                if (category.Tools == null)
                {
                    category.Tools = new List<ToolItem>();
                }

                for (int toolOffset = 0; toolOffset < category.Tools.Count; toolOffset++)
                {
                    int toolIndex = toolOffset + 1;
                    ToolItem tool = category.Tools[toolOffset];
                    if (tool == null)
                    {
                        throw new ToolboxConfigException(
                            "分类中包含空工具项。",
                            categoryIndex,
                            category.Name,
                            toolIndex,
                            null,
                            null);
                    }

                    tool.CategoryIndex = categoryIndex;
                    tool.ToolIndex = toolIndex;
                    tool.Name = RequireText(
                        tool.Name,
                        "工具名称",
                        categoryIndex,
                        category.Name,
                        toolIndex,
                        tool.Name,
                        "name");
                    tool.Path = RequireText(
                        tool.Path,
                        "工具路径",
                        categoryIndex,
                        category.Name,
                        toolIndex,
                        tool.Name,
                        "path");
                    tool.Type = NormalizeTargetType(
                        tool.Type,
                        categoryIndex,
                        category.Name,
                        toolIndex,
                        tool.Name);
                    tool.Note = tool.Note ?? string.Empty;
                    tool.Arguments = tool.Arguments ?? string.Empty;
                    tool.Version = tool.Version ?? string.Empty;
                    tool.Source = tool.Source ?? string.Empty;
                    tool.Sha256 = NormalizeSha256(tool.Sha256);
                    if (tool.Sha256.Length > 0 && !IsValidSha256(tool.Sha256))
                    {
                        throw new ToolboxConfigException(
                            "SHA-256 必须是 64 位十六进制字符。",
                            categoryIndex,
                            category.Name,
                            toolIndex,
                            tool.Name,
                            "sha256");
                    }
                    tool.Tags = NormalizeTags(tool.Tags);
                }
            }
        }

        internal static string NormalizeSha256(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }
            return value.Trim();
        }

        internal static bool IsValidSha256(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64)
            {
                return false;
            }

            foreach (char character in value)
            {
                bool isHex =
                    (character >= '0' && character <= '9') ||
                    (character >= 'a' && character <= 'f') ||
                    (character >= 'A' && character <= 'F');
                if (!isHex)
                {
                    return false;
                }
            }
            return true;
        }

        internal static List<string> NormalizeTags(List<string> tags)
        {
            List<string> result = new List<string>();
            if (tags == null)
            {
                return result;
            }

            HashSet<string> seen =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string tag in tags)
            {
                if (string.IsNullOrWhiteSpace(tag))
                {
                    continue;
                }
                string normalized = tag.Trim();
                if (normalized.Length == 0)
                {
                    continue;
                }
                if (seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }
            return result;
        }

        private static string NormalizeTargetType(
            string value,
            int categoryIndex,
            string categoryName,
            int toolIndex,
            string toolName)
        {
            string type = string.IsNullOrWhiteSpace(value)
                ? "auto"
                : value.Trim().ToLowerInvariant();
            if (type == "auto" || type == "file" || type == "folder" || type == "uri")
            {
                return type;
            }

            throw new ToolboxConfigException(
                "仅支持 auto、file、folder、uri。",
                categoryIndex,
                categoryName,
                toolIndex,
                toolName,
                "type");
        }

        private static string RequireText(
            string value,
            string label,
            int categoryIndex,
            string categoryName,
            int toolIndex,
            string toolName,
            string field)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ToolboxConfigException(
                    label + "不能为空。",
                    categoryIndex,
                    categoryName,
                    toolIndex,
                    toolName,
                    field);
            }
            return value.Trim();
        }
    }

    public static class ToolboxDiagnostics
    {
        public static List<ToolboxDiagnostic> Analyze(
            ToolboxConfig config,
            string baseDirectory)
        {
            List<ToolboxDiagnostic> result = new List<ToolboxDiagnostic>();
            Dictionary<string, ToolItem> localPaths =
                new Dictionary<string, ToolItem>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, ToolItem> uriPaths =
                new Dictionary<string, ToolItem>(StringComparer.Ordinal);

            foreach (ToolCategory category in config.Categories)
            {
                Dictionary<string, ToolItem> names =
                    new Dictionary<string, ToolItem>(StringComparer.OrdinalIgnoreCase);
                foreach (ToolItem tool in category.Tools)
                {
                    if (names.ContainsKey(tool.Name))
                    {
                        result.Add(new ToolboxDiagnostic(
                            ToolboxDiagnosticCode.DuplicateToolName,
                            category,
                            tool,
                            "name",
                            "同一分类中存在重复工具名，请确认是否需要区分。"));
                    }
                    else
                    {
                        names.Add(tool.Name, tool);
                    }

                    ToolTarget target;
                    try
                    {
                        target = ToolLauncher.ResolveTarget(tool, baseDirectory);
                    }
                    catch (ToolLaunchException)
                    {
                        // 无效目标仍由列表和实际启动路径报告，不阻断整份配置。
                        continue;
                    }

                    if (target.Type == ToolTargetType.Folder ||
                        target.Type == ToolTargetType.Uri)
                    {
                        string targetKind = target.Type == ToolTargetType.Folder
                            ? "文件夹"
                            : "URI";
                        if (tool.Admin)
                        {
                            result.Add(new ToolboxDiagnostic(
                                ToolboxDiagnosticCode.UnsupportedAdmin,
                                category,
                                tool,
                                "admin",
                                targetKind + "目标不支持 admin:true；请删除该字段或改为 false。"));
                        }
                        if (!string.IsNullOrWhiteSpace(tool.Arguments))
                        {
                            result.Add(new ToolboxDiagnostic(
                                ToolboxDiagnosticCode.UnsupportedArguments,
                                category,
                                tool,
                                "arguments",
                                targetKind + "目标不支持 arguments；请删除该字段或清空。"));
                        }
                    }

                    Dictionary<string, ToolItem> paths = target.Type == ToolTargetType.Uri
                        ? uriPaths
                        : localPaths;
                    if (paths.ContainsKey(target.Location))
                    {
                        result.Add(new ToolboxDiagnostic(
                            ToolboxDiagnosticCode.DuplicateToolPath,
                            category,
                            tool,
                            "path",
                            "与其他工具指向同一目标，请确认是否重复配置。"));
                    }
                    else
                    {
                        paths.Add(target.Location, tool);
                    }
                }
            }
            return result;
        }
    }

    [DataContract]
    public sealed class ToolCategory
    {
        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "tools")]
        public List<ToolItem> Tools { get; set; }
    }

    [DataContract]
    public sealed class ToolItem
    {
        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "path")]
        public string Path { get; set; }

        [DataMember(Name = "type")]
        public string Type { get; set; }

        [DataMember(Name = "admin")]
        public bool Admin { get; set; }

        [DataMember(Name = "arguments")]
        public string Arguments { get; set; }

        [DataMember(Name = "note")]
        public string Note { get; set; }

        [DataMember(Name = "version")]
        public string Version { get; set; }

        [DataMember(Name = "source")]
        public string Source { get; set; }

        [DataMember(Name = "sha256")]
        public string Sha256 { get; set; }

        [DataMember(Name = "tags")]
        public List<string> Tags { get; set; }

        public string Category { get; set; }
        public int CategoryIndex { get; set; }
        public int ToolIndex { get; set; }
    }

    public sealed class ToolboxConfigException : Exception
    {
        public ConfigErrorKind Kind { get; private set; }
        public int CategoryIndex { get; private set; }
        public string CategoryName { get; private set; }
        public int ToolIndex { get; private set; }
        public string ToolName { get; private set; }
        public string Field { get; private set; }

        public ToolboxConfigException(string message)
            : this(ConfigErrorKind.Validation, message, null)
        {
        }

        public ToolboxConfigException(string message, Exception innerException)
            : this(ConfigErrorKind.Validation, message, innerException)
        {
        }

        public ToolboxConfigException(
            ConfigErrorKind kind,
            string message,
            Exception innerException)
            : this(kind, message, innerException, 0, null, 0, null, null)
        {
        }

        public ToolboxConfigException(
            string message,
            int categoryIndex,
            string categoryName,
            int toolIndex,
            string toolName,
            string field)
            : this(
                ConfigErrorKind.Validation,
                message,
                null,
                categoryIndex,
                categoryName,
                toolIndex,
                toolName,
                field)
        {
        }

        internal ToolboxConfigException(
            ConfigErrorKind kind,
            string message,
            Exception innerException,
            int categoryIndex,
            string categoryName,
            int toolIndex,
            string toolName,
            string field)
            : base(message, innerException)
        {
            Kind = kind;
            CategoryIndex = categoryIndex;
            CategoryName = categoryName;
            ToolIndex = toolIndex;
            ToolName = toolName;
            Field = field;
        }

        public string GetUserMessage()
        {
            return ToolboxMessage.Location(
                CategoryIndex,
                CategoryName,
                ToolIndex,
                ToolName,
                Field) + Message;
        }
    }
}
