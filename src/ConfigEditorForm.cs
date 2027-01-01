using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace unicher
{
    // 内置配置编辑器：在内存模型上编辑，只有点击“保存”才经 ToolboxConfigStore 写盘。
    public sealed class ConfigEditorForm : Form
    {
        private static readonly string[] TargetTypes = { "auto", "file", "folder", "uri" };

        private readonly ToolboxConfigSnapshot snapshot;
        private readonly ToolboxConfig model;
        private bool dirty;
        private bool suppressEvents;
        private bool detailDirty;
        private ToolItem currentTool;
        private int deletedCategoryCount;
        private int deletedToolCount;

        // 测试可注入的确认入口；为 null 时使用消息框。参数为消息和标题，返回用户是否确认。
        internal Func<string, string, bool> ConfirmCallback { get; set; }

        private Label sourceLabel;
        private ListBox categoryListBox;
        private TextBox categoryNameTextBox;
        private Button applyCategoryNameButton;
        private Button addCategoryButton;
        private Button deleteCategoryButton;
        private Button moveCategoryUpButton;
        private Button moveCategoryDownButton;
        private ListView toolListView;
        private TextBox toolNameTextBox;
        private TextBox toolPathTextBox;
        private ComboBox toolTypeComboBox;
        private CheckBox toolAdminCheckBox;
        private TextBox toolArgumentsTextBox;
        private TextBox toolNoteTextBox;
        private TextBox toolVersionTextBox;
        private TextBox toolSourceTextBox;
        private TextBox toolSha256TextBox;
        private TextBox toolTagsTextBox;
        private Button applyToolButton;
        private Button addToolButton;
        private Button deleteToolButton;
        private Button moveToolUpButton;
        private Button moveToolDownButton;
        private Button importLnkButton;
        private Button copyJsonButton;
        private Label statusLabel;
        private Button saveButton;
        private Button cancelButton;
        private TableLayoutPanel toolLayout;
        private TableLayoutPanel rootLayout;
        private TableLayoutPanel bottomLayout;
        private TabControl detailTabs;
        private TabPage basicPage;
        private TableLayoutPanel detailLayout;
        private TableLayoutPanel metadataLayout;
        private TableLayoutPanel categoryLayout;
        private FlowLayoutPanel categoryButtons;
        private bool adjustingEditorLayout;

        public ConfigEditorForm(ToolboxConfigSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException("snapshot");
            }
            this.snapshot = snapshot;
            model = CloneConfig(snapshot.Config);

            InitializeWindow();
            BuildInterface();
            EnableFileDrop(this);
            Shown += delegate
            {
                AdjustEditorLayout();
                PopulateCategories(0);
            };
            Resize += delegate { AdjustEditorLayout(); };
        }

        private void InitializeWindow()
        {
            Text = "编辑配置";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(920, 640);
            MinimumSize = new Size(760, 540);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            ShowInTaskbar = false;
        }

        private void BuildInterface()
        {
            rootLayout = new TableLayoutPanel();
            rootLayout.Name = "editorRootLayout";
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.Padding = new Padding(10, 10, 10, 8);
            rootLayout.ColumnCount = 1;
            rootLayout.RowCount = 3;
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            Controls.Add(rootLayout);

            sourceLabel = new Label();
            sourceLabel.Name = "sourceLabel";
            sourceLabel.Dock = DockStyle.Fill;
            sourceLabel.TextAlign = ContentAlignment.MiddleLeft;
            sourceLabel.AutoEllipsis = true;
            sourceLabel.Text = snapshot.Source == ToolboxConfigSource.EmbeddedTemplate
                ? "配置来源：内置默认模板（首次保存后创建：" + snapshot.ConfigPath + "）"
                : "配置来源：" + snapshot.ConfigPath;
            rootLayout.Controls.Add(sourceLabel, 0, 0);

            TableLayoutPanel contentLayout = new TableLayoutPanel();
            contentLayout.Dock = DockStyle.Fill;
            contentLayout.Margin = new Padding(0);
            contentLayout.ColumnCount = 2;
            contentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240F));
            contentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rootLayout.Controls.Add(contentLayout, 0, 1);

            BuildCategoryPanel(contentLayout);
            BuildToolPanel(contentLayout);
            BuildBottomBar(rootLayout);
        }

        private void BuildCategoryPanel(TableLayoutPanel contentLayout)
        {
            categoryLayout = new TableLayoutPanel();
            categoryLayout.Name = "categoryLayout";
            categoryLayout.Dock = DockStyle.Fill;
            categoryLayout.Margin = new Padding(0, 0, 8, 0);
            categoryLayout.ColumnCount = 1;
            categoryLayout.RowCount = 4;
            categoryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            categoryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            categoryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            categoryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
            contentLayout.Controls.Add(categoryLayout, 0, 0);

            Label categoryLabel = new Label();
            categoryLabel.Name = "categoryLabel";
            categoryLabel.Text = "分类";
            categoryLabel.Dock = DockStyle.Fill;
            categoryLabel.TextAlign = ContentAlignment.MiddleLeft;
            categoryLayout.Controls.Add(categoryLabel, 0, 0);

            categoryListBox = new ListBox();
            categoryListBox.Name = "categoryListBox";
            categoryListBox.Dock = DockStyle.Fill;
            categoryListBox.IntegralHeight = false;
            categoryListBox.SelectedIndexChanged += delegate { OnCategorySelected(); };
            categoryLayout.Controls.Add(categoryListBox, 0, 1);

            categoryNameTextBox = new TextBox();
            categoryNameTextBox.Name = "categoryNameTextBox";
            categoryNameTextBox.Dock = DockStyle.Fill;
            categoryNameTextBox.Margin = new Padding(0, 4, 0, 0);
            categoryLayout.Controls.Add(categoryNameTextBox, 0, 2);

            categoryButtons = new FlowLayoutPanel();
            categoryButtons.Name = "categoryButtons";
            categoryButtons.Dock = DockStyle.Fill;
            categoryButtons.FlowDirection = FlowDirection.LeftToRight;
            categoryButtons.WrapContents = true;
            categoryButtons.Margin = new Padding(0, 4, 0, 0);
            categoryLayout.Controls.Add(categoryButtons, 0, 3);

            applyCategoryNameButton = NewButton("applyCategoryNameButton", "应用改名");
            applyCategoryNameButton.AutoSize = true;
            applyCategoryNameButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            applyCategoryNameButton.Click += delegate { ApplyCategoryName(); };
            addCategoryButton = NewButton("addCategoryButton", "新增");
            addCategoryButton.AutoSize = true;
            addCategoryButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            addCategoryButton.Click += delegate { AddCategory(); };
            deleteCategoryButton = NewButton("deleteCategoryButton", "删除");
            deleteCategoryButton.AutoSize = true;
            deleteCategoryButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            deleteCategoryButton.Click += delegate { DeleteCategory(); };
            moveCategoryUpButton = NewButton("moveCategoryUpButton", "上移");
            moveCategoryUpButton.AutoSize = true;
            moveCategoryUpButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            moveCategoryUpButton.Click += delegate { MoveCategory(-1); };
            moveCategoryDownButton = NewButton("moveCategoryDownButton", "下移");
            moveCategoryDownButton.AutoSize = true;
            moveCategoryDownButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            moveCategoryDownButton.Click += delegate { MoveCategory(1); };
            categoryButtons.Controls.Add(applyCategoryNameButton);
            categoryButtons.Controls.Add(addCategoryButton);
            categoryButtons.Controls.Add(deleteCategoryButton);
            categoryButtons.Controls.Add(moveCategoryUpButton);
            categoryButtons.Controls.Add(moveCategoryDownButton);
        }

        private void BuildToolPanel(TableLayoutPanel contentLayout)
        {
            toolLayout = new TableLayoutPanel();
            toolLayout.Dock = DockStyle.Fill;
            toolLayout.Margin = new Padding(0);
            toolLayout.ColumnCount = 1;
            toolLayout.RowCount = 3;
            toolLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            toolLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 250F));
            toolLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            contentLayout.Controls.Add(toolLayout, 1, 0);

            toolListView = new ListView();
            toolListView.Name = "toolListView";
            toolListView.Dock = DockStyle.Fill;
            toolListView.View = View.Details;
            toolListView.FullRowSelect = true;
            toolListView.GridLines = true;
            toolListView.HideSelection = false;
            toolListView.MultiSelect = false;
            toolListView.Columns.Add("名称", 150);
            toolListView.Columns.Add("类型", 60);
            toolListView.Columns.Add("路径", 230);
            toolListView.Columns.Add("说明", 150);
            toolListView.SelectedIndexChanged += delegate { OnToolSelected(); };
            toolLayout.Controls.Add(toolListView, 0, 0);

            detailTabs = new TabControl();
            detailTabs.Name = "detailTabs";
            detailTabs.Dock = DockStyle.Fill;
            toolLayout.Controls.Add(detailTabs, 0, 1);

            basicPage = new TabPage("基本");
            basicPage.Name = "basicPage";
            detailTabs.TabPages.Add(basicPage);

            detailLayout = new TableLayoutPanel();
            detailLayout.Name = "detailLayout";
            detailLayout.Dock = DockStyle.Fill;
            detailLayout.Padding = new Padding(2);
            detailLayout.ColumnCount = 2;
            detailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            detailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            detailLayout.RowCount = 6;
            for (int row = 0; row < 6; row++)
            {
                detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 16.66F));
            }
            basicPage.Controls.Add(detailLayout);

            toolNameTextBox = NewDetailTextBox("toolNameTextBox", detailLayout, 0, "名称");
            toolPathTextBox = NewDetailTextBox("toolPathTextBox", detailLayout, 1, "路径");

            Label typeLabel = NewDetailLabel("类型");
            detailLayout.Controls.Add(typeLabel, 0, 2);
            toolTypeComboBox = new ComboBox();
            toolTypeComboBox.Name = "toolTypeComboBox";
            toolTypeComboBox.Dock = DockStyle.Fill;
            toolTypeComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            toolTypeComboBox.Items.AddRange(TargetTypes);
            toolTypeComboBox.SelectedIndexChanged += delegate { MarkDetailDirty(); };
            detailLayout.Controls.Add(toolTypeComboBox, 1, 2);

            toolArgumentsTextBox = NewDetailTextBox("toolArgumentsTextBox", detailLayout, 3, "参数");
            toolNoteTextBox = NewDetailTextBox("toolNoteTextBox", detailLayout, 4, "说明");

            Label adminLabel = NewDetailLabel("权限");
            adminLabel.Name = "adminLabel";
            detailLayout.Controls.Add(adminLabel, 0, 5);
            toolAdminCheckBox = new CheckBox();
            toolAdminCheckBox.Name = "toolAdminCheckBox";
            toolAdminCheckBox.Text = "以管理员身份运行（仅文件目标）";
            toolAdminCheckBox.Dock = DockStyle.Fill;
            toolAdminCheckBox.CheckedChanged += delegate { MarkDetailDirty(); };
            detailLayout.Controls.Add(toolAdminCheckBox, 1, 5);

            TabPage metadataPage = new TabPage("元数据");
            detailTabs.TabPages.Add(metadataPage);

            metadataLayout = new TableLayoutPanel();
            metadataLayout.Name = "metadataLayout";
            metadataLayout.Dock = DockStyle.Fill;
            metadataLayout.Padding = new Padding(2);
            metadataLayout.ColumnCount = 2;
            metadataLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            metadataLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            metadataLayout.RowCount = 4;
            for (int row = 0; row < 4; row++)
            {
                metadataLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            }
            metadataPage.Controls.Add(metadataLayout);

            toolVersionTextBox = NewDetailTextBox("toolVersionTextBox", metadataLayout, 0, "版本");
            toolSourceTextBox = NewDetailTextBox("toolSourceTextBox", metadataLayout, 1, "来源");
            toolSha256TextBox = NewDetailTextBox("toolSha256TextBox", metadataLayout, 2, "SHA-256");

            metadataLayout.Controls.Add(NewDetailLabel("标签"), 0, 3);
            toolTagsTextBox = new TextBox();
            toolTagsTextBox.Name = "toolTagsTextBox";
            toolTagsTextBox.Dock = DockStyle.Fill;
            toolTagsTextBox.Multiline = true;
            toolTagsTextBox.ScrollBars = ScrollBars.Vertical;
            toolTagsTextBox.WordWrap = true;
            toolTagsTextBox.AcceptsReturn = true;
            toolTagsTextBox.TextChanged += delegate { MarkDetailDirty(); };
            metadataLayout.Controls.Add(toolTagsTextBox, 1, 3);

            FlowLayoutPanel toolButtons = new FlowLayoutPanel();
            toolButtons.Dock = DockStyle.Fill;
            toolButtons.FlowDirection = FlowDirection.LeftToRight;
            toolButtons.WrapContents = true;
            toolButtons.Margin = new Padding(0, 4, 0, 0);
            toolLayout.Controls.Add(toolButtons, 0, 2);

            applyToolButton = NewButton("applyToolButton", "应用");
            applyToolButton.AutoSize = true;
            applyToolButton.Click += delegate { CommitDetail(true); };
            addToolButton = NewButton("addToolButton", "新增");
            addToolButton.AutoSize = true;
            addToolButton.Click += delegate { AddTool(); };
            deleteToolButton = NewButton("deleteToolButton", "删除");
            deleteToolButton.AutoSize = true;
            deleteToolButton.Click += delegate { DeleteTool(); };
            moveToolUpButton = NewButton("moveToolUpButton", "上移");
            moveToolUpButton.AutoSize = true;
            moveToolUpButton.Click += delegate { MoveTool(-1); };
            moveToolDownButton = NewButton("moveToolDownButton", "下移");
            moveToolDownButton.AutoSize = true;
            moveToolDownButton.Click += delegate { MoveTool(1); };
            importLnkButton = NewButton("importLnkButton", "导入 LNK…");
            importLnkButton.AutoSize = true;
            importLnkButton.Click += delegate { ChooseShortcutFile(); };
            copyJsonButton = NewButton("copyJsonButton", "复制 JSON");
            copyJsonButton.AutoSize = true;
            copyJsonButton.Click += delegate { CopyCurrentToolJson(); };
            toolButtons.Controls.Add(applyToolButton);
            toolButtons.Controls.Add(addToolButton);
            toolButtons.Controls.Add(deleteToolButton);
            toolButtons.Controls.Add(moveToolUpButton);
            toolButtons.Controls.Add(moveToolDownButton);
            toolButtons.Controls.Add(importLnkButton);
            toolButtons.Controls.Add(copyJsonButton);
        }

        // 按内容所需高度调整详情页签与分类按钮区，并按标签首选宽度调整详情/元数据标签列。
        private void AdjustEditorLayout()
        {
            if (adjustingEditorLayout ||
                toolLayout == null ||
                detailTabs == null ||
                basicPage == null ||
                detailLayout == null ||
                !detailTabs.IsHandleCreated ||
                basicPage.ClientSize.Height <= 0 ||
                detailTabs.Height <= 0)
            {
                return;
            }

            adjustingEditorLayout = true;
            try
            {
                int requiredRowHeight = 0;
                for (int row = 0; row < detailLayout.RowCount; row++)
                {
                    int rowHeight = 0;
                    Control label = detailLayout.GetControlFromPosition(0, row);
                    Control input = detailLayout.GetControlFromPosition(1, row);
                    if (label != null)
                    {
                        rowHeight = Math.Max(
                            rowHeight,
                            label.GetPreferredSize(Size.Empty).Height + label.Margin.Vertical);
                    }
                    if (input != null)
                    {
                        rowHeight = Math.Max(
                            rowHeight,
                            input.GetPreferredSize(Size.Empty).Height + input.Margin.Vertical);
                    }
                    requiredRowHeight = Math.Max(requiredRowHeight, rowHeight);
                }

                int requiredPageHeight =
                    requiredRowHeight * detailLayout.RowCount +
                    detailLayout.Padding.Vertical;
                int tabChrome = detailTabs.Height - basicPage.ClientSize.Height;
                int requiredTabHeight = requiredPageHeight + tabChrome + 4;
                int desiredRowHeight = Math.Max(
                    250,
                    requiredTabHeight + detailTabs.Margin.Vertical);
                if ((int)Math.Round(toolLayout.RowStyles[1].Height) != desiredRowHeight)
                {
                    toolLayout.RowStyles[1].Height = desiredRowHeight;
                }

                AdjustLabelColumn(detailLayout);
                AdjustLabelColumn(metadataLayout);
                AdjustCategoryButtonsHeight();
                AdjustRowHeights();
            }
            finally
            {
                adjustingEditorLayout = false;
            }
        }

        private static void AdjustLabelColumn(TableLayoutPanel layout)
        {
            if (layout == null || layout.ColumnStyles.Count == 0)
            {
                return;
            }
            int width = 100;
            for (int row = 0; row < layout.RowCount; row++)
            {
                Control label = layout.GetControlFromPosition(0, row);
                if (label == null)
                {
                    continue;
                }
                Size preferred = label.GetPreferredSize(Size.Empty);
                width = Math.Max(width, preferred.Width + label.Margin.Horizontal);
            }
            if (layout.ColumnStyles[0].SizeType != SizeType.Absolute ||
                (int)Math.Round(layout.ColumnStyles[0].Width) != width)
            {
                layout.ColumnStyles[0].SizeType = SizeType.Absolute;
                layout.ColumnStyles[0].Width = width;
            }
        }

        private void AdjustRowHeights()
        {
            SetRowHeight(
                rootLayout,
                0,
                Math.Max(28, sourceLabel.GetPreferredSize(Size.Empty).Height +
                    sourceLabel.Margin.Vertical));

            Control categoryTitle = categoryLayout == null
                ? null
                : categoryLayout.GetControlFromPosition(0, 0);
            if (categoryTitle != null)
            {
                SetRowHeight(
                    categoryLayout,
                    0,
                    Math.Max(26, categoryTitle.GetPreferredSize(Size.Empty).Height +
                        categoryTitle.Margin.Vertical));
            }
            if (categoryNameTextBox != null)
            {
                SetRowHeight(
                    categoryLayout,
                    2,
                    Math.Max(30, categoryNameTextBox.GetPreferredSize(Size.Empty).Height +
                        categoryNameTextBox.Margin.Vertical));
            }
            if (bottomLayout != null && statusLabel != null &&
                saveButton != null && cancelButton != null)
            {
                int bottomContentHeight = Math.Max(
                    statusLabel.GetPreferredSize(Size.Empty).Height + statusLabel.Margin.Vertical,
                    Math.Max(
                        saveButton.GetPreferredSize(Size.Empty).Height + saveButton.Margin.Vertical,
                        cancelButton.GetPreferredSize(Size.Empty).Height + cancelButton.Margin.Vertical));
                SetRowHeight(
                    rootLayout,
                    2,
                    Math.Max(40, bottomContentHeight + bottomLayout.Margin.Vertical));
            }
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

        private void AdjustCategoryButtonsHeight()
        {
            if (categoryButtons == null ||
                categoryLayout == null ||
                categoryButtons.ClientSize.Width <= 0)
            {
                return;
            }
            Size preferred = categoryButtons.GetPreferredSize(
                new Size(categoryButtons.ClientSize.Width, 0));
            int desiredHeight = Math.Max(
                64,
                preferred.Height + categoryButtons.Margin.Vertical);
            if ((int)Math.Round(categoryLayout.RowStyles[3].Height) != desiredHeight)
            {
                categoryLayout.RowStyles[3].Height = desiredHeight;
            }
        }

        private void BuildBottomBar(TableLayoutPanel rootLayout)
        {
            bottomLayout = new TableLayoutPanel();
            bottomLayout.Name = "bottomLayout";
            bottomLayout.Dock = DockStyle.Fill;
            bottomLayout.Margin = new Padding(0, 6, 0, 0);
            bottomLayout.ColumnCount = 3;
            bottomLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            bottomLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            rootLayout.Controls.Add(bottomLayout, 0, 2);

            statusLabel = new Label();
            statusLabel.Name = "statusLabel";
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.AutoEllipsis = true;
            statusLabel.Text = "修改只保存在内存中，点击“保存”才写入文件。";
            bottomLayout.Controls.Add(statusLabel, 0, 0);

            saveButton = NewButton("saveButton", "保存");
            saveButton.Click += delegate { SaveConfiguration(); };
            bottomLayout.Controls.Add(saveButton, 1, 0);

            cancelButton = NewButton("cancelButton", "取消");
            cancelButton.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            bottomLayout.Controls.Add(cancelButton, 2, 0);
            CancelButton = cancelButton;
        }

        private static Button NewButton(string name, string text)
        {
            Button button = new Button();
            button.Name = name;
            button.Text = text;
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, 4, 0);
            return button;
        }

        private static Label NewDetailLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private TextBox NewDetailTextBox(
            string name,
            TableLayoutPanel detailLayout,
            int row,
            string labelText)
        {
            detailLayout.Controls.Add(NewDetailLabel(labelText), 0, row);
            TextBox textBox = new TextBox();
            textBox.Name = name;
            textBox.Dock = DockStyle.Fill;
            textBox.TextChanged += delegate { MarkDetailDirty(); };
            detailLayout.Controls.Add(textBox, 1, row);
            return textBox;
        }

        private static ToolboxConfig CloneConfig(ToolboxConfig source)
        {
            ToolboxConfig clone = new ToolboxConfig();
            clone.Categories = new List<ToolCategory>();
            foreach (ToolCategory category in source.Categories)
            {
                ToolCategory categoryClone = new ToolCategory();
                categoryClone.Name = category.Name;
                categoryClone.Tools = new List<ToolItem>();
                foreach (ToolItem tool in category.Tools)
                {
                    ToolItem toolClone = new ToolItem();
                    toolClone.Name = tool.Name;
                    toolClone.Path = tool.Path;
                    toolClone.Type = tool.Type;
                    toolClone.Admin = tool.Admin;
                    toolClone.Arguments = tool.Arguments;
                    toolClone.Note = tool.Note;
                    toolClone.Version = tool.Version;
                    toolClone.Source = tool.Source;
                    toolClone.Sha256 = tool.Sha256;
                    toolClone.Tags = new List<string>();
                    if (tool.Tags != null)
                    {
                        toolClone.Tags.AddRange(tool.Tags);
                    }
                    categoryClone.Tools.Add(toolClone);
                }
                clone.Categories.Add(categoryClone);
            }
            return clone;
        }

        private void MarkDetailDirty()
        {
            if (!suppressEvents && currentTool != null)
            {
                detailDirty = true;
            }
        }

        private ToolCategory GetSelectedCategory()
        {
            int index = categoryListBox.SelectedIndex;
            if (index < 0 || index >= model.Categories.Count)
            {
                return null;
            }
            return model.Categories[index];
        }

        private ToolItem GetSelectedTool()
        {
            if (toolListView.SelectedItems.Count == 0)
            {
                return null;
            }
            return toolListView.SelectedItems[0].Tag as ToolItem;
        }

        private void PopulateCategories(int selectIndex)
        {
            suppressEvents = true;
            categoryListBox.BeginUpdate();
            categoryListBox.Items.Clear();
            foreach (ToolCategory category in model.Categories)
            {
                categoryListBox.Items.Add(category.Name);
            }
            categoryListBox.EndUpdate();
            suppressEvents = false;

            if (model.Categories.Count == 0)
            {
                suppressEvents = true;
                categoryNameTextBox.Text = string.Empty;
                suppressEvents = false;
                RefreshToolList(-1);
                UpdateCategoryButtons();
                return;
            }
            if (selectIndex < 0)
            {
                selectIndex = 0;
            }
            if (selectIndex >= model.Categories.Count)
            {
                selectIndex = model.Categories.Count - 1;
            }
            categoryListBox.SelectedIndex = selectIndex;
            UpdateCategoryButtons();
        }

        private void OnCategorySelected()
        {
            if (suppressEvents)
            {
                return;
            }
            SettleDetailEdits();
            ToolCategory category = GetSelectedCategory();
            suppressEvents = true;
            categoryNameTextBox.Text = category == null ? string.Empty : category.Name;
            suppressEvents = false;
            RefreshToolList(0);
            UpdateCategoryButtons();
        }

        private void RefreshToolList(int selectIndex)
        {
            suppressEvents = true;
            toolListView.BeginUpdate();
            toolListView.Items.Clear();
            ToolCategory category = GetSelectedCategory();
            if (category != null)
            {
                foreach (ToolItem tool in category.Tools)
                {
                    ListViewItem row = new ListViewItem(tool.Name);
                    row.SubItems.Add(tool.Type);
                    row.SubItems.Add(tool.Path);
                    row.SubItems.Add(tool.Note);
                    row.Tag = tool;
                    toolListView.Items.Add(row);
                }
            }
            toolListView.EndUpdate();
            suppressEvents = false;

            if (selectIndex < 0 || toolListView.Items.Count == 0)
            {
                LoadToolDetail(null);
                return;
            }
            if (selectIndex >= toolListView.Items.Count)
            {
                selectIndex = toolListView.Items.Count - 1;
            }
            toolListView.Items[selectIndex].Selected = true;
            toolListView.Items[selectIndex].Focused = true;
            if (toolListView.SelectedItems.Count == 0)
            {
                LoadToolDetail(null);
            }
        }

        private void OnToolSelected()
        {
            if (suppressEvents)
            {
                return;
            }
            SettleDetailEdits();
            LoadToolDetail(GetSelectedTool());
        }

        private void SettleDetailEdits()
        {
            if (!detailDirty)
            {
                return;
            }
            if (!CommitDetail(false))
            {
                Status("修改无效（名称、路径不能为空，或 SHA-256 格式不正确），已还原未应用的输入。");
            }
            detailDirty = false;
        }

        private static string FormatTags(List<string> tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return string.Empty;
            }
            return string.Join(Environment.NewLine, tags.ToArray());
        }

        private static List<string> ParseTags(string text)
        {
            List<string> tags = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return tags;
            }

            string[] lines = text.Split(
                new char[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    tags.Add(line.Trim());
                }
            }
            return ToolboxConfig.NormalizeTags(tags);
        }

        private void LoadToolDetail(ToolItem tool)
        {
            currentTool = tool;
            suppressEvents = true;
            bool has = tool != null;
            toolNameTextBox.Text = has ? tool.Name : string.Empty;
            toolPathTextBox.Text = has ? tool.Path : string.Empty;
            int typeIndex = has ? Array.IndexOf(TargetTypes, tool.Type) : -1;
            toolTypeComboBox.SelectedIndex = typeIndex >= 0 ? typeIndex : 0;
            toolAdminCheckBox.Checked = has && tool.Admin;
            toolArgumentsTextBox.Text = has ? tool.Arguments : string.Empty;
            toolNoteTextBox.Text = has ? tool.Note : string.Empty;
            toolVersionTextBox.Text = has ? tool.Version : string.Empty;
            toolSourceTextBox.Text = has ? tool.Source : string.Empty;
            toolSha256TextBox.Text = has ? tool.Sha256 : string.Empty;
            toolTagsTextBox.Text = has ? FormatTags(tool.Tags) : string.Empty;
            suppressEvents = false;
            detailDirty = false;

            toolNameTextBox.Enabled = has;
            toolPathTextBox.Enabled = has;
            toolTypeComboBox.Enabled = has;
            toolAdminCheckBox.Enabled = has;
            toolArgumentsTextBox.Enabled = has;
            toolNoteTextBox.Enabled = has;
            toolVersionTextBox.Enabled = has;
            toolSourceTextBox.Enabled = has;
            toolSha256TextBox.Enabled = has;
            toolTagsTextBox.Enabled = has;
            UpdateToolButtons();
        }

        private void UpdateCategoryButtons()
        {
            int index = categoryListBox.SelectedIndex;
            bool has = index >= 0 && index < model.Categories.Count;
            applyCategoryNameButton.Enabled = has;
            deleteCategoryButton.Enabled = has;
            moveCategoryUpButton.Enabled = has && index > 0;
            moveCategoryDownButton.Enabled = has && index < model.Categories.Count - 1;
            categoryNameTextBox.Enabled = has;
        }

        private void UpdateToolButtons()
        {
            ToolCategory category = GetSelectedCategory();
            bool has = currentTool != null && category != null;
            int index = has ? category.Tools.IndexOf(currentTool) : -1;
            applyToolButton.Enabled = has;
            deleteToolButton.Enabled = has;
            copyJsonButton.Enabled = has;
            moveToolUpButton.Enabled = has && index > 0;
            moveToolDownButton.Enabled = has && index >= 0 && index < category.Tools.Count - 1;
        }

        private void ApplyCategoryName()
        {
            ToolCategory category = GetSelectedCategory();
            if (category == null)
            {
                return;
            }
            string name = categoryNameTextBox.Text.Trim();
            if (name.Length == 0)
            {
                Status("分类名称不能为空。");
                return;
            }
            if (string.Equals(category.Name, name, StringComparison.Ordinal))
            {
                return;
            }
            category.Name = name;
            dirty = true;
            PopulateCategories(categoryListBox.SelectedIndex);
            Status("已应用分类改名（尚未保存到文件）。");
        }

        private void AddCategory()
        {
            ToolCategory category = new ToolCategory();
            category.Name = "新分类";
            category.Tools = new List<ToolItem>();
            model.Categories.Add(category);
            dirty = true;
            PopulateCategories(model.Categories.Count - 1);
            Status("已新增分类（尚未保存到文件）。");
        }

        private void DeleteCategory()
        {
            ToolCategory category = GetSelectedCategory();
            if (category == null)
            {
                return;
            }
            if (!Confirm(
                "确定删除分类「" + category.Name + "」及其 " + category.Tools.Count +
                " 个工具？删除在保存后生效，且没有自动备份。",
                "删除分类"))
            {
                return;
            }
            deletedCategoryCount++;
            deletedToolCount += category.Tools.Count;
            int index = model.Categories.IndexOf(category);
            model.Categories.Remove(category);
            dirty = true;
            PopulateCategories(index - 1);
            Status("已删除分类（尚未保存到文件）。");
        }

        private void MoveCategory(int delta)
        {
            int index = categoryListBox.SelectedIndex;
            int target = index + delta;
            if (index < 0 || target < 0 || target >= model.Categories.Count)
            {
                return;
            }
            ToolCategory moving = model.Categories[index];
            model.Categories[index] = model.Categories[target];
            model.Categories[target] = moving;
            dirty = true;
            PopulateCategories(target);
            Status("已调整分类顺序（尚未保存到文件）。");
        }

        private void AddTool()
        {
            ToolCategory category = GetSelectedCategory();
            if (category == null)
            {
                Status("请先选择或新增一个分类。");
                return;
            }
            SettleDetailEdits();
            ToolItem tool = new ToolItem();
            tool.Name = "新工具";
            tool.Path = ".";
            tool.Type = "auto";
            tool.Admin = false;
            tool.Arguments = string.Empty;
            tool.Note = string.Empty;
            tool.Version = string.Empty;
            tool.Source = string.Empty;
            tool.Sha256 = string.Empty;
            tool.Tags = new List<string>();
            AppendTool(category, tool, "已新增工具（尚未保存到文件）。");
        }

        // 把一个已经准备好的工具项加入内存模型并选中。调用前必须完成全部校验和确认。
        private void AppendTool(ToolCategory category, ToolItem tool, string statusMessage)
        {
            category.Tools.Add(tool);
            dirty = true;
            RefreshToolList(category.Tools.Count - 1);
            Status(statusMessage);
        }

        // 为除文本输入控件外的容器启用文件拖放；文本框保持原有行为不变。
        private void EnableFileDrop(Control control)
        {
            if (control is TextBoxBase || control is ComboBox)
            {
                return;
            }
            control.AllowDrop = true;
            control.DragEnter += HandleDragEnter;
            control.DragDrop += HandleDragDrop;
            foreach (Control child in control.Controls)
            {
                EnableFileDrop(child);
            }
        }

        private void HandleDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = GetSingleShortcutPath(e) != null
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private void HandleDragDrop(object sender, DragEventArgs e)
        {
            string path = GetSingleShortcutPath(e);
            if (path == null)
            {
                Status("只能导入单个 .lnk 快捷方式文件，现有列表未改变。");
                return;
            }
            ImportShortcut(path);
        }

        private static string GetSingleShortcutPath(DragEventArgs e)
        {
            if (e == null || e.Data == null ||
                !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return null;
            }
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length != 1)
            {
                return null;
            }
            string path = files[0];
            if (!LnkShortcutReader.IsShortcutPath(path) || Directory.Exists(path))
            {
                return null;
            }
            return path;
        }

        private void ChooseShortcutFile()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要导入的快捷方式";
                dialog.Filter = "快捷方式 (*.lnk)|*.lnk";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                ImportShortcut(dialog.FileName);
            }
        }

        // 读取快捷方式并把建议值加入当前分类的内存模型。任何失败都不改变现有列表，
        // 也不会自动保存配置。
        internal void ImportShortcut(string linkPath)
        {
            ToolCategory category = GetSelectedCategory();
            if (category == null)
            {
                Status("请先选择或新增一个分类，再导入快捷方式。现有列表未改变。");
                return;
            }

            LnkImportSuggestion suggestion;
            try
            {
                suggestion = LnkShortcutReader.Read(linkPath);
            }
            catch (LnkImportException ex)
            {
                Status("导入失败：" + ex.Message + " 现有列表未改变。");
                return;
            }
            catch (Exception)
            {
                Status("导入失败：读取快捷方式时发生未预期错误。现有列表未改变。");
                return;
            }

            if (suggestion.WorkingDirectoryDiffers &&
                !Confirm(
                    "该快捷方式使用自定义工作目录「" + suggestion.WorkingDirectory +
                    "」，配置无法保存该设置，启动行为可能不同。仍要导入吗？",
                    "导入快捷方式"))
            {
                Status("已取消导入，现有列表未改变。");
                return;
            }

            SettleDetailEdits();
            AppendTool(
                category,
                suggestion.ToToolItem(),
                BuildImportStatus(suggestion));
        }

        private static string BuildImportStatus(LnkImportSuggestion suggestion)
        {
            string message = "已导入快捷方式建议（尚未保存到文件）。";
            if (!suggestion.TargetExistenceKnown)
            {
                message += " 无法在导入时确认目标是否存在。";
            }
            else if (!suggestion.TargetExists)
            {
                message += " 目标当前不存在，保存后可在只读分析中查看。";
            }
            return message;
        }

        // 复制当前工具的规范化 JSON 片段，不写入配置。
        private void CopyCurrentToolJson()
        {
            if (currentTool == null)
            {
                Status("请先选择一个工具。");
                return;
            }
            if (detailDirty && !CommitDetail(false))
            {
                Status("存在未应用且无效的修改（名称、路径不能为空，或 SHA-256 格式不正确），请先修正或还原。");
                return;
            }

            try
            {
                Clipboard.SetDataObject(
                    ToolJsonSnippet.Serialize(currentTool), true, 20, 50);
                Status("已复制 JSON 片段：" + currentTool.Name +
                    "；配置未被修改，请粘贴到文本编辑器审查。");
            }
            catch (ExternalException)
            {
                Status("复制失败：无法访问剪贴板。配置未被修改。");
            }
            catch (Exception)
            {
                Status("复制失败：无法访问剪贴板。配置未被修改。");
            }
        }

        private void DeleteTool()
        {
            ToolCategory category = GetSelectedCategory();
            ToolItem tool = currentTool;
            if (category == null || tool == null)
            {
                return;
            }
            if (!Confirm(
                "确定删除工具「" + tool.Name + "」？删除在保存后生效，且没有自动备份。",
                "删除工具"))
            {
                return;
            }
            deletedToolCount++;
            category.Tools.Remove(tool);
            dirty = true;
            RefreshToolList(-1);
            Status("已删除工具（尚未保存到文件）。");
        }

        private void MoveTool(int delta)
        {
            ToolCategory category = GetSelectedCategory();
            ToolItem tool = currentTool;
            if (category == null || tool == null)
            {
                return;
            }
            int index = category.Tools.IndexOf(tool);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= category.Tools.Count)
            {
                return;
            }
            category.Tools[index] = category.Tools[target];
            category.Tools[target] = tool;
            dirty = true;
            RefreshToolList(target);
            Status("已调整工具顺序（尚未保存到文件）。");
        }

        private bool CommitDetail(bool announce)
        {
            if (currentTool == null)
            {
                return true;
            }
            string name = toolNameTextBox.Text.Trim();
            string path = toolPathTextBox.Text.Trim();
            if (name.Length == 0 || path.Length == 0)
            {
                if (announce)
                {
                    Status("工具名称和路径不能为空，修改未应用。");
                }
                return false;
            }
            string sha256 = toolSha256TextBox.Text.Trim();
            if (sha256.Length > 0 && !ToolboxConfig.IsValidSha256(sha256))
            {
                if (announce)
                {
                    Status("SHA-256 必须是 64 位十六进制字符，修改未应用。");
                }
                return false;
            }
            currentTool.Name = name;
            currentTool.Path = path;
            currentTool.Type = (string)toolTypeComboBox.SelectedItem;
            currentTool.Admin = toolAdminCheckBox.Checked;
            currentTool.Arguments = toolArgumentsTextBox.Text;
            currentTool.Note = toolNoteTextBox.Text;
            currentTool.Version = toolVersionTextBox.Text;
            currentTool.Source = toolSourceTextBox.Text;
            currentTool.Sha256 = sha256;
            currentTool.Tags = ParseTags(toolTagsTextBox.Text);
            detailDirty = false;
            dirty = true;

            foreach (ListViewItem row in toolListView.Items)
            {
                if (object.ReferenceEquals(row.Tag, currentTool))
                {
                    row.Text = currentTool.Name;
                    row.SubItems[1].Text = currentTool.Type;
                    row.SubItems[2].Text = currentTool.Path;
                    row.SubItems[3].Text = currentTool.Note;
                    break;
                }
            }
            if (announce)
            {
                Status("已应用到列表（尚未保存到文件）。");
            }
            return true;
        }

        private void SaveConfiguration()
        {
            if (detailDirty && !CommitDetail(false))
            {
                Status("存在未应用且无效的修改（名称、路径不能为空，或 SHA-256 格式不正确），请先修正或还原。");
                return;
            }

            if (deletedCategoryCount + deletedToolCount > 0)
            {
                bool confirmed = Confirm(
                    "本次保存将删除 " + deletedCategoryCount + " 个分类、" +
                    deletedToolCount + " 个工具。删除没有自动备份，确定继续保存？",
                    "确认保存");
                if (!confirmed)
                {
                    Status("已取消保存，修改仍保留在编辑器中。");
                    return;
                }
            }

            try
            {
                ToolboxConfigStore.Save(CloneConfig(model), snapshot);
            }
            catch (ToolboxSaveException ex)
            {
                Status(DescribeSaveFailure(ex));
                return;
            }

            dirty = false;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static string DescribeSaveFailure(ToolboxSaveException ex)
        {
            if (ex.Kind == ToolboxSaveErrorKind.UnknownField && ex.UnknownFields.Count > 0)
            {
                const int maxShown = 6;
                int shown = Math.Min(maxShown, ex.UnknownFields.Count);
                StringBuilder fields = new StringBuilder();
                for (int index = 0; index < shown; index++)
                {
                    if (index > 0)
                    {
                        fields.Append("；");
                    }
                    fields.Append(ex.UnknownFields[index]);
                }
                if (ex.UnknownFields.Count > shown)
                {
                    fields.Append("；等 ").Append(ex.UnknownFields.Count).Append(" 个");
                }
                return "已阻断保存：" + ex.Message + " 不支持字段：" + fields;
            }
            return "已阻断保存：" + ex.Message;
        }

        private bool Confirm(string message, string title)
        {
            if (ConfirmCallback != null)
            {
                return ConfirmCallback(message, title);
            }
            return MessageBox.Show(
                this,
                message,
                title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        private void Status(string message)
        {
            statusLabel.Text = message;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (dirty && !Confirm("有未保存的修改，确定放弃并关闭？", "放弃修改"))
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }
    }
}
