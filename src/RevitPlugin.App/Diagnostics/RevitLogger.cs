using System;
using System.IO;
using Serilog;

namespace RevitPlugin.App.Diagnostics
{
    public static class RevitLogger
    {
        public static void Initialize()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string logFolder = Path.Combine(appData, "TY_Extensions", "Logs");
            Directory.CreateDirectory(logFolder);

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.File(
                    Path.Combine(logFolder, "plugin_log_.txt"),
                    rollingInterval: RollingInterval.Day,
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
                .CreateLogger();

            Log.Information("--- Плагин Kushon BIM Suite запущен ---");
        }

        public static void Shutdown()
        {
            Log.Information("--- Плагин Kushon BIM Suite завершил работу ---");
            Log.CloseAndFlush();
        }
    }
}
