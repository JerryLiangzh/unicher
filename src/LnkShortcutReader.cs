using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace unicher
{
    public enum LnkImportErrorKind
    {
        // 路径为空、不是 .lnk 扩展名。
        NotShortcut,
        // 文件不存在、无权限或读取失败。
        ReadFailed,
        // 文件存在但不是有效的 Windows 快捷方式。
        InvalidFormat,
        // 快捷方式没有本地文件或文件夹目标。
        NoLocalTarget
    }

    // 导入失败一律抛出，调用方必须保持现有列表和未保存输入不变。
    public sealed class LnkImportException : Exception
    {
        public LnkImportException(
            LnkImportErrorKind kind,
            string message,
            Exception innerException)
            : base(message, innerException)
        {
            Kind = kind;
        }

        public LnkImportErrorKind Kind { get; private set; }
    }

    // 只读解析结果。字段都是建议值，由用户在编辑器中确认后显式保存。
    public sealed class LnkImportSuggestion
    {
        internal LnkImportSuggestion(
            string sourcePath,
            string name,
            string targetPath,
            string arguments,
            string workingDirectory,
            bool workingDirectoryDiffers,
            bool targetExistenceKnown,
            bool targetExists)
        {
            SourcePath = sourcePath;
            Name = name;
            TargetPath = targetPath;
            Arguments = arguments;
            WorkingDirectory = workingDirectory;
            WorkingDirectoryDiffers = workingDirectoryDiffers;
            TargetExistenceKnown = targetExistenceKnown;
            TargetExists = targetExists;
        }

        // 被读取的 .lnk 完整路径。
        public string SourcePath { get; private set; }
        // 建议名称：快捷方式文件名去掉扩展名。
        public string Name { get; private set; }
        // 建议路径：快捷方式保存的原始目标文本，不展开环境变量。
        public string TargetPath { get; private set; }
        // 快捷方式参数，原样保留，不修剪。
        public string Arguments { get; private set; }
        // 快捷方式自定义工作目录；现有配置无法表达，仅用于提示。
        public string WorkingDirectory { get; private set; }
        // 工作目录与目标父目录不同时为 true，导入前需要用户确认。
        public bool WorkingDirectoryDiffers { get; private set; }
        // 目标是否可以在导入阶段判断存在性。
        public bool TargetExistenceKnown { get; private set; }
        public bool TargetExists { get; private set; }

        // 生成待加入内存模型的工具项：type 固定 auto，admin 固定 false，note 留空。
        public ToolItem ToToolItem()
        {
            ToolItem tool = new ToolItem();
            tool.Name = Name;
            tool.Path = TargetPath;
            tool.Type = "auto";
            tool.Admin = false;
            tool.Arguments = Arguments ?? string.Empty;
            tool.Note = string.Empty;
            tool.Version = string.Empty;
            tool.Source = string.Empty;
            tool.Sha256 = string.Empty;
            tool.Tags = new List<string>();
            return tool;
        }
    }

    // 只读读取 Windows 快捷方式的目标和参数。不调用 Resolve，不启动目标，不写任何文件。
    public static class LnkShortcutReader
    {
        private const int BufferSize = 1024;
        // STGM_READ：只读打开，不请求写权限。
        private const uint StgmRead = 0;
        // SLGP_RAWPATH：返回快捷方式保存的原始路径，不展开环境变量。
        private const uint RawPathFlag = 0x4;
        // ShellLink 文件头固定为 0x0000004C。
        private const byte HeaderSize = 0x4C;

        public static bool IsShortcutPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            string extension;
            try
            {
                extension = Path.GetExtension(path.Trim());
            }
            catch (ArgumentException)
            {
                return false;
            }
            return string.Equals(extension, ".lnk", StringComparison.OrdinalIgnoreCase);
        }

        public static LnkImportSuggestion Read(string linkPath)
        {
            string fullPath = NormalizeLinkPath(linkPath);
            EnsureShellLinkHeader(fullPath);

            object instance = null;
            try
            {
                instance = new ShellLinkCoClass();
                IPersistFile persistFile = (IPersistFile)instance;
                IShellLinkW shellLink = (IShellLinkW)instance;

                try
                {
                    persistFile.Load(fullPath, StgmRead);
                }
                catch (COMException ex)
                {
                    throw new LnkImportException(
                        LnkImportErrorKind.InvalidFormat,
                        "无法读取快捷方式，文件可能已损坏。",
                        ex);
                }
                catch (IOException ex)
                {
                    throw new LnkImportException(
                        LnkImportErrorKind.ReadFailed,
                        "读取快捷方式失败。",
                        ex);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new LnkImportException(
                        LnkImportErrorKind.ReadFailed,
                        "没有权限读取该快捷方式。",
                        ex);
                }

                string targetPath = ReadPath(shellLink);
                string arguments = ReadArguments(shellLink);
                string workingDirectory = ReadWorkingDirectory(shellLink);

                if (!IsLocalTargetPath(targetPath))
                {
                    throw new LnkImportException(
                        LnkImportErrorKind.NoLocalTarget,
                        "该快捷方式没有本地文件或文件夹目标，无法导入。",
                        null);
                }

                string name = Path.GetFileNameWithoutExtension(fullPath);
                name = string.IsNullOrWhiteSpace(name) ? "新工具" : name.Trim();

                bool existenceKnown;
                bool exists;
                bool isDirectory;
                ResolveTargetState(
                    targetPath,
                    out existenceKnown,
                    out exists,
                    out isDirectory);

                return new LnkImportSuggestion(
                    fullPath,
                    name,
                    targetPath,
                    arguments,
                    workingDirectory,
                    WorkingDirectoryDiffers(
                        targetPath, workingDirectory, isDirectory),
                    existenceKnown,
                    exists);
            }
            finally
            {
                ReleaseComObject(instance);
            }
        }

        // 判断目标文本是否指向本地文件或文件夹。空路径、Shell 命名空间和带协议前缀
        // 的目标都不属于本版本支持范围。
        internal static bool IsLocalTargetPath(string targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return false;
            }
            string value = targetPath.Trim();
            if (value.StartsWith("::", StringComparison.Ordinal))
            {
                return false;
            }
            // 盘符路径的冒号位于索引 1；其余位置的冒号视为协议前缀。
            if (value.IndexOf(':') > 1)
            {
                return false;
            }
            if (value.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return false;
            }
            return true;
        }

        private static string NormalizeLinkPath(string linkPath)
        {
            if (string.IsNullOrWhiteSpace(linkPath))
            {
                throw new LnkImportException(
                    LnkImportErrorKind.NotShortcut,
                    "没有可导入的快捷方式路径。",
                    null);
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(linkPath.Trim());
            }
            catch (ArgumentException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "快捷方式路径无效。",
                    ex);
            }
            catch (NotSupportedException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "快捷方式路径无效。",
                    ex);
            }
            catch (PathTooLongException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "快捷方式路径无效。",
                    ex);
            }

            if (!IsShortcutPath(fullPath))
            {
                throw new LnkImportException(
                    LnkImportErrorKind.NotShortcut,
                    "只支持 .lnk 快捷方式文件。",
                    null);
            }
            if (Directory.Exists(fullPath))
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "该路径是文件夹，不是快捷方式文件。",
                    null);
            }
            if (!File.Exists(fullPath))
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "找不到快捷方式文件。",
                    null);
            }
            return fullPath;
        }

        // 在调用 COM 之前确认文件头，避免对伪造或损坏文件触发不确定的 Shell 行为。
        private static void EnsureShellLinkHeader(string path)
        {
            byte[] header = new byte[4];
            try
            {
                using (FileStream stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    int read = stream.Read(header, 0, header.Length);
                    if (read == header.Length &&
                        header[0] == HeaderSize &&
                        header[1] == 0x00 &&
                        header[2] == 0x00 &&
                        header[3] == 0x00)
                    {
                        return;
                    }
                }
            }
            catch (IOException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "读取快捷方式失败。",
                    ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.ReadFailed,
                    "没有权限读取该快捷方式。",
                    ex);
            }

            throw new LnkImportException(
                LnkImportErrorKind.InvalidFormat,
                "该文件不是有效的 Windows 快捷方式。",
                null);
        }

        private static string ReadPath(IShellLinkW shellLink)
        {
            StringBuilder buffer = new StringBuilder(BufferSize);
            try
            {
                shellLink.GetPath(buffer, buffer.Capacity, IntPtr.Zero, RawPathFlag);
            }
            catch (COMException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.InvalidFormat,
                    "无法读取快捷方式目标，文件可能已损坏。",
                    ex);
            }
            return buffer.ToString().Trim();
        }

        private static string ReadArguments(IShellLinkW shellLink)
        {
            StringBuilder buffer = new StringBuilder(BufferSize);
            try
            {
                shellLink.GetArguments(buffer, buffer.Capacity);
            }
            catch (COMException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.InvalidFormat,
                    "无法读取快捷方式参数，文件可能已损坏。",
                    ex);
            }
            return buffer.ToString();
        }

        private static string ReadWorkingDirectory(IShellLinkW shellLink)
        {
            StringBuilder buffer = new StringBuilder(BufferSize);
            try
            {
                shellLink.GetWorkingDirectory(buffer, buffer.Capacity);
            }
            catch (COMException ex)
            {
                throw new LnkImportException(
                    LnkImportErrorKind.InvalidFormat,
                    "无法读取快捷方式工作目录，文件可能已损坏。",
                    ex);
            }
            return buffer.ToString().Trim();
        }

        // 只用于提示，不改变建议路径文本。isDirectory 沿用 auto 的识别口径：
        // 能确认是已存在目录时按文件夹处理，否则按文件处理。
        private static void ResolveTargetState(
            string targetPath,
            out bool known,
            out bool exists,
            out bool isDirectory)
        {
            known = false;
            exists = false;
            isDirectory = false;
            try
            {
                string expanded = Environment.ExpandEnvironmentVariables(targetPath);
                if (expanded.IndexOf('%') >= 0)
                {
                    return;
                }
                if (!Path.IsPathRooted(expanded))
                {
                    return;
                }
                string full = Path.GetFullPath(expanded);
                known = true;
                isDirectory = Directory.Exists(full);
                exists = isDirectory || File.Exists(full);
            }
            catch (ArgumentException)
            {
            }
            catch (NotSupportedException)
            {
            }
            catch (PathTooLongException)
            {
            }
            catch (IOException)
            {
            }
        }

        // 文件目标期望工作目录是目标父目录；目录目标期望工作目录是目录本身，
        // 与 ToolLauncher 的启动口径一致。
        private static bool WorkingDirectoryDiffers(
            string targetPath,
            string workingDirectory,
            bool isDirectory)
        {
            if (string.IsNullOrWhiteSpace(workingDirectory))
            {
                return false;
            }
            string expected = isDirectory ? targetPath : SafeDirectoryOf(targetPath);
            string expectedDirectory = NormalizeDirectory(expected);
            string customDirectory = NormalizeDirectory(workingDirectory);
            if (expectedDirectory == null || customDirectory == null)
            {
                return true;
            }
            return !string.Equals(
                expectedDirectory,
                customDirectory,
                StringComparison.OrdinalIgnoreCase);
        }

        private static string SafeDirectoryOf(string targetPath)
        {
            try
            {
                return Path.GetDirectoryName(targetPath.Trim());
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static string NormalizeDirectory(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            string full;
            try
            {
                full = Path.GetFullPath(value.Trim());
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (PathTooLongException)
            {
                return null;
            }

            string trimmed = full.TrimEnd('\\', '/');
            if (trimmed.Length == 0)
            {
                return "\\";
            }
            if (trimmed.EndsWith(":", StringComparison.Ordinal))
            {
                return trimmed + "\\";
            }
            return trimmed;
        }

        private static void ReleaseComObject(object instance)
        {
            if (instance == null)
            {
                return;
            }
            try
            {
                Marshal.FinalReleaseComObject(instance);
            }
            catch (Exception)
            {
                // 释放失败不影响已得到的只读结果，由 GC 兜底。
            }
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCoClass
        {
        }

        // 方法顺序必须与 IShellLinkW 的虚表顺序一致。
        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath(
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,
                int cch,
                IntPtr pfd,
                uint fFlags);

            void GetIDList(out IntPtr ppidl);

            void SetIDList(IntPtr pidl);

            void GetDescription(
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName,
                int cch);

            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

            void GetWorkingDirectory(
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir,
                int cch);

            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

            void GetArguments(
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs,
                int cch);

            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

            void GetHotkey(out short pwHotkey);

            void SetHotkey(short wHotkey);

            void GetShowCmd(out int piShowCmd);

            void SetShowCmd(int iShowCmd);

            void GetIconLocation(
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
                int cch,
                out int piIcon);

            void SetIconLocation(
                [MarshalAs(UnmanagedType.LPWStr)] string pszIconPath,
                int iIcon);

            void SetRelativePath(
                [MarshalAs(UnmanagedType.LPWStr)] string pszPathRel,
                uint dwReserved);

            void Resolve(IntPtr hwnd, uint fFlags);

            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        // 方法顺序必须与 IPersistFile 的虚表顺序一致。
        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);

            [PreserveSig]
            int IsDirty();

            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

            void Save(
                [MarshalAs(UnmanagedType.LPWStr)] string pszFileName,
                [MarshalAs(UnmanagedType.Bool)] bool fRemember);

            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

            void GetCurFileName([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }
    }
}
