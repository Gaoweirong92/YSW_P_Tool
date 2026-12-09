using System.Text;
using KittingChecker.Data;
using KittingChecker.Models;
using KittingChecker.Services;

namespace KittingChecker.UI;

public sealed class MainForm : Form
{
    private readonly ExcelKittingReader _excelReader = new();
    private readonly PhotoVersionVerifier _versionVerifier = new();
    private readonly KittingRepository _repository;

    private readonly Button _btnUpload = new();
    private readonly Button _btnDelete = new();
    private readonly Button _btnDownload = new();
    private readonly Button _btnSearch = new();
    private readonly Button _btnReset = new();
    private readonly TextBox _txtDeliveredTo = new();
    private readonly TextBox _txtKittingTagNo = new();
    private readonly DateTimePicker _dtpDeliveryFrom = CreateDatePicker();
    private readonly DateTimePicker _dtpDeliveryTo = CreateDatePicker();
    private readonly DateTimePicker _dtpKittingFrom = CreateDatePicker();
    private readonly DateTimePicker _dtpKittingTo = CreateDatePicker();
    private readonly DateTimePicker _dtpUploadFrom = CreateDatePicker();
    private readonly DateTimePicker _dtpUploadTo = CreateDatePicker();
    private readonly ComboBox _cboStatus = new();
    private readonly DataGridView _grid = new();
    private readonly TextBox _txtDetail = new();
    private readonly Label _lblLastImport = new();
    private readonly Label _lblStatus = new();
    private readonly ProgressBar _progress = new();
    private readonly Panel _busyOverlay = new();
    private readonly Label _busyTitle = new();
    private readonly Label _busyFile = new();
    private readonly ProgressBar _busyBar = new();
    private readonly Label _busyPercent = new();
    private readonly List<KittingRecord> _pageSource = new();
    private readonly ComboBox _cboPageSize = new();
    private readonly Button _btnPrevPage = new();
    private readonly Button _btnNextPage = new();
    private readonly Label _lblPageInfo = new();
    private int _pageIndex;
    private int _pageSize = 10;

    public MainForm()
    {
        _repository = new KittingRepository(DefaultDatabasePath);
        ApplyWindowIcon();
        BuildLayout();
        Load += (_, _) => RunSearch();
    }

    private void ApplyWindowIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("KittingChecker.Assets.app.ico");
        if (stream != null)
        {
            Icon = new Icon(stream);
        }

        // 后台预加载 OCR 模型，缩短第一次上传的等待时间。
        _ = Task.Run(PaddleOcrService.WarmUp);
    }

    private static string DefaultDatabasePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KittingChecker",
        "kitting.db");

    private void BuildLayout()
    {
        Text = "Global PC Kitting Sheet 校验工具";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1280, 720);
        Size = new Size(1360, 820);
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.White;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 136));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

        root.Controls.Add(BuildTopPanel(), 0, 0);
        root.Controls.Add(BuildGrid(), 0, 1);
        root.Controls.Add(BuildPager(), 0, 2);
        root.Controls.Add(BuildDetailPanel(), 0, 3);
        root.Controls.Add(BuildStatusPanel(), 0, 4);
        Controls.Add(root);

        BuildBusyOverlay();
    }

    private void BuildBusyOverlay()
    {
        _busyOverlay.Size = new Size(480, 138);
        _busyOverlay.BackColor = Color.White;
        _busyOverlay.BorderStyle = BorderStyle.FixedSingle;
        _busyOverlay.Visible = false;

        _busyTitle.Text = "正在导入 Excel";
        _busyTitle.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        _busyTitle.TextAlign = ContentAlignment.MiddleCenter;
        _busyTitle.SetBounds(12, 12, 454, 24);

        _busyFile.AutoEllipsis = true;
        _busyFile.TextAlign = ContentAlignment.MiddleLeft;
        _busyFile.SetBounds(22, 44, 436, 20);
        _busyFile.ForeColor = Color.FromArgb(75, 85, 99);
        _busyFile.Text = "准备中…";

        _busyBar.SetBounds(22, 70, 436, 18);
        _busyBar.Style = ProgressBarStyle.Continuous;

        _busyPercent.TextAlign = ContentAlignment.MiddleRight;
        _busyPercent.SetBounds(22, 94, 436, 20);
        _busyPercent.ForeColor = Color.FromArgb(75, 85, 99);
        _busyPercent.Text = "0%";

        _busyOverlay.Controls.Add(_busyTitle);
        _busyOverlay.Controls.Add(_busyFile);
        _busyOverlay.Controls.Add(_busyBar);
        _busyOverlay.Controls.Add(_busyPercent);
        Controls.Add(_busyOverlay);

        Resize += (_, _) => CenterBusyOverlay();
    }

    private void CenterBusyOverlay()
    {
        if (!_busyOverlay.Visible)
        {
            return;
        }

        _busyOverlay.Location = new Point(
            Math.Max(0, (ClientSize.Width - _busyOverlay.Width) / 2),
            Math.Max(0, (ClientSize.Height - _busyOverlay.Height) / 2));
    }

    private void ShowBusyOverlay(int total)
    {
        _busyBar.Minimum = 0;
        _busyBar.Maximum = Math.Max(1, total);
        _busyBar.Value = 0;
        _busyFile.Text = "准备中…";
        _busyPercent.Text = $"0%（0/{total}）";
        _busyOverlay.Visible = true;
        _busyOverlay.BringToFront();
        CenterBusyOverlay();
    }

    private void UpdateBusyOverlay(int completed, int total, string? fileName)
    {
        if (fileName != null)
        {
            _busyFile.Text = $"正在处理 {completed + 1}/{total}：{fileName}";
            _busyPercent.Text = $"{completed * 100 / total}%（{completed}/{total}）";
            return;
        }

        _busyBar.Value = Math.Min(completed, _busyBar.Maximum);
        _busyPercent.Text = $"{completed * 100 / total}%（{completed}/{total}）";
    }

    private Control BuildTopPanel()
    {
        var top = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(246, 248, 251),
            Padding = new Padding(12, 8, 12, 4)
        };

        var rows = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        _btnUpload.Text = "上传 Excel";
        _btnUpload.Size = new Size(120, 32);
        _btnUpload.Margin = new Padding(0, 2, 14, 0);
        _btnUpload.FlatStyle = FlatStyle.Flat;
        _btnUpload.FlatAppearance.BorderSize = 0;
        _btnUpload.BackColor = Color.FromArgb(37, 99, 235);
        _btnUpload.ForeColor = Color.White;
        _btnUpload.Click += OnUploadClick;

        _lblLastImport.Text = "尚未导入数据";
        _lblLastImport.AutoSize = true;
        _lblLastImport.Margin = new Padding(0, 10, 0, 0);
        _lblLastImport.ForeColor = Color.FromArgb(107, 114, 128);

        _btnDelete.Text = "删除记录";
        _btnDelete.Size = new Size(100, 32);
        _btnDelete.Margin = new Padding(0, 2, 10, 0);
        _btnDelete.FlatStyle = FlatStyle.Flat;
        _btnDelete.FlatAppearance.BorderSize = 0;
        _btnDelete.BackColor = Color.FromArgb(220, 38, 38);
        _btnDelete.ForeColor = Color.White;
        _btnDelete.Click += OnDeleteClick;

        _btnDownload.Text = "下载 Excel";
        _btnDownload.Size = new Size(110, 32);
        _btnDownload.Margin = new Padding(0, 2, 14, 0);
        _btnDownload.FlatStyle = FlatStyle.Flat;
        _btnDownload.FlatAppearance.BorderSize = 0;
        _btnDownload.BackColor = Color.FromArgb(229, 231, 235);
        _btnDownload.ForeColor = Color.FromArgb(55, 65, 81);
        _btnDownload.Click += OnDownloadClick;

        row1.Controls.Add(_btnUpload);
        row1.Controls.Add(_btnDelete);
        row1.Controls.Add(_btnDownload);
        row1.Controls.Add(_lblLastImport);

        var row2 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        _txtDeliveredTo.Width = 150;
        _txtDeliveredTo.Margin = new Padding(0, 5, 14, 0);
        _txtDeliveredTo.PlaceholderText = "输入交付对象";
        _txtDeliveredTo.KeyDown += OnFilterKeyDown;

        _txtKittingTagNo.Width = 140;
        _txtKittingTagNo.Margin = new Padding(0, 5, 14, 0);
        _txtKittingTagNo.PlaceholderText = "输入 Kitting 标签号";
        _txtKittingTagNo.KeyDown += OnFilterKeyDown;

        _cboStatus.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboStatus.Width = 96;
        _cboStatus.Margin = new Padding(0, 5, 12, 0);
        _cboStatus.Items.AddRange(new object[] { "全部", "通过", "不一致" });
        _cboStatus.SelectedIndex = 0;

        _btnSearch.Text = "查询";
        _btnSearch.Size = new Size(76, 30);
        _btnSearch.Margin = new Padding(4, 4, 8, 0);
        _btnSearch.FlatStyle = FlatStyle.Flat;
        _btnSearch.FlatAppearance.BorderSize = 0;
        _btnSearch.BackColor = Color.FromArgb(37, 99, 235);
        _btnSearch.ForeColor = Color.White;
        _btnSearch.Click += (_, _) => RunSearch();

        _btnReset.Text = "重置";
        _btnReset.Size = new Size(76, 30);
        _btnReset.Margin = new Padding(0, 4, 0, 0);
        _btnReset.FlatStyle = FlatStyle.Flat;
        _btnReset.FlatAppearance.BorderSize = 0;
        _btnReset.BackColor = Color.FromArgb(229, 231, 235);
        _btnReset.ForeColor = Color.FromArgb(55, 65, 81);
        _btnReset.Click += (_, _) => ResetFilters();

        row2.Controls.Add(CreateFilterLabel("交付对象"));
        row2.Controls.Add(_txtDeliveredTo);
        row2.Controls.Add(CreateFilterLabel("Kitting 标签号"));
        row2.Controls.Add(_txtKittingTagNo);
        row2.Controls.Add(CreateFilterLabel("状态"));
        row2.Controls.Add(_cboStatus);
        row2.Controls.Add(CreateFilterLabel("上传日期"));
        row2.Controls.Add(_dtpUploadFrom);
        row2.Controls.Add(CreateFilterLabel("~"));
        row2.Controls.Add(_dtpUploadTo);

        var row3 = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        row3.Controls.Add(CreateFilterLabel("交货日期"));
        row3.Controls.Add(_dtpDeliveryFrom);
        row3.Controls.Add(CreateFilterLabel("~"));
        row3.Controls.Add(_dtpDeliveryTo);
        row3.Controls.Add(CreateFilterLabel("Kitting 日期"));
        row3.Controls.Add(_dtpKittingFrom);
        row3.Controls.Add(CreateFilterLabel("~"));
        row3.Controls.Add(_dtpKittingTo);
        row3.Controls.Add(_btnSearch);
        row3.Controls.Add(_btnReset);

        rows.Controls.Add(row1, 0, 0);
        rows.Controls.Add(row2, 0, 1);
        rows.Controls.Add(row3, 0, 2);
        top.Controls.Add(rows);
        return top;
    }

    private Control BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AutoGenerateColumns = false;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.ReadOnly = false;
        _grid.MultiSelect = true;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.RowHeadersVisible = false;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.GridColor = Color.FromArgb(229, 231, 235);
        _grid.ColumnHeadersHeight = 34;
        _grid.RowTemplate.Height = 27;
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 251, 252);
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 242, 247);
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        _grid.EnableHeadersVisualStyles = false;
        _grid.SelectionChanged += (_, _) => ShowSelectedDetail();
        _grid.DataBindingComplete += (_, _) => ApplyRowStyles();
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty)
            {
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };

        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "Selected",
            HeaderText = "选择",
            Width = 48,
            ReadOnly = false,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleCenter,
                NullValue = false
            }
        });

        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "RowNumber",
            HeaderText = "序号",
            Width = 56,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleCenter
            }
        });

        AddTextColumn("DeliveredTo", "交付对象", 118);
        AddTextColumn("DeliveryDate", "交货日期", 100, "yyyy-MM-dd");
        AddTextColumn("KittingTagNo", "Kitting 标签号", 120);
        AddTextColumn("KittingDate", "Kitting 日期", 108, "yyyy-MM-dd");
        AddTextColumn("VpVersion", "VP 版本", 95);
        AddTextColumn("SeVersion", "SE 版本", 90);
        AddTextColumn("CiVersion", "CI 版本", 90);
        AddTextColumn("PhotoVpVersion", "照片 VP 版本", 100);
        AddTextColumn("PhotoSeVersion", "照片 SE 版本", 100);
        AddTextColumn("PhotoCiVersion", "照片 CI 版本", 100);
        AddTextColumn("ExcelFileName", "Excel 文件", 210);
        AddTextColumn("VerificationStatus", "校验结果", 84);
        var reasonColumn = AddTextColumn("FailureReason", "不通过原因", 260);
        reasonColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        reasonColumn.MinimumWidth = 220;
        AddTextColumn("UploadedAt", "上传时间", 138, "yyyy-MM-dd HH:mm");

        return _grid;
    }

    private Control BuildPager()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.FromArgb(246, 248, 251),
            Padding = new Padding(12, 3, 8, 0)
        };

        bar.Controls.Add(new Label
        {
            Text = "每页显示",
            AutoSize = true,
            Margin = new Padding(0, 6, 6, 0),
            ForeColor = Color.FromArgb(55, 65, 81)
        });

        _cboPageSize.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboPageSize.Items.AddRange(new object[] { "10", "20" });
        _cboPageSize.SelectedIndex = 0;
        _cboPageSize.Width = 64;
        _cboPageSize.Margin = new Padding(0, 2, 0, 0);
        _cboPageSize.SelectedIndexChanged += (_, _) =>
        {
            _pageSize = _cboPageSize.SelectedIndex == 1 ? 20 : 10;
            _pageIndex = 0;
            RenderPage();
        };
        bar.Controls.Add(_cboPageSize);

        bar.Controls.Add(new Label
        {
            Text = "条",
            AutoSize = true,
            Margin = new Padding(6, 6, 18, 0),
            ForeColor = Color.FromArgb(55, 65, 81)
        });

        _btnPrevPage.Text = "上一页";
        _btnPrevPage.Size = new Size(76, 28);
        _btnPrevPage.Margin = new Padding(0, 0, 8, 0);
        _btnPrevPage.FlatStyle = FlatStyle.Flat;
        _btnPrevPage.FlatAppearance.BorderSize = 0;
        _btnPrevPage.BackColor = Color.FromArgb(229, 231, 235);
        _btnPrevPage.ForeColor = Color.FromArgb(55, 65, 81);
        _btnPrevPage.Click += (_, _) =>
        {
            if (_pageIndex > 0)
            {
                _pageIndex--;
                RenderPage();
            }
        };
        bar.Controls.Add(_btnPrevPage);

        _lblPageInfo.AutoSize = true;
        _lblPageInfo.Text = "第 1/1 页    共 0 条";
        _lblPageInfo.Margin = new Padding(0, 6, 10, 0);
        _lblPageInfo.ForeColor = Color.FromArgb(75, 85, 99);
        bar.Controls.Add(_lblPageInfo);

        _btnNextPage.Text = "下一页";
        _btnNextPage.Size = new Size(76, 28);
        _btnNextPage.FlatStyle = FlatStyle.Flat;
        _btnNextPage.FlatAppearance.BorderSize = 0;
        _btnNextPage.BackColor = Color.FromArgb(229, 231, 235);
        _btnNextPage.ForeColor = Color.FromArgb(55, 65, 81);
        _btnNextPage.Click += (_, _) =>
        {
            if (_pageIndex < PageCount - 1)
            {
                _pageIndex++;
                RenderPage();
            }
        };
        bar.Controls.Add(_btnNextPage);

        return bar;
    }

    private int PageCount => _pageSource.Count == 0
        ? 1
        : (int)Math.Ceiling(_pageSource.Count / (double)_pageSize);

    private void RenderPage()
    {
        if (_pageIndex >= PageCount)
        {
            _pageIndex = PageCount - 1;
        }

        if (_pageIndex < 0)
        {
            _pageIndex = 0;
        }

        _grid.DataSource = null;
        _grid.DataSource = _pageSource
            .Skip(_pageIndex * _pageSize)
            .Take(_pageSize)
            .ToList();

        _lblPageInfo.Text = $"第 {_pageIndex + 1}/{PageCount} 页    共 {_pageSource.Count} 条";
        _btnPrevPage.Enabled = _pageIndex > 0;
        _btnNextPage.Enabled = _pageIndex < PageCount - 1;
        _lblStatus.Text = $"共 {_pageSource.Count} 条记录    |    数据库：{_repository.DatabasePath}";
    }

    private Control BuildDetailPanel()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Padding = new Padding(12, 2, 12, 6)
        };

        var label = new Label
        {
            Text = "校验详情（选中列表行后显示）",
            Dock = DockStyle.Top,
            Height = 24,
            ForeColor = Color.FromArgb(75, 85, 99)
        };

        _txtDetail.Dock = DockStyle.Fill;
        _txtDetail.Multiline = true;
        _txtDetail.ReadOnly = true;
        _txtDetail.ScrollBars = ScrollBars.Vertical;
        _txtDetail.BackColor = Color.FromArgb(250, 251, 252);
        _txtDetail.BorderStyle = BorderStyle.FixedSingle;
        _txtDetail.Font = new Font("Consolas", 9F);

        panel.Controls.Add(_txtDetail);
        panel.Controls.Add(label);
        return panel;
    }

    private Control BuildStatusPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.FromArgb(246, 248, 251)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblStatus.Text = "就绪";
        _lblStatus.Dock = DockStyle.Fill;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblStatus.Padding = new Padding(12, 0, 0, 0);
        _lblStatus.ForeColor = Color.FromArgb(107, 114, 128);
        panel.Controls.Add(_lblStatus, 0, 0);

        var progressHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 6, 12, 6)
        };
        _progress.Dock = DockStyle.Fill;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Visible = false;
        progressHost.Controls.Add(_progress);
        panel.Controls.Add(progressHost, 1, 0);

        return panel;
    }

    private static DateTimePicker CreateDatePicker() => new()
    {
        ShowCheckBox = true,
        Checked = false,
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "yyyy-MM-dd",
        Width = 122,
        Margin = new Padding(0, 5, 8, 0)
    };

    private static Label CreateFilterLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(0, 10, 6, 0),
        ForeColor = Color.FromArgb(55, 65, 81)
    };

    private DataGridViewTextBoxColumn AddTextColumn(string propertyName, string header, int width, string? format = null)
    {
        var column = new DataGridViewTextBoxColumn
        {
            Name = propertyName,
            DataPropertyName = propertyName,
            HeaderText = header,
            Width = width,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            ReadOnly = true
        };

        if (format != null)
        {
            column.DefaultCellStyle.Format = format;
        }

        _grid.Columns.Add(column);
        return column;
    }

    private async void OnUploadClick(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择 Kitting 表格文件（可多选）",
            Filter = "Excel 工作簿 (*.xlsx;*.xlsm)|*.xlsx;*.xlsm",
            CheckFileExists = true,
            Multiselect = true
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        SetBusy(true);
        try
        {
            await ImportFilesAsync(dialog.FileNames);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "批量导入失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnDeleteClick(object? sender, EventArgs e)
    {
        _grid.EndEdit();
        var checkedRecords = _grid.Rows
            .Cast<DataGridViewRow>()
            .Where(row => row.Cells["Selected"].Value is true)
            .Select(row => row.DataBoundItem)
            .OfType<KittingRecord>()
            .DistinctBy(record => record.Id)
            .ToList();

        var records = checkedRecords.Count > 0
            ? checkedRecords
            : _grid.SelectedRows
                .Cast<DataGridViewRow>()
                .Select(row => row.DataBoundItem)
                .OfType<KittingRecord>()
                .DistinctBy(record => record.Id)
                .ToList();

        if (records.Count == 0)
        {
            MessageBox.Show(this, "请先勾选要删除的记录（可勾选多条）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var names = string.Join(
            Environment.NewLine,
            records.Take(5).Select(record => $"• {record.DeliveredTo} / {record.KittingTagNo}"));
        if (records.Count > 5)
        {
            names += $"{Environment.NewLine}… 等共 {records.Count} 条";
        }

        var confirm = MessageBox.Show(
            this,
            $"确定删除选中的 {records.Count} 条记录吗？删除后无法恢复。{Environment.NewLine}{Environment.NewLine}{names}",
            "删除记录",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes)
        {
            return;
        }

        try
        {
            foreach (var record in records)
            {
                _repository.Delete(record.Id);
            }

            RunSearch();
            _txtDetail.Text = string.Empty;
            _lblStatus.Text = $"已删除 {records.Count} 条记录    |    共 {_pageSource.Count} 条记录";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "删除失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnDownloadClick(object? sender, EventArgs e)
    {
        if (_grid.CurrentRow?.DataBoundItem is not KittingRecord record)
        {
            MessageBox.Show(this, "请先在列表中选中要下载的记录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(record.ExcelPath) || !File.Exists(record.ExcelPath))
        {
            MessageBox.Show(
                this,
                "找不到原始 Excel 文件，无法下载。" + Environment.NewLine +
                (string.IsNullOrWhiteSpace(record.ExcelPath) ? "该记录未保存文件路径。" : record.ExcelPath),
                "下载失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "保存 Excel 文件",
            FileName = record.ExcelFileName,
            Filter = "Excel 工作簿 (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|所有文件 (*.*)|*.*",
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            File.Copy(record.ExcelPath, dialog.FileName, true);
            _lblStatus.Text = "已下载：" + dialog.FileName;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "下载失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ImportFilesAsync(IReadOnlyList<string> filePaths)
    {
        var outcomes = new List<ImportOutcome>();

        _progress.Minimum = 0;
        _progress.Maximum = filePaths.Count;
        _progress.Value = 0;
        _progress.Visible = true;
        ShowBusyOverlay(filePaths.Count);

        try
        {
            for (var index = 0; index < filePaths.Count; index++)
            {
                var filePath = filePaths[index];
                var fileName = Path.GetFileName(filePath);
                _lblLastImport.Text = $"正在处理 {index + 1}/{filePaths.Count}：{fileName}";
                UpdateBusyOverlay(index, filePaths.Count, fileName);
                await Task.Yield(); // 让界面刷新进度

                try
                {
                    outcomes.Add(await ImportSingleAsync(filePath));
                }
                catch (Exception ex)
                {
                    outcomes.Add(new ImportOutcome
                    {
                        FileName = fileName,
                        Success = false,
                        Error = ex.Message
                    });
                }

                _progress.Value = index + 1;
                UpdateBusyOverlay(index + 1, filePaths.Count, null);
            }
        }
        finally
        {
            _progress.Visible = false;
            _progress.Value = 0;
            _busyOverlay.Visible = false;
        }

        RunSearch();

        var lastSuccess = outcomes.LastOrDefault(outcome => outcome.Success);
        if (lastSuccess != null)
        {
            SelectRecord(lastSuccess.DeliveredTo, lastSuccess.KittingTagNo);
        }

        var successCount = outcomes.Count(outcome => outcome.Success);
        _lblLastImport.Text = $"最近导入：{filePaths.Count} 个文件，成功 {successCount}，失败 {outcomes.Count - successCount}";

        ShowImportSummary(outcomes);
    }

    private async Task<ImportOutcome> ImportSingleAsync(string filePath)
    {
        var parsed = _excelReader.Read(filePath);
        if (!parsed.IsValid)
        {
            return new ImportOutcome
            {
                FileName = Path.GetFileName(filePath),
                Success = false,
                Error = string.Join("；", parsed.Errors)
            };
        }

        var check = await _versionVerifier.VerifyAsync(
            parsed.PhotoBytes, parsed.VpVersion, parsed.SeVersion, parsed.CiVersion);

        var record = new KittingRecord
        {
            DeliveryDate = parsed.DeliveryDate,
            DeliveredTo = parsed.DeliveredTo,
            VpVersion = parsed.VpVersion,
            SeVersion = parsed.SeVersion,
            CiVersion = parsed.CiVersion,
            KittingTagNo = parsed.KittingTagNo,
            KittingDate = parsed.KittingDate,
            ExcelFileName = parsed.ExcelFileName,
            ExcelPath = parsed.ExcelPath,
            VerificationStatus = check.StatusText,
            VerificationMessage = BuildVerificationMessage(check),
            PhotoVpVersion = check.VpPhotoVersion,
            PhotoSeVersion = check.SePhotoVersion,
            PhotoCiVersion = check.CiPhotoVersion,
            FailureReason = check.FailureReason
        };

        var inserted = _repository.Upsert(record);

        return new ImportOutcome
        {
            FileName = record.ExcelFileName,
            Success = true,
            Inserted = inserted,
            DeliveredTo = record.DeliveredTo,
            KittingTagNo = record.KittingTagNo,
            VpVersion = record.VpVersion,
            SeVersion = record.SeVersion,
            CiVersion = record.CiVersion,
            StatusText = check.StatusText,
            Check = check
        };
    }

    private void ShowImportSummary(IReadOnlyList<ImportOutcome> outcomes)
    {
        var success = outcomes.Where(outcome => outcome.Success).ToList();
        var failed = outcomes.Where(outcome => !outcome.Success).ToList();
        var mismatches = success.Where(outcome => outcome.StatusText == "不一致").ToList();
        var builder = new StringBuilder();

        if (outcomes.Count == 1 && success.Count == 1)
        {
            var outcome = success[0];
            builder.AppendLine($"{(outcome.Inserted ? "新增" : "更新")}记录：交付对象 = {outcome.DeliveredTo}，Kitting 标签号 = {outcome.KittingTagNo}");
            builder.AppendLine($"VP：{Display(outcome.VpVersion)}    SE：{Display(outcome.SeVersion)}    CI：{Display(outcome.CiVersion)}");
            builder.AppendLine();
            builder.AppendLine($"校验结果：{outcome.StatusText}");
            if (outcome.Check != null)
            {
                foreach (var detail in outcome.Check.Details)
                {
                    builder.AppendLine("• " + detail);
                }
            }
        }
        else
        {
            var insertedCount = success.Count(outcome => outcome.Inserted);
            builder.AppendLine($"共 {outcomes.Count} 个文件：成功 {success.Count}（新增 {insertedCount}，更新 {success.Count - insertedCount}），失败 {failed.Count}");
            if (mismatches.Count > 0)
            {
                builder.AppendLine($"版本校验不通过：{mismatches.Count} 个");
            }

            builder.AppendLine();
            var displayed = outcomes.Take(20).ToList();
            foreach (var outcome in displayed)
            {
                if (!outcome.Success)
                {
                    builder.AppendLine($"失败｜{outcome.FileName}：{outcome.Error}");
                    continue;
                }

                builder.AppendLine($"{(outcome.Inserted ? "新增" : "更新")}｜{outcome.FileName}：{outcome.StatusText}");
                if (outcome.StatusText != "通过" && outcome.Check != null)
                {
                    foreach (var issue in outcome.Check.Details.Where(detail => detail.Contains('✗')))
                    {
                        builder.AppendLine("    • " + issue);
                    }
                }
            }

            if (outcomes.Count > displayed.Count)
            {
                builder.AppendLine($"……其余 {outcomes.Count - displayed.Count} 个文件未在弹窗中显示，可在列表中查看");
            }
        }

        var hasProblem = failed.Count > 0 || mismatches.Count > 0;
        var title = outcomes.Count == 1
            ? (success.Count == 1 ? "导入完成" : "导入失败")
            : "批量导入完成";

        MessageBox.Show(
            this,
            builder.ToString().TrimEnd(),
            title,
            MessageBoxButtons.OK,
            hasProblem ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private sealed class ImportOutcome
    {
        public string FileName { get; init; } = string.Empty;

        public bool Success { get; init; }

        public string Error { get; init; } = string.Empty;

        public bool Inserted { get; init; }

        public string DeliveredTo { get; init; } = string.Empty;

        public string KittingTagNo { get; init; } = string.Empty;

        public string? VpVersion { get; init; }

        public string? SeVersion { get; init; }

        public string? CiVersion { get; init; }

        public string StatusText { get; init; } = string.Empty;

        public VersionCheckResult? Check { get; init; }
    }

    private void RunSearch()
    {
        try
        {
            _pageSource.Clear();
            _pageSource.AddRange(_repository.Query(BuildQuery()));
            _pageIndex = 0;
            RenderPage();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "查询失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private KittingQuery BuildQuery() => new()
    {
        DeliveredTo = string.IsNullOrWhiteSpace(_txtDeliveredTo.Text) ? null : _txtDeliveredTo.Text.Trim(),
        KittingTagNo = string.IsNullOrWhiteSpace(_txtKittingTagNo.Text) ? null : _txtKittingTagNo.Text.Trim(),
        DeliveryDateFrom = _dtpDeliveryFrom.Checked ? _dtpDeliveryFrom.Value.Date : null,
        DeliveryDateTo = _dtpDeliveryTo.Checked ? _dtpDeliveryTo.Value.Date : null,
        KittingDateFrom = _dtpKittingFrom.Checked ? _dtpKittingFrom.Value.Date : null,
        KittingDateTo = _dtpKittingTo.Checked ? _dtpKittingTo.Value.Date : null,
        UploadDateFrom = _dtpUploadFrom.Checked ? _dtpUploadFrom.Value : null,
        UploadDateTo = _dtpUploadTo.Checked ? _dtpUploadTo.Value : null,
        Status = _cboStatus.SelectedIndex <= 0 ? null : _cboStatus.SelectedItem?.ToString()
    };

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
        {
            return;
        }

        e.SuppressKeyPress = true;
        RunSearch();
    }

    private void ResetFilters()
    {
        _txtDeliveredTo.Clear();
        _txtKittingTagNo.Clear();
        _dtpDeliveryFrom.Checked = false;
        _dtpDeliveryTo.Checked = false;
        _dtpKittingFrom.Checked = false;
        _dtpKittingTo.Checked = false;
        _dtpUploadFrom.Checked = false;
        _dtpUploadTo.Checked = false;
        _cboStatus.SelectedIndex = 0;
        RunSearch();
    }

    private void SetBusy(bool busy)
    {
        _btnUpload.Enabled = !busy;
        _btnDelete.Enabled = !busy;
        _btnDownload.Enabled = !busy;
        _btnSearch.Enabled = !busy;
        _btnReset.Enabled = !busy;
        _grid.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private void ApplyRowStyles()
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.Cells["RowNumber"].Value = _pageIndex * _pageSize + row.Index + 1;

            if (row.DataBoundItem is not KittingRecord record)
            {
                continue;
            }

            switch (record.VerificationStatus)
            {
                case "不一致":
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(185, 28, 28);
                    break;
                default:
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(31, 41, 55);
                    break;
            }
        }
    }

    private void SelectRecord(string deliveredTo, string kittingTagNo)
    {
        var index = _pageSource.FindIndex(record =>
            record.DeliveredTo == deliveredTo &&
            record.KittingTagNo == kittingTagNo);
        if (index < 0)
        {
            return;
        }

        var page = index / _pageSize;
        if (page != _pageIndex)
        {
            _pageIndex = page;
            RenderPage();
        }

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.DataBoundItem is KittingRecord record &&
                record.DeliveredTo == deliveredTo &&
                record.KittingTagNo == kittingTagNo)
            {
                row.Selected = true;
                _grid.CurrentCell = row.Cells[0];
                return;
            }
        }
    }

    private void ShowSelectedDetail()
    {
        _txtDetail.Text = _grid.CurrentRow?.DataBoundItem is KittingRecord record
            ? FormatDetail(record)
            : string.Empty;
    }

    private static string BuildVerificationMessage(VersionCheckResult check)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"[{check.StatusText}] {check.Summary}");
        foreach (var detail in check.Details)
        {
            builder.AppendLine("• " + detail);
        }

        if (!string.IsNullOrWhiteSpace(check.OcrText))
        {
            builder.AppendLine();
            builder.AppendLine("—— OCR 识别文本 ——");
            builder.AppendLine(check.OcrText);
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatDetail(KittingRecord record)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Excel 文件：{record.ExcelFileName}");
        if (!string.IsNullOrWhiteSpace(record.ExcelPath))
        {
            builder.AppendLine($"文件路径：{record.ExcelPath}");
        }

        builder.AppendLine($"交付对象：{record.DeliveredTo}    Kitting 标签号：{record.KittingTagNo}");
        builder.AppendLine($"交货日期：{FormatDate(record.DeliveryDate)}    Kitting 日期：{FormatDate(record.KittingDate)}");
        builder.AppendLine($"VP：{Display(record.VpVersion)}    SE：{Display(record.SeVersion)}    CI：{Display(record.CiVersion)}");
        builder.AppendLine($"校验结果：{record.VerificationStatus}");
        builder.AppendLine($"记录时间：{record.UploadedAt:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine();
        builder.AppendLine("—— 校验说明 ——");
        builder.Append(record.VerificationMessage);
        return builder.ToString();
    }

    private static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "（空）" : value;

    private static string FormatDate(DateTime? value) => value?.ToString("yyyy-MM-dd") ?? "（空）";
}