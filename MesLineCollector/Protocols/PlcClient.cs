using MesLineCollector.Models;
using S7.Net;

namespace MesLineCollector.Protocols;

/// <summary>
/// PLC 通信抽象接口：支持真实西门子 S7-1200/1500 与内置模拟器一键切换
/// </summary>
public interface IPlcClient : IDisposable
{
    string Name { get; }
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken ct = default);
    Task<PlcSnapshot> ReadSnapshotAsync(CancellationToken ct = default);
    Task WriteAckAsync(bool ack, CancellationToken ct = default);
    void Disconnect();
}

/// <summary>
/// 西门子 S7 PLC 客户端（基于 S7netplus：演示 DB 块读取、字节序处理与握手信号回写）
/// </summary>
public class SiemensS7PlcClient : IPlcClient
{
    private readonly string _ip;
    private readonly CpuType _cpuType;
    private readonly short _rack;
    private readonly short _slot;
    private Plc? _plc;

    public SiemensS7PlcClient(string ip = "127.0.0.1", CpuType cpuType = CpuType.S71200, short rack = 0, short slot = 1)
    {
        _ip = ip;
        _cpuType = cpuType;
        _rack = rack;
        _slot = slot;
    }

    public string Name => $"Siemens {_cpuType} ({_ip})";
    public bool IsConnected => _plc?.IsConnected == true;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        Disconnect();
        _plc = new Plc(_cpuType, _ip, _rack, _slot);
        await _plc.OpenAsync(ct).ConfigureAwait(false);
    }

    public async Task<PlcSnapshot> ReadSnapshotAsync(CancellationToken ct = default)
    {
        if (!IsConnected || _plc == null)
            throw new IOException("西门子 PLC 未连接");

        // 一次批量读取 DB1 前 12 个字节（工业实践：合并连续地址减少通信往返次数！）
        byte[] raw = await _plc.ReadBytesAsync(DataType.DataBlock, 1, 0, 12, ct).ConfigureAwait(false);

        bool triggerBit = (raw[0] & 0x01) != 0;
        bool alarmBit = (raw[0] & 0x02) != 0;
        float torque = S7.Net.Types.Real.FromByteArray(raw.AsSpan(2, 4).ToArray());
        float cycleTime = S7.Net.Types.Real.FromByteArray(raw.AsSpan(6, 4).ToArray());
        ushort okFlag = S7.Net.Types.Word.FromByteArray(raw.AsSpan(10, 2).ToArray());

        return new PlcSnapshot
        {
            TriggerBit = triggerBit,
            AlarmBit = alarmBit,
            Torque = torque,
            CycleTime = cycleTime,
            OkFlag = okFlag
        };
    }

    /// <summary>向 PLC 回写采集完成握手信号 (DB1.DBX0.2)，通知产线放行下一件</summary>
    public async Task WriteAckAsync(bool ack, CancellationToken ct = default)
    {
        if (!IsConnected || _plc == null) return;
        await _plc.WriteBitAsync(DataType.DataBlock, 1, 0, 2, ack, ct).ConfigureAwait(false);
    }

    public void Disconnect()
    {
        try { _plc?.Close(); } catch { /* ignore */ }
        _plc = null;
    }

    public void Dispose() => Disconnect();
}

/// <summary>
/// 内置产线 PLC 模拟器：每 1.2 秒模拟一次工件到位触发信号（含 8% 随机 NG 率）
/// </summary>
public class SimulatedPlcClient : IPlcClient
{
    private bool _connected;
    private int _step;

    public string Name => "内置产线 PLC 模拟器 (S7 DB1 仿真)";
    public bool IsConnected => _connected;

    public Task ConnectAsync(CancellationToken ct = default)
    {
        _connected = true;
        return Task.CompletedTask;
    }

    public Task<PlcSnapshot> ReadSnapshotAsync(CancellationToken ct = default)
    {
        if (!_connected) throw new InvalidOperationException("模拟器未连接");

        // 偶数步置高 TriggerBit，奇数步拉低，真实模拟 PLC 上升沿握手采集逻辑！
        bool trigger = (++_step % 2) == 1;
        bool isNg = Random.Shared.NextDouble() < 0.08;

        return Task.FromResult(new PlcSnapshot
        {
            TriggerBit = trigger,
            AlarmBit = false,
            Torque = (float)Math.Round(isNg ? 18.4 + Random.Shared.NextDouble() * 3 : 12.0 + Random.Shared.NextDouble() * 1.2, 2),
            CycleTime = (float)Math.Round(3.2 + Random.Shared.NextDouble() * 0.6, 2),
            OkFlag = (ushort)(isNg ? 2 : 1)
        });
    }

    public Task WriteAckAsync(bool ack, CancellationToken ct = default) => Task.CompletedTask;

    public void Disconnect() => _connected = false;

    public void Dispose() => Disconnect();
}
