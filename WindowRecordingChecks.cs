using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ScreenRecorderLib;

namespace LightRecorder;
public partial class MainWindow
{
    private async Task RunWindowChecks()
    {
        inWindowChecks=true;
        var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"--window-test");
        string folder=index+1<args.Length?args[index+1]:Path.Combine(AppContext.BaseDirectory,"窗口验证");Directory.CreateDirectory(folder);
        var steps=new List<object>();bool passed=false;double occludedAt=0;string video="",regionVideo="";
        var originalFolder=settings.OutputFolder;var originalCountdown=settings.Countdown;var originalMinimize=settings.Minimize;var originalStop=settings.StopAfterMinutes;
        var originalAudio=SystemAudio.IsChecked;var originalMic=Microphone.IsChecked;var originalHardware=Hardware.IsChecked;
        Window? pattern=null,blocker=null;WindowPicker? picker=null;RegionPicker? regionPicker=null;var gallerySamples=new List<Window>();
        void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);steps.Add(new {Name=name,Passed=true});}
        async Task WaitFor(Func<bool> condition,string name,int timeout=15000)
        {
            var until=DateTime.UtcNow.AddMilliseconds(timeout);
            while(!condition()){if(DateTime.UtcNow>until)throw new TimeoutException(name+"；"+lastRecordingError);await Task.Delay(80);}
        }
        try
        {
            var canvas=new Grid{Background=new SolidColorBrush(Color.FromRgb(28,64,108))};
            var label=new TextBlock{Text="窗口跟随测试\n蓝色窗口是录制目标",Foreground=Brushes.White,FontSize=27,Margin=new Thickness(40)};canvas.Children.Add(label);
            var block=new Border{Background=Brushes.LightSkyBlue,Width=75,Height=75,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(35,0,0,45),CornerRadius=new CornerRadius(12)};
            var motion=new TranslateTransform();block.RenderTransform=motion;motion.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(0,300,TimeSpan.FromSeconds(1.5)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});canvas.Children.Add(block);
            pattern=new Window{Title="窗口验证 · 蓝色目标",Width=700,Height=460,Left=80,Top=120,Content=canvas};pattern.Show();await Task.Delay(500);
            var handle=new WindowInteropHelper(pattern).Handle;var target=Native.DescribeWindow(handle,true)!;
            Check(target.Width>0&&target.ProcessId==(uint)Environment.ProcessId,"读取目标窗口身份和物理尺寸");
            string[] sampleNames={"演示文档","演示聊天","素材文件夹","项目编辑器","演示画布"};
            for(int i=0;i<sampleNames.Length;i++)
            {
                var sample=new Window{Title=sampleNames[i],Width=640,Height=400,Left=160+i*24,Top=160+i*20,Content=new Border{Background=new SolidColorBrush(Color.FromRgb((byte)(35+i*12),(byte)(65+i*10),(byte)(85+i*7))),Child=new TextBlock{Text=sampleNames[i]+"\n仅用于界面验证",FontSize=30,Foreground=Brushes.White,Margin=new Thickness(32)}}};
                sample.Show();gallerySamples.Add(sample);
            }
            picker=new WindowPicker(target,()=>new List<CaptureTarget>{Native.DescribeWindow(handle,true)!}.Concat(gallerySamples.Select(w=>Native.DescribeWindow(new WindowInteropHelper(w).Handle,true)!)).ToList());picker.Show();
            await WaitFor(()=>picker.HasLivePreview,"实时预览未建立");Check(picker.HasLivePreview,"DWM实时预览已建立");
            // Capture only this synthetic picker and test window, never the desktop.
            await SavePickerPreview(picker,Path.Combine(folder,"窗口选择预览.mp4"));
            picker.Close();picker=null;
            foreach(var sample in gallerySamples)sample.Close();gallerySamples.Clear();
            WindowMode.IsChecked=true;SourceCombo.ItemsSource=new List<CaptureTarget>{target};SourceCombo.SelectedItem=target;
            settings.OutputFolder=folder;settings.Countdown=false;settings.Minimize=false;settings.StopAfterMinutes=0;
            SystemAudio.IsChecked=false;Microphone.IsChecked=false;Hardware.IsChecked=false;
            await ToggleRecording();await WaitFor(()=>phase==Phase.Recording,"窗口录制未开始");video=currentPath;await Task.Delay(1300);
            pattern.Left=230;pattern.Top=180;label.Text="窗口已移动\n画面应继续跟随蓝色窗口";await Task.Delay(1300);
            Check(phase==Phase.Recording&&activeWindow?.Handle==handle,"移动后保持同一个录制目标");
            pattern.Width=960;pattern.Height=610;label.Text="窗口已放大\n画面保持比例，视频尺寸固定";await Task.Delay(1500);
            Check(phase==Phase.Recording,"目标缩放后继续录制");
            blocker=new Window{Title="窗口验证 · 红色遮挡",Width=1000,Height=680,Left=210,Top=160,Topmost=true,Content=new Border{Background=Brushes.DarkRed,Child=new TextBlock{Text="遮挡窗口，不应进入录像",Foreground=Brushes.White,FontSize=30,Margin=new Thickness(50)}}};
            blocker.Show();occludedAt=clock.Elapsed.TotalSeconds;await Task.Delay(1700);
            Check(phase==Phase.Recording,"目标被遮挡时继续录制");blocker.Close();blocker=null;
            pattern.WindowState=WindowState.Minimized;
            await WaitFor(()=>phase==Phase.Paused&&pausedForTarget,"最小化未自动暂停");
            double pausedAt=clock.Elapsed.TotalSeconds;await Task.Delay(1400);
            Check(Math.Abs(clock.Elapsed.TotalSeconds-pausedAt)<0.15,"最小化期间暂停计时");
            pattern.WindowState=WindowState.Normal;await WaitFor(()=>phase==Phase.Recording&&!pausedForTarget,"恢复后未自动继续");await Task.Delay(1000);
            Check(phase==Phase.Recording,"恢复窗口后自动继续");
            TogglePause();await WaitFor(()=>phase==Phase.Paused,"手动暂停失败");
            pattern.WindowState=WindowState.Minimized;await Task.Delay(600);pattern.WindowState=WindowState.Normal;await Task.Delay(700);
            Check(phase==Phase.Paused&&!pausedForTarget,"手动暂停不因窗口恢复而意外继续");
            TogglePause();await WaitFor(()=>phase==Phase.Recording,"手动继续失败");
            pattern.Title="窗口验证 · 标题已更新";await Task.Delay(1000);
            Check(TargetLabel.Text==pattern.Title,"目标标题变化同步到工具条");
            pattern.Close();pattern=null;await WaitFor(()=>phase==Phase.Idle,"目标关闭后未结束录制",25000);
            Check(string.IsNullOrEmpty(lastRecordingError)&&File.Exists(video)&&new FileInfo(video).Length>1000,"关闭目标后自动停止并保存");
            UpdateWindowSelection();
            Check(phase==Phase.Idle&&RecordText.Text=="选窗口"&&WindowTargetState.Text=="窗口已关闭","目标关闭后明确提示重新选择");
            var screen=System.Windows.Forms.Screen.PrimaryScreen!;
            regionPicker=new RegionPicker(screen);regionPicker.Show();await Task.Delay(250);
            regionPicker.BeginSelection(new Point(100,100));regionPicker.DragSelection(new Point(420,340));regionPicker.EndSelection();
            var first=regionPicker.CalculateSelected();
            Check(first.Width>=320&&first.Height>=240&&first.Width%2==0&&first.Height%2==0,"框选区域保留待确认，坐标转换为偶数像素");
            regionPicker.BeginSelection(new Point(200,200));regionPicker.DragSelection(new Point(250,230));regionPicker.EndSelection();
            var moved=regionPicker.CalculateSelected();Check(moved.Width==first.Width&&moved.Height==first.Height&&moved.X>first.X&&moved.Y>first.Y,"拖动内部移动选区并保持尺寸");
            regionPicker.BeginSelection(new Point(470,370));regionPicker.DragSelection(new Point(570,430));regionPicker.EndSelection();
            var resized=regionPicker.CalculateSelected();Check(resized.Width>moved.Width&&resized.Height>moved.Height,"拖动右下角调整选区大小");
            regionPicker.Close();regionPicker=null;
            pattern=new Window{Title="区域录制验证",Width=700,Height=460,Left=80,Top=100,Topmost=true,Content=new Border{Background=new SolidColorBrush(Color.FromRgb(28,64,108)),Child=new TextBlock{Text="区域录制验证\n蓝色区域，边框不会进入视频",Foreground=Brushes.White,FontSize=22,Margin=new Thickness(35)}}};pattern.Show();await Task.Delay(300);
            var patternHandle=new WindowInteropHelper(pattern).Handle;Native.GetWindowRect(patternHandle,out var patternRect);
            screen=System.Windows.Forms.Screen.FromHandle(patternHandle);
            RegionMode.IsChecked=true;
            SourceCombo.SelectedItem=((IEnumerable<CaptureTarget>)SourceCombo.ItemsSource).First(t=>t.Screen?.DeviceName==screen.DeviceName);
            region=new System.Drawing.Rectangle(patternRect.Left-screen.Bounds.Left+35,patternRect.Top-screen.Bounds.Top+45,320,240);UpdateSummary();
            await ToggleRecording();await WaitFor(()=>phase==Phase.Recording,"区域录制未开始");regionVideo=currentPath;
            Check(regionFrame!=null&&bar!=null,"区域录制显示持续边框和附近控制条");await Task.Delay(1800);
            StopRecording();await WaitFor(()=>phase==Phase.Idle,"区域录制未保存");
            Check(lastRecordingError==""&&regionFrame==null&&File.Exists(regionVideo),"停止区域录制后保存并清理边框");pattern.Close();pattern=null;
            passed=true;
        }
        catch(Exception ex){steps.Add(new{Name="验证失败",Passed=false,Error=ex.ToString()});}
        finally
        {
            if(recorder!=null){StopRecording();try{await WaitFor(()=>phase==Phase.Idle,"验证清理超时",8000);}catch{}}
            regionPicker?.Close();picker?.Close();blocker?.Close();pattern?.Close();foreach(var sample in gallerySamples)sample.Close();
            settings.OutputFolder=originalFolder;settings.Countdown=originalCountdown;settings.Minimize=originalMinimize;settings.StopAfterMinutes=originalStop;
            SystemAudio.IsChecked=originalAudio;Microphone.IsChecked=originalMic;Hardware.IsChecked=originalHardware;SavePreferences();
            File.WriteAllText(Path.Combine(folder,"窗口验证结果.json"),System.Text.Json.JsonSerializer.Serialize(new{Passed=passed,Video=video,RegionVideo=regionVideo,OccludedAtSeconds=occludedAt,Steps=steps},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            Application.Current.Shutdown(passed?0:1);
        }
    }
    private static async Task SavePickerPreview(Window picker,string path)
    {
        var completion=new TaskCompletionSource<string>();var started=new TaskCompletionSource<bool>();
        using var rec=Recorder.CreateRecorder(new RecorderOptions
        {
            SourceOptions=new SourceOptions{RecordingSources=new List<RecordingSourceBase>{new WindowRecordingSource(new WindowInteropHelper(picker).Handle)}},
            AudioOptions=new AudioOptions{IsAudioEnabled=false},
            VideoEncoderOptions=new VideoEncoderOptions{Framerate=15,Bitrate=3000000,IsHardwareEncodingEnabled=false,Encoder=new H264VideoEncoder()},
            OutputOptions=new OutputOptions{RecorderMode=RecorderMode.Video}
        });
        rec.OnRecordingComplete+=(_,e)=>completion.TrySetResult(e.FilePath);
        rec.OnRecordingFailed+=(_,e)=>{started.TrySetException(new Exception(e.Error));completion.TrySetException(new Exception(e.Error));};
        rec.OnStatusChanged+=(_,e)=>{if(e.Status.ToString()=="Recording")started.TrySetResult(true);};
        rec.Record(path);await started.Task.WaitAsync(TimeSpan.FromSeconds(15));await Task.Delay(1500);rec.Stop();await completion.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
