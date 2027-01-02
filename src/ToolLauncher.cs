using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace unicher
{
    public enum LaunchOutcome
    {
        Started,
        Cancelled
    }

    public enum ToolTargetType
    {
        Auto,
        File,
        Folder,
        Uri
    }

    public sealed class ToolTarget
    {
        public ToolTargetType Type { get; private set; }
        public string Location { get; private set; }

        public ToolTarget(ToolTargetType type, string location)
        {
            Type = type;
            Location = location;
        }
    }

    public static class ToolLauncher
    {
        private const int ErrorCancelled = 1223;
        private const int ErrorFileNotFound = 2;
        private const int ErrorPathNotFound = 3;
        private const int ErrorNoAssociation = 1155;

        public static ToolTarget ResolveTarget(ToolItem tool, string baseDirectory)
        {
            ToolTargetType requestedType = ParseTargetType(tool.Type);
            if (requestedType == ToolTargetType.Uri)
            {
                ValidateUri(tool.Path);
                return new ToolTarget(ToolTargetType.Uri, tool.Path);
            }

            if (requestedType == ToolTargetType.Auto && IsUri(tool.Path))
            {
                return new ToolTarget(ToolTargetType.Uri, tool.Path);
            }

            string location = ResolveFileSystemPath(tool.Path, baseDirectory);
            ToolTargetType actualType = requestedType;
            if (actualType == ToolTargetType.Auto)
            {
                actualType = Directory.Exists(location)
                    ? ToolTargetType.Folder
                    : ToolTargetType.File;
            }
            return new ToolTarget(actualType, location);
        }

        public static bool TargetExists(ToolTarget target)
        {
            if (target.Type == ToolTargetType.Uri)
            {
                return true;
            }
            if (target.Type == ToolTargetType.Folder)
            {
                return Directory.Exists(target.Location);
            }
            return File.Exists(target.Location);
        }

        public static LaunchOutcome Launch(
            ToolItem tool,
            string baseDirectory,
            bool runAsAdministrator)
        {
            ToolTarget target = ResolveTarget(tool, baseDirectory);
            EnsureTargetExists(target);

            if (runAsAdministrator && target.Type != ToolTargetType.File)
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.UnsupportedOption,
                    "admin",
                    "只有文件目标支持管理员启动。");
            }
            if (target.Type != ToolTargetType.File &&
                !string.IsNullOrWhiteSpace(tool.Arguments))
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.UnsupportedOption,
                    "arguments",
                    "只有文件目标支持 arguments 参数。");
            }

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = target.Location;
            startInfo.UseShellExecute = true;
            startInfo.Verb = runAsAdministrator ? "runas" : string.Empty;

            if (target.Type == ToolTargetType.File)
            {
                startInfo.WorkingDirectory = Path.GetDirectoryName(target.Location);
                startInfo.Arguments = tool.Arguments ?? string.Empty;
            }
            else if (target.Type == ToolTargetType.Folder)
            {
                startInfo.WorkingDirectory = target.Location;
            }

            try
            {
                using (Process process = Process.Start(startInfo))
                {
                    // 不等待、不持有目标进程；释放 Process 对象不会关闭目标。
                }
                return LaunchOutcome.Started;
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == ErrorCancelled)
                {
                    return LaunchOutcome.Cancelled;
                }
                throw ClassifyShellException(ex);
            }
        }

        public static void OpenDirectory(ToolItem tool, string baseDirectory)
        {
            ProcessStartInfo startInfo = CreateOpenDirectoryStartInfo(tool, baseDirectory);
            try
            {
                using (Process process = Process.Start(startInfo))
                {
                }
            }
            catch (Win32Exception ex)
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.StartFailed,
                    "path",
                    "Windows 无法打开目标目录：\r\n" + startInfo.FileName,
                    ex);
            }
        }

        // 交给系统按默认方式打开目录（与双击文件夹一致），不拼接 explorer.exe 参数，
        // 以正确处理根目录和含逗号路径，并尊重系统默认文件管理器。
        internal static ProcessStartInfo CreateOpenDirectoryStartInfo(
            ToolItem tool,
            string baseDirectory)
        {
            ToolTarget target = ResolveTarget(tool, baseDirectory);
            if (target.Type == ToolTargetType.Uri)
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.UnsupportedOption,
                    "path",
                    "URI 目标没有本地所在目录。");
            }

            string directory = target.Type == ToolTargetType.Folder
                ? target.Location
                : Path.GetDirectoryName(target.Location);
            if (!Directory.Exists(directory))
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.DirectoryNotFound,
                    "path",
                    "找不到目标目录：\r\n" + directory);
            }

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = directory;
            startInfo.UseShellExecute = true;
            return startInfo;
        }

        internal static ToolLaunchException ClassifyShellException(Win32Exception ex)
        {
            if (ex.NativeErrorCode == ErrorNoAssociation)
            {
                return new ToolLaunchException(
                    ToolLaunchErrorKind.NoShellAssociation,
                    "path",
                    "Windows 没有为该目标配置默认打开程序。",
                    ex);
            }
            if (ex.NativeErrorCode == ErrorFileNotFound)
            {
                return new ToolLaunchException(
                    ToolLaunchErrorKind.FileNotFound,
                    "path",
                    "启动时已找不到目标文件。",
                    ex);
            }
            if (ex.NativeErrorCode == ErrorPathNotFound)
            {
                return new ToolLaunchException(
                    ToolLaunchErrorKind.DirectoryNotFound,
                    "path",
                    "启动时已找不到目标目录。",
                    ex);
            }
            return new ToolLaunchException(
                ToolLaunchErrorKind.StartFailed,
                "path",
                "Windows 无法启动或打开该目标。",
                ex);
        }

        private static string ResolveFileSystemPath(string configuredPath, string baseDirectory)
        {
            try
            {
                if (configuredPath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                {
                    throw InvalidPath(configuredPath, null);
                }
                string expandedPath = Environment.ExpandEnvironmentVariables(configuredPath);
                if (expandedPath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                {
                    throw InvalidPath(configuredPath, null);
                }
                if (Path.IsPathRooted(expandedPath))
                {
                    return Path.GetFullPath(expandedPath);
                }
                return Path.GetFullPath(Path.Combine(baseDirectory, expandedPath));
            }
            catch (ArgumentException ex)
            {
                throw InvalidPath(configuredPath, ex);
            }
            catch (NotSupportedException ex)
            {
                throw InvalidPath(configuredPath, ex);
            }
            catch (PathTooLongException ex)
            {
                throw InvalidPath(configuredPath, ex);
            }
        }

        private static ToolLaunchException InvalidPath(string configuredPath, Exception ex)
        {
            return new ToolLaunchException(
                ToolLaunchErrorKind.InvalidPath,
                "path",
                "本地路径无效：\r\n" + configuredPath,
                ex);
        }

        private static ToolTargetType ParseTargetType(string configuredType)
        {
            switch (configuredType)
            {
                case null:
                case "":
                case "auto":
                    return ToolTargetType.Auto;
                case "file":
                    return ToolTargetType.File;
                case "folder":
                    return ToolTargetType.Folder;
                case "uri":
                    return ToolTargetType.Uri;
                default:
                    throw new ToolLaunchException(
                        ToolLaunchErrorKind.InvalidTargetType,
                        "type",
                        "不支持的目标类型：" + configuredType);
            }
        }

        private static void EnsureTargetExists(ToolTarget target)
        {
            if (TargetExists(target))
            {
                return;
            }

            if (target.Type == ToolTargetType.Folder)
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.DirectoryNotFound,
                    "path",
                    "找不到目标文件夹：\r\n" + target.Location);
            }
            throw new ToolLaunchException(
                ToolLaunchErrorKind.FileNotFound,
                "path",
                "找不到目标文件：\r\n" + target.Location);
        }

        private static void ValidateUri(string value)
        {
            if (!IsUri(value))
            {
                throw new ToolLaunchException(
                    ToolLaunchErrorKind.InvalidUri,
                    "path",
                    "URI 无效或缺少协议前缀：\r\n" + value);
            }
        }

        private static bool IsUri(string value)
        {
            Uri parsedUri;
            return Uri.TryCreate(value, UriKind.Absolute, out parsedUri) &&
                   parsedUri.Scheme.Length > 1 &&
                   value.IndexOf(':') > 1;
        }
    }

    public enum ToolLaunchErrorKind
    {
        InvalidPath,
        InvalidUri,
        InvalidTargetType,
        FileNotFound,
        DirectoryNotFound,
        UnsupportedOption,
        NoShellAssociation,
        StartFailed
    }

    public sealed class ToolLaunchException : Exception
    {
        public ToolLaunchErrorKind Kind { get; private set; }
        public string Field { get; private set; }

        public ToolLaunchException(string message)
            : this(ToolLaunchErrorKind.StartFailed, null, message, null)
        {
        }

        public ToolLaunchException(string message, Exception innerException)
            : this(ToolLaunchErrorKind.StartFailed, null, message, innerException)
        {
        }

        public ToolLaunchException(
            ToolLaunchErrorKind kind,
            string field,
            string message)
            : this(kind, field, message, null)
        {
        }

        public ToolLaunchException(
            ToolLaunchErrorKind kind,
            string field,
            string message,
            Exception innerException)
            : base(message, innerException)
        {
            Kind = kind;
            Field = field;
        }
    }
}
