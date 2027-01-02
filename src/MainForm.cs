using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace unicher
{
    public sealed class MainForm : Form
    {
        private const string AllCategories = "全部";
        private const string AboutTitle = "关于 Unicher";
        private const string AboutApplicationName = "Unicher";
        private const string AboutAuthor = "JerryLiangzh";
        private const string AboutProjectAddress = "JerryLiangzh/unicher@GitHub";
        private const string AboutSummary = "轻量、便携、由本地 JSON 驱动的 Windows 通用启动器";

        private readonly string baseDirectory;
        private readonly string configPath;
        private readonly List<ToolItem> allTools = new List<ToolItem>();
        private readonly List<ToolboxDiagnostic> configurationWarnings =
            new List<ToolboxDiagnostic>();
        private ToolboxConfigSnapshot loadedSnapshot;

        private TextBox searchTextBox;
        private ListBox categoryListBox;
        private ListView toolListView;
        private ToolStripStatusLabel statusLabel;
        private bool reloading;

        public MainForm()
        {
            baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            configPath = Path.Combine(baseDirectory, ToolboxConfigStore.ConfigFileName);

            InitializeWindow();
            ApplyApplicationIcon();
            BuildInterface();
            Shown += delegate { ReloadConfiguration(); };
        }

        private void ApplyApplicationIcon()
        {
            try
            {
                System.Drawing.Icon applicationIcon =
                    System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                Icon = applicationIcon != null ? applicationIcon : SystemIcons.Application;
            }
            catch (Exception)
            {
                Icon = SystemIcons.Application;
            }
        }

        private void InitializeWindow()
        {
            Text = "Unicher";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(900, 540);
            MinimumSize = new Size(680, 420);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            KeyPreview = true;
        }

        private void BuildInterface()
        {
            TableLayoutPanel rootLayout = new TableLayoutPanel();
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.Padding = new Padding(8, 8, 8, 4);
            rootLayout.ColumnCount = 1;
            rootLayout.RowCount = 3;
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(rootLayout);

            TableLayoutPanel topLayout = new TableLayoutPanel();
            topLayout.Dock = DockStyle.Fill;
            topLayout.AutoSize = true;
            topLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topLayout.Padding = new Padding(0, 3, 0, 2);
            topLayout.Margin = new Padding(0);
            topLayout.ColumnCount = 3;
            topLayout.RowCount = 1;
            topLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rootLayout.Controls.Add(topLayout, 0, 0);

            Label searchLabel = new Label();
            searchLabel.Name = "searchLabel";
            searchLabel.Text = "搜索：";
            searchLabel.AutoSize = true;
            searchLabel.Anchor = AnchorStyles.Left;
            searchLabel.Margin = new Padding(0, 3, 6, 3);
            searchLabel.TextAlign = ContentAlignment.MiddleLeft;
            topLayout.Controls.Add(searchLabel, 0, 0);

            searchTextBox = new TextBox();
            searchTextBox.Name = "searchTextBox";
            searchTextBox.Dock = DockStyle.Fill;
            searchTextBox.Margin = new Padding(3, 5, 3, 3);
            searchTextBox.TextChanged += delegate { RefreshToolList(); };
            searchTextBox.KeyDown += SearchTextBox_KeyDown;
            topLayout.Controls.Add(searchTextBox, 1, 0);

            Button reloadButton = new Button();
            reloadButton.Name = "reloadButton";
            reloadButton.Text = "重新加载";
            reloadButton.AutoSize = true;
            reloadButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            reloadButton.Anchor = AnchorStyles.Left;
            reloadButton.Margin = new Padding(3, 3, 0, 3);
            reloadButton.Click += delegate { ReloadConfiguration(); };
            topLayout.Controls.Add(reloadButton, 2, 0);

            SplitContainer splitContainer = new SplitContainer();
            splitContainer.Dock = DockStyle.Fill;
            splitContainer.Size = new Size(800, 400);
            splitContainer.FixedPanel = FixedPanel.Panel1;
            splitContainer.Panel1MinSize = 110;
            splitContainer.Panel2MinSize = 300;
            splitContainer.SplitterDistance = 155;
            rootLayout.Controls.Add(splitContainer, 0, 1);

            TableLayoutPanel categoryLayout = new TableLayoutPanel();
            categoryLayout.Dock = DockStyle.Fill;
            categoryLayout.Margin = new Padding(0, 0, 6, 0);
            categoryLayout.RowCount = 2;
            categoryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            categoryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            splitContainer.Panel1.Controls.Add(categoryLayout);

            Label categoryLabel = new Label();
            categoryLabel.Text = "分类";
            categoryLabel.Dock = DockStyle.Fill;
            categoryLabel.TextAlign = ContentAlignment.MiddleLeft;
            categoryLayout.Controls.Add(categoryLabel, 0, 0);

            categoryListBox = new ListBox();
            categoryListBox.Dock = DockStyle.Fill;
            categoryListBox.IntegralHeight = false;
            categoryListBox.SelectedIndexChanged += delegate
            {
                if (!reloading)
                {
                    RefreshToolList();
                }
            };
            categoryLayout.Controls.Add(categoryListBox, 0, 1);

            toolListView = new ListView();
            toolListView.Dock = DockStyle.Fill;
            toolListView.View = View.Details;
            toolListView.FullRowSelect = true;
            toolListView.GridLines = true;
            toolListView.HideSelection = false;
            toolListView.MultiSelect = false;
            toolListView.ShowItemToolTips = true;
            toolListView.Columns.Add("名称", 180);
            toolListView.Columns.Add("分类", 90);
            toolListView.Columns.Add("目标", 110);
            toolListView.Columns.Add("说明", 330);
            toolListView.ItemActivate += delegate { ActivateSelectedTool(); };
            toolListView.KeyDown += ToolListView_KeyDown;
            splitContainer.Panel2.Controls.Add(toolListView);

            ContextMenuStrip contextMenu = new ContextMenuStrip();
            ToolStripMenuItem launchItem = new ToolStripMenuItem("打开");
            launchItem.Click += delegate { LaunchSelectedTool(false); };
            ToolStripMenuItem adminItem = new ToolStripMenuItem("以管理员身份运行");
            adminItem.Click += delegate { LaunchSelectedTool(true); };
            ToolStripMenuItem directoryItem = new ToolStripMenuItem("打开所在目录");
            directoryItem.Click += delegate { OpenSelectedToolDirectory(); };
            ToolStripMenuItem verifyHashItem = new ToolStripMenuItem("核对 SHA-256…");
            verifyHashItem.Click += delegate { VerifySelectedToolHash(); };
            contextMenu.Items.Add(launchItem);
            contextMenu.Items.Add(adminItem);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(directoryItem);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(verifyHashItem);
            contextMenu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                ToolItem selectedTool = GetSelectedTool();
                e.Cancel = selectedTool == null;
                if (e.Cancel)
                {
                    return;
                }

                ToolTarget target = TryResolveTarget(selectedTool);
                adminItem.Enabled = target != null && target.Type == ToolTargetType.File;
                directoryItem.Enabled = target != null && target.Type != ToolTargetType.Uri;
                directoryItem.Text = target != null && target.Type == ToolTargetType.Folder
                    ? "打开文件夹"
                    : "打开所在目录";
                verifyHashItem.Enabled = true;
            };
            toolListView.ContextMenuStrip = contextMenu;

            StatusStrip statusStrip = new StatusStrip();
            statusStrip.Name = "statusStrip";
            statusStrip.Dock = DockStyle.Fill;
            statusStrip.AutoSize = true;
            statusStrip.SizingGrip = false;
            statusLabel = new ToolStripStatusLabel();
            statusLabel.Name = "statusLabel";
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusStrip.Items.Add(statusLabel);
            rootLayout.Controls.Add(statusStrip, 0, 2);

            MenuStrip mainMenu = new MenuStrip();
            mainMenu.Name = "mainMenu";
            ToolStripMenuItem configurationMenu = new ToolStripMenuItem("配置(&C)");
            configurationMenu.Name = "configurationMenu";
            ToolStripMenuItem editItem = new ToolStripMenuItem("编辑配置(&E)...");
            editItem.ShortcutKeys = Keys.F7;
            editItem.Click += delegate { ShowConfigEditor(); };
            ToolStripMenuItem analysisItem = new ToolStripMenuItem("只读配置分析(&A)...");
            analysisItem.ShortcutKeys = Keys.F6;
            analysisItem.Click += delegate { ShowConfigurationAnalysis(); };
            configurationMenu.DropDownItems.Add(editItem);
            configurationMenu.DropDownItems.Add(analysisItem);
            ToolStripMenuItem aboutMenu = new ToolStripMenuItem("关于");
            aboutMenu.Name = "aboutMenu";
            aboutMenu.Click += delegate { ShowAbout(); };
            mainMenu.Items.Add(configurationMenu);
            mainMenu.Items.Add(aboutMenu);
            MainMenuStrip = mainMenu;
            Controls.Add(mainMenu);
        }

        private static string BuildAboutText()
        {
            StringBuilder message = new StringBuilder();
            message.AppendLine(AboutApplicationName);
            message.Append("版本：").AppendLine(Application.ProductVersion);
            message.Append("作者：").AppendLine(AboutAuthor);
            message.Append("项目地址：").AppendLine(AboutProjectAddress);
            message.Append(AboutSummary);
            return message.ToString();
        }

        private void ShowAbout()
        {
            MessageBox.Show(
                this,
                BuildAboutText(),
                AboutTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            Activate();
        }

        private void ReloadConfiguration()
        {
            try
            {
                ToolboxConfigSnapshot snapshot = ToolboxConfigStore.Load(baseDirectory);
                List<ToolboxDiagnostic> warnings =
                    ToolboxDiagnostics.Analyze(snapshot.Config, baseDirectory);
                allTools.Clear();
                allTools.AddRange(snapshot.Config.FlattenTools());
                loadedSnapshot = snapshot;
                configurationWarnings.Clear();
                configurationWarnings.AddRange(warnings);
                PopulateCategories(snapshot.Config);
                RefreshToolList();
                if (warnings.Count > 0)
                {
                    ShowConfigurationWarnings();
                }
            }
            catch (ToolboxConfigException ex)
            {
                HandleConfigurationLoadFailure(ex.GetUserMessage());
            }
            catch (Exception)
            {
                HandleConfigurationLoadFailure("发生未预期的配置加载错误。");
            }
        }

        private void HandleConfigurationLoadFailure(string message)
        {
            loadedSnapshot = null;
            allTools.Clear();
            configurationWarnings.Clear();
            PopulateCategories(null);
            RefreshToolList();
            statusLabel.Text = "配置加载失败";
            string location = File.Exists(configPath) || Directory.Exists(configPath)
                ? "配置文件：" + configPath
                : "配置来源：内置默认模板（未找到 " + configPath + "）";
            MessageBox.Show(
                this,
                message + "\r\n\r\n" + location,
                "配置加载失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void ShowConfigurationAnalysis()
        {
            using (ConfigAnalysisForm form = new ConfigAnalysisForm(
                loadedSnapshot,
                baseDirectory,
                configurationWarnings))
            {
                form.ShowDialog(this);
            }
        }

        private void ShowConfigEditor()
        {
            if (loadedSnapshot == null)
            {
                MessageBox.Show(
                    this,
                    "配置尚未成功加载，无法打开编辑器。请先修复配置并按 F5 重新加载，" +
                    "或删除配置文件以使用内置默认模板。",
                    "编辑配置",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            using (ConfigEditorForm form = new ConfigEditorForm(loadedSnapshot))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    ReloadConfiguration();
                }
            }
        }

        private void ShowConfigurationWarnings()
        {
            StringBuilder message = new StringBuilder();
            message.AppendLine("配置已加载，以下项目需要人工检查：");
            message.AppendLine();
            foreach (ToolboxDiagnostic warning in configurationWarnings)
            {
                message.AppendLine(warning.Format());
                message.AppendLine();
            }
            message.Append("这些警告不会自动修改配置，也不会阻止其他工具打开。");
            MessageBox.Show(
                this,
                message.ToString(),
                "配置警告（" + configurationWarnings.Count + " 条）",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void PopulateCategories(ToolboxConfig config)
        {
            reloading = true;
            categoryListBox.BeginUpdate();
            categoryListBox.Items.Clear();
            categoryListBox.Items.Add(AllCategories);

            if (config != null)
            {
                HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ToolCategory category in config.Categories)
                {
                    if (names.Add(category.Name))
                    {
                        categoryListBox.Items.Add(category.Name);
                    }
                }
            }

            categoryListBox.SelectedIndex = 0;
            categoryListBox.EndUpdate();
            reloading = false;
        }

        private void RefreshToolList()
        {
            if (toolListView == null || categoryListBox == null)
            {
                return;
            }

            string selectedCategory = categoryListBox.SelectedItem as string;
            string query = searchTextBox == null ? string.Empty : searchTextBox.Text.Trim();

            toolListView.BeginUpdate();
            toolListView.Items.Clear();

            foreach (ToolItem tool in allTools)
            {
                if (!string.IsNullOrEmpty(selectedCategory) &&
                    selectedCategory != AllCategories &&
                    !string.Equals(tool.Category, selectedCategory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!ToolboxSearch.MatchesQuery(tool, query))
                {
                    continue;
                }

                ToolTarget target = TryResolveTarget(tool);
                string resolvedPath = target == null ? tool.Path : target.Location;
                bool exists = target != null && ToolLauncher.TargetExists(target);

                ListViewItem item = new ListViewItem(tool.Name);
                item.SubItems.Add(tool.Category);
                item.SubItems.Add(GetTargetDescription(tool, target));
                item.SubItems.Add(tool.Note);
                item.Tag = tool;
                item.ToolTipText = resolvedPath;
                if (!exists)
                {
                    item.ForeColor = SystemColors.GrayText;
                }
                toolListView.Items.Add(item);
            }

            toolListView.EndUpdate();
            string warningStatus = configurationWarnings.Count == 0
                ? string.Empty
                : "，发现 " + configurationWarnings.Count + " 条配置警告";
            string sourceStatus = loadedSnapshot != null &&
                loadedSnapshot.Source == ToolboxConfigSource.EmbeddedTemplate
                ? "；当前为内置默认模板"
                : string.Empty;
            statusLabel.Text = string.Format(
                "显示 {0} / {1} 个目标{2}{3}；灰色表示本地目标不存在。F5 重新加载，Ctrl+F 搜索。",
                toolListView.Items.Count,
                allTools.Count,
                warningStatus,
                sourceStatus);
        }

        private ToolTarget TryResolveTarget(ToolItem tool)
        {
            try
            {
                return ToolLauncher.ResolveTarget(tool, baseDirectory);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string GetTargetDescription(ToolItem tool, ToolTarget target)
        {
            if (target == null)
            {
                return "无效路径";
            }
            if (target.Type == ToolTargetType.Folder)
            {
                return "文件夹";
            }
            if (target.Type == ToolTargetType.Uri)
            {
                return "URI";
            }
            return tool.Admin ? "文件·管理员" : "文件";
        }

        private ToolItem GetSelectedTool()
        {
            if (toolListView.SelectedItems.Count == 0)
            {
                return null;
            }
            return toolListView.SelectedItems[0].Tag as ToolItem;
        }

        private void ActivateSelectedTool()
        {
            ToolItem tool = GetSelectedTool();
            if (tool != null)
            {
                LaunchSelectedTool(tool.Admin);
            }
        }

        private void LaunchSelectedTool(bool runAsAdministrator)
        {
            ToolItem tool = GetSelectedTool();
            if (tool == null)
            {
                return;
            }

            try
            {
                LaunchOutcome outcome = ToolLauncher.Launch(
                    tool,
                    baseDirectory,
                    runAsAdministrator);
                if (outcome == LaunchOutcome.Cancelled)
                {
                    statusLabel.Text = "已取消管理员启动：" + tool.Name;
                }
                else
                {
                    statusLabel.Text = runAsAdministrator
                        ? "已请求管理员启动：" + tool.Name
                        : "已请求打开：" + tool.Name;
                }
            }
            catch (ToolLaunchException ex)
            {
                statusLabel.Text = "打开失败：" + tool.Name;
                MessageBox.Show(
                    this,
                    GetToolErrorMessage(tool, ex),
                    "无法打开 " + tool.Name,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
                statusLabel.Text = "打开失败：" + tool.Name;
                MessageBox.Show(
                    this,
                    "发生未预期的启动错误，目标未打开。",
                    "无法打开 " + tool.Name,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OpenSelectedToolDirectory()
        {
            ToolItem tool = GetSelectedTool();
            if (tool == null)
            {
                return;
            }

            try
            {
                ToolLauncher.OpenDirectory(tool, baseDirectory);
                statusLabel.Text = "已打开目录：" + tool.Name;
            }
            catch (ToolLaunchException ex)
            {
                statusLabel.Text = "打开目录失败：" + tool.Name;
                MessageBox.Show(
                    this,
                    GetToolErrorMessage(tool, ex),
                    "无法打开目录",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
                statusLabel.Text = "打开目录失败：" + tool.Name;
                MessageBox.Show(
                    this,
                    "发生未预期的目录打开错误。",
                    "无法打开目录",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void VerifySelectedToolHash()
        {
            ToolItem tool = GetSelectedTool();
            if (tool == null)
            {
                return;
            }

            statusLabel.Text = "正在核对 SHA-256：" + tool.Name;
            ThreadPool.QueueUserWorkItem(delegate
            {
                ToolHashVerificationResult result = null;
                Exception error = null;
                try
                {
                    result = ToolHashVerifier.Verify(tool, baseDirectory);
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                try
                {
                    BeginInvoke((Action)delegate
                    {
                        CompleteHashVerification(tool, result, error);
                    });
                }
                catch (InvalidOperationException)
                {
                    // 窗口已关闭或句柄不可用，不再显示结果。
                }
            });
        }

        private void CompleteHashVerification(
            ToolItem tool,
            ToolHashVerificationResult result,
            Exception error)
        {
            if (IsDisposed)
            {
                return;
            }
            if (error != null || result == null)
            {
                statusLabel.Text = "SHA-256 核对失败：" + tool.Name;
                MessageBox.Show(
                    this,
                    "核对 SHA-256 时发生未预期错误，配置未被修改。",
                    "SHA-256 核对",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            statusLabel.Text = BuildHashStatusText(tool, result);
            MessageBox.Show(
                this,
                BuildHashMessage(tool, result),
                "SHA-256 核对",
                MessageBoxButtons.OK,
                result.Status == ToolHashVerificationStatus.Match
                    ? MessageBoxIcon.Information
                    : MessageBoxIcon.Warning);
        }

        private static string BuildHashStatusText(
            ToolItem tool,
            ToolHashVerificationResult result)
        {
            switch (result.Status)
            {
                case ToolHashVerificationStatus.Match:
                    return "SHA-256 匹配：" + tool.Name;
                case ToolHashVerificationStatus.Mismatch:
                    return "SHA-256 不匹配：" + tool.Name;
                case ToolHashVerificationStatus.MissingExpectedHash:
                    return "未填写预期 SHA-256：" + tool.Name;
                case ToolHashVerificationStatus.InvalidExpectedHash:
                    return "SHA-256 格式无效：" + tool.Name;
                case ToolHashVerificationStatus.UnsupportedTarget:
                    return "目标不是本地文件，无法核对：" + tool.Name;
                case ToolHashVerificationStatus.InvalidTarget:
                    return "目标路径无效，无法核对：" + tool.Name;
                case ToolHashVerificationStatus.FileNotFound:
                    return "目标文件不存在，无法核对：" + tool.Name;
                default:
                    return "读取目标文件失败：" + tool.Name;
            }
        }

        private static string BuildHashMessage(
            ToolItem tool,
            ToolHashVerificationResult result)
        {
            StringBuilder message = new StringBuilder();
            message.Append("工具：").AppendLine(tool.Name);
            if (result.TargetPath.Length > 0)
            {
                message.Append("文件：").AppendLine(result.TargetPath);
            }

            switch (result.Status)
            {
                case ToolHashVerificationStatus.Match:
                    message.AppendLine();
                    message.AppendLine("SHA-256 匹配，文件内容与记录的预期值一致。");
                    message.Append("SHA-256：").Append(result.ActualSha256);
                    break;
                case ToolHashVerificationStatus.Mismatch:
                    message.AppendLine();
                    message.AppendLine("SHA-256 不匹配，文件可能已变化或预期值有误。");
                    message.Append("预期：").AppendLine(result.ExpectedSha256);
                    message.Append("实际：").Append(result.ActualSha256);
                    break;
                case ToolHashVerificationStatus.MissingExpectedHash:
                    message.AppendLine();
                    message.Append("尚未填写预期 SHA-256。请打开编辑器，在“元数据”页填写后再核对。");
                    break;
                case ToolHashVerificationStatus.InvalidExpectedHash:
                    message.AppendLine();
                    message.Append("预期 SHA-256 必须是 64 位十六进制字符。");
                    break;
                case ToolHashVerificationStatus.UnsupportedTarget:
                    message.AppendLine();
                    message.Append("只支持核对本地文件目标；文件夹和 URI 不进行哈希核对。");
                    break;
                case ToolHashVerificationStatus.InvalidTarget:
                    message.AppendLine();
                    message.Append("目标路径无效，请检查配置中的 path 字段。");
                    break;
                case ToolHashVerificationStatus.FileNotFound:
                    message.AppendLine();
                    message.Append("找不到目标文件，无法读取并计算 SHA-256。");
                    break;
                default:
                    message.AppendLine();
                    message.Append("读取目标文件失败，可能文件被占用或没有读取权限。");
                    break;
            }
            return message.ToString();
        }

        private static string GetToolErrorMessage(ToolItem tool, ToolLaunchException ex)
        {
            return ToolboxMessage.ToolLocation(tool, ex.Field) + ex.Message;
        }

        private void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
            {
                return;
            }

            if (toolListView.Items.Count > 0)
            {
                toolListView.Items[0].Selected = true;
                toolListView.Items[0].Focused = true;
                ActivateSelectedTool();
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private void ToolListView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                ActivateSelectedTool();
                e.Handled = true;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled)
            {
                return;
            }

            if (e.KeyCode == Keys.F5)
            {
                ReloadConfiguration();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F6)
            {
                ShowConfigurationAnalysis();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F7)
            {
                ShowConfigEditor();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.F)
            {
                searchTextBox.Focus();
                searchTextBox.SelectAll();
                e.Handled = true;
            }
        }
    }
}
