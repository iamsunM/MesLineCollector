using System.ComponentModel;
using MesLineCollector.Models;
using MesLineCollector.Protocols;
using MesLineCollector.Services;

namespace MesLineCollector;

/// <summary>
/// WinForm 产线采集与 MES 看板主窗体（纯代码布局，无需设计器即可直接编译运行）
/// 面试高频展示点：
/// 1. PLC 上升沿触发采集 + 握手信号回写（防同一工件重复报工！）
/// 2. 后台 Task 轮询 + Control.BeginInvoke 跨线程安全刷新 DataGridView（不卡死、不跨线程报错）
/// 3. 实时良品率（Yield / OK / NG）统计 + MES 断网本地暂存与一键补传
/// </summary>
public class MainForm : Form
{
    private readonly MesStorageAndSyncService _mesService = new();
    private readonly BindingList<ProductionRecord> _records = [];

    private ComboBox _cboPlcMode = null!;
    private TextBox _txtPlcIp = null!;
    private TextBox _txtWorkOrder = null!;
    private Button _btnStart = null!;
    private Button _btnStop = null!;
    private Button _btnToggleOffline = null!;
    private Button _btnRetrySync = null!;
    private Button _btnExport = null!;
    private Label _lblTotal = null!;
    private Label _lblOk = null!;
    private Label _lblNg = null!;
    private Label _lblYield = null!;
    private Label _lblStatus = null!;
    private DataGridView _grid = null!;

    private IPlcClient? _plcClient;
    private CancellationTokenSource? _cts;
    private int _totalCount;
    private int _okCount;
    private int _ngCount;

    public MainForm()
    {
        Text = "MesLineCollector — WinForm 产线 S7 PLC 数据采集与 MES 条码追溯客户端 (.NET 8)";
        Width = 1120;
        Height = 700;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        DoubleBuffered = true;

        BuildLayout();
        FormClosing += (_, _) => StopPolling();
    }

    private void BuildLayout()
    {
        // 1. 顶部工具条
        var topPanel = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Color.FromArgb(15, 23, 42), Padding = new Padding(12, 10, 12, 10) };

        _cboPlcMode = new ComboBox { Left = 12, Top = 14, Width = 210, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboPlcMode.Items.AddRange(["内置 PLC 模拟器 (S7 DB1)", "真实西门子 S7-1200"]);
        _cboPlcMode.SelectedIndex = 0;

        _txtPlcIp = new TextBox { Left = 230, Top = 14, Width = 120, Text = "127.0.0.1" };
        _txtWorkOrder = new TextBox { Left = 358, Top = 14, Width = 155, Text = "WO-20261210-001" };

        _btnStart = CreateButton("启动采集", 522, Color.FromArgb(30, 58, 95));
        _btnStart.Click += async (_, _) => await StartPollingAsync();

        _btnStop = CreateButton("停止", 614, Color.FromArgb(100, 116, 139));
        _btnStop.Enabled = false;
        _btnStop.Click += (_, _) => StopPolling();

        _btnToggleOffline = CreateButton("模拟MES断网", 686, Color.FromArgb(217, 119, 6), 110);
        _btnToggleOffline.Click += (_, _) => ToggleMesOffline();

        _btnRetrySync = CreateButton("补传PENDING", 804, Color.FromArgb(37, 99, 235), 115);
        _btnRetrySync.Click += async (_, _) => await RetryPendingAsync();

        _btnExport = CreateButton("导出Excel", 927, Color.FromArgb(5, 150, 105), 95);
        _btnExport.Click += async (_, _) => await ExportExcelAsync();

        topPanel.Controls.AddRange([_cboPlcMode, _txtPlcIp, _txtWorkOrder, _btnStart, _btnStop, _btnToggleOffline, _btnRetrySync, _btnExport]);

        // 2. KPI 良品率看板条
        var kpiPanel = new TableLayoutPanel { Dock = DockStyle.Top, Height = 72, ColumnCount = 4, Padding = new Padding(12, 8, 12, 4), BackColor = Color.FromArgb(241, 245, 249) };
        for (int i = 0; i < 4; i++) kpiPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));

        _lblTotal = AddKpiCard(kpiPanel, 0, "总产出 (PCS)", "0", Color.FromArgb(15, 23, 42));
        _lblOk = AddKpiCard(kpiPanel, 1, "良品数 (OK)", "0", Color.FromArgb(5, 150, 105));
        _lblNg = AddKpiCard(kpiPanel, 2, "不良数 (NG)", "0", Color.FromArgb(220, 38, 38));
        _lblYield = AddKpiCard(kpiPanel, 3, "实时直通率 (FPY)", "100.0%", Color.FromArgb(30, 58, 95));

        // 3. 底部状态栏
        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 30, BackColor = Color.FromArgb(30, 41, 59), Padding = new Padding(12, 5, 12, 5) };
        _lblStatus = new Label { Dock = DockStyle.Fill, ForeColor = Color.White, Text = "就绪：点击【启动采集】体验 PLC 上升沿触发采集与 MES 报工追溯" };
        statusBar.Controls.Add(_lblStatus);

        // 4. 中间 DataGridView 追溯列表
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            DataSource = _records,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false,
            BackgroundColor = Color.White
        };

        var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 10), BackColor = Color.FromArgb(241, 245, 249) };
        gridHost.Controls.Add(_grid);

        Controls.Add(gridHost);
        Controls.Add(kpiPanel);
        Controls.Add(topPanel);
        Controls.Add(statusBar);
    }

    private static Button CreateButton(string text, int left, Color bg, int width = 84) => new()
    {
        Text = text,
        Left = left,
        Top = 12,
        Width = width,
        Height = 32,
        BackColor = bg,
        ForeColor = Color.White,
        FlatStyle = FlatStyle.Flat,
        Cursor = Cursors.Hand
    };

    private static Label AddKpiCard(TableLayoutPanel parent, int col, string title, string value, Color valueColor)
    {
        var card = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(4), Padding = new Padding(10, 6, 10, 6) };
        var lblTitle = new Label { Text = title, Dock = DockStyle.Top, Height = 18, ForeColor = Color.Gray, Font = new Font("Microsoft YaHei UI", 8.5f) };
        var lblVal = new Label { Text = value, Dock = DockStyle.Fill, ForeColor = valueColor, Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold) };
        card.Controls.Add(lblVal);
        card.Controls.Add(lblTitle);
        parent.Controls.Add(card, col, 0);
        return lblVal;
    }

    private async Task StartPollingAsync()
    {
        StopPolling();
        _plcClient = _cboPlcMode.SelectedIndex == 0
            ? new SimulatedPlcClient()
            : new SiemensS7PlcClient(_txtPlcIp.Text.Trim());

        _cts = new CancellationTokenSource();
        _btnStart.Enabled = false;
        _btnStop.Enabled = true;
        SetStatus($"正在连接 {_plcClient.Name}...");

        try
        {
            await _plcClient.ConnectAsync(_cts.Token);
            SetStatus($"已连接 {_plcClient.Name}，监听 DB1.DBX0.0 上升沿信号...");
            _ = Task.Run(() => RunPlcPollingLoopAsync(_plcClient, _txtWorkOrder.Text.Trim(), _cts.Token));
        }
        catch (Exception ex)
        {
            SetStatus($"PLC 连接失败：{ex.Message}");
            StopPolling();
        }
    }

    private async Task RunPlcPollingLoopAsync(IPlcClient plc, string workOrder, CancellationToken ct)
    {
        bool prevTrigger = false;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                PlcSnapshot snap = await plc.ReadSnapshotAsync(ct).ConfigureAwait(false);

                // 工业核心逻辑：检测上升沿（false → true），杜绝同一件工件被重复采集成多条 MES 报工！
                if (snap.TriggerBit && !prevTrigger)
                {
                    var record = new ProductionRecord
                    {
                        ProductSn = $"SN{DateTime.Now:yyyyMMddHHmmssfff}",
                        WorkOrderNo = workOrder,
                        StationCode = "ST-01-TORQUE",
                        Torque = snap.Torque,
                        CycleTimeSec = snap.CycleTime,
                        Result = snap.OkFlag == 1 ? "OK" : "NG",
                        ProducedAt = DateTime.Now
                    };

                    await _mesService.SaveAndTrySyncAsync(record).ConfigureAwait(false);
                    await plc.WriteAckAsync(true, ct).ConfigureAwait(false); // 回写握手确认位

                    // WinForm 跨线程安全刷新 UI：使用 BeginInvoke 异步投递，不阻塞采集线程
                    BeginInvoke(() => AppendRecordToUi(record));
                }

                prevTrigger = snap.TriggerBit;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                BeginInvoke(() => SetStatus($"PLC 轮询异常（自动重试中）：{ex.Message}"));
            }

            await Task.Delay(600, ct).ConfigureAwait(false);
        }
    }

    private void AppendRecordToUi(ProductionRecord record)
    {
        _records.Insert(0, record);
        while (_records.Count > 300) _records.RemoveAt(_records.Count - 1);

        _totalCount++;
        if (record.Result == "OK") _okCount++; else _ngCount++;

        _lblTotal.Text = _totalCount.ToString();
        _lblOk.Text = _okCount.ToString();
        _lblNg.Text = _ngCount.ToString();
        _lblYield.Text = $"{(_okCount * 100.0 / _totalCount):F1}%";
        SetStatus($"最新报工：{record.ProductSn} | 扭矩 {record.Torque} N·m | {record.Result} | MES={record.MesSyncStatus}");
    }

    private void ToggleMesOffline()
    {
        _mesService.SimulateMesOffline = !_mesService.SimulateMesOffline;
        _btnToggleOffline.Text = _mesService.SimulateMesOffline ? "恢复MES联网" : "模拟MES断网";
        SetStatus(_mesService.SimulateMesOffline
            ? "MES 已模拟断网：新报工记录将落盘本地 SQLite (PENDING)"
            : "MES 已恢复联网：点击【补传PENDING】可补传断网期间记录");
    }

    private async Task RetryPendingAsync()
    {
        int count = await _mesService.RetryPendingRecordsAsync();
        SetStatus($"补传完成：本次成功向 MES 补传 {count} 条断网缓存记录");
    }

    private async Task ExportExcelAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "Excel 文件 (*.xlsx)|*.xlsx",
            FileName = $"MES追溯报表_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx"
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;

        int rows = await _mesService.ExportToExcelAsync(dialog.FileName);
        SetStatus($"报表导出完成（{rows} 条）：{Path.GetFileName(dialog.FileName)}");
    }

    private void StopPolling()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _plcClient?.Dispose();
        _plcClient = null;
        _btnStart.Enabled = true;
        _btnStop.Enabled = false;
        SetStatus("已停止 PLC 采集");
    }

    private void SetStatus(string text) => _lblStatus.Text = $"[{DateTime.Now:HH:mm:ss}] {text}";
}
