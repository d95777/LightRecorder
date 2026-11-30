using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ScreenRecorderLib;
using DrawingRect = System.Drawing.Rectangle;

namespace LightRecorder;
public partial class MainWindow : Window
{
    private enum Phase { Idle, Countdown, Starting, Recording, Paused, Stopping }
    private Phase phase;
    private readonly UserSettings settings = UserSettings.Load();
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private Recorder? recorder;
    private DrawingRect? region;
    private CancellationTokenSource? countdown;
    private RecordingBar? bar;
    private RegionFrame? regionFrame;
    private HwndSource? hwndSource;
    private bool initialized, closeAfterSave;
    private string currentPath = "";
    private CaptureTarget? selectedWindow,activeWindow;
    private bool refreshingSources,pausedForTarget,inWindowChecks;
    private string autoStopReason="",lastRecordingError="";
    private string currentCaptureLog="";
    private int selectionTicks;
    private bool selectingRegion;
    private bool f6Registered;
    private bool hotkeysInitialized;
    private int f6RegistrationError;
    public MainWindow()
    {
        InitializeComponent(); initialized = true;
        SystemAudio.IsChecked=settings.SystemAudio; Microphone.IsChecked=settings.Microphone; CaptureCursor.IsChecked=settings.Cursor; ClickHighlight.IsChecked=settings.Clicks; Hardware.IsChecked=settings.Hardware;
        FpsCombo.SelectedIndex=Math.Clamp(settings.FpsIndex,0,2); QualityCombo.SelectedIndex=Math.Clamp(settings.QualityIndex,0,2); EncoderCombo.SelectedIndex=Math.Clamp(settings.EncoderIndex,0,1);
        RefreshSources(); RefreshHistory();
        tick.Tick += (_,_) =>
        {
            MonitorWindowTarget();
            if(++selectionTicks%5==0) UpdateWindowSelection();
            string time = clock.Elapsed.ToString(@"hh\:mm\:ss"); TimerText.Text=time; bar?.Update(time,phase==Phase.Paused,pausedForTarget);
            if (phase == Phase.Recording && settings.StopAfterMinutes > 0 && clock.Elapsed.TotalMinutes >= settings.StopAfterMinutes) StopRecording();
        };
        tick.Start();
        SourceInitialized += (_,_) => InitializeHotkeys();
        Closing += (_,e) =>
        {
            if (phase != Phase.Idle)
            {
                e.Cancel=true;
                if (phase==Phase.Stopping) { closeAfterSave=true; return; }
                if (MessageBox.Show(this,"停止当前录制并保存后退出？","轻录屏",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                { closeAfterSave=true; if (phase==Phase.Countdown) countdown?.Cancel(); else StopRecording(); }
                return;
            }
            try { SavePreferences(); } catch { }
            tick.Stop(); var h=new WindowInteropHelper(this).Handle; Native.UnregisterHotKey(h,1); Native.UnregisterHotKey(h,2); Native.UnregisterHotKey(h,3); hwndSource?.RemoveHook(WindowMessage);
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_,_) => Dispatcher.BeginInvoke(new Action(()=>{ if(phase==Phase.Idle && WindowMode.IsChecked!=true) RefreshSources(); }));
        Loaded += async (_,_) =>
        {
            InitializeHotkeys();
            if (Environment.GetCommandLineArgs().Contains("--hotkey-check")) await RunHotkeyCheck();
            else if (Environment.GetCommandLineArgs().Contains("--multiscreen-check")) await RunMultiScreenCheck();
            else if (Environment.GetCommandLineArgs().Contains("--godot-check")) await RunGodotCompatibilityCheck();
            else if (Environment.GetCommandLineArgs().Contains("--diagnose-window")) await CaptureDiagnostic.Run(this);
            else if (Environment.GetCommandLineArgs().Contains("--self-test")) await RecorderSelfTest.Run(this);
            else if (Environment.GetCommandLineArgs().Contains("--window-test")) await RunWindowChecks();
            else if (Environment.GetCommandLineArgs().Contains("--preview")) await ExportPreview();
        };
    }
    private void InitializeHotkeys()
    {
        if(hotkeysInitialized)return;
        var handle=new WindowInteropHelper(this).Handle;if(handle==IntPtr.Zero)return;
        hwndSource=HwndSource.FromHwnd(handle);hwndSource?.AddHook(WindowMessage);
        f6Registered=Native.RegisterHotKey(handle,3,0x4000,0x75);
        f6RegistrationError=f6Registered?0:System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        bool start=Native.RegisterHotKey(handle,1,0x4006,0x78),pause=Native.RegisterHotKey(handle,2,0x4006,0x79);
        hotkeysInitialized=true;
        HotkeyText.Text=$"F6　开始 / 停止（倒计时中按下可取消）{(f6Registered?"":" · 注册失败，错误 "+f6RegistrationError)}\nCtrl + Shift + F9　开始 / 停止{(start?"":" · 注册失败")}\nCtrl + Shift + F10　暂停 / 继续{(pause?"":" · 注册失败")}";
        UpdateRecordHint();
    }
    private IntPtr WindowMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if (msg==0x312) { handled=true; if (w.ToInt32() is 1 or 3) _=ToggleRecording(); else if(w.ToInt32()==2) TogglePause(); } return IntPtr.Zero;
    }
    private void ModeChanged(object sender,RoutedEventArgs e) { if(initialized) { region=null; RefreshSources(); } }
    private void ModeMenuClick(object sender,RoutedEventArgs e)
    {
        SourcePopup.IsOpen=false;
        Dispatcher.BeginInvoke(new Action(()=>OpenSourceSelection()));
    }
    private void SourceTileClick(object sender,RoutedEventArgs e)=>OpenSourceSelection();
    private void OpenSourceSelection()
    {
        if(phase!=Phase.Idle)return;
        SourcePopup.IsOpen=false;DisplayPopup.IsOpen=false;
        if(WindowMode.IsChecked==true)PickWindow();
        else if(RegionMode.IsChecked==true)_=PickRegion();
        else { RefreshSources();DisplayPopup.IsOpen=true; }
    }
    private void RefreshSources()
    {
        refreshingSources=true;
        if(WindowMode.IsChecked==true)
        {
            var windows=Native.Windows();SourceCombo.ItemsSource=windows;
            SourceCombo.SelectedItem=windows.FirstOrDefault(t=>selectedWindow!=null && t.Handle==selectedWindow.Handle && t.ProcessId==selectedWindow.ProcessId);
            SourceAction.Content="使用此屏幕";
        }
        else
        { var previous= (SourceCombo.SelectedItem as CaptureTarget)?.Screen?.DeviceName;var screens=System.Windows.Forms.Screen.AllScreens.Select((s,i)=>new CaptureTarget($"显示器 {i+1}{(s.Primary?" · 主屏幕":"")}    {s.Bounds.Width} × {s.Bounds.Height}  ({s.Bounds.X}, {s.Bounds.Y})",s,IntPtr.Zero)).ToList();SourceCombo.ItemsSource=screens; SourceCombo.SelectedItem=screens.FirstOrDefault(t=>t.Screen?.DeviceName==previous)??screens.FirstOrDefault(); SourceAction.Content=RegionMode.IsChecked==true?"在此屏幕框选区域":"使用此屏幕"; }
        refreshingSources=false;UpdateSummary();
    }
    private void SourceChanged(object sender,SelectionChangedEventArgs e) { if(initialized && !refreshingSources) { region=null;if(WindowMode.IsChecked==true)selectedWindow=SourceCombo.SelectedItem as CaptureTarget; UpdateSummary(); } }
    private void UpdateSummary()
    {
        CaptureSummary.Text=WindowMode.IsChecked==true ? "点击上方窗口图标，从缩略图中选择录制目标。" : RegionMode.IsChecked==true ? region is DrawingRect r ? $"显示器 {SourceCombo.SelectedIndex+1} · {r.Width} × {r.Height} 像素 · 点击区域图标调整" : "可直接在任意显示器上框选；每次录制一个屏幕内的区域" : "录制所选显示器的完整画面";
        SourceModeIcon.Data=(System.Windows.Media.Geometry)FindResource(WindowMode.IsChecked==true?"WindowIcon":RegionMode.IsChecked==true?"RegionIcon":"MonitorIcon");
        SourceMenuLabel.Text=WindowMode.IsChecked==true ? "窗口录制" : RegionMode.IsChecked==true ? "区域录制" : "全屏录制";
        var target=SourceCombo.SelectedItem as CaptureTarget;
        TargetLabel.Text=RegionMode.IsChecked==true && region is DrawingRect selected ? $"屏幕 {SourceCombo.SelectedIndex+1} · {selected.Width} × {selected.Height}" : target?.Screen!=null ? $"显示器 {SourceCombo.SelectedIndex+1}" : target?.Label ?? "请选择目标";
        TargetLabel.ToolTip=target?.Label ?? TargetLabel.Text;
        UpdateWindowSelection();
    }
    private void ChangeWindowClick(object sender,RoutedEventArgs e) { if(phase==Phase.Idle)PickWindow(); }
    private void UpdateWindowSelection()
    {
        bool windowMode=WindowMode.IsChecked==true;
        WindowTargetPanel.Visibility=windowMode?Visibility.Visible:Visibility.Collapsed;
        if(!windowMode){SourceMenuButton.ToolTip="选择录制范围与显示器";if(phase==Phase.Idle){RecordText.Text="录制";StateBadge.Text="准备就绪";StatusLed.Fill=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(136,205,184));System.Windows.Automation.AutomationProperties.SetName(RecordButton,"开始录制");}return;}
        var target=activeWindow??SourceCombo.SelectedItem as CaptureTarget;
        bool valid=target!=null && Native.SameWindow(target);
        var current=valid?Native.DescribeWindow(target!.Handle,true):null;
        bool unavailable=valid && (Native.IsIconic(target!.Handle)||!Native.IsWindowVisible(target.Handle));
        bool recording=phase is Phase.Recording or Phase.Starting or Phase.Stopping;
        string state=!valid?target==null?"待选择":"窗口已关闭":unavailable?"等待恢复":phase==Phase.Paused?"已暂停":recording?"正在录制":"✓ 已选窗口";
        WindowTargetState.Text=state;
        WindowTargetTitle.Text=current?.Label??target?.Label??"尚未选择录制窗口";
        WindowTargetDetails.Text=!valid?target==null?"先选窗口，确认后再开始录制":"目标已失效，请重新选择":unavailable?"请恢复目标窗口；自动暂停的录制将随之继续":(current?.ProcessName??target!.ProcessName)+" · "+(current?.Width??target!.Width)+" × "+(current?.Height??target!.Height)+(phase==Phase.Idle?" · 点击右侧“录制”开始":" · 持续跟随此窗口");
        var converter=new System.Windows.Media.BrushConverter();
        bool ready=valid&&!unavailable;
        WindowTargetPanel.Background=(System.Windows.Media.Brush)converter.ConvertFromString(ready?"#203B3A":"#40372B")!;
        WindowTargetPanel.BorderBrush=(System.Windows.Media.Brush)converter.ConvertFromString(ready?"#6DAB9A":"#B59A6B")!;
        WindowTargetBadge.Background=(System.Windows.Media.Brush)converter.ConvertFromString(ready?"#355F53":"#655337")!;
        WindowTargetState.Foreground=(System.Windows.Media.Brush)converter.ConvertFromString(ready?"#BDFFE2":"#FFE0A8")!;
        ChangeWindowButton.Content=valid?"更换":"选择窗口";
        ChangeWindowButton.Visibility=phase==Phase.Idle?Visibility.Visible:Visibility.Collapsed;
        SourceMenuButton.ToolTip=valid?"当前窗口："+(current?.Label??target!.Label)+"\n点击切换录制范围":"点击选择录制范围";
        if(phase==Phase.Idle)
        {
            TargetLabel.Text=valid?"✓ 已选 · "+(current?.Label??target!.Label):"请选择窗口";
            TargetLabel.ToolTip=current?.Label??target?.Label;
            RecordText.Text=valid?"录制":"选窗口";
            StateBadge.Text=!valid?target==null?"待选窗口":"重新选择":unavailable?"等待恢复":"窗口就绪";
            StatusLed.Fill=(System.Windows.Media.Brush)converter.ConvertFromString(ready?"#88CDB8":"#E9BD78")!;
            System.Windows.Automation.AutomationProperties.SetName(RecordButton,valid?"开始录制所选窗口":"选择录制窗口");
        }
    }
    private void SourceActionClick(object sender,RoutedEventArgs e) { DisplayPopup.IsOpen=false;UpdateSummary(); if(RegionMode.IsChecked==true) Dispatcher.BeginInvoke(new Action(()=>_=PickRegion())); }
    private bool PickWindow()
    {
        SourcePopup.IsOpen=false;
        var picker=new WindowPicker(SourceCombo.SelectedItem as CaptureTarget??selectedWindow){Owner=this};
        if(picker.ShowDialog()!=true || picker.SelectedTarget==null)return false;
        selectedWindow=picker.SelectedTarget;RefreshSources();return SourceCombo.SelectedItem is CaptureTarget;
    }
    private async Task<bool> PickRegion()
    {
        if(selectingRegion)return false;
        if(SourceCombo.SelectedItem is not CaptureTarget { Screen: not null } target) return false;
        SourcePopup.IsOpen=false;DisplayPopup.IsOpen=false;selectingRegion=true;
        Hide();bool accepted=false,start=false;
        try
        {
            var selection=await new RegionSelectionSession().ShowAsync(this,target.Screen,region,SystemAudio.IsChecked==true,Microphone.IsChecked==true);
            if(selection!=null)
            {
                RefreshSources();SourceCombo.SelectedItem=((IEnumerable<CaptureTarget>)SourceCombo.ItemsSource).FirstOrDefault(t=>t.Screen?.DeviceName==selection.Screen.DeviceName);
                if(SourceCombo.SelectedItem==null){SetStatus("所选显示器已断开，请重新框选。");return false;}
                region=selection.Area;SystemAudio.IsChecked=selection.Sound;Microphone.IsChecked=selection.Microphone;start=selection.Start;accepted=true;UpdateSummary();
            }
        }
        catch(Exception ex){SetStatus("无法选择区域："+ex.Message);}
        finally { selectingRegion=false;Show(); Activate(); }
        if(start)_=Dispatcher.BeginInvoke(new Action(()=>_=ToggleRecording()));
        return accepted;
    }
    private async void RecordClick(object sender,RoutedEventArgs e) => await ToggleRecording();
    private async Task ToggleRecording()
    {
        if(selectingRegion)return;
        if(phase==Phase.Countdown) { countdown?.Cancel(); return; }
        if(phase is Phase.Recording or Phase.Paused) { StopRecording(); return; }
        if(phase!=Phase.Idle) return;
        SourcePopup.IsOpen=false;DisplayPopup.IsOpen=false; SettingsPopup.IsOpen=false; HistoryButton.IsChecked=false;
        if(RegionMode.IsChecked==true && region==null) { await PickRegion();return; }
        if(WindowMode.IsChecked==true && (SourceCombo.SelectedItem is not CaptureTarget chosen || !Native.SameWindow(chosen))) { PickWindow();return; }
        if(SourceCombo.SelectedItem is not CaptureTarget target) { SetStatus("请先选择一个录制目标。"); return; }
        if(WindowMode.IsChecked==true && (!Native.SameWindow(target)||Native.IsIconic(target.Handle)||!Native.IsWindowVisible(target.Handle))) { SetStatus("目标窗口已关闭、隐藏或最小化，请点击窗口图标重新确认。"); return; }
        if(WindowMode.IsChecked==true&&!WindowCaptureSupport.Check(target,out var captureError,true)){SetStatus(captureError);RefreshSources();return;}
        try
        {
            activeWindow=null;pausedForTarget=false;autoStopReason="";lastRecordingError="";
            SavePreferences(); Directory.CreateDirectory(settings.OutputFolder);
            currentPath=Path.Combine(settings.OutputFolder,$"录像_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.mp4");
            if(settings.Countdown)
            {
                if(WindowState==WindowState.Minimized)RestoreMain();
                countdown=new CancellationTokenSource(); SetPhase(Phase.Countdown);
                for(int i=3;i>0;i--) { ShowCountdown(i); await Task.Delay(1000,countdown.Token); }
            }
            if(WindowMode.IsChecked==true && (!Native.SameWindow(target)||Native.IsIconic(target.Handle)||!Native.IsWindowVisible(target.Handle)))throw new InvalidOperationException("倒计时期间目标窗口已关闭、隐藏或最小化，请恢复窗口后重试。");
            if(WindowMode.IsChecked==true&&!WindowCaptureSupport.Check(target,out captureError,true))throw new InvalidOperationException(captureError);
            SetPhase(Phase.Starting); SetStatus("正在初始化录制设备…"); clock.Reset();
            RecordingSourceBase source=WindowMode.IsChecked==true?new WindowRecordingSource(target.Handle):new DisplayRecordingSource(target.Screen!.DeviceName);
            var output=new OutputOptions {RecorderMode=RecorderMode.Video};
            if(WindowMode.IsChecked==true)
            {
                activeWindow=Native.DescribeWindow(target.Handle,true)??throw new InvalidOperationException("无法读取目标窗口。");
                int width=activeWindow.Width/2*2,height=activeWindow.Height/2*2;
                if(width<16||height<16)throw new InvalidOperationException("目标窗口尺寸过小，无法录制。");
                var frameSize=new ScreenSize(width,height);
                source.OutputSize=frameSize;source.Stretch=StretchMode.Uniform;source.AnchorPoint=Anchor.Center;
                output.OutputFrameSize=frameSize;output.Stretch=StretchMode.Uniform;
                ((WindowRecordingSource)source).IsBorderRequired=true;
                ((WindowRecordingSource)source).IsCursorCaptureEnabled=CaptureCursor.IsChecked==true;
            }
            if(RegionMode.IsChecked==true && region is DrawingRect rect) source.SourceRect=new ScreenRect(rect.X,rect.Y,rect.Width,rect.Height);
            var audio=new List<AudioSourceBase>();
            if(SystemAudio.IsChecked==true) audio.Add(LoopbackAudioSource.Default);
            if(Microphone.IsChecked==true) audio.Add(CaptureAudioSource.Default);
            string logFolder=Path.Combine(AppContext.BaseDirectory,"诊断日志");Directory.CreateDirectory(logFolder);
            currentCaptureLog=Path.Combine(logFolder,Path.GetFileNameWithoutExtension(currentPath)+".log");
            var options=new RecorderOptions
            {
                SourceOptions=new SourceOptions { RecordingSources=new List<RecordingSourceBase>{source} },
                OutputOptions=output,
                LogOptions=new LogOptions{IsLogEnabled=true,LogFilePath=currentCaptureLog,LogSeverityLevel=LogLevel.Error},
                AudioOptions=new AudioOptions { IsAudioEnabled=audio.Count>0, AudioSources=audio, Bitrate=AudioBitrate.bitrate_128kbps, Channels=AudioChannels.Stereo },
                VideoEncoderOptions=new VideoEncoderOptions
                {
                    Framerate=int.Parse(((ComboBoxItem)FpsCombo.SelectedItem).Tag.ToString()!), Bitrate=int.Parse(((ComboBoxItem)QualityCombo.SelectedItem).Tag.ToString()!),
                    IsFixedFramerate=true, IsHardwareEncodingEnabled=Hardware.IsChecked==true, IsThrottlingDisabled=false,
                    Encoder=EncoderCombo.SelectedIndex==1?new H265VideoEncoder { BitrateMode=H265BitrateControlMode.CBR, EncoderProfile=H265Profile.Main }:new H264VideoEncoder { BitrateMode=H264BitrateControlMode.CBR, EncoderProfile=H264Profile.Main },
                    IsMp4FastStartEnabled=true
                },
                MouseOptions=new MouseOptions { IsMousePointerEnabled=CaptureCursor.IsChecked==true, IsMouseClicksDetected=ClickHighlight.IsChecked==true, MouseLeftClickDetectionColor="#4F8BFF", MouseRightClickDetectionColor="#FF9E43", MouseClickDetectionRadius=18, MouseClickDetectionDuration=220 }
            };
            var active=Recorder.CreateRecorder(options); recorder=active;
            active.OnStatusChanged += (_,args) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if(recorder!=active || phase==Phase.Stopping) return;
                string status=args.Status.ToString();
                if(status=="Recording") { clock.Start(); SetPhase(Phase.Recording); SetStatus(activeWindow==null?"正在录制，文件保存在本机":"正在跟随窗口："+activeWindow.Label); }
                else if(status=="Paused") { clock.Stop(); SetPhase(Phase.Paused); SetStatus(pausedForTarget?"目标窗口已最小化或隐藏，恢复窗口后自动继续。":"已暂停，点击继续可接着录制"); }
            }));
            active.OnRecordingComplete += (_,args) => Dispatcher.BeginInvoke(new Action(()=>Finish(active,null)));
            active.OnRecordingFailed += (_,args) => Dispatcher.BeginInvoke(new Action(()=>Finish(active,args.Error)));
            Native.Exclude(this);
            bar=new RecordingBar(TogglePause,StopRecording,RestoreMain); bar.Show(); bar.Update("00:00:00",false);
            if(RegionMode.IsChecked==true && region is DrawingRect selectedRegion)
            {
                var bounds=target.Screen!.Bounds;
                var desktopRegion=new DrawingRect(bounds.X+selectedRegion.X,bounds.Y+selectedRegion.Y,selectedRegion.Width,selectedRegion.Height);
                regionFrame=new RegionFrame(desktopRegion);regionFrame.Show();bar.AnchorNear(desktopRegion,target.Screen);
            }
            if(settings.Minimize) WindowState=WindowState.Minimized;
            active.Record(currentPath);
        }
        catch(OperationCanceledException) { ResetRecording(); SetStatus("已取消开始录制"); }
        catch(Exception ex) { if(recorder!=null) Finish(recorder,ex.Message); else { ResetRecording(); SetStatus("无法开始："+ex.Message); } }
        finally { countdown?.Dispose(); countdown=null; }
    }
    private void PauseClick(object sender,RoutedEventArgs e) => TogglePause();
    private void TogglePause()
    {
        if(phase==Phase.Paused && activeWindow!=null && (!Native.SameWindow(activeWindow)||Native.IsIconic(activeWindow.Handle)||!Native.IsWindowVisible(activeWindow.Handle)))
        {SetStatus("请先恢复目标窗口，再继续录制。");return;}
        try { if(phase==Phase.Recording) { recorder?.Pause(); clock.Stop(); SetPhase(Phase.Paused); } else if(phase==Phase.Paused) { recorder?.Resume(); clock.Start(); SetPhase(Phase.Recording); } }
        catch(Exception ex) { SetStatus("暂停／继续失败："+ex.Message); }
    }
    private void MonitorWindowTarget()
    {
        if(activeWindow==null || recorder==null || phase is Phase.Idle or Phase.Stopping or Phase.Countdown)return;
        if(!Native.SameWindow(activeWindow))
        {
            autoStopReason="目标窗口已关闭，已自动停止";StopRecording();return;
        }
        bool unavailable=Native.IsIconic(activeWindow.Handle)||!Native.IsWindowVisible(activeWindow.Handle);
        try
        {
            if(unavailable && phase==Phase.Recording)
            {
                pausedForTarget=true;recorder.Pause();clock.Stop();SetPhase(Phase.Paused);SetStatus("目标窗口已最小化或隐藏，恢复窗口后自动继续。");
            }
            else if(!unavailable && pausedForTarget && phase==Phase.Paused)
            {
                pausedForTarget=false;recorder.Resume();clock.Start();SetPhase(Phase.Recording);SetStatus("目标窗口已恢复，正在继续录制。");
            }
            var current=Native.DescribeWindow(activeWindow.Handle,true);
            if(current!=null){TargetLabel.Text=current.Label;TargetLabel.ToolTip=$"{current.Label}\n{current.Details}\n录制跟随此窗口，缩放时保持画面比例。";}
        }
        catch(Exception ex){SetStatus("窗口状态处理失败："+ex.Message);StopRecording();}
    }
    private void StopRecording()
    {
        if(phase is Phase.Idle or Phase.Stopping or Phase.Countdown) return;
        SetPhase(Phase.Stopping); clock.Stop(); SetStatus("正在写入视频，请稍候…");
        try { recorder?.Stop(); } catch(Exception ex) { if(recorder!=null) Finish(recorder,ex.Message); }
    }
    private void Finish(Recorder active,string? error)
    {
        if(recorder!=active) return;
        recorder=null; try { active.Dispose(); } catch { }
        ResetRecording();
        lastRecordingError=error??"";
        if(error==null) SetStatus((string.IsNullOrEmpty(autoStopReason)?"录制已保存":autoStopReason+"并保存")+" · "+Path.GetFileName(currentPath));
        else
        {
            closeAfterSave=false;
            SetStatus("录制失败，请查看错误详情");
            string detail="录制未能完成：\n"+error;
            try
            {
                if(File.Exists(currentCaptureLog)&&File.ReadAllText(currentCaptureLog).Contains("GetCaptureItem"))detail+="\n\n无法捕获这个窗口。请重新选择目标应用的外层窗口；嵌入式游戏画面可能不支持直接捕获。";
                else detail+="\n\n请查看诊断日志中的具体失败环节。";
            }
            catch { }
            detail+="\n日志："+currentCaptureLog;
            if(!inWindowChecks)MessageBox.Show(this,detail,"轻录屏",MessageBoxButton.OK,MessageBoxImage.Error);
        }
        RefreshHistory(); if(closeAfterSave) Close();
    }
    private void ResetRecording()
    {
        clock.Stop();activeWindow=null;pausedForTarget=false;SetPhase(Phase.Idle); Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle,0);
        if(bar!=null) { bar.AllowClose=true; bar.Close(); bar=null; }
        regionFrame?.Close();regionFrame=null;
        RestoreMain();
        if(closeAfterSave && recorder==null && countdown!=null) Dispatcher.BeginInvoke(new Action(Close));
    }
    private void RestoreMain() { Show(); WindowState=WindowState.Normal; Activate(); }
    private void SetStatus(string text)
    {
        StatusText.Text=text; StateBadge.ToolTip=text;
        InfoPanel.Visibility=phase is Phase.Idle or Phase.Countdown or Phase.Stopping || pausedForTarget ? Visibility.Visible : Visibility.Collapsed;
    }
    private void SetPhase(Phase value)
    {
        phase=value; bool idle=value==Phase.Idle;
        SourcePanel.IsEnabled=SourceMenuButton.IsEnabled=SourceActionButton.IsEnabled=AudioPanel.IsEnabled=OptionsPanel.IsEnabled=SettingsButton.IsEnabled=idle;
        RecordButton.IsEnabled=value is Phase.Idle or Phase.Countdown or Phase.Recording or Phase.Paused;
        RecordText.Text=value switch { Phase.Idle=>"录制", Phase.Countdown=>"取消", Phase.Stopping=>"保存", Phase.Starting=>"准备", _=>"停止" };
        RecordMark.Visibility=value==Phase.Countdown?Visibility.Collapsed:Visibility.Visible;
        RecordText.FontSize=value==Phase.Countdown?22:15;
        UpdateRecordHint();
        RecordMark.CornerRadius=new CornerRadius(value==Phase.Idle?6:3);
        System.Windows.Automation.AutomationProperties.SetName(RecordButton,RecordText.Text);
        PauseButton.IsEnabled=value is Phase.Recording or Phase.Paused; PauseButton.Content=value==Phase.Paused?"继续":"暂停";
        PauseButton.Visibility=value is Phase.Recording or Phase.Paused?Visibility.Visible:Visibility.Collapsed;
        StateBadge.Text=value switch { Phase.Idle=>"准备就绪", Phase.Countdown=>"即将开始", Phase.Starting=>"正在准备", Phase.Recording=>"正在录制", Phase.Paused=>"已暂停", _=>"正在保存" };
        StatusLed.Fill=new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value==Phase.Idle?"#88CDB8":"#FF987F"));
        if(value==Phase.Recording){var pulse=new System.Windows.Media.Animation.DoubleAnimation(1,0.25,TimeSpan.FromMilliseconds(800)){AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever,EasingFunction=new System.Windows.Media.Animation.SineEase()};StatusLed.BeginAnimation(UIElement.OpacityProperty,pulse);}else StatusLed.BeginAnimation(UIElement.OpacityProperty,null);
        if(!idle) InfoPanel.Visibility=Visibility.Collapsed;
        UpdateWindowSelection();
    }
    private void UpdateRecordHint()
    {
        RecordShortcut.Text=phase==Phase.Countdown?"点击取消":phase is Phase.Starting or Phase.Stopping?"请稍候":f6Registered?"F6":"点击";
        RecordButton.ToolTip=phase==Phase.Countdown?(f6Registered?"F6 或点击按钮取消倒计时":"点击按钮取消倒计时"):(f6Registered?"F6 开始／停止 · Ctrl + Shift + F9 也可使用":"F6 已被其他程序占用，请点击按钮开始／停止");
    }
    private void ShowCountdown(int seconds)
    {
        RecordText.Text=$"{seconds}秒";
        System.Windows.Automation.AutomationProperties.SetName(RecordButton,$"{seconds} 秒后开始录制，点击取消");
        SetStatus($"{seconds} 秒后开始，点击按钮或按 F6 可取消");
    }
    private void SavePreferences()
    {
        settings.SystemAudio=SystemAudio.IsChecked==true; settings.Microphone=Microphone.IsChecked==true; settings.Cursor=CaptureCursor.IsChecked==true; settings.Clicks=ClickHighlight.IsChecked==true; settings.Hardware=Hardware.IsChecked==true;
        settings.FpsIndex=FpsCombo.SelectedIndex; settings.QualityIndex=QualityCombo.SelectedIndex; settings.EncoderIndex=EncoderCombo.SelectedIndex; settings.Save();
    }
    private void SettingsClick(object sender,RoutedEventArgs e) { SettingsPopup.IsOpen=false; var dialog=new SettingsWindow(settings){Owner=this}; if(dialog.ShowDialog()==true) RefreshHistory(); }
    private void TitleDrag(object sender,System.Windows.Input.MouseButtonEventArgs e)
    {
        var element=e.OriginalSource as DependencyObject;
        while(element!=null) { if(element is System.Windows.Controls.Primitives.ButtonBase) return; element=element is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(element):LogicalTreeHelper.GetParent(element); }
        if(e.LeftButton==System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }
    private void MinimizeClick(object sender,RoutedEventArgs e) => WindowState=WindowState.Minimized;
    private void CloseClick(object sender,RoutedEventArgs e) => Close();
    private void PinChanged(object sender,RoutedEventArgs e) { if(initialized) Topmost=PinButton.IsChecked==true; }
    private void HistoryChanged(object sender,RoutedEventArgs e)
    {
        if(!initialized) return;
        bool expanded=HistoryButton.IsChecked==true; HistoryPanel.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
        HistoryButton.ToolTip=expanded?"收起录像列表":"录像列表";
        if(expanded) RefreshHistory();
    }
    private async Task ExportPreview()
    {
        string folder=Path.Combine(AppContext.BaseDirectory,"界面预览"); Directory.CreateDirectory(folder);
        void Save(FrameworkElement element,string name)
        {
            element.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream=File.Create(Path.Combine(folder,name+".png")); encoder.Save(stream);
        }
        await Task.Delay(350);
        Save((FrameworkElement)Content,"工具条");
        PreviewRoot.Background=System.Windows.Media.Brushes.Black; Save((FrameworkElement)Content,"黑色背景"); PreviewRoot.Background=System.Windows.Media.Brushes.Transparent;
        HistoryButton.IsChecked=true; await Task.Delay(150); Save((FrameworkElement)Content,"录像列表"); HistoryButton.IsChecked=false;
        SourcePopup.IsOpen=true; await Task.Delay(150); Save((FrameworkElement)SourcePopup.Child,"范围菜单"); SourcePopup.IsOpen=false;
        SettingsPopup.IsOpen=true; await Task.Delay(150); Save((FrameworkElement)SettingsPopup.Child,"设置菜单"); SettingsPopup.IsOpen=false;
        SetPhase(Phase.Recording); await Task.Delay(150); Save((FrameworkElement)Content,"录制状态"); SetPhase(Phase.Idle);
        var previewBar=new RecordingBar(()=>{},()=>{},()=>{}) { AllowClose=true };
        previewBar.Show(); previewBar.Update("00:01:28",false); await Task.Delay(150); Save((FrameworkElement)previewBar.Content,"悬浮控制条"); previewBar.Close();
        WindowMode.IsChecked=true;SourceCombo.SelectedItem=null;UpdateWindowSelection();
        PreviewRoot.Background=System.Windows.Media.Brushes.Black;
        await Task.Delay(150);Save((FrameworkElement)Content,"窗口待选择");
        var sample=new Window{Title="项目演示 — 产品设计稿与功能说明",Width=960,Height=640,Content=new TextBlock{Text="界面预览测试窗口"}};
        sample.Show();await Task.Delay(150);
        var sampleTarget=Native.DescribeWindow(new WindowInteropHelper(sample).Handle,true)!;
        SourceCombo.ItemsSource=new List<CaptureTarget>{sampleTarget};SourceCombo.SelectedItem=sampleTarget;
        UpdateWindowSelection();await Task.Delay(150);Save((FrameworkElement)Content,"窗口已选中");
        sample.WindowState=WindowState.Minimized;UpdateWindowSelection();await Task.Delay(150);Save((FrameworkElement)Content,"窗口已最小化");
        sample.Close();UpdateWindowSelection();await Task.Delay(150);Save((FrameworkElement)Content,"窗口已关闭");
        var regionDemo=new RegionPicker(System.Windows.Forms.Screen.PrimaryScreen!);
        regionDemo.Show();regionDemo.Width=1100;regionDemo.Height=650;await Task.Delay(150);
        ((Canvas)regionDemo.Content).Background=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(46,56,69));
        regionDemo.PreviewRegion(new Rect(60,90,878,326));await Task.Delay(150);Save((FrameworkElement)regionDemo.Content,"区域调整");regionDemo.Close();
        Application.Current.Shutdown();
    }
    private void RefreshClick(object sender,RoutedEventArgs e) => RefreshHistory();
    private void RefreshHistory()
    {
        FolderText.Text=settings.OutputFolder; FolderText.ToolTip=settings.OutputFolder;
        try
        {
            var rows=Directory.Exists(settings.OutputFolder)?new DirectoryInfo(settings.OutputFolder).EnumerateFiles("*.mp4").Where(f=>f.Length>0).OrderByDescending(f=>f.CreationTime).Take(100).Select(f=>new RecordingItem(f.FullName,f.Name,f.CreationTime.ToString("yyyy-MM-dd HH:mm"),$"{f.Length/1048576.0:F1} MB")).ToList():new List<RecordingItem>();
            HistoryList.ItemsSource=rows; EmptyText.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        }
        catch(Exception ex) { SetStatus("无法读取录像目录："+ex.Message); }
    }
    private static void Open(string path) { try { Process.Start(new ProcessStartInfo(path){UseShellExecute=true}); } catch(Exception ex) { MessageBox.Show("无法打开："+ex.Message,"轻录屏"); } }
    private void OpenFolderClick(object sender,RoutedEventArgs e) { try { Directory.CreateDirectory(settings.OutputFolder); Open(settings.OutputFolder); } catch(Exception ex) { SetStatus(ex.Message); } }
    private void PlayClick(object sender,RoutedEventArgs e) { if(((FrameworkElement)sender).DataContext is RecordingItem item) Open(item.Path); }
    private void HistoryDoubleClick(object sender,System.Windows.Input.MouseButtonEventArgs e) { if(HistoryList.SelectedItem is RecordingItem item) Open(item.Path); }
    private void LocateClick(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is RecordingItem item)
        { try { Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{item.Path}\""){UseShellExecute=true}); } catch(Exception ex) { SetStatus(ex.Message); } }
    }
}
public sealed record RecordingItem(string Path,string Name,string Created,string Size);
