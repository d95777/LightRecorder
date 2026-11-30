using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace LightRecorder;
public partial class MainWindow
{
    private async Task RunGodotCompatibilityCheck()
    {
        inWindowChecks=true;var args=Environment.GetCommandLineArgs();string folder=args[Array.IndexOf(args,"--godot-check")+1];Directory.CreateDirectory(folder);
        var previousFolder=settings.OutputFolder;bool previousCountdown=settings.Countdown,previousMinimize=settings.Minimize;
        var oldSound=SystemAudio.IsChecked;var oldMic=Microphone.IsChecked;var oldHardware=Hardware.IsChecked;int oldStop=settings.StopAfterMinutes;
        bool passed=false;string error="",video="";var checks=new List<object>();
        async Task WaitFor(Func<bool> condition){var until=DateTime.UtcNow.AddSeconds(25);while(!condition()){if(DateTime.UtcNow>until)throw new Exception("录制状态超时："+lastRecordingError);await Task.Delay(80);}}
        try
        {
            var raw=Native.VisibleWindows(false).Where(t=>t.Label=="Zombie Block Demo (DEBUG)").ToList();
            foreach(var item in raw){bool supported=WindowCaptureSupport.Check(item,out var reason,true);checks.Add(new{Handle=item.Handle.ToInt64(),item.ProcessId,Supported=supported,Reason=reason});}
            var available=Native.Windows().Where(t=>t.Label=="Zombie Block Demo (DEBUG)").ToList();
            if(raw.Count<2||available.Count!=1)throw new Exception($"原始同名窗口 {raw.Count} 个，可捕获窗口 {available.Count} 个；未满足此次复现条件。");
            WindowMode.IsChecked=true;SourceCombo.SelectedItem=((IEnumerable<CaptureTarget>)SourceCombo.ItemsSource).First(t=>t.Handle==available[0].Handle);
            settings.OutputFolder=folder;settings.Countdown=true;settings.Minimize=true;settings.StopAfterMinutes=0;
            SystemAudio.IsChecked=true;Microphone.IsChecked=false;Hardware.IsChecked=true;
            await ToggleRecording();await WaitFor(()=>phase==Phase.Recording);video=currentPath;
            await Task.Delay(3500);StopRecording();await WaitFor(()=>phase==Phase.Idle);
            if(lastRecordingError!=""||!File.Exists(video)||new FileInfo(video).Length<1000)throw new Exception("录像保存失败："+lastRecordingError);
            passed=true;
        }
        catch(Exception ex){error=ex.ToString();}
        finally
        {
            if(recorder!=null){StopRecording();try{await WaitFor(()=>phase==Phase.Idle);}catch{}}
            settings.OutputFolder=previousFolder;settings.Countdown=previousCountdown;settings.Minimize=previousMinimize;settings.StopAfterMinutes=oldStop;
            SystemAudio.IsChecked=oldSound;Microphone.IsChecked=oldMic;Hardware.IsChecked=oldHardware;SavePreferences();
            File.WriteAllText(Path.Combine(folder,"修复验证.json"),System.Text.Json.JsonSerializer.Serialize(new{Passed=passed,Error=error,Video=video,Checks=checks},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            Application.Current.Shutdown(passed?0:1);
        }
    }
}
