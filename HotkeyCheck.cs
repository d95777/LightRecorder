using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LightRecorder;
public partial class MainWindow
{
    [DllImport("user32.dll",EntryPoint="PostMessageW")] private static extern bool PostTestMessage(IntPtr handle,uint message,IntPtr wParam,IntPtr lParam);
    private async Task RunHotkeyCheck()
    {
        inWindowChecks=true;var args=Environment.GetCommandLineArgs();string folder=args[Array.IndexOf(args,"--hotkey-check")+1];Directory.CreateDirectory(folder);
        bool passed=false;string error="",video="";var checks=new List<string>();Window? fixture=null;
        string oldFolder=settings.OutputFolder;bool oldCountdown=settings.Countdown,oldMinimize=settings.Minimize;int oldStop=settings.StopAfterMinutes,oldEncoder=EncoderCombo.SelectedIndex;
        var oldSound=SystemAudio.IsChecked;var oldMic=Microphone.IsChecked;var oldHardware=Hardware.IsChecked;
        void Check(bool condition,string label){if(!condition)throw new Exception(label);checks.Add(label);}
        async Task Wait(Func<bool> condition){var until=DateTime.UtcNow.AddSeconds(20);while(!condition()){if(DateTime.UtcNow>until)throw new Exception("等待超时："+lastRecordingError);await Task.Delay(25);}}
        void F6(){if(!PostTestMessage(new WindowInteropHelper(this).Handle,0x312,new IntPtr(3),new IntPtr(0x75L<<16)))throw new Exception("无法发送测试热键消息");}
        void Screenshot(string name)
        {
            var root=(FrameworkElement)Content;root.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(Path.Combine(folder,name+".png"));png.Save(stream);
        }
        try
        {
            Check(f6Registered,"F6 全局快捷键注册成功，错误码："+f6RegistrationError);
            fixture=new Window{Title="F6 录制验证",Width=640,Height=400,Content=new Border{Background=Brushes.DarkSlateBlue,Child=new TextBlock{Text="F6 与按钮倒计时验证",Foreground=Brushes.White,FontSize=25,Margin=new Thickness(30)}}};fixture.Show();await Task.Delay(200);
            var target=Native.DescribeWindow(new WindowInteropHelper(fixture).Handle,true)!;
            WindowMode.IsChecked=true;SourceCombo.ItemsSource=new List<CaptureTarget>{target};SourceCombo.SelectedItem=target;
            settings.OutputFolder=folder;settings.Countdown=true;settings.Minimize=false;settings.StopAfterMinutes=0;SystemAudio.IsChecked=false;Microphone.IsChecked=false;Hardware.IsChecked=false;EncoderCombo.SelectedIndex=0;
            WindowState=WindowState.Minimized;F6();await Wait(()=>phase==Phase.Countdown);
            Check(RecordText.Text=="3秒"&&WindowState==WindowState.Normal,"F6 启动后恢复工具条并显示 3 秒");
            F6();await Wait(()=>phase==Phase.Idle);
            Check(recorder==null&&Directory.GetFiles(folder,"录像_*.mp4").Length==0&&RecordText.Text=="录制","再次按 F6 取消倒计时且没有生成录像");
            F6();
            foreach(int seconds in new[]{3,2,1}){await Wait(()=>phase==Phase.Countdown&&RecordText.Text==$"{seconds}秒");Check(RecordMark.Visibility==Visibility.Collapsed,$"按钮显示 {seconds} 秒且没有图标挤占文字");Screenshot($"倒计时{seconds}秒");}
            await Wait(()=>phase==Phase.Recording);video=currentPath;
            Check(RecordText.Text=="停止"&&RecordShortcut.Text=="F6"&&RecordMark.Visibility==Visibility.Visible,"倒计时结束后按钮切换为停止并恢复 F6 标记");
            await Task.Delay(1800);F6();await Wait(()=>phase==Phase.Idle);
            Check(lastRecordingError==""&&File.Exists(video)&&new FileInfo(video).Length>1000,"F6 停止并成功保存录像");
            Check(RecordText.Text=="录制"&&RecordShortcut.Text=="F6","保存后恢复录制按钮状态");passed=true;
        }
        catch(Exception ex){error=ex.ToString();}
        finally
        {
            countdown?.Cancel();if(recorder!=null){StopRecording();try{await Wait(()=>phase==Phase.Idle);}catch{}}
            fixture?.Close();settings.OutputFolder=oldFolder;settings.Countdown=oldCountdown;settings.Minimize=oldMinimize;settings.StopAfterMinutes=oldStop;
            SystemAudio.IsChecked=oldSound;Microphone.IsChecked=oldMic;Hardware.IsChecked=oldHardware;EncoderCombo.SelectedIndex=oldEncoder;SavePreferences();
            File.WriteAllText(Path.Combine(folder,"快捷键验证.json"),System.Text.Json.JsonSerializer.Serialize(new{Passed=passed,Error=error,Video=video,Checks=checks},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            Application.Current.Shutdown(passed?0:1);
        }
    }
}
