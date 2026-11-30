using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LightRecorder;
internal partial class RecordingBar : Window
{
    public bool AllowClose { get; set; }
    public RecordingBar(Action onPause, Action onStop, Action onShow)
    {
        InitializeComponent();
        Left=SystemParameters.WorkArea.Right-Width-20; Top=SystemParameters.WorkArea.Top+16;
        BarPause.Click+=(_,_)=>onPause();
        BarStop.Click+=(_,_)=>{BarStop.IsEnabled=false;BarPause.IsEnabled=false;onStop();};
        BarShow.Click+=(_,_)=>onShow();
        MouseLeftButtonDown+=(_,e)=>
        {
            var element=e.OriginalSource as DependencyObject;
            while(element!=null)
            {
                if(element is ButtonBase) return;
                element=element is Visual?VisualTreeHelper.GetParent(element):LogicalTreeHelper.GetParent(element);
            }
            DragMove();
        };
        SourceInitialized+=(_,_)=>Native.Exclude(this);
        Closing+=(_,e)=>{if(!AllowClose)e.Cancel=true;};
    }
    public void Update(string value,bool paused,bool waitingForTarget=false)
    {
        BarTimer.Text=value;BarPause.Content=waitingForTarget?"等待":paused?"继续":"暂停";
        BarPause.IsEnabled=!waitingForTarget&&BarStop.IsEnabled;
        BarPause.ToolTip=waitingForTarget?"目标窗口已最小化或隐藏，恢复后自动继续。":null;
    }
    internal void AnchorNear(System.Drawing.Rectangle area,System.Windows.Forms.Screen screen)
    {
        var scale=PresentationSource.FromVisual(this)!.CompositionTarget.TransformToDevice;
        int width=(int)(ActualWidth*scale.M11),height=(int)(ActualHeight*scale.M22);
        var bounds=screen.Bounds;
        int left=Math.Clamp(area.Right-width,bounds.Left,Math.Max(bounds.Left,bounds.Right-width));
        int top=area.Bottom+8;
        if(top+height>bounds.Bottom)top=area.Top-height-8;
        top=Math.Clamp(top,bounds.Top,Math.Max(bounds.Top,bounds.Bottom-height));
        Native.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(this).Handle,new IntPtr(-1),left,top,width,height,0x0010);
    }
}
