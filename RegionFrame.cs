using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LightRecorder;
internal sealed class RegionFrame : Window
{
    internal RegionFrame(System.Drawing.Rectangle area)
    {
        Title="轻录屏 · 区域边框";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;Background=Brushes.Transparent;Topmost=true;ShowInTaskbar=false;ShowActivated=false;
        IsHitTestVisible=false;Focusable=false;
        Content=new Rectangle{Stroke=new SolidColorBrush(Color.FromRgb(255,116,114)),StrokeThickness=2,StrokeDashArray=new DoubleCollection{7,4},Margin=new Thickness(1)};
        SourceInitialized+=(_,_)=>
        {
            Native.MakeClickThrough(this);Native.Exclude(this);
            Native.SetWindowPos(new WindowInteropHelper(this).Handle,new IntPtr(-1),area.X-3,area.Y-3,area.Width+6,area.Height+6,0x0010|0x0040);
        };
    }
}
