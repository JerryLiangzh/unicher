using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace unicher
{
    public enum ToolboxConfigSource
    {
        ExternalFile,
        EmbeddedTemplate
    }

    // 一次成功加载的结果。Bytes 是本次实际解析的字节（外置文件内容或内嵌模板内容），
    // 保存时用于和磁盘当前字节做冲突比对。
    public sealed class ToolboxConfigSnapshot
    {
        internal ToolboxConfigSnapshot(
            ToolboxConfig config,
            ToolboxConfigSource source,
            string configPath,
            bool externalFileExists,
            byte[] bytes)
        {
            Config = config;
            Source = source;
            ConfigPath = configPath;
            ExternalFileExists = externalFileExists;
            Bytes = bytes;
        }

        public ToolboxConfig Config { get; private set; }
        public ToolboxConfigSource Source { get; private set; }
        public string ConfigPath { get; private set; }
        public bool ExternalFileExists { get; private set; }
        public byte[] Bytes { get; private set; }
    }

    public enum ToolboxSaveErrorKind
    {
        ExternalModified,
        UnknownField,
        Validation,
        SelfCheckFailed,
        TempWriteFailed,
        ReplaceFailed,
        ReadBackFailed
    }

    // 保存失败一律抛出，调用方必须保留未保存输入并提示原因。
    public sealed class ToolboxSaveException : Exception
    {
        public ToolboxSaveException(
            ToolboxSaveErrorKind kind,
            string message,
            Exception innerException)
            : base(message, innerException)
        {
            Kind = kind;
            UnknownFields = new List<string>();
        }

        public ToolboxSaveErrorKind Kind { get; private set; }
        public List<string> UnknownFields { get; private set; }
    }

    // 唯一的配置读写入口，不依赖 WinForms。
    public static class ToolboxConfigStore
    {
        public const string ConfigFileName = "unicher-config.json";
        public const string TempFileName = "unicher-config.json.tmp";

        // 0.9.0 起只识别新文件名。旧 toolbox.json 仅作为历史名称保留：
        // 不读取、不复制、不重命名、不删除，也不提示。
        public const string LegacyConfigFileName = "toolbox.json";

        // 必须与 build.cmd 的 /resource:unicher-config.json,<名称> 保持一致。
        internal const string TemplateResourceName = "unicher-config.json";

        // 外置文件存在但读取、解析或校验失败时抛出 ToolboxConfigException，不回退内嵌模板；
        // 外置文件不存在时解析内嵌模板，不创建任何文件。
        public static ToolboxConfigSnapshot Load(string baseDirectory)
        {
            string configPath = Path.Combine(baseDirectory, ConfigFileName);
            if (ConfigExists(configPath))
            {
                byte[] externalBytes = ToolboxConfig.ReadConfigBytes(configPath);
                ToolboxConfig external = ToolboxConfig.Parse(externalBytes);
                return new ToolboxConfigSnapshot(
                    external,
                    ToolboxConfigSource.ExternalFile,
                    configPath,
                    true,
                    externalBytes);
            }

            byte[] templateBytes = ReadTemplateBytes();
            ToolboxConfig template;
            try
            {
                template = ToolboxConfig.Parse(templateBytes);
            }
            catch (ToolboxConfigException ex)
            {
                throw new ToolboxConfigException(
                    ConfigErrorKind.Read,
                    "内置默认模板无法解析，构建可能不完整。",
                    ex);
            }
            return new ToolboxConfigSnapshot(
                template,
                ToolboxConfigSource.EmbeddedTemplate,
                configPath,
                false,
                templateBytes);
        }

        // 写入位置由 loadedSnapshot.ConfigPath 决定。依次执行冲突、未知字段、校验三道门禁；
        // 校验后发现编辑内容与加载快照规范化后相同，则直接返回原快照，不写盘也不新建文件。
        // 否则继续序列化回读自检，再写临时文件并原子替换；成功后从磁盘重读并返回新快照。
        // 任何失败都不改动原配置，并清理临时文件。
        public static ToolboxConfigSnapshot Save(
            ToolboxConfig editedConfig,
            ToolboxConfigSnapshot loadedSnapshot)
        {
            if (editedConfig == null)
            {
                throw new ArgumentNullException("editedConfig");
            }
            if (loadedSnapshot == null)
            {
                throw new ArgumentNullException("loadedSnapshot");
            }

            string configPath = loadedSnapshot.ConfigPath;
            string directory = Path.GetDirectoryName(configPath);

            EnsureNoExternalModification(configPath, loadedSnapshot);
            EnsureNoUnknownFields(loadedSnapshot.Bytes);
            NormalizeForSave(editedConfig);
            if (ConfigEquals(loadedSnapshot.Config, editedConfig))
            {
                return loadedSnapshot;
            }

            byte[] output = SerializeAndVerify(editedConfig);
            string tempPath = Path.Combine(directory, TempFileName);
            WriteTempFile(tempPath, output);
            try
            {
                ReplaceTarget(tempPath, configPath);
            }
            catch
            {
                TryDeleteTempFile(tempPath);
                throw;
            }

            try
            {
                return Load(directory);
            }
            catch (ToolboxConfigException ex)
            {
                throw new ToolboxSaveException(
                    ToolboxSaveErrorKind.ReadBackFailed,
                    "配置已写入，但重新读取失败。请在主窗口按 F5 检查状态。",
                    ex);
            }
        }

        private static bool ConfigExists(string configPath)
        {
            return File.Exists(configPath) || Directory.Exists(configPath);
        }

        private static byte[] ReadTemplateBytes()
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream(TemplateResourceName))
            {
                if (stream == null)
                {
                    throw new ToolboxConfigException(
                        ConfigErrorKind.Read,
                        "内置默认模板缺失，构建可能不完整。",
                        null);
                }
                using (MemoryStream memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    return memory.ToArray();
                }
            }
        }

        private static void EnsureNoExternalModification(
            string configPath,
            ToolboxConfigSnapshot snapshot)
        {
            bool exists = ConfigExists(configPath);
            if (exists != snapshot.ExternalFileExists)
            {
                throw new ToolboxSaveException(
                    ToolboxSaveErrorKind.ExternalModified,
                    snapshot.ExternalFileExists
                        ? "配置文件在加载后已被外部删除，已阻断保存。"
                        : "配置目录在加载后出现了新的配置文件，已阻断保存。",
                    null);
            }
            if (!exists)
            {
                return;
            }

            byte[] current;
            try
            {
                current = File.ReadAllBytes(configPath);
            }
            catch (IOException ex)
            {
                throw ExternalReadFailed(ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw ExternalReadFailed(ex);
            }

            if (!BytesEqual(current, snapshot.Bytes))
            {
                throw new ToolboxSaveException(
                    ToolboxSaveErrorKind.ExternalModified,
                    "配置文件在加载后已被外部修改，已阻断保存。请关闭编辑器并重新加载后再编辑。",
                    null);
            }
        }

        private static ToolboxSaveException ExternalReadFailed(Exception inner)
        {
            return new ToolboxSaveException(
                ToolboxSaveErrorKind.ExternalModified,
                "无法读取当前配置文件以确认是否被外部修改，已阻断保存。",
                inner);
        }

        private static void EnsureNoUnknownFields(byte[] bytes)
        {
            List<string> unknown = ToolboxJsonFields.FindUnknownFields(bytes);
            if (unknown.Count == 0)
            {
                return;
            }

            ToolboxSaveException ex = new ToolboxSaveException(
                ToolboxSaveErrorKind.UnknownField,
                "配置包含编辑器不支持的字段，已阻断保存以避免丢失这些字段。",
                null);
            ex.UnknownFields.AddRange(unknown);
            throw ex;
        }

        private static void NormalizeForSave(ToolboxConfig config)
        {
            try
            {
                config.ValidateAndNormalize();
            }
            catch (ToolboxConfigException ex)
            {
                throw new ToolboxSaveException(
                    ToolboxSaveErrorKind.Validation,
                    ex.GetUserMessage(),
                    ex);
            }
        }

        private static byte[] SerializeAndVerify(ToolboxConfig config)
        {
            byte[] output = ToolboxConfig.Serialize(config);
            ToolboxConfig parsed;
            try
            {
                parsed = ToolboxConfig.Parse(output);
            }
            catch (ToolboxConfigException ex)
            {
                throw new ToolboxSaveException(
                    ToolboxSaveErrorKind.SelfCheckFailed,
                    "序列化结果无法通过解析自检，已阻断保存。",
                    ex);
            }
            if (!ConfigEquals(config, parsed))
            {
                throw new ToolboxSaveException(
                    ToolboxSaveErrorKind.SelfCheckFailed,
                    "序列化回读结果与编辑内容不一致，已阻断保存。",
                    null);
            }
            return output;
        }

        private static bool ConfigEquals(ToolboxConfig left, ToolboxConfig right)
        {
            if (left.Categories.Count != right.Categories.Count)
            {
                return false;
            }
            for (int categoryOffset = 0;
                categoryOffset < left.Categories.Count;
                categoryOffset++)
            {
                ToolCategory leftCategory = left.Categories[categoryOffset];
                ToolCategory rightCategory = right.Categories[categoryOffset];
                if (!string.Equals(leftCategory.Name, rightCategory.Name, StringComparison.Ordinal) ||
                    leftCategory.Tools.Count != rightCategory.Tools.Count)
                {
                    return false;
                }
                for (int toolOffset = 0;
                    toolOffset < leftCategory.Tools.Count;
                    toolOffset++)
                {
                    if (!ToolEquals(
                        leftCategory.Tools[toolOffset],
                        rightCategory.Tools[toolOffset]))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool ToolEquals(ToolItem left, ToolItem right)
        {
            return string.Equals(left.Name, right.Name, StringComparison.Ordinal) &&
                   string.Equals(left.Path, right.Path, StringComparison.Ordinal) &&
                   string.Equals(left.Type, right.Type, StringComparison.Ordinal) &&
                   left.Admin == right.Admin &&
                   string.Equals(left.Arguments, right.Arguments, StringComparison.Ordinal) &&
                   string.Equals(left.Note, right.Note, StringComparison.Ordinal) &&
                   string.Equals(left.Version, right.Version, StringComparison.Ordinal) &&
                   string.Equals(left.Source, right.Source, StringComparison.Ordinal) &&
                   string.Equals(left.Sha256, right.Sha256, StringComparison.Ordinal) &&
                   TagsEqual(left.Tags, right.Tags);
        }

        private static bool TagsEqual(List<string> left, List<string> right)
        {
            if (left == null || right == null)
            {
                return left == null && right == null;
            }
            if (left.Count != right.Count)
            {
                return false;
            }
            for (int index = 0; index < left.Count; index++)
            {
                if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }
            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }
            return true;
        }

        private static void WriteTempFile(string tempPath, byte[] bytes)
        {
            try
            {
                using (FileStream stream = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
            }
            catch (IOException ex)
            {
                TryDeleteTempFile(tempPath);
                throw TempWriteFailed(ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                TryDeleteTempFile(tempPath);
                throw TempWriteFailed(ex);
            }
        }

        private static ToolboxSaveException TempWriteFailed(Exception inner)
        {
            return new ToolboxSaveException(
                ToolboxSaveErrorKind.TempWriteFailed,
                "无法写入临时文件，原配置未被修改。",
                inner);
        }

        private static void ReplaceTarget(string tempPath, string configPath)
        {
            try
            {
                if (File.Exists(configPath))
                {
                    File.Replace(tempPath, configPath, null, true);
                }
                else
                {
                    File.Move(tempPath, configPath);
                }
            }
            catch (IOException ex)
            {
                throw ReplaceFailed(ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw ReplaceFailed(ex);
            }
            catch (PlatformNotSupportedException ex)
            {
                throw ReplaceFailed(ex);
            }
        }

        private static ToolboxSaveException ReplaceFailed(Exception inner)
        {
            return new ToolboxSaveException(
                ToolboxSaveErrorKind.ReplaceFailed,
                "无法替换配置文件（目标可能被占用或只读，或当前文件系统不支持原子替换）；原配置未被修改。",
                inner);
        }

        private static void TryDeleteTempFile(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception)
            {
                // 清理失败不掩盖真正的保存结果。
            }
        }
    }

    internal static class ToolboxJsonFields
    {
        private enum FrameKind
        {
            Root,
            CategoriesArray,
            Category,
            ToolsArray,
            Tool,
            Other
        }

        // 按根、分类、工具三层比对已知字段名，返回带位置的未知字段，例如
        // categories[1].tools[2].futureField。输入必须是已通过解析的 JSON 字节。
        internal static List<string> FindUnknownFields(byte[] json)
        {
            List<string> unknown = new List<string>();
            if (json == null || json.Length == 0)
            {
                return unknown;
            }

            using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(
                json,
                XmlDictionaryReaderQuotas.Max))
            {
                Stack<FrameKind> contexts = new Stack<FrameKind>();
                int categoryIndex = 0;
                int toolIndex = 0;

                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        string name = reader.LocalName;
                        FrameKind child = FrameKind.Other;

                        if (contexts.Count == 0)
                        {
                            child = FrameKind.Root;
                        }
                        else
                        {
                            FrameKind parent = contexts.Peek();
                            if (parent == FrameKind.CategoriesArray)
                            {
                                categoryIndex++;
                                toolIndex = 0;
                                child = FrameKind.Category;
                            }
                            else if (parent == FrameKind.ToolsArray)
                            {
                                toolIndex++;
                                child = FrameKind.Tool;
                            }
                            else if (parent == FrameKind.Root ||
                                     parent == FrameKind.Category ||
                                     parent == FrameKind.Tool)
                            {
                                if (!IsKnownMember(parent, name))
                                {
                                    unknown.Add(BuildPath(
                                        parent, name, categoryIndex, toolIndex));
                                    child = FrameKind.Other;
                                }
                                else if (parent == FrameKind.Root && name == "categories")
                                {
                                    child = FrameKind.CategoriesArray;
                                }
                                else if (parent == FrameKind.Category && name == "tools")
                                {
                                    child = FrameKind.ToolsArray;
                                }
                            }
                        }

                        if (!reader.IsEmptyElement)
                        {
                            contexts.Push(child);
                        }
                    }
                    else if (reader.NodeType == XmlNodeType.EndElement)
                    {
                        contexts.Pop();
                    }
                }
            }
            return unknown;
        }

        private static bool IsKnownMember(FrameKind parent, string name)
        {
            if (parent == FrameKind.Root)
            {
                return name == "categories";
            }
            if (parent == FrameKind.Category)
            {
                return name == "name" || name == "tools";
            }
            return name == "name" ||
                   name == "path" ||
                   name == "type" ||
                   name == "admin" ||
                   name == "arguments" ||
                   name == "note" ||
                   name == "version" ||
                   name == "source" ||
                   name == "sha256" ||
                   name == "tags";
        }

        private static string BuildPath(
            FrameKind parent,
            string name,
            int categoryIndex,
            int toolIndex)
        {
            if (parent == FrameKind.Root)
            {
                return name;
            }
            if (parent == FrameKind.Category)
            {
                return "categories[" + categoryIndex + "]." + name;
            }
            return "categories[" + categoryIndex + "].tools[" + toolIndex + "]." + name;
        }
    }
}
