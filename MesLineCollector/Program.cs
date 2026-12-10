using System.IO;
using Serilog;

namespace MesLineCollector;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        string logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
        Directory.CreateDirectory(logDir);
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(Path.Combine(logDir, "mes-collector-.log"), rollingInterval: RollingInterval.Day)
            .CreateLogger();

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) =>
        {
            Log.Error(e.Exception, "WinForm UI 未捕获异常");
            MessageBox.Show($"运行异常已记录日志：{e.Exception.Message}", "异常保护", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };

        Application.Run(new MainForm());
        Log.CloseAndFlush();
    }
}
