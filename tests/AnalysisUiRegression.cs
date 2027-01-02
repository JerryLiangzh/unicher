using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace unicher
{
    internal static class AnalysisUiRegression
    {
        private static int passed;
        private static int failed;
        private static string caseDirectory;
        private static string configPath;
        private static byte[] originalConfigBytes;
        private static int originalFileCount;
        private static IDataObject previousClipboard;
        private static bool clipboardAvailable;
        private static string clipboardUnavailableReason;
        private static int skipped;

        [STAThread]
        private static int Main()
        {
            string binaryDirectory = Path.GetDirectoryName(
                System.Reflection.Assembly.GetExecutingAssembly().Location);
            caseDirectory = Path.Combine(
                binaryDirectory,
                "analysis-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(caseDirectory);
            configPath = Path.Combine(caseDirectory, "unicher-config.json");
            File.WriteAllText(configPath,
                "{\"categories\":[{\"name\":\"一\",\"tools\":[" +
                "{\"name\":\"同名\",\"type\":\"folder\",\"path\":\".\",\"admin\":true}," +
                "{\"name\":\"同名\",\"type\":\"folder\",\"path\":\".\",\"arguments\":\"/x\"}]}]}",
                new UTF8Encoding(false));
            originalConfigBytes = File.ReadAllBytes(configPath);
            originalFileCount = Directory.GetFiles(caseDirectory).Length;

            try
            {
                previousClipboard = Clipboard.GetDataObject();
            }
            catch
            {
                previousClipboard = null;
            }

            try
            {
                ProbeClipboard();
                Run("AU01", VerifyAnalysisWindowAndClipboard);
                Run("AU02", VerifyUnavailableConfiguration);
                Run("AU03", VerifyReadOnlyBoundary);
                Run("AU04", VerifyAnalysisLayoutBoundaries);
            }
            finally
            {
                RestoreClipboard();
                DeleteCaseDirectory();
            }

            Console.WriteLine();
            Console.WriteLine("Analysis UI regression: " + passed + " passed, " + failed +
                " failed, " + skipped + " skipped.");
            return failed == 0 ? 0 : 1;
        }

        private static void ProbeClipboard()
        {
            const string probe = "Unicher clipboard probe";
            try
            {
                Clipboard.SetDataObject(probe, true, 2, 20);
                clipboardAvailable = Clipboard.GetText() == probe;
                if (!clipboardAvailable)
                {
                    clipboardUnavailableReason = "SetText 后 GetText 未返回探针文本。";
                }
            }
            catch (Exception ex)
            {
                clipboardAvailable = false;
                clipboardUnavailableReason = ex.GetType().Name + "：" + ex.Message;
            }

            if (!clipboardAvailable)
            {
                skipped++;
                Console.WriteLine("SKIP AU00 真实剪贴板往返不可用：" + clipboardUnavailableReason);
            }
        }

        private static void VerifyAnalysisWindowAndClipboard()
        {
            ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(caseDirectory);
            ToolboxConfig config = snapshot.Config;
            config.FlattenTools();
            List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);

            using (ConfigAnalysisForm form = new ConfigAnalysisForm(
                snapshot,
                caseDirectory,
                warnings))
            {
                form.Show();
                Application.DoEvents();

                Label summary = FindControl<Label>(form,
                    delegate(Label label) { return label.Text.Contains("目标："); });
                True(summary != null, "找不到分析摘要");
                Contains("目标：2", summary.Text, "目标统计");
                Contains("本地缺失：0", summary.Text, "缺失统计");
                Contains("环境变量问题：0", summary.Text, "环境变量统计");
                Contains("配置诊断：4", summary.Text, "诊断统计");

                TabControl tabs = FindControl<TabControl>(form,
                    delegate(TabControl control) { return true; });
                True(tabs != null, "找不到分析标签控件");
                tabs.SelectedIndex = 1;
                Application.DoEvents();
                TextBox diagnostics = FindControl<TextBox>(form,
                    delegate(TextBox textBox) { return textBox.Multiline && textBox.ReadOnly; });
                True(diagnostics != null, "找不到诊断文本框");
                Contains("同一分类中存在重复工具名", diagnostics.Text, "重复名称诊断");
                Contains("与其他工具指向同一目标", diagnostics.Text, "重复路径诊断");
                Contains("字段 admin", diagnostics.Text, "admin 诊断");
                Contains("字段 arguments", diagnostics.Text, "arguments 诊断");

                tabs.SelectedIndex = 0;
                Application.DoEvents();
                ListView targets = FindControl<ListView>(form,
                    delegate(ListView control) { return true; });
                True(targets != null, "找不到目标列表");
                Equal(2, targets.Items.Count, "目标行数");
                Equal(1, targets.SelectedItems.Count, "Shown 后默认选择");

                Button copy = FindCopyButton(form);
                True(copy.Enabled, "默认选择后复制按钮可用");
                bool clickRaised = false;
                copy.Click += delegate { clickRaised = true; };
                copy.PerformClick();
                Application.DoEvents();
                True(clickRaised, "复制按钮 Click 事件已触发");
                Equal(1, targets.SelectedItems.Count, "复制后目标仍被选择");

                Label copiedStatus = FindControl<Label>(form,
                    delegate(Label label) { return label.Text.StartsWith("已复制：", StringComparison.Ordinal); });
                if (copiedStatus != null)
                {
                    string snippet = Clipboard.GetText();
                    ToolItem copied = DeserializeTool(snippet);
                    Equal("同名", copied.Name, "复制工具名称");
                    Equal("folder", copied.Type, "复制工具类型");
                    Equal(true, copied.Admin, "复制工具 admin");
                    Equal(string.Empty, copied.Note, "复制规范化 note");
                }
                else
                {
                    True(!clipboardAvailable, "剪贴板环境探针可用，但窗口复制未成功");
                    Label failedStatus = FindControl<Label>(form,
                        delegate(Label label) { return label.Text.StartsWith("复制失败：", StringComparison.Ordinal); });
                    True(failedStatus != null, "剪贴板不可用时显示失败提示");
                }
                form.Close();
                Application.DoEvents();
            }
        }

        private static void VerifyUnavailableConfiguration()
        {
            using (ConfigAnalysisForm form = new ConfigAnalysisForm(
                null,
                caseDirectory,
                new List<ToolboxDiagnostic>()))
            {
                form.Show();
                Application.DoEvents();
                Label summary = FindControl<Label>(form,
                    delegate(Label label) { return label.Text.Contains("尚未成功加载"); });
                True(summary != null, "无效配置提示");
                True(!FindCopyButton(form).Enabled, "无效配置禁用复制");
                form.Close();
                Application.DoEvents();
            }
        }

        private static void VerifyReadOnlyBoundary()
        {
            byte[] current = File.ReadAllBytes(configPath);
            Equal(originalConfigBytes.Length, current.Length, "配置字节长度不变");
            for (int index = 0; index < originalConfigBytes.Length; index++)
            {
                Equal(originalConfigBytes[index], current[index], "配置字节不变");
            }
            Equal(originalFileCount, Directory.GetFiles(caseDirectory).Length, "窗口操作不生成文件");
        }

        private static void VerifyAnalysisLayoutBoundaries()
        {
            ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(caseDirectory);
            ToolboxConfig config = snapshot.Config;
            config.FlattenTools();
            List<ToolboxDiagnostic> warnings = ToolboxDiagnostics.Analyze(config, caseDirectory);

            using (ConfigAnalysisForm form = new ConfigAnalysisForm(
                snapshot,
                caseDirectory,
                warnings))
            {
                form.Show();
                Application.DoEvents();

                TableLayoutPanel pathLayout = FindControl<TableLayoutPanel>(form,
                    delegate(TableLayoutPanel layout) { return layout.Name == "pathLayout"; });
                True(pathLayout != null, "AU04 找到路径行布局");
                Label pathLabel = FindControl<Label>(form,
                    delegate(Label label) { return label.Name == "pathLabel"; });
                TextBox pathBox = FindControl<TextBox>(form,
                    delegate(TextBox textBox) { return textBox.Name == "configPathTextBox"; });
                Label summary = FindControl<Label>(form,
                    delegate(Label label) { return label.Name == "summaryLabel"; });
                Label copyStatus = FindControl<Label>(form,
                    delegate(Label label) { return label.Name == "copyStatusLabel"; });
                FlowLayoutPanel buttonLayout = FindControl<FlowLayoutPanel>(form,
                    delegate(FlowLayoutPanel layout) { return layout.Name == "buttonLayout"; });
                Button copy = FindControl<Button>(form,
                    delegate(Button button) { return button.Name == "copyButton"; });
                Button close = FindControl<Button>(form,
                    delegate(Button button) { return button.Name == "closeButton"; });
                ListView list = FindControl<ListView>(form,
                    delegate(ListView view) { return view.Name == "targetListView"; });
                TabControl tabs = FindControl<TabControl>(form,
                    delegate(TabControl control) { return control.Name == "analysisTabs"; });
                True(pathLayout != null && pathLabel != null && pathBox != null &&
                    summary != null && copyStatus != null && buttonLayout != null &&
                    copy != null && close != null && list != null && tabs != null,
                    "AU04 找到分析窗口关键控件");

                Size summaryPreferred = summary.GetPreferredSize(Size.Empty);
                Size pathPreferred = pathBox.GetPreferredSize(Size.Empty);
                True(summary.Height >= summaryPreferred.Height,
                    "AU04 摘要高度覆盖两行文本");
                True(pathLayout.Height >= pathPreferred.Height + pathBox.Margin.Vertical,
                    "AU04 路径行高度覆盖文本框与边距");
                True(pathBox.Bottom <= pathLayout.ClientSize.Height &&
                    pathLabel.Bottom <= pathLayout.ClientSize.Height,
                    "AU04 路径标签和文本框位于路径行内");
                True(pathLayout.Bottom <= summary.Top,
                    "AU04 路径行不与摘要行重叠");
                True(copyStatus.Height >= copyStatus.GetPreferredSize(Size.Empty).Height,
                    "AU04 复制状态文本高度完整");
                True(buttonLayout.Height >= copy.Height + copy.Margin.Vertical,
                    "AU04 按钮区高度覆盖按钮与上边距");
                True(copy.Bottom <= buttonLayout.ClientSize.Height &&
                    close.Bottom <= buttonLayout.ClientSize.Height,
                    "AU04 底部按钮位于按钮区边界内");

                float scale = form.CurrentAutoScaleDimensions.Width / 96F;
                if (scale <= 0F)
                {
                    scale = 1F;
                }
                int[] logicalWidths = new int[] { 120, 75, 160, 100, 220, 360 };
                string columnText = string.Empty;
                for (int index = 0; index < logicalWidths.Length; index++)
                {
                    int expected = (int)Math.Round(logicalWidths[index] * scale);
                    Equal(expected, list.Columns[index].Width,
                        "AU04 DPI 列宽 " + list.Columns[index].Text);
                    if (columnText.Length > 0)
                    {
                        columnText += ",";
                    }
                    columnText += list.Columns[index].Width;
                }

                tabs.SelectedIndex = 1;
                Application.DoEvents();
                TextBox diagnostics = FindControl<TextBox>(form,
                    delegate(TextBox textBox) { return textBox.Name == "diagnosticsTextBox"; });
                True(diagnostics != null && diagnostics.Width > 0 && diagnostics.Height > 0,
                    "AU04 配置诊断页文本框具有可用边界");
                Console.WriteLine("  AU04 行高=[" + summary.Height + "," +
                    pathLayout.Height + "," + copyStatus.Height + "," + buttonLayout.Height +
                    "] 列宽=[" + columnText + "] scale=" + scale.ToString("0.##"));
                form.Close();
                Application.DoEvents();
            }
        }

        private static Button FindCopyButton(Control root)
        {
            Button button = FindControl<Button>(root,
                delegate(Button candidate) { return candidate.Text == "复制所选目标 JSON"; });
            if (button == null)
            {
                throw new Exception("找不到复制按钮。");
            }
            return button;
        }

        private static T FindControl<T>(Control root, Func<T, bool> predicate) where T : Control
        {
            foreach (Control child in root.Controls)
            {
                T match = child as T;
                if (match != null && predicate(match))
                {
                    return match;
                }
                T nested = FindControl(child, predicate);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
        }

        private static ToolItem DeserializeTool(string json)
        {
            DataContractJsonSerializer serializer =
                new DataContractJsonSerializer(typeof(ToolItem));
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return serializer.ReadObject(stream) as ToolItem;
            }
        }

        private static void RestoreClipboard()
        {
            if (previousClipboard == null)
            {
                return;
            }
            try
            {
                Clipboard.SetDataObject(previousClipboard, true);
            }
            catch
            {
            }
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
                    Thread.Sleep(50);
                }
                catch (UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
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

        private static void Contains(string expectedPart, string actual, string label)
        {
            if (actual == null || actual.IndexOf(expectedPart, StringComparison.Ordinal) < 0)
            {
                throw new Exception(label + "：未找到“" + expectedPart + "”。");
            }
        }
    }
}
