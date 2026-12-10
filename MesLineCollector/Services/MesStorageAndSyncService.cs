using System.IO;
using System.Net.Http.Json;
using MesLineCollector.Models;
using MiniExcelLibs;
using Serilog;
using SqlSugar;

namespace MesLineCollector.Services;

/// <summary>
/// 本地 SQLite 追溯存储 + MES HTTP 上报与断网补传服务
/// </summary>
public class MesStorageAndSyncService
{
    private readonly string _connStr;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _dbLock = new(1, 1);

    public volatile bool SimulateMesOffline;
    public string MesApiUrl { get; set; } = string.Empty; // 为空时走本地模拟上报成功

    public MesStorageAndSyncService()
    {
        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        Directory.CreateDirectory(dir);
        _connStr = $"DataSource={Path.Combine(dir, "mes_line.db")}";

        using var db = CreateDb();
        db.Ado.ExecuteCommand("PRAGMA journal_mode=WAL;");
        db.CodeFirst.InitTables(typeof(ProductionRecord));
    }

    private SqlSugarClient CreateDb() => new(new ConnectionConfig
    {
        ConnectionString = _connStr,
        DbType = DbType.Sqlite,
        IsAutoCloseConnection = true,
        InitKeyType = InitKeyType.Attribute
    });

    public async Task<ProductionRecord> SaveAndTrySyncAsync(ProductionRecord record)
    {
        bool synced = await TryReportToMesAsync(record).ConfigureAwait(false);
        record.MesSyncStatus = synced ? "SYNCED" : "PENDING";

        await _dbLock.WaitAsync().ConfigureAwait(false);
        try
        {
            using var db = CreateDb();
            record.Id = await db.Insertable(record).ExecuteReturnBigIdentityAsync().ConfigureAwait(false);
        }
        finally
        {
            _dbLock.Release();
        }
        return record;
    }

    /// <summary>定时/手动补传所有 PENDING 状态的断网缓存记录</summary>
    public async Task<int> RetryPendingRecordsAsync()
    {
        if (SimulateMesOffline) return 0;

        List<ProductionRecord> pending;
        using (var db = CreateDb())
        {
            pending = await db.Queryable<ProductionRecord>()
                .Where(x => x.MesSyncStatus == "PENDING")
                .Take(100)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        int success = 0;
        foreach (var item in pending)
        {
            if (await TryReportToMesAsync(item).ConfigureAwait(false))
            {
                await _dbLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    using var db = CreateDb();
                    await db.Updateable<ProductionRecord>()
                        .SetColumns(x => x.MesSyncStatus == "SYNCED")
                        .Where(x => x.Id == item.Id)
                        .ExecuteCommandAsync()
                        .ConfigureAwait(false);
                }
                finally
                {
                    _dbLock.Release();
                }
                success++;
            }
        }
        return success;
    }

    public async Task<int> ExportToExcelAsync(string filePath)
    {
        using var db = CreateDb();
        var rows = await db.Queryable<ProductionRecord>()
            .OrderByDescending(x => x.Id)
            .Take(50000)
            .ToListAsync()
            .ConfigureAwait(false);
        await MiniExcel.SaveAsAsync(filePath, rows, overwriteFile: true).ConfigureAwait(false);
        return rows.Count;
    }

    private async Task<bool> TryReportToMesAsync(ProductionRecord record)
    {
        if (SimulateMesOffline) return false;

        try
        {
            if (string.IsNullOrWhiteSpace(MesApiUrl))
            {
                await Task.Delay(10).ConfigureAwait(false);
                return true; // 无外部 MES 地址时模拟上报成功
            }

            var resp = await _httpClient.PostAsJsonAsync(MesApiUrl, record).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "MES 上报失败，已转本地 PENDING 待补传 SN={Sn}", record.ProductSn);
            return false;
        }
    }
}
