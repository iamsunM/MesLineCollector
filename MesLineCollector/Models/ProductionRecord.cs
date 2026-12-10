using SqlSugar;

namespace MesLineCollector.Models;

/// <summary>
/// 产线工位单件加工与条码追溯记录（对应制造业 MES 核心表：SN条码 + 工单 + 工艺参数 + OK/NG + MES上报状态）
/// </summary>
[SugarTable("mes_production_records")]
public class ProductionRecord
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = true)]
    public long Id { get; set; }

    /// <summary>产品唯一追溯条码 (SN)</summary>
    [SugarColumn(Length = 64)]
    public string ProductSn { get; set; } = string.Empty;

    /// <summary>生产工单号</summary>
    [SugarColumn(Length = 32)]
    public string WorkOrderNo { get; set; } = "WO-20261210-001";

    /// <summary>工位编号</summary>
    [SugarColumn(Length = 32)]
    public string StationCode { get; set; } = "ST-01-TEST";

    /// <summary>PLC 采集工艺参数：扭矩 (N·m)</summary>
    public double Torque { get; set; }

    /// <summary>PLC 采集工艺参数：节拍耗时 (s)</summary>
    public double CycleTimeSec { get; set; }

    /// <summary>质检结果：OK / NG</summary>
    [SugarColumn(Length = 8)]
    public string Result { get; set; } = "OK";

    /// <summary>MES 上报状态：SYNCED / PENDING</summary>
    [SugarColumn(Length = 16)]
    public string MesSyncStatus { get; set; } = "PENDING";

    public DateTime ProducedAt { get; set; } = DateTime.Now;
}

/// <summary>
/// PLC 实时点位快照（模拟西门子 S7 DB1 数据块：触发信号 + 工艺参数 + 急停/报警位）
/// </summary>
public class PlcSnapshot
{
    public bool TriggerBit { get; set; }     // DB1.DBX0.0: 加工完成触发信号（上升沿触发采集）
    public bool AlarmBit { get; set; }       // DB1.DBX0.1: 设备急停/故障位
    public float Torque { get; set; }        // DB1.DBD2:   拧紧扭矩 (Real/float)
    public float CycleTime { get; set; }     // DB1.DBD6:   节拍耗时 (Real/float)
    public ushort OkFlag { get; set; }       // DB1.DBW10:  1=OK, 2=NG
}
