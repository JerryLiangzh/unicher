using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace unicher
{
    // 进程内真实创建 ConfigEditorForm，驱动实际控件验证编辑器行为。
    internal static class EditorUiRegression
    {
        private static int passed;
        private static int failed;
        private static string caseDirectory;

        [STAThread]
        private static int Main()
        {
            string binaryDirectory = Path.GetDirectoryName(
                System.Reflection.Assembly.GetExecutingAssembly().Location);
            caseDirectory = Path.Combine(
                binaryDirectory,
                "editor-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(caseDirectory);

            try
            {
                Run("EU01", VerifyCancelKeepsConfigUntouched);
                Run("EU02", VerifyAddToolAndSaveCreatesFile);
                Run("EU03", VerifyInlineValidationBlocksApply);
                Run("EU04", VerifyUnknownFieldBlocksSave);
                Run("EU05", VerifyExternalModificationBlocksSave);
                Run("EU06", VerifyDeletionConfirmationFlow);
            }
            finally
            {
                DeleteCaseDirectory();
            }

            Console.WriteLine();
            Console.WriteLine("Editor UI regression: " + passed + " passed, " + failed + " failed.");
            return failed == 0 ? 0 : 1;
        }

        private static void VerifyCancelKeepsConfigUntouched()
        {
            string dir = NewCaseDirectory("eu01");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                Button cancel = FindByName<Button>(form, "cancelButton");
                cancel.PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "取消后配置字节不变");
            Equal(1, Directory.GetFiles(dir).Length, "取消后不产生任何文件");
        }

        private static void VerifyAddToolAndSaveCreatesFile()
        {
            string dir = NewCaseDirectory("eu02");

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();

                FindByName<Button>(form, "addToolButton").PerformClick();
                Application.DoEvents();
                FindByName<TextBox>(form, "toolNameTextBox").Text = "测试工具";
                FindByName<TextBox>(form, "toolPathTextBox").Text = "tools/t.exe";
                FindByName<Button>(form, "applyToolButton").PerformClick();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
            }

            string path = Path.Combine(dir, "toolbox.json");
            True(File.Exists(path), "保存后生成配置文件");
            Equal(1, Directory.GetFiles(dir).Length, "保存后只有配置文件");
            List<ToolItem> tools = ToolboxConfigStore.Load(dir).Config.FlattenTools();
            Equal(6, tools.Count, "模板 5 个工具加新增 1 个");
            ToolItem added = null;
            foreach (ToolItem tool in tools)
            {
                if (tool.Name == "测试工具")
                {
                    added = tool;
                }
            }
            True(added != null, "新增工具已保存");
            Equal("tools/t.exe", added.Path, "新增工具路径");
            Equal("auto", added.Type, "新增工具类型");
        }

        private static void VerifyInlineValidationBlocksApply()
        {
            string dir = NewCaseDirectory("eu03");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<TextBox>(form, "toolNameTextBox").Text = " ";
                FindByName<Button>(form, "applyToolButton").PerformClick();
                Application.DoEvents();

                Label status = FindByName<Label>(form, "statusLabel");
                Contains("不能为空", status.Text, "内联校验提示");
                True(form.Visible, "校验失败编辑器保持打开");
                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "无效输入未写入配置");
        }

        private static void VerifyUnknownFieldBlocksSave()
        {
            string dir = NewCaseDirectory("eu04");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\",\"tags\":[\"x\"]}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();

                Label status = FindByName<Label>(form, "statusLabel");
                Contains("阻断", status.Text, "未知字段阻断提示");
                Contains("tags", status.Text, "未知字段列出位置");
                True(form.Visible, "未知字段阻断后编辑器保持打开");
                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "未知字段阻断后配置字节不变");
        }

        private static void VerifyExternalModificationBlocksSave()
        {
            string dir = NewCaseDirectory("eu05");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                File.WriteAllText(path,
                    "{\"categories\":[{\"name\":\"B\",\"tools\":[]}]}",
                    new UTF8Encoding(false));
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();

                Label status = FindByName<Label>(form, "statusLabel");
                Contains("外部", status.Text, "外部修改阻断提示");
                True(form.Visible, "外部修改阻断后编辑器保持打开");
                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(
                new UTF8Encoding(false).GetBytes("{\"categories\":[{\"name\":\"B\",\"tools\":[]}]}"),
                path, "外部修改内容被保留");
        }

        private static void VerifyDeletionConfirmationFlow()
        {
            string dir = NewCaseDirectory("eu06");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"分类A\",\"tools\":[" +
                "{\"name\":\"工具一\",\"path\":\".\"}," +
                "{\"name\":\"工具二\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            List<string> prompts = new List<string>();
            int deletePrompts = 0;
            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.ConfirmCallback = delegate(string message, string title)
                {
                    prompts.Add(title + "：" + message);
                    if (message.IndexOf("删除工具", StringComparison.Ordinal) >= 0)
                    {
                        deletePrompts++;
                        return deletePrompts >= 2;
                    }
                    if (message.IndexOf("继续保存", StringComparison.Ordinal) >= 0)
                    {
                        return false;
                    }
                    return true;
                };
                form.Show();
                Application.DoEvents();

                ListView toolList = FindByName<ListView>(form, "toolListView");
                Equal(2, toolList.Items.Count, "初始两个工具");

                FindByName<Button>(form, "deleteToolButton").PerformClick();
                Application.DoEvents();
                Equal(2, toolList.Items.Count, "拒绝确认后工具保留");

                FindByName<Button>(form, "deleteToolButton").PerformClick();
                Application.DoEvents();
                Equal(1, toolList.Items.Count, "确认后工具删除");

                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
                Label status = FindByName<Label>(form, "statusLabel");
                Contains("已取消保存", status.Text, "删除保存可取消");
                True(form.Visible, "取消删除保存后编辑器保持打开");

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            Equal(4, prompts.Count, "确认提示次数");
            Contains("工具一", prompts[0], "首次删除提示包含工具名");
            Contains("工具一", prompts[1], "再次删除提示包含工具名");
            Contains("继续保存", prompts[2], "保存前列出删除项");
            Contains("放弃", prompts[3], "关闭时放弃未保存修改");
            AssertFileBytes(before, path, "全程未写入配置");
        }

        private static ConfigEditorForm NewEditor(string dir)
        {
            ConfigEditorForm form = new ConfigEditorForm(ToolboxConfigStore.Load(dir));
            form.ConfirmCallback = delegate { return true; };
            return form;
        }

        private static string NewCaseDirectory(string name)
        {
            string dir = Path.Combine(caseDirectory, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string WriteExternalConfig(string dir, string json)
        {
            string path = Path.Combine(dir, "toolbox.json");
            File.WriteAllText(path, json, new UTF8Encoding(false));
            return path;
        }

        private static T FindByName<T>(Control root, string name) where T : Control
        {
            T found = FindByNameOrNull<T>(root, name);
            if (found == null)
            {
                throw new Exception("找不到控件 " + name + "。");
            }
            return found;
        }

        private static T FindByNameOrNull<T>(Control root, string name) where T : Control
        {
            foreach (Control child in root.Controls)
            {
                T match = child as T;
                if (match != null && match.Name == name)
                {
                    return match;
                }
                T nested = FindByNameOrNull<T>(child, name);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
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
