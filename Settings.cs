using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace LightRecorder;
internal sealed class UserSettings
{
    public string OutputFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "录像");
    public bool Countdown { get; set; } = true;
    public bool Minimize { get; set; } = true;
    public int StopAfterMinutes { get; set; }
    public bool SystemAudio { get; set; } = true;
    public bool Microphone { get; set; }
    public bool Cursor { get; set; } = true;
    public bool Clicks { get; set; }
    public bool Hardware { get; set; } = true;
    public int FpsIndex { get; set; } = 1;
    public int QualityIndex { get; set; } = 1;
    public int EncoderIndex { get; set; }
    private static string FilePath => Path.Combine(AppContext.BaseDirectory, "设置.json");
    public static UserSettings Load()
    {
        try { return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }
    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}
internal sealed class SettingsWindow : Window
{
    public SettingsWindow(UserSettings settings)
    {
        Title = "录制设置"; Width = 560; Height = 395; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily=new System.Windows.Media.FontFamily("Microsoft YaHei UI"); FontSize=12;
        Foreground=(System.Windows.Media.Brush)FindResource("Ink"); Background=(System.Windows.Media.Brush)FindResource("FaceBrush");
        var panel = new StackPanel { Margin = new Thickness(26) };
        Content = panel;
        panel.Children.Add(new TextBlock { Text = "保存与录制习惯", FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,20) });
        panel.Children.Add(new TextBlock { Text = "录像保存位置", Margin = new Thickness(0,0,0,8) });
        var folder = new TextBox { Text = settings.OutputFolder, IsReadOnly = true, Padding = new Thickness(8), VerticalContentAlignment = VerticalAlignment.Center };
        var browse = new Button { Content = "选择文件夹", Margin = new Thickness(8,0,0,0) };
        var row = new DockPanel(); DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(folder); panel.Children.Add(row);
        browse.Click += (_, _) => { var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择录像保存文件夹" }; if (dialog.ShowDialog(this) == true) folder.Text = dialog.FolderName; };
        var countdown = new CheckBox { Content = "开始前倒计时 3 秒", IsChecked = settings.Countdown, Margin = new Thickness(0,18,0,10) };
        var minimize = new CheckBox { Content = "录制时最小化主窗口，显示悬浮控制条", IsChecked = settings.Minimize };
        panel.Children.Add(countdown); panel.Children.Add(minimize);
        var stop = new TextBox { Text = settings.StopAfterMinutes.ToString(), Width = 65, Padding = new Thickness(6) };
        var stopRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,14,0,18) };
        stopRow.Children.Add(new TextBlock { Text = "自动停止（分钟）", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,10,0) }); stopRow.Children.Add(stop);
        stopRow.Children.Add(new TextBlock { Text = "  0 表示不限制时长", VerticalAlignment = VerticalAlignment.Center }); panel.Children.Add(stopRow);
        var save = new Button { Content = "保存设置", HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        panel.Children.Add(save);
        save.Click += (_, _) =>
        {
            if (!int.TryParse(stop.Text, out var minutes) || minutes < 0 || minutes > 1440) { MessageBox.Show(this, "请输入 0 至 1440 的整数分钟数。", "录制设置"); return; }
            settings.OutputFolder = folder.Text; settings.Countdown = countdown.IsChecked == true; settings.Minimize = minimize.IsChecked == true; settings.StopAfterMinutes = minutes;
            try { settings.Save(); DialogResult = true; } catch (Exception ex) { MessageBox.Show(this, "无法保存设置：" + ex.Message, "录制设置"); }
        };
    }
}
