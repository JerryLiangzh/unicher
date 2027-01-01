using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace unicher
{
    public sealed class ConfigAnalysisForm : Form
    {
        private readonly string displayPath;
        private readonly ToolboxConfig config;
        private readonly List<ToolboxDiagnostic> warnings;
        private readonly string baseDirectory;

        private TextBox configPathTextBox;
        private Label summaryLabel;
        private ListView targetListView;
        private TextBox diagnosticsTextBox;
        private Button copyButton;
        private Label copyStatusLabel;
        private TableLayoutPanel rootLayout;
        private TableLayoutPanel pathLayout;
        private FlowLayoutPanel buttonLayout;
        private Button closeButton;

        public ConfigAnalysisForm(
            ToolboxConfigSnapshot snapshot,
            string baseDirectory,
            List<ToolboxDiagnostic> warnings)
        {
            this.baseDirectory = baseDirectory;
            this.warnings = warnings;
            config = snapshot == null ? null : snapshot.Config;
            if (snapshot == null)
            {
                displayPath = Path.Combine(
                    baseDirectory, ToolboxConfigStore.ConfigFileName);
            }
            else if (snapshot.Source == ToolboxConfigSource.EmbeddedTemplate)
            {
                displayPath = "内置默认模板（保存后创建：" + snapshot.ConfigPath + "）";
            }
            else
            {
                displayPath = snapshot.ConfigPath;
            }

            InitializeWindow();
            BuildInterface();
            PopulateAnalysis();
            Shown += delegate
            {
                AdjustAnalysisLayout();
                ScaleTargetColumns();
                if (targetListView.Items.Count > 0)
                {
                    targetListView.Items[0].Selected = true;
                    targetListView.Items[0].Focused = true;
                }
                UpdateCopyButton();
            };
            Resize += delegate { AdjustAnalysisLayout(); };
        }

        private void InitializeWindow()
        {
            Text = "只读配置分析";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 620);
            MinimumSize = new Size(760, 480);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            ShowInTaskbar = false;
        }

        private void BuildInterface()
        {
            rootLayout = new TableLayoutPanel();
            rootLayout.Name = "analysisRootLayout";
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.Padding = new Padding(10);
            rootLayout.ColumnCount = 1;
            rootLayout.RowCount = 5;
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            Controls.Add(rootLayout);

            pathLayout = new TableLayoutPanel();
            pathLayout.Name = "pathLayout";
            pathLayout.Dock = DockStyle.Fill;
            pathLayout.Margin = new Padding(0);
            pathLayout.ColumnCount = 2;
            pathLayout.RowCount = 1;
            pathLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            pathLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rootLayout.Controls.Add(pathLayout, 0, 0);

            Label pathLabel = new Label();
            pathLabel.Name = "pathLabel";
            pathLabel.Text = "配置文件：";
            pathLabel.AutoSize = true;
            pathLabel.Anchor = AnchorStyles.Left;
            pathLabel.Margin = new Padding(0, 0, 6, 0);
            pathLabel.TextAlign = ContentAlignment.MiddleLeft;
            pathLayout.Controls.Add(pathLabel, 0, 0);

            configPathTextBox = new TextBox();
            configPathTextBox.Name = "configPathTextBox";
            configPathTextBox.ReadOnly = true;
            configPathTextBox.BackColor = SystemColors.Window;
            configPathTextBox.Dock = DockStyle.Fill;
            configPathTextBox.Margin = new Padding(3, 4, 0, 3);
            configPathTextBox.Text = displayPath;
            pathLayout.Controls.Add(configPathTextBox, 1, 0);

            summaryLabel = new Label();
            summaryLabel.Name = "summaryLabel";
            summaryLabel.Dock = DockStyle.Fill;
            summaryLabel.TextAlign = ContentAlignment.MiddleLeft;
            rootLayout.Controls.Add(summaryLabel, 0, 1);

            TabControl tabControl = new TabControl();
            tabControl.Name = "analysisTabs";
            tabControl.Dock = DockStyle.Fill;
            rootLayout.Controls.Add(tabControl, 0, 2);

            TabPage targetsPage = new TabPage("目标");
            tabControl.TabPages.Add(targetsPage);

            targetListView = new ListView();
            targetListView.Name = "targetListView";
            targetListView.Dock = DockStyle.Fill;
            targetListView.View = View.Details;
            targetListView.FullRowSelect = true;
            targetListView.GridLines = true;
            targetListView.HideSelection = false;
            targetListView.MultiSelect = false;
            targetListView.ShowItemToolTips = true;
            targetListView.Columns.Add("分类", 120);
            targetListView.Columns.Add("工具", 75);
            targetListView.Columns.Add("名称", 160);
            targetListView.Columns.Add("类型", 100);
            targetListView.Columns.Add("状态", 220);
            targetListView.Columns.Add("解析位置", 360);
            targetListView.SelectedIndexChanged += delegate { UpdateCopyButton(); };
            targetsPage.Controls.Add(targetListView);

            TabPage diagnosticsPage = new TabPage("配置诊断");
            tabControl.TabPages.Add(diagnosticsPage);

            diagnosticsTextBox = new TextBox();
            diagnosticsTextBox.Name = "diagnosticsTextBox";
            diagnosticsTextBox.Dock = DockStyle.Fill;
            diagnosticsTextBox.Multiline = true;
            diagnosticsTextBox.ReadOnly = true;
            diagnosticsTextBox.BackColor = SystemColors.Window;
            diagnosticsTextBox.ScrollBars = ScrollBars.Vertical;
            diagnosticsTextBox.WordWrap = true;
            diagnosticsPage.Controls.Add(diagnosticsTextBox);

            copyStatusLabel = new Label();
            copyStatusLabel.Name = "copyStatusLabel";
            copyStatusLabel.Dock = DockStyle.Fill;
            copyStatusLabel.TextAlign = ContentAlignment.MiddleLeft;
            copyStatusLabel.AutoEllipsis = true;
            rootLayout.Controls.Add(copyStatusLabel, 0, 3);

            buttonLayout = new FlowLayoutPanel();
            buttonLayout.Name = "buttonLayout";
            buttonLayout.Dock = DockStyle.Fill;
            buttonLayout.FlowDirection = FlowDirection.RightToLeft;
            buttonLayout.WrapContents = false;
            buttonLayout.Margin = new Padding(0);
            rootLayout.Controls.Add(buttonLayout, 0, 4);

            closeButton = new Button();
            closeButton.Name = "closeButton";
            closeButton.Text = "关闭";
            closeButton.AutoSize = true;
            closeButton.DialogResult = DialogResult.Cancel;
            closeButton.Margin = new Padding(0, 4, 0, 0);
            buttonLayout.Controls.Add(closeButton);

            copyButton = new Button();
            copyButton.Name = "copyButton";
            copyButton.Text = "复制所选目标 JSON";
            copyButton.AutoSize = true;
            copyButton.Margin = new Padding(0, 4, 8, 0);
            copyButton.Click += delegate { CopySelectedToolJson(); };
            buttonLayout.Controls.Add(copyButton);

            CancelButton = closeButton;
        }

        // 各固定行按实际字体和按钮首选尺寸调整，避免 200% 缩放下文本或按钮被裁切。
        private void AdjustAnalysisLayout()
        {
            if (rootLayout == null ||
                pathLayout == null ||
                summaryLabel == null ||
                copyStatusLabel == null ||
                buttonLayout == null ||
                copyButton == null ||
                closeButton == null ||
                configPathTextBox == null)
            {
                return;
            }

            int pathHeight = configPathTextBox.GetPreferredSize(Size.Empty).Height +
                configPathTextBox.Margin.Vertical;
            Control pathLabel = pathLayout.GetControlFromPosition(0, 0);
            if (pathLabel != null)
            {
                pathHeight = Math.Max(
                    pathHeight,
                    pathLabel.GetPreferredSize(Size.Empty).Height + pathLabel.Margin.Vertical);
            }
            SetRowHeight(rootLayout, 0, Math.Max(32, pathHeight));

            SetRowHeight(
                rootLayout,
                1,
                Math.Max(54, summaryLabel.GetPreferredSize(Size.Empty).Height +
                    summaryLabel.Margin.Vertical));

            SetRowHeight(
                rootLayout,
                3,
                Math.Max(28, copyStatusLabel.GetPreferredSize(Size.Empty).Height +
                    copyStatusLabel.Margin.Vertical));

            int buttonHeight = Math.Max(
                closeButton.GetPreferredSize(Size.Empty).Height + closeButton.Margin.Vertical,
                copyButton.GetPreferredSize(Size.Empty).Height + copyButton.Margin.Vertical);
            SetRowHeight(
                rootLayout,
                4,
                Math.Max(40, buttonHeight + buttonLayout.Margin.Vertical));
        }

        private static void SetRowHeight(TableLayoutPanel layout, int row, int height)
        {
            if (layout == null || row < 0 || row >= layout.RowStyles.Count)
            {
                return;
            }
            if (layout.RowStyles[row].SizeType != SizeType.Absolute ||
                (int)Math.Round(layout.RowStyles[row].Height) != height)
            {
                layout.RowStyles[row].SizeType = SizeType.Absolute;
                layout.RowStyles[row].Height = height;
            }
        }

        private void ScaleTargetColumns()
        {
            int[] logicalWidths = new int[] { 120, 75, 160, 100, 220, 360 };
            float scale = CurrentAutoScaleDimensions.Width / 96F;
            if (scale <= 0F)
            {
                scale = 1F;
            }
            for (int index = 0; index < logicalWidths.Length; index++)
            {
                targetListView.Columns[index].Width =
                    (int)Math.Round(logicalWidths[index] * scale);
            }
        }

        private void PopulateAnalysis()
        {
            PopulateDiagnostics();
            if (config == null)
            {
                summaryLabel.Text = "配置尚未成功加载。请修复配置、按 F5 后重新打开分析窗口。";
                copyStatusLabel.Text = "没有可复制的已加载目标。";
                UpdateCopyButton();
                return;
            }

            ToolboxAnalysisResult result = ToolboxAnalysis.Analyze(config, baseDirectory);
            summaryLabel.Text = string.Format(
                "目标：{0}    本地缺失：{1}    环境变量问题：{2}    配置诊断：{3}\r\n" +
                "配置来自最近一次成功加载；目标状态在打开窗口时检查。",
                result.TotalTargets,
                result.MissingCount,
                result.EnvironmentVariableIssueCount,
                warnings.Count);
            copyStatusLabel.Text = "选择目标后可复制其规范化 JSON 片段；不会修改配置。";

            targetListView.BeginUpdate();
            foreach (ToolAnalysisItem analysisItem in result.Items)
            {
                ToolItem tool = analysisItem.Tool;
                string category = tool.CategoryIndex + ". " + tool.Category;
                string location = analysisItem.Target == null
                    ? tool.Path
                    : analysisItem.Target.Location;

                ListViewItem row = new ListViewItem(category);
                row.SubItems.Add(tool.ToolIndex.ToString());
                row.SubItems.Add(tool.Name);
                row.SubItems.Add(GetTargetTypeDescription(analysisItem.Target));
                row.SubItems.Add(analysisItem.GetStatusDescription());
                row.SubItems.Add(location);
                row.Tag = analysisItem;
                row.ToolTipText = BuildToolTip(analysisItem);
                if (analysisItem.Status == ToolAnalysisStatus.Missing ||
                    analysisItem.Status == ToolAnalysisStatus.UndefinedEnvironmentVariable ||
                    analysisItem.Status == ToolAnalysisStatus.InvalidTarget)
                {
                    row.ForeColor = SystemColors.GrayText;
                }
                targetListView.Items.Add(row);
            }
            targetListView.EndUpdate();
            UpdateCopyButton();
        }

        private void PopulateDiagnostics()
        {
            StringBuilder text = new StringBuilder();
            if (config == null)
            {
                text.Append("配置尚未成功加载，没有可显示的分析诊断。");
            }
            else if (warnings.Count == 0)
            {
                text.Append("未发现现有配置诊断。");
            }
            else
            {
                foreach (ToolboxDiagnostic warning in warnings)
                {
                    text.AppendLine(warning.Format());
                    text.AppendLine();
                }
            }
            diagnosticsTextBox.Text = text.ToString();
        }

        private static string GetTargetTypeDescription(ToolTarget target)
        {
            if (target == null)
            {
                return "未知";
            }
            if (target.Type == ToolTargetType.Folder)
            {
                return "文件夹";
            }
            if (target.Type == ToolTargetType.Uri)
            {
                return "URI";
            }
            return "文件";
        }

        private static string BuildToolTip(ToolAnalysisItem item)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("配置路径：" + item.Tool.Path);
            if (item.Target != null)
            {
                text.AppendLine("解析位置：" + item.Target.Location);
            }
            text.Append("状态：" + item.GetStatusDescription());
            if (item.MissingEnvironmentVariables.Count > 0)
            {
                text.AppendLine();
                text.Append("未定义环境变量：" +
                    string.Join(", ", item.MissingEnvironmentVariables.ToArray()));
            }
            if (!string.IsNullOrEmpty(item.ErrorMessage))
            {
                text.AppendLine();
                text.Append(item.ErrorMessage);
            }
            return text.ToString();
        }

        private ToolAnalysisItem GetSelectedAnalysisItem()
        {
            if (targetListView.SelectedItems.Count == 0)
            {
                return null;
            }
            return targetListView.SelectedItems[0].Tag as ToolAnalysisItem;
        }

        private void UpdateCopyButton()
        {
            copyButton.Enabled = config != null && GetSelectedAnalysisItem() != null;
        }

        private void CopySelectedToolJson()
        {
            ToolAnalysisItem selected = GetSelectedAnalysisItem();
            if (selected == null)
            {
                return;
            }

            try
            {
                Clipboard.SetDataObject(ToolJsonSnippet.Serialize(selected.Tool), true, 20, 50);
                copyStatusLabel.Text = "已复制：" + selected.Tool.Name +
                    "；请粘贴到文本编辑器审查。";
            }
            catch (ExternalException)
            {
                ShowClipboardFailure(selected.Tool.Name);
            }
            catch (Exception)
            {
                ShowClipboardFailure(selected.Tool.Name);
            }
        }

        private void ShowClipboardFailure(string toolName)
        {
            copyStatusLabel.Text = "复制失败：" + toolName +
                "；无法访问剪贴板，请检查后重试。配置未被修改。";
        }
    }
}
