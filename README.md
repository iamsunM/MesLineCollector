# MesLineCollector — WinForm 产线西门子 S7 PLC 数据采集与 MES 条码追溯客户端 (.NET 8)

本项目是你的第 2 个真实可运行 C# 上位机实战作品，与 `SmartDeviceMonitor`（WPF + Modbus/串口）形成 **“WPF + WinForm / Modbus + 西门子 S7 PLC / 产测 + MES 报工追溯”** 完整双作品组合，直接覆盖苏州/无锡 90% 的纯软件类上位机与 MES 开发岗位需求。

## 运行方式
装好 Visual Studio 2022（勾选 `.NET 桌面开发`）或 `.NET 8 SDK` 后，直接打开 `MesLineCollector.sln` 按 `F5` 运行，或在终端执行：
```powershell
dotnet run --project MesLineCollector\MesLineCollector.csproj
```

## 面试 60 秒核心亮点演示
1. **PLC 上升沿触发 + 握手回写防重报工**：`RunPlcPollingLoopAsync` 检测 `DB1.DBX0.0` 上升沿触发单件采集，采集并落库后回写 `DB1.DBX0.2` 通知产线放行，避免同一工件重复生成多条报工记录。
2. **批量读 DB 块优化**：`SiemensS7PlcClient` 一次 `ReadBytesAsync` 读取连续 12 字节再按位/Real/Word 解析，大幅减少工业网络往返耗时。
3. **WinForm 跨线程防卡死**：后台 `Task` 轮询 + `Control.BeginInvoke` 异步更新 `BindingList<T>` 与 KPI 实时直通率（FPY）看板。
4. **MES 断网本地暂存与补传**：点击【模拟 MES 断网】后新记录以 `PENDING` 落盘本地 SQLite WAL；恢复联网后一键【补传 PENDING】自动回传 MES，并支持 `MiniExcel` 一键导出追溯报表。
