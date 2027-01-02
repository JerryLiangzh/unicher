using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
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
                Run("EU07", VerifyImportThenCancelKeepsConfigUntouched);
                Run("EU08", VerifyInvalidImportKeepsListUntouched);
                Run("EU09", VerifyImportWithoutCategoryIsBlocked);
                Run("EU10", VerifyImportAndSaveReusesSavePath);
                Run("EU11", VerifyCopyJsonAfterEditingImportedTool);
                Run("EU12", VerifyImportSaveGateFailure);
                Run("EU13", VerifyMetadataEditAndSave);
                Run("EU14", VerifyInvalidHashBlocksApply);
                Run("EU15", VerifyDetailPermissionRowFitsContent);
                Run("EU16", VerifyCompleteEditorLayoutBoundaries);
                Run("EU17", VerifyUnchangedSaveKeepsExternalFileUntouched);
                Run("EU18", VerifyUnchangedTemplateSaveCreatesNoFile);
                Run("EU19", VerifyChangedSaveWritesIndentedJson);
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

            string path = Path.Combine(dir, "unicher-config.json");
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
                "{\"name\":\"T\",\"path\":\".\",\"futureField\":[\"x\"]}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();

                Label status = FindByName<Label>(form, "statusLabel");
                Contains("阻断", status.Text, "未知字段阻断提示");
                Contains("futureField", status.Text, "未知字段列出位置");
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

        private static void VerifyImportThenCancelKeepsConfigUntouched()
        {
            string dir = NewCaseDirectory("eu07");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);
            string link = CreateImportFixtures(dir, "导入目标.lnk", "probe.exe", "--flag \"a b\"");
            string target = FixtureTargetPath(dir, "probe.exe");

            List<string> prompts = new List<string>();
            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.ConfirmCallback = delegate(string message, string title)
                {
                    prompts.Add(title + "：" + message);
                    return true;
                };
                form.Show();
                Application.DoEvents();

                ListView toolList = FindByName<ListView>(form, "toolListView");
                Equal(1, toolList.Items.Count, "初始工具数");

                form.ImportShortcut(link);
                Application.DoEvents();

                Equal(2, toolList.Items.Count, "导入后工具数");
                Equal("导入目标", FindByName<TextBox>(form, "toolNameTextBox").Text, "预填名称");
                Equal(target, FindByName<TextBox>(form, "toolPathTextBox").Text, "预填路径");
                Equal("--flag \"a b\"",
                    FindByName<TextBox>(form, "toolArgumentsTextBox").Text, "预填参数");
                Equal("auto",
                    FindByName<ComboBox>(form, "toolTypeComboBox").SelectedItem, "预填类型");
                Equal(false,
                    FindByName<CheckBox>(form, "toolAdminCheckBox").Checked, "预填权限");
                Contains("尚未保存",
                    FindByName<Label>(form, "statusLabel").Text, "导入提示");

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            Equal(1, prompts.Count, "只有放弃修改确认");
            Contains("放弃", prompts[0], "关闭时放弃未保存修改");
            AssertFileBytes(before, path, "取消后配置字节不变");
            Equal(1, Directory.GetFiles(dir).Length, "取消后不产生文件");
        }

        private static void VerifyInvalidImportKeepsListUntouched()
        {
            string dir = NewCaseDirectory("eu08");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            string fixtures = Path.Combine(dir, "fixtures");
            Directory.CreateDirectory(fixtures);
            string fake = Path.Combine(fixtures, "fake.lnk");
            File.WriteAllText(fake, "not a shortcut", new UTF8Encoding(false));
            string note = Path.Combine(fixtures, "note.txt");
            File.WriteAllText(note, "x", new UTF8Encoding(false));
            string missing = Path.Combine(fixtures, "missing.lnk");

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();

                ListView toolList = FindByName<ListView>(form, "toolListView");
                Label status = FindByName<Label>(form, "statusLabel");
                FindByName<Button>(form, "addToolButton").PerformClick();
                Application.DoEvents();
                Equal(2, toolList.Items.Count, "新增后工具数");

                form.ImportShortcut(fake);
                Application.DoEvents();
                Equal(2, toolList.Items.Count, "伪造文件不新增工具");
                Contains("导入失败", status.Text, "伪造文件提示");
                Equal("新工具",
                    FindByName<TextBox>(form, "toolNameTextBox").Text, "当前选择未改变");

                form.ImportShortcut(note);
                Application.DoEvents();
                Equal(2, toolList.Items.Count, "非 lnk 不新增工具");
                Contains("导入失败", status.Text, "非 lnk 提示");

                form.ImportShortcut(missing);
                Application.DoEvents();
                Equal(2, toolList.Items.Count, "缺失文件不新增工具");
                Contains("导入失败", status.Text, "缺失文件提示");

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "失败导入后配置字节不变");
            Equal(1, Directory.GetFiles(dir).Length, "失败导入不产生配置文件");
        }

        private static void VerifyImportWithoutCategoryIsBlocked()
        {
            string dir = NewCaseDirectory("eu09");
            string path = WriteExternalConfig(dir, "{\"categories\":[]}");
            byte[] before = File.ReadAllBytes(path);
            string link = CreateImportFixtures(dir, "无分类目标.lnk", "probe.exe", string.Empty);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();

                ListView toolList = FindByName<ListView>(form, "toolListView");
                Equal(0, toolList.Items.Count, "无分类时工具列表为空");

                form.ImportShortcut(link);
                Application.DoEvents();

                Contains("分类",
                    FindByName<Label>(form, "statusLabel").Text, "无分类提示");
                Equal(0, toolList.Items.Count, "无分类不新增工具");
                Equal(0,
                    FindByName<ListBox>(form, "categoryListBox").Items.Count,
                    "不自动创建分类");

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "无分类导入后配置字节不变");
            Equal(1, Directory.GetFiles(dir).Length, "无分类导入不产生文件");
        }

        private static void VerifyImportAndSaveReusesSavePath()
        {
            string dir = NewCaseDirectory("eu10");
            string link = CreateImportFixtures(dir, "保存目标.lnk", "probe.exe", "--flag \"a b\"");
            string target = FixtureTargetPath(dir, "probe.exe");

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                form.ImportShortcut(link);
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
            }

            string path = Path.Combine(dir, "unicher-config.json");
            True(File.Exists(path), "保存后生成配置文件");
            True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "无临时文件残留");
            Equal(1, Directory.GetFiles(dir).Length, "目录只有配置文件");

            List<ToolItem> tools = ToolboxConfigStore.Load(dir).Config.FlattenTools();
            Equal(6, tools.Count, "模板 5 个工具加导入 1 个");
            ToolItem imported = null;
            foreach (ToolItem tool in tools)
            {
                if (tool.Name == "保存目标")
                {
                    imported = tool;
                }
            }
            True(imported != null, "导入工具已保存");
            Equal(target, imported.Path, "导入路径");
            Equal("--flag \"a b\"", imported.Arguments, "导入参数");
            Equal("auto", imported.Type, "导入类型");
            Equal(false, imported.Admin, "导入权限");
            Equal(string.Empty, imported.Note, "导入说明为空");
        }

        private static void VerifyCopyJsonAfterEditingImportedTool()
        {
            string dir = NewCaseDirectory("eu11");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);
            string link = CreateImportFixtures(dir, "复制目标.lnk", "probe.exe", string.Empty);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                form.ImportShortcut(link);
                Application.DoEvents();

                FindByName<TextBox>(form, "toolNameTextBox").Text = "改名后";
                FindByName<TextBox>(form, "toolNoteTextBox").Text = "人工备注";
                FindByName<TextBox>(form, "toolVersionTextBox").Text = "3.4.5";
                FindByName<TextBox>(form, "toolSourceTextBox").Text = "人工来源";
                FindByName<TextBox>(form, "toolSha256TextBox").Text = new string('C', 64);
                FindByName<TextBox>(form, "toolTagsTextBox").Text = "硬件\r\nCPU";
                FindByName<Button>(form, "copyJsonButton").PerformClick();
                Application.DoEvents();

                ListView toolList = FindByName<ListView>(form, "toolListView");
                Equal("改名后",
                    toolList.Items[toolList.Items.Count - 1].Text, "复制前已应用修改");

                Label status = FindByName<Label>(form, "statusLabel");
                if (status.Text.StartsWith("已复制", StringComparison.Ordinal))
                {
                    string clip = TryReadClipboard();
                    if (clip == null)
                    {
                        Console.WriteLine("SKIP EU11 剪贴板内容核对：读取剪贴板失败。");
                    }
                    else
                    {
                        Contains("\r\n", clip, "JSON 片段为缩进输出");
                        Contains("改名后", clip, "JSON 含最新名称");
                        Contains("人工备注", clip, "JSON 含最新说明");
                        Contains("\"version\": \"3.4.5\"", clip, "JSON 含版本");
                        Contains("\"source\": \"人工来源\"", clip, "JSON 含来源");
                        Contains("\"sha256\": \"" + new string('C', 64) + "\"",
                            clip, "JSON 含 SHA-256");
                        Contains("\"tags\": [\r\n", clip, "JSON 缩进输出标签数组");
                        Contains("\"硬件\"", clip, "JSON 含标签");
                        True(clip.IndexOf("categories", StringComparison.Ordinal) < 0,
                            "JSON 不含外层 categories");
                    }
                }
                else
                {
                    Contains("复制失败", status.Text, "剪贴板不可用提示");
                    Console.WriteLine("SKIP EU11 剪贴板内容核对：环境剪贴板不可用。");
                }

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "复制不写配置");
            Equal(1, Directory.GetFiles(dir).Length, "复制不产生文件");
        }

        private static void VerifyImportSaveGateFailure()
        {
            string dir = NewCaseDirectory("eu12");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\",\"futureField\":[\"x\"]}]}]}");
            byte[] before = File.ReadAllBytes(path);
            string link = CreateImportFixtures(dir, "门禁目标.lnk", "probe.exe", string.Empty);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                form.ImportShortcut(link);
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();

                Label status = FindByName<Label>(form, "statusLabel");
                Contains("阻断", status.Text, "未知字段阻断提示");
                Contains("futureField", status.Text, "未知字段列出位置");
                True(form.Visible, "阻断后编辑器保持打开");

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "阻断后配置字节不变");
            True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "阻断后无临时文件");
        }

        private static void VerifyMetadataEditAndSave()
        {
            string dir = NewCaseDirectory("eu13");
            WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            string hash = new string('D', 64);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<TextBox>(form, "toolVersionTextBox").Text = "1.2.3";
                FindByName<TextBox>(form, "toolSourceTextBox").Text = "官网手动下载";
                FindByName<TextBox>(form, "toolSha256TextBox").Text = hash;
                FindByName<TextBox>(form, "toolTagsTextBox").Text =
                    " 硬件 \r\nCPU\r\ncpu\r\n\r\n";
                FindByName<Button>(form, "applyToolButton").PerformClick();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
            }

            ToolItem loaded = ToolboxConfigStore.Load(dir).Config.FlattenTools()[0];
            Equal("1.2.3", loaded.Version, "编辑器保存 version");
            Equal("官网手动下载", loaded.Source, "编辑器保存 source");
            Equal(hash, loaded.Sha256, "编辑器保存 sha256");
            Equal(2, loaded.Tags.Count, "编辑器保存 tags 数量");
            Equal("硬件", loaded.Tags[0], "编辑器保存首个标签");
            Equal("CPU", loaded.Tags[1], "编辑器标签去重");
        }

        private static void VerifyInvalidHashBlocksApply()
        {
            string dir = NewCaseDirectory("eu14");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<TextBox>(form, "toolSha256TextBox").Text = "abc";
                FindByName<Button>(form, "applyToolButton").PerformClick();
                Application.DoEvents();

                Label status = FindByName<Label>(form, "statusLabel");
                Contains("SHA-256", status.Text, "非法 SHA-256 提示");
                True(form.Visible, "非法 SHA-256 时编辑器保持打开");
                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "非法 SHA-256 未写入配置");
            Equal(1, Directory.GetFiles(dir).Length, "非法 SHA-256 不产生额外文件");
        }

        private static void VerifyDetailPermissionRowFitsContent()
        {
            string dir = NewCaseDirectory("eu15");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                AssertDetailPermissionRowFits(form, "EU15");
                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "布局检查后配置字节不变");
            Equal(1, Directory.GetFiles(dir).Length, "布局检查不产生额外文件");
        }

        private static void AssertDetailPermissionRowFits(ConfigEditorForm form, string label)
        {
            Label adminLabel = FindByName<Label>(form, "adminLabel");
            CheckBox adminCheckBox = FindByName<CheckBox>(form, "toolAdminCheckBox");
            TabControl detailTabs = FindByName<TabControl>(form, "detailTabs");
            True(detailTabs.Height > 0, label + " 详情页签具有高度");
            TableLayoutPanel detailLayout = detailTabs.SelectedTab.Controls.Count > 0
                ? detailTabs.SelectedTab.Controls[0] as TableLayoutPanel
                : null;
            True(detailLayout != null, label + " 找到基本页详情布局");

            int[] rowHeights = detailLayout.GetRowHeights();
            Equal(6, rowHeights.Length, label + " 基本页详情行数");
            int labelRequired = adminLabel.GetPreferredSize(Size.Empty).Height +
                adminLabel.Margin.Vertical;
            int checkBoxRequired = adminCheckBox.GetPreferredSize(Size.Empty).Height +
                adminCheckBox.Margin.Vertical;
            True(rowHeights[5] >= Math.Max(labelRequired, checkBoxRequired),
                label + " 权限行高度覆盖内容所需高度");

            Size labelPreferred = adminLabel.GetPreferredSize(Size.Empty);
            Size checkBoxPreferred = adminCheckBox.GetPreferredSize(Size.Empty);
            Console.WriteLine("  EU15 FontHeight=" + form.Font.Height +
                " Form=" + form.Size +
                " tabs=" + detailTabs.Height +
                " page=" + detailTabs.SelectedTab.ClientSize.Height +
                " row5=" + rowHeights[5] +
                " label=" + adminLabel.Size + "/" + labelPreferred +
                " check=" + adminCheckBox.Size + "/" + checkBoxPreferred);
            True(adminLabel.Width >= labelPreferred.Width && adminLabel.Height >= labelPreferred.Height,
                label + " 权限标签显示边界完整");
            True(adminCheckBox.Width >= checkBoxPreferred.Width &&
                adminCheckBox.Height >= checkBoxPreferred.Height,
                label + " 权限复选框显示边界完整");
            True(adminLabel.Bottom <= detailLayout.ClientSize.Height,
                label + " 权限标签位于详情区边界内");
            True(adminCheckBox.Bottom <= detailLayout.ClientSize.Height,
                label + " 权限复选框位于详情区边界内");
        }

        private static void VerifyCompleteEditorLayoutBoundaries()
        {
            string dir = NewCaseDirectory("eu16");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                AssertEditorLayoutFits(form, "EU16");

                TabControl tabs = FindByName<TabControl>(form, "detailTabs");
                tabs.SelectedIndex = 1;
                Application.DoEvents();
                Label shaLabel = FindControl<Label>(form,
                    delegate(Label label) { return label.Text == "SHA-256"; });
                True(shaLabel != null, "EU16 找到 SHA-256 标签");
                Size shaPreferred = shaLabel.GetPreferredSize(Size.Empty);
                Console.WriteLine("  EU16 metadata 页 SHA-256 标签=" + shaLabel.Size +
                    "/" + shaPreferred);
                True(shaLabel.Width >= shaPreferred.Width &&
                    shaLabel.Height >= shaPreferred.Height,
                    "EU16 元数据页 SHA-256 标签宽度和高度完整");

                FindByName<Button>(form, "cancelButton").PerformClick();
                Application.DoEvents();
            }

            AssertFileBytes(before, path, "EU16 布局检查后配置字节不变");
            Equal(1, Directory.GetFiles(dir).Length, "EU16 布局检查不产生额外文件");
        }

        private static void AssertEditorLayoutFits(ConfigEditorForm form, string label)
        {
            Label sourceLabel = FindByName<Label>(form, "sourceLabel");
            Size sourcePreferred = sourceLabel.GetPreferredSize(Size.Empty);
            True(sourceLabel.Height >= sourcePreferred.Height,
                label + " 配置来源行高度覆盖文本");

            Label categoryLabel = FindByName<Label>(form, "categoryLabel");
            Size categoryPreferred = categoryLabel.GetPreferredSize(Size.Empty);
            True(categoryLabel.Width >= categoryPreferred.Width &&
                categoryLabel.Height >= categoryPreferred.Height,
                label + " 分类标题完整显示");

            TextBox categoryName = FindByName<TextBox>(form, "categoryNameTextBox");
            FlowLayoutPanel categoryButtons = FindByName<FlowLayoutPanel>(form, "categoryButtons");
            TableLayoutPanel categoryLayout = FindByName<TableLayoutPanel>(form, "categoryLayout");
            int[] categoryRows = categoryLayout.GetRowHeights();
            True(categoryRows[2] >= categoryName.GetPreferredSize(Size.Empty).Height +
                categoryName.Margin.Vertical,
                label + " 分类名输入行高度覆盖输入框");
            True(categoryName.Bottom <= categoryButtons.Top,
                label + " 分类名输入框不与分类按钮区重叠");

            string[] categoryButtonNames = new string[]
            {
                "applyCategoryNameButton", "addCategoryButton",
                "deleteCategoryButton", "moveCategoryUpButton", "moveCategoryDownButton"
            };
            string buttonSizes = string.Empty;
            foreach (string name in categoryButtonNames)
            {
                Button button = FindByName<Button>(form, name);
                Size preferred = button.GetPreferredSize(Size.Empty);
                True(button.Width >= preferred.Width && button.Height >= preferred.Height,
                    label + " 分类按钮 " + button.Text + " 边界完整");
                True(button.Right <= categoryButtons.ClientSize.Width &&
                    button.Bottom <= categoryButtons.ClientSize.Height,
                    label + " 分类按钮 " + button.Text + " 位于按钮区边界内");
                if (buttonSizes.Length > 0)
                {
                    buttonSizes += ",";
                }
                buttonSizes += button.Text + "=" + button.Width + "x" + button.Height;
            }
            True(categoryButtons.Height >= categoryButtons.GetPreferredSize(
                new Size(categoryButtons.ClientSize.Width, 0)).Height,
                label + " 分类按钮区高度覆盖换行后的按钮");

            Label statusLabel = FindByName<Label>(form, "statusLabel");
            True(statusLabel.Height >= statusLabel.GetPreferredSize(Size.Empty).Height,
                label + " 底部状态文本高度完整");
            Button saveButton = FindByName<Button>(form, "saveButton");
            Button cancelButton = FindByName<Button>(form, "cancelButton");
            True(saveButton.Height >= saveButton.GetPreferredSize(Size.Empty).Height &&
                cancelButton.Height >= cancelButton.GetPreferredSize(Size.Empty).Height,
                label + " 底部保存/取消按钮高度完整");

            Console.WriteLine("  EU16 来源行高=" + sourceLabel.Height +
                " 分类按钮=[" + buttonSizes + "]" +
                " 分类按钮区=" + categoryButtons.Size +
                " 底部按钮高=" + saveButton.Height);
        }

        private static void VerifyUnchangedSaveKeepsExternalFileUntouched()
        {
            string dir = NewCaseDirectory("eu17");
            string path = WriteExternalConfig(dir,
                "{\"categories\":[{\"name\":\"A\",\"tools\":[" +
                "{\"name\":\"T\",\"path\":\".\"}]}]}");
            byte[] before = File.ReadAllBytes(path);
            DateTime fixedTime = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, fixedTime);
            DateTime expectedTime = File.GetLastWriteTimeUtc(path);

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
                True(!form.Visible, "无改动保存后编辑器已关闭");
                Equal(DialogResult.OK, form.DialogResult, "无改动保存按成功关闭");
            }

            AssertFileBytes(before, path, "无改动保存后原配置字节不变");
            Equal(expectedTime, File.GetLastWriteTimeUtc(path), "无改动保存后时间戳不变");
            True(!File.Exists(Path.Combine(dir, "unicher-config.json.tmp")), "无改动保存无临时文件");
            Equal(1, Directory.GetFiles(dir).Length, "无改动保存不产生额外文件");
        }

        private static void VerifyUnchangedTemplateSaveCreatesNoFile()
        {
            string dir = NewCaseDirectory("eu18");

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
                True(!form.Visible, "模板无改动保存后编辑器已关闭");
                Equal(DialogResult.OK, form.DialogResult, "模板无改动保存按成功关闭");
            }

            True(!File.Exists(Path.Combine(dir, "unicher-config.json")), "模板无改动保存不新建配置");
            Equal(0, Directory.GetFiles(dir).Length, "模板无改动保存目录为空");
        }

        private static void VerifyChangedSaveWritesIndentedJson()
        {
            string dir = NewCaseDirectory("eu19");

            using (ConfigEditorForm form = NewEditor(dir))
            {
                form.Show();
                Application.DoEvents();
                FindByName<Button>(form, "addToolButton").PerformClick();
                Application.DoEvents();
                FindByName<TextBox>(form, "toolNameTextBox").Text = "缩进保存工具";
                FindByName<TextBox>(form, "toolPathTextBox").Text = "tools/indent.exe";
                FindByName<Button>(form, "applyToolButton").PerformClick();
                Application.DoEvents();
                FindByName<Button>(form, "saveButton").PerformClick();
                Application.DoEvents();
                True(!form.Visible, "修改保存后编辑器已关闭");
            }

            string path = Path.Combine(dir, "unicher-config.json");
            True(File.Exists(path), "修改保存生成配置文件");
            byte[] bytes = File.ReadAllBytes(path);
            True(!(bytes.Length >= 3 && bytes[0] == 0xEF &&
                bytes[1] == 0xBB && bytes[2] == 0xBF), "修改保存无 BOM");
            string text = new UTF8Encoding(false).GetString(bytes);
            Contains("\r\n  \"categories\": [\r\n", text, "修改保存为缩进 JSON");
            Contains("\"tags\": [ ]", text, "修改保存空数组格式");
            List<ToolItem> tools = ToolboxConfigStore.Load(dir).Config.FlattenTools();
            Equal(6, tools.Count, "模板 5 个工具加新增 1 个");
            ToolItem added = null;
            foreach (ToolItem tool in tools)
            {
                if (tool.Name == "缩进保存工具")
                {
                    added = tool;
                }
            }
            True(added != null, "缩进输出可重新加载");
            Equal("tools/indent.exe", added.Path, "缩进输出路径往返");
            Equal(1, Directory.GetFiles(dir).Length, "保存后只有配置文件");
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

        private static string CreateImportFixtures(
            string dir,
            string linkFileName,
            string targetFileName,
            string arguments)
        {
            string fixtures = Path.Combine(dir, "fixtures");
            Directory.CreateDirectory(fixtures);
            string target = Path.Combine(fixtures, targetFileName);
            File.WriteAllText(target, "probe", new UTF8Encoding(false));
            string link = Path.Combine(fixtures, linkFileName);
            CreateShortcut(link, target, arguments, fixtures);
            return link;
        }

        private static string FixtureTargetPath(string dir, string targetFileName)
        {
            return Path.Combine(Path.Combine(dir, "fixtures"), targetFileName);
        }

        private static void CreateShortcut(
            string linkPath,
            string targetPath,
            string arguments,
            string workingDirectory)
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
                SetComProperty(shortcutType, shortcut, "WorkingDirectory", workingDirectory);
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

        private static string TryReadClipboard()
        {
            try
            {
                return Clipboard.GetText();
            }
            catch (ExternalException)
            {
                return null;
            }
            catch (Exception)
            {
                return null;
            }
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
            string path = Path.Combine(dir, "unicher-config.json");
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
