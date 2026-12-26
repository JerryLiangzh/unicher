using System;
using System.IO;
using System.Security.Cryptography;

namespace unicher
{
    public enum ToolHashVerificationStatus
    {
        Match,
        Mismatch,
        MissingExpectedHash,
        InvalidExpectedHash,
        UnsupportedTarget,
        InvalidTarget,
        FileNotFound,
        ReadFailed
    }

    public sealed class ToolHashVerificationResult
    {
        internal ToolHashVerificationResult(
            ToolHashVerificationStatus status,
            string expectedSha256,
            string actualSha256,
            string targetPath)
        {
            Status = status;
            ExpectedSha256 = expectedSha256 ?? string.Empty;
            ActualSha256 = actualSha256 ?? string.Empty;
            TargetPath = targetPath ?? string.Empty;
        }

        public ToolHashVerificationStatus Status { get; private set; }
        public string ExpectedSha256 { get; private set; }
        public string ActualSha256 { get; private set; }
        public string TargetPath { get; private set; }
    }

    // 只在用户明确触发时调用；不写配置、不生成报告，也不在启动或搜索时隐式读取目标。
    public static class ToolHashVerifier
    {
        public static ToolHashVerificationResult Verify(
            ToolItem tool,
            string baseDirectory)
        {
            if (tool == null)
            {
                throw new ArgumentNullException("tool");
            }

            string expected = ToolboxConfig.NormalizeSha256(tool.Sha256);
            if (expected.Length == 0)
            {
                return new ToolHashVerificationResult(
                    ToolHashVerificationStatus.MissingExpectedHash,
                    string.Empty,
                    string.Empty,
                    string.Empty);
            }
            if (!ToolboxConfig.IsValidSha256(expected))
            {
                return new ToolHashVerificationResult(
                    ToolHashVerificationStatus.InvalidExpectedHash,
                    expected,
                    string.Empty,
                    string.Empty);
            }

            ToolTarget target;
            try
            {
                target = ToolLauncher.ResolveTarget(tool, baseDirectory);
            }
            catch (ToolLaunchException)
            {
                return new ToolHashVerificationResult(
                    ToolHashVerificationStatus.InvalidTarget,
                    expected,
                    string.Empty,
                    string.Empty);
            }

            if (target.Type != ToolTargetType.File)
            {
                return new ToolHashVerificationResult(
                    ToolHashVerificationStatus.UnsupportedTarget,
                    expected,
                    string.Empty,
                    target.Location);
            }
            if (!File.Exists(target.Location))
            {
                return new ToolHashVerificationResult(
                    ToolHashVerificationStatus.FileNotFound,
                    expected,
                    string.Empty,
                    target.Location);
            }

            try
            {
                string actual;
                using (FileStream stream = new FileStream(
                    target.Location,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha256 = SHA256.Create())
                {
                    byte[] hash = sha256.ComputeHash(stream);
                    actual = BitConverter.ToString(hash)
                        .Replace("-", string.Empty)
                        .ToUpperInvariant();
                }

                bool matches = string.Equals(
                    expected,
                    actual,
                    StringComparison.OrdinalIgnoreCase);
                return new ToolHashVerificationResult(
                    matches
                        ? ToolHashVerificationStatus.Match
                        : ToolHashVerificationStatus.Mismatch,
                    expected,
                    actual,
                    target.Location);
            }
            catch (IOException)
            {
                return ReadFailed(expected, target.Location);
            }
            catch (UnauthorizedAccessException)
            {
                return ReadFailed(expected, target.Location);
            }
            catch (CryptographicException)
            {
                return ReadFailed(expected, target.Location);
            }
        }

        private static ToolHashVerificationResult ReadFailed(
            string expected,
            string targetPath)
        {
            return new ToolHashVerificationResult(
                ToolHashVerificationStatus.ReadFailed,
                expected,
                string.Empty,
                targetPath);
        }
    }
}
