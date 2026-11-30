using System;
using System.IO;
using System.Windows;

namespace LightRecorder;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "错误日志.txt"), DateTime.Now + "\n" + args.Exception + "\n"); } catch { }
            MessageBox.Show("操作未完成：" + args.Exception.Message, "轻录屏", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
