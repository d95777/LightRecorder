using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Screen=System.Windows.Forms.Screen;

namespace LightRecorder;
public partial class MainWindow
{
    private async Task RunMultiScreenCheck()
    {
        inWindowChecks=true;var args=Environment.GetCommandLineArgs();string folder=args[Array.IndexOf(args,"--multiscreen-check")+1];Directory.CreateDirectory(folder);
        var steps=new List<object>();var fixtures=new List<Window>();var videos=new List<string>();bool passed=false;string error="";
        string originalFolder=settings.OutputFolder;bool originalCountdown=settings.Countdown,originalMinimize=settings.Minimize;int originalStop=settings.StopAfterMinutes,originalEncoder=EncoderCombo.SelectedIndex;
        var originalSound=SystemAudio.IsChecked;var originalMic=Microphone.IsChecked;var originalHardware=Hardware.IsChecked;
        var screens=Screen.AllScreens;
        void Check(bool value,string name){if(!value)throw new InvalidOperationException(name);steps.Add(new{Name=name,Passed=true});}
        async Task WaitFor(Func<bool> condition){var until=DateTime.UtcNow.AddSeconds(20);while(!condition()){if(DateTime.UtcNow>until)throw new Exception("等待状态超时："+lastRecordingError);await Task.Delay(80);}}
        try
        {
            Check(screens.Length>=2,"检测到至少两块真实显示器");
            foreach(var display in screens)
            {
                int number=Array.IndexOf(screens,display)+1;
                var fixture=new Window{Title=$"多屏验证 · 显示器 {number}",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Topmost=true,Width=700,Height=500,Content=new Border{Background=number==1?Brushes.DarkRed:Brushes.DarkBlue,Child=new TextBlock{Text=$"显示器 {number}\n区域录制验证",Foreground=Brushes.White,FontSize=30,Margin=new Thickness(40)}}};
                void Position()=>Native.SetWindowPos(new WindowInteropHelper(fixture).Handle,new IntPtr(-1),display.Bounds.X+60,display.Bounds.Y+60,700,500,0x0040);
                fixture.SourceInitialized+=(_,_)=>Position();fixture.Loaded+=(_,_)=>Position();fixture.Show();fixtures.Add(fixture);
            }
            await Task.Delay(300);
            RegionMode.IsChecked=true;
            settings.OutputFolder=folder;settings.Countdown=false;settings.Minimize=false;settings.StopAfterMinutes=0;SystemAudio.IsChecked=false;Microphone.IsChecked=false;Hardware.IsChecked=false;EncoderCombo.SelectedIndex=0;
            // Exercise the actual main-window entry point and confirmation flow on each monitor.
            foreach(var display in screens.Reverse())
            {
                int number=Array.IndexOf(screens,display)+1;
                var pending=PickRegion();await Task.Delay(400);
                var pickers=Application.Current.Windows.OfType<RegionPicker>().ToList();
                Check(pickers.Count==screens.Length,$"选屏 {number} 时所有显示器都有框选层");
                foreach(var overlay in pickers)
                {
                    Native.GetWindowRect(new WindowInteropHelper(overlay).Handle,out var rect);var b=overlay.CaptureScreen.Bounds;
                    Check(rect.Left==b.Left&&rect.Top==b.Top&&rect.Right==b.Right&&rect.Bottom==b.Bottom,$"{overlay.CaptureScreen.DeviceName} 框选层覆盖正确物理范围");
                }
                var picker=pickers.Single(p=>p.CaptureScreen.DeviceName==display.DeviceName);
                var from=picker.ScreenToLocal(new Point(display.Bounds.X+100,display.Bounds.Y+100));
                var to=picker.ScreenToLocal(new Point(display.Bounds.X+420,display.Bounds.Y+340));
                picker.BeginSelection(from);picker.DragSelection(to);picker.EndSelection();
                Check(picker.CalculateSelected()==new System.Drawing.Rectangle(100,100,320,240),$"显示器 {number} 选区转换为屏内像素坐标");
                picker.Confirm(false);Check(await pending,$"显示器 {number} 确认选区成功");
                Check((SourceCombo.SelectedItem as CaptureTarget)?.Screen?.DeviceName==display.DeviceName&&region==new System.Drawing.Rectangle(100,100,320,240),$"主工具条切换到显示器 {number} 并保留选区");
                Check(!Application.Current.Windows.OfType<RegionPicker>().Any(),"确认后关闭所有屏幕框选层");
                await ToggleRecording();await WaitFor(()=>phase==Phase.Recording);videos.Add(currentPath);await Task.Delay(1800);StopRecording();await WaitFor(()=>phase==Phase.Idle);
                Check(lastRecordingError==""&&new FileInfo(videos.Last()).Length>1000,$"显示器 {number} 区域录像保存成功");
            }
            var before=region;var beforeScreen=(SourceCombo.SelectedItem as CaptureTarget)?.Screen?.DeviceName;
            var cancelled=PickRegion();await Task.Delay(250);Application.Current.Windows.OfType<RegionPicker>().Last().Complete(false);
            Check(!await cancelled&&region==before&&(SourceCombo.SelectedItem as CaptureTarget)?.Screen?.DeviceName==beforeScreen,"从另一屏取消时保留原屏幕与选区");
            Check(!Application.Current.Windows.OfType<RegionPicker>().Any(),"取消后关闭全部框选层");passed=true;
        }
        catch(Exception ex){error=ex.ToString();}
        finally
        {
            foreach(var picker in Application.Current.Windows.OfType<RegionPicker>().ToArray())picker.Close();
            if(recorder!=null){StopRecording();try{await WaitFor(()=>phase==Phase.Idle);}catch{}}
            foreach(var fixture in fixtures)fixture.Close();
            settings.OutputFolder=originalFolder;settings.Countdown=originalCountdown;settings.Minimize=originalMinimize;settings.StopAfterMinutes=originalStop;
            SystemAudio.IsChecked=originalSound;Microphone.IsChecked=originalMic;Hardware.IsChecked=originalHardware;EncoderCombo.SelectedIndex=originalEncoder;SavePreferences();
            File.WriteAllText(Path.Combine(folder,"多屏验证.json"),System.Text.Json.JsonSerializer.Serialize(new{Passed=passed,Error=error,Screens=screens.Select(s=>new{s.DeviceName,s.Bounds.X,s.Bounds.Y,s.Bounds.Width,s.Bounds.Height}),Videos=videos,Steps=steps},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            Application.Current.Shutdown(passed?0:1);
        }
    }
}
