using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Screen=System.Windows.Forms.Screen;
using DrawingRect=System.Drawing.Rectangle;

namespace LightRecorder;
internal sealed record RegionSelection(Screen Screen,DrawingRect Area,bool Start,bool Sound,bool Microphone);
internal sealed class RegionSelectionSession
{
    private readonly List<RegionPicker> pickers=new();
    internal IReadOnlyList<RegionPicker> Pickers=>pickers;
    internal async Task<RegionSelection?> ShowAsync(Window owner,Screen preferred,DrawingRect? initial,bool sound,bool microphone)
    {
        var completion=new TaskCompletionSource<RegionSelection?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool closing=false;
        void DisplayChanged(object? sender,EventArgs e)=>owner.Dispatcher.BeginInvoke(new Action(()=>completion.TrySetResult(null)));
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
        try
        {
            var screens=Screen.AllScreens;
            for(int i=0;i<screens.Length;i++)
            {
                var screen=screens[i];
                var picker=new RegionPicker(screen,screen.DeviceName==preferred.DeviceName?initial:null,sound,microphone){Owner=owner};
                picker.SetScreenHint(i+1);
                picker.SelectionStarted+=active=>{foreach(var other in pickers)if(other!=active)other.ClearSelection();};
                picker.SelectionFinished+=(selected,accepted)=>completion.TrySetResult(accepted&&selected.Selected is DrawingRect area?new RegionSelection(selected.CaptureScreen,area,selected.StartRequested,selected.SystemAudioEnabled,selected.MicrophoneEnabled):null);
                picker.Closed+=(_,_)=>{if(!closing)completion.TrySetResult(null);};
                pickers.Add(picker);picker.Show();
            }
            (pickers.FirstOrDefault(p=>p.CaptureScreen.DeviceName==preferred.DeviceName)??pickers.FirstOrDefault())?.Activate();
            return await completion.Task;
        }
        finally
        {
            closing=true;Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;
            foreach(var picker in pickers)if(picker.IsVisible)picker.Close();
            pickers.Clear();
        }
    }
}
