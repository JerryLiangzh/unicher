using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace unicher
{
    [DataContract]
    public sealed class ToolboxConfig
    {
        [DataMember(Name = "categories")]
        public List<ToolCategory> Categories { get; set; }

        public static ToolboxConfig Load(string path)
        {
            try
            {
                DataContractJsonSerializer serializer =
                    new DataContractJsonSerializer(typeof(ToolboxConfig));
                ToolboxConfig config;

                using (FileStream stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    EnsureNoTrailingCommas(stream);
                    SkipUtf8Bom(stream);
                    config = serializer.ReadObject(stream) as ToolboxConfig;
                }

                if (config == null)
                {
                    throw new ToolboxConfigException("配置文件内容为空。");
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
                throw new ToolboxConfigException("配置 JSON 格式不正确：" + ex.Message, ex);
            }
            catch (IOException ex)
            {
                throw new ToolboxConfigException("无法读取配置文件：" + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new ToolboxConfigException("没有权限读取配置文件：" + ex.Message, ex);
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

        private static void EnsureNoTrailingCommas(FileStream stream)
        {
            bool inString = false;
            bool escaped = false;
            bool afterComma = false;
            int value;

            stream.Position = 0;
            while ((value = stream.ReadByte()) >= 0)
            {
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
                            "配置 JSON 格式不正确：不支持尾随逗号。");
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
            stream.Position = 0;
        }

        private static void SkipUtf8Bom(FileStream stream)
        {
            stream.Position = 0;
            if (stream.Length >= 3 &&
                stream.ReadByte() == 0xEF &&
                stream.ReadByte() == 0xBB &&
                stream.ReadByte() == 0xBF)
            {
                return;
            }
            stream.Position = 0;
        }

        private static bool IsJsonWhitespace(int value)
        {
            return value == ' ' || value == '\t' ||
                   value == '\r' || value == '\n';
        }

        private void ValidateAndNormalize()
        {
            if (Categories == null)
            {
                throw new ToolboxConfigException("配置中必须包含 categories 数组。");
            }

            foreach (ToolCategory category in Categories)
            {
                if (category == null)
                {
                    throw new ToolboxConfigException("分类不能为 null。");
                }

                category.Name = RequireText(category.Name, "分类名称");
                if (category.Tools == null)
                {
                    category.Tools = new List<ToolItem>();
                }

                foreach (ToolItem tool in category.Tools)
                {
                    if (tool == null)
                    {
                        throw new ToolboxConfigException("分类“" + category.Name + "”中包含空工具项。");
                    }

                    tool.Name = RequireText(tool.Name, "工具名称");
                    tool.Path = RequireText(tool.Path, "工具 " + tool.Name + " 的 path");
                    tool.Type = NormalizeTargetType(tool.Type, tool.Name);
                    tool.Note = tool.Note ?? string.Empty;
                    tool.Arguments = tool.Arguments ?? string.Empty;
                }
            }
        }

        private static string NormalizeTargetType(string value, string toolName)
        {
            string type = string.IsNullOrWhiteSpace(value)
                ? "auto"
                : value.Trim().ToLowerInvariant();
            if (type == "auto" || type == "file" || type == "folder" || type == "uri")
            {
                return type;
            }

            throw new ToolboxConfigException(
                "工具 " + toolName + " 的 type 仅支持 auto、file、folder、uri。");
        }

        private static string RequireText(string value, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ToolboxConfigException(fieldName + "不能为空。");
            }
            return value.Trim();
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

        public string Category { get; set; }
    }

    public sealed class ToolboxConfigException : Exception
    {
        public ToolboxConfigException(string message)
            : base(message)
        {
        }

        public ToolboxConfigException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
