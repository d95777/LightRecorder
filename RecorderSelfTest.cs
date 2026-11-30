using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ScreenRecorderLib;

namespace LightRecorder;
internal static class RecorderSelfTest
{
    internal static async Task Run(Window owner)
    {
        var args=Environment.GetCommandLineArgs(); int arg=Array.IndexOf(args,"--self-test");
        string folder=arg>=0 && arg+1<args.Length?args[arg+1]:Path.Combine(AppContext.BaseDirectory,"验证");
        Directory.CreateDirectory(folder);
        var results=new List<object>(); bool failed=false;
        var panel=new Grid { Background=new SolidColorBrush(Color.FromRgb(24,44,78)) };
        panel.Children.Add(new TextBlock { Text="轻录屏 · 动态录制验证\n\n画面移动 / 暂停继续 / 音轨 / 区域裁切", FontSize=24, Foreground=Brushes.White, Margin=new Thickness(48), TextWrapping=TextWrapping.Wrap });
        var motion=new Border { Width=100, Height=100, Background=Brushes.CornflowerBlue, HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Bottom, Margin=new Thickness(40,0,0,45), CornerRadius=new CornerRadius(20) };
        var translate=new TranslateTransform(); motion.RenderTransform=translate;
        translate.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(0,480,TimeSpan.FromSeconds(2)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever}); panel.Children.Add(motion);
        var pattern=new Window { Title="轻录屏 · 测试画面", Width=760,Height=520,Content=panel,WindowStartupLocation=WindowStartupLocation.CenterScreen,Topmost=true };
        try
        {
            pattern.Show(); await Task.Delay(800);
            var handle=new WindowInteropHelper(pattern).Handle;
            foreach(var test in new[] { (Name:"01_窗口_暂停继续",Audio:false,Crop:false,Hardware:false,Pause:true), (Name:"02_区域_系统声音",Audio:true,Crop:true,Hardware:false,Pause:false), (Name:"03_窗口_硬件编码",Audio:false,Crop:false,Hardware:true,Pause:false) })
            {
                try
                {
                    var complete=new TaskCompletionSource<string>(); var started=new TaskCompletionSource<bool>();
                    var source=new WindowRecordingSource(handle);
                    if(test.Crop) source.SourceRect=new ScreenRect(40,60,320,240);
                    var audios=new List<AudioSourceBase>(); if(test.Audio) audios.Add(LoopbackAudioSource.Default);
                    var options=new RecorderOptions
                    {
                        SourceOptions=new SourceOptions { RecordingSources=new List<RecordingSourceBase>{source} },
                        AudioOptions=new AudioOptions { IsAudioEnabled=test.Audio, AudioSources=audios, Channels=AudioChannels.Stereo, Bitrate=AudioBitrate.bitrate_128kbps },
                        VideoEncoderOptions=new VideoEncoderOptions { Framerate=30,Bitrate=4000000,IsFixedFramerate=true,IsHardwareEncodingEnabled=test.Hardware,Encoder=new H264VideoEncoder { BitrateMode=H264BitrateControlMode.CBR },IsMp4FastStartEnabled=true },
                        OutputOptions=new OutputOptions { RecorderMode=RecorderMode.Video },
                        MouseOptions=new MouseOptions { IsMousePointerEnabled=false },
                        LogOptions=new LogOptions { IsLogEnabled=true,LogFilePath=Path.Combine(folder,test.Name+".log"),LogSeverityLevel=LogLevel.Debug }
                    };
                    using(var rec=Recorder.CreateRecorder(options))
                    {
                        rec.OnStatusChanged+=(_,e)=>{if(e.Status.ToString()=="Recording") started.TrySetResult(true);};
                        rec.OnRecordingComplete+=(_,e)=>complete.TrySetResult(e.FilePath);
                        rec.OnRecordingFailed+=(_,e)=>{var ex=new Exception(e.Error); started.TrySetException(ex); complete.TrySetException(ex);};
                        var path=Path.Combine(folder,test.Name+".mp4"); rec.Record(path);
                        await started.Task.WaitAsync(TimeSpan.FromSeconds(20));
                        await Task.Delay(2200);
                        if(test.Pause) { rec.Pause(); await Task.Delay(1800); rec.Resume(); await Task.Delay(2200); }
                        else await Task.Delay(1800);
                        rec.Stop(); var saved=await complete.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        var size=new FileInfo(saved).Length; if(size<1000) throw new Exception("录像文件异常小");
                        results.Add(new { test.Name, Passed=true, Bytes=size, File=saved, test.Audio,test.Crop,test.Hardware,test.Pause });
                    }
                }
                catch(Exception ex) { failed=true; results.Add(new { test.Name,Passed=false,Error=ex.ToString() }); }
            }
        }
        catch(Exception ex) { failed=true; results.Add(new { Passed=false,Error=ex.ToString() }); }
        finally
        {
            pattern.Close();
            File.WriteAllText(Path.Combine(folder,"录制自检.json"),System.Text.Json.JsonSerializer.Serialize(results,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            Application.Current.Shutdown(failed?1:0);
        }
    }
}
