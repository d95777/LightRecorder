using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenRecorderLib;

namespace LightRecorder;
internal static class CaptureDiagnostic
{
    internal static async Task Run(Window owner)
    {
        var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"--diagnose-window");
        string folder=args[i+1];Directory.CreateDirectory(folder);
        var results=new List<object>();Window? fixture=null;
        try
        {
            var candidates=Native.Windows().Where(t=>t.ProcessName.Contains("Godot",StringComparison.OrdinalIgnoreCase)).ToList();
            foreach(var process in System.Diagnostics.Process.GetProcesses().Where(p=>p.ProcessName.Contains("Godot",StringComparison.OrdinalIgnoreCase)))
            {
                using(process){var item=Native.DescribeWindow(process.MainWindowHandle);if(item!=null&&!candidates.Any(t=>t.Handle==item.Handle))candidates.Add(item);}
            }
            File.WriteAllText(Path.Combine(folder,"Godot窗口.json"),System.Text.Json.JsonSerializer.Serialize(candidates.Select(t=>new{t.Label,t.ProcessId,Handle=t.Handle.ToInt64(),t.Minimized,Info=Native.CaptureWindowInfo(t.Handle)})));
            var matches=candidates.Where(t=>t.Label.Contains("Zombie Block Demo",StringComparison.OrdinalIgnoreCase)&&t.Label.Contains("DEBUG",StringComparison.OrdinalIgnoreCase)).ToList();
            CaptureTarget target;
            if(matches.Count>0)target=matches[Math.Clamp(args.Length>i+2&&int.TryParse(args[i+2],out int targetIndex)?targetIndex:0,0,matches.Count-1)];
            else
            {
                fixture=new Window{Title="编码参数验证",Width=1280,Height=720,Content=new Border{Background=Brushes.DarkSlateBlue,Child=new TextBlock{Text="编码与声音参数验证",FontSize=30,Foreground=Brushes.White,Margin=new Thickness(40)}}};fixture.Show();await Task.Delay(400);
                target=Native.DescribeWindow(new WindowInteropHelper(fixture).Handle,true)!;
            }
            File.WriteAllText(Path.Combine(folder,"目标.json"),System.Text.Json.JsonSerializer.Serialize(new{target.Label,target.Width,target.Height,target.ProcessName,ActualGame=fixture==null}));
            foreach(var test in new[]{(Name:"硬件_声音",Hardware:true,Audio:true),(Name:"软件_声音",Hardware:false,Audio:true),(Name:"硬件_静音",Hardware:true,Audio:false),(Name:"软件_静音",Hardware:false,Audio:false)})
            {
                try
                {
                    var started=new TaskCompletionSource<bool>();var done=new TaskCompletionSource<string>();
                    var size=new ScreenSize(target.Width/2*2,target.Height/2*2);
                    var source=new WindowRecordingSource(target.Handle){OutputSize=size,Stretch=StretchMode.Uniform,AnchorPoint=Anchor.Center,IsBorderRequired=true,IsCursorCaptureEnabled=true};
                    var options=new RecorderOptions
                    {
                        SourceOptions=new SourceOptions{RecordingSources=new List<RecordingSourceBase>{source}},
                        OutputOptions=new OutputOptions{RecorderMode=RecorderMode.Video,OutputFrameSize=size,Stretch=StretchMode.Uniform},
                        AudioOptions=new AudioOptions{IsAudioEnabled=test.Audio,AudioSources=test.Audio?new List<AudioSourceBase>{LoopbackAudioSource.Default}:new(),Bitrate=AudioBitrate.bitrate_128kbps,Channels=AudioChannels.Stereo},
                        VideoEncoderOptions=new VideoEncoderOptions{Framerate=30,Bitrate=8000000,IsFixedFramerate=true,IsHardwareEncodingEnabled=test.Hardware,IsThrottlingDisabled=false,Encoder=new H264VideoEncoder{BitrateMode=H264BitrateControlMode.CBR,EncoderProfile=H264Profile.Main},IsMp4FastStartEnabled=true},
                        MouseOptions=new MouseOptions{IsMousePointerEnabled=true},
                        LogOptions=new LogOptions{IsLogEnabled=true,LogFilePath=Path.Combine(folder,test.Name+".log"),LogSeverityLevel=LogLevel.Debug}
                    };
                    using var rec=Recorder.CreateRecorder(options);
                    rec.OnStatusChanged+=(_,e)=>{if(e.Status.ToString()=="Recording")started.TrySetResult(true);};
                    rec.OnRecordingComplete+=(_,e)=>done.TrySetResult(e.FilePath);
                    rec.OnRecordingFailed+=(_,e)=>{started.TrySetResult(false);done.TrySetResult("错误："+e.Error);};
                    rec.Record(Path.Combine(folder,test.Name+".mp4"));
                    if(await started.Task.WaitAsync(TimeSpan.FromSeconds(15))){await Task.Delay(2200);rec.Stop();}
                    var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
                    results.Add(new{test.Name,Passed=!result.StartsWith("错误："),Result=result});
                }
                catch(Exception ex){results.Add(new{test.Name,Passed=false,Error=ex.ToString()});}
                File.WriteAllText(Path.Combine(folder,"结果.json"),System.Text.Json.JsonSerializer.Serialize(results,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            }
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"诊断异常.txt"),ex.ToString());}
        finally{fixture?.Close();Application.Current.Shutdown();}
    }
}
