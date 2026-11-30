using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DrawingRect = System.Drawing.Rectangle;

namespace LightRecorder;
internal sealed class RegionPicker : Window
{
    private readonly Canvas canvas=new(){Background=new SolidColorBrush(Color.FromArgb(1,0,0,0))};
    private readonly System.Windows.Forms.Screen screen;
    private readonly Path shade=new(){Fill=new SolidColorBrush(Color.FromArgb(105,8,13,20)),IsHitTestVisible=false};
    private readonly Rectangle selection=new(){Stroke=new SolidColorBrush(Color.FromRgb(255,116,114)),StrokeThickness=2,StrokeDashArray=new DoubleCollection{7,4},IsHitTestVisible=false};
    private readonly Rectangle[] handles=new Rectangle[8];
    private readonly Border toolbar;
    private readonly TextBlock dimensions=new(){FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,MinWidth=110};
    private readonly CheckBox systemAudio,microphone;
    private readonly TextBlock hint=new(){Text="拖动框选区域 · 拖动内部移动 · 拖动边角调整 · Esc 取消",Foreground=Brushes.White,FontSize=14,IsHitTestVisible=false};
    private Rect box=Rect.Empty,original;
    private Point down;
    private string drag="";
    public DrawingRect? Selected {get;private set;}
    public bool StartRequested {get;private set;}
    internal System.Windows.Forms.Screen CaptureScreen=>screen;
    internal event Action<RegionPicker,bool>? SelectionFinished;
    internal event Action<RegionPicker>? SelectionStarted;
    public bool SystemAudioEnabled=>systemAudio.IsChecked==true;
    public bool MicrophoneEnabled=>microphone.IsChecked==true;
    public RegionPicker(System.Windows.Forms.Screen screen,DrawingRect? initial=null,bool sound=true,bool mic=false)
    {
        this.screen=screen;
        Title="选择录制区域";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;Topmost=true;ShowInTaskbar=false;Cursor=Cursors.Cross;
        Content=canvas;canvas.Children.Add(shade);canvas.Children.Add(selection);
        for(int i=0;i<8;i++){handles[i]=new Rectangle{Width=8,Height=8,Fill=new SolidColorBrush(Color.FromRgb(255,137,133)),IsHitTestVisible=false};canvas.Children.Add(handles[i]);}
        var hintBox=new Border{Background=new SolidColorBrush(Color.FromRgb(31,40,52)),Padding=new Thickness(14,10,14,10),CornerRadius=new CornerRadius(7),Child=hint,IsHitTestVisible=false};Canvas.SetLeft(hintBox,20);Canvas.SetTop(hintBox,20);canvas.Children.Add(hintBox);
        var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(dimensions);
        Button Make(string title,Action action,bool accent=false){var b=new Button{Content=title,Padding=new Thickness(11,8,11,8),Margin=new Thickness(8,0,0,0)};if(accent)b.Style=(Style)FindResource("AccentButton");b.Click+=(_,e)=>{e.Handled=true;action();};row.Children.Add(b);return b;}
        Make("重选",()=>{box=Rect.Empty;Draw();});
        systemAudio=new CheckBox{Content="系统声音",IsChecked=sound,Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center};row.Children.Add(systemAudio);
        microphone=new CheckBox{Content="麦克风",IsChecked=mic,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};row.Children.Add(microphone);
        Make("使用区域",()=>Confirm(false));Make("录制",()=>Confirm(true),true);Make("×",()=>Complete(false)).ToolTip="取消选择";
        toolbar=new Border{Background=(Brush)FindResource("FaceBrush"),BorderBrush=new SolidColorBrush(Color.FromRgb(113,129,150)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(14,9,14,9),Child=row,Visibility=Visibility.Collapsed};canvas.Children.Add(toolbar);
        SourceInitialized+=(_,_)=>{var b=screen.Bounds;Native.SetWindowPos(new WindowInteropHelper(this).Handle,new IntPtr(-1),b.X,b.Y,b.Width,b.Height,0x0040);};
        Loaded+=(_,_)=>{var bounds=screen.Bounds;Native.SetWindowPos(new WindowInteropHelper(this).Handle,new IntPtr(-1),bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0040);if(initial is DrawingRect r){var a=canvas.PointFromScreen(new Point(bounds.X+r.X,bounds.Y+r.Y));var b=canvas.PointFromScreen(new Point(bounds.X+r.Right,bounds.Y+r.Bottom));box=new Rect(a,b);}Draw();};
        SizeChanged+=(_,_)=>Draw();
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape)Complete(false);else if(e.Key==Key.Enter&&!box.IsEmpty)Confirm(false);};
        canvas.MouseLeftButtonDown+=BeginDrag;canvas.MouseMove+=MoveDrag;canvas.MouseLeftButtonUp+=EndDrag;
    }
    private bool InToolbar(DependencyObject? node){while(node!=null){if(node==toolbar)return true;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);}return false;}
    private Point Clamp(Point p)=>new(Math.Clamp(p.X,0,Math.Max(0,canvas.ActualWidth)),Math.Clamp(p.Y,0,Math.Max(0,canvas.ActualHeight)));
    private string Hit(Point p)
    {
        if(box.IsEmpty)return "new";
        bool x=p.X>=box.Left-9&&p.X<=box.Right+9,y=p.Y>=box.Top-9&&p.Y<=box.Bottom+9;
        if(!x||!y)return "new";
        string h=Math.Abs(p.X-box.Left)<9?"l":Math.Abs(p.X-box.Right)<9?"r":"";
        string v=Math.Abs(p.Y-box.Top)<9?"t":Math.Abs(p.Y-box.Bottom)<9?"b":"";
        return h+v!=""?h+v:box.Contains(p)?"move":"new";
    }
    private void BeginDrag(object sender,MouseButtonEventArgs e)
    {
        if(InToolbar(e.OriginalSource as DependencyObject))return;
        BeginSelection(e.GetPosition(canvas));canvas.CaptureMouse();e.Handled=true;
    }
    internal void BeginSelection(Point point){SelectionStarted?.Invoke(this);down=Clamp(point);original=box;drag=Hit(down);if(drag=="new")box=new Rect(down,down);Draw();}
    private void MoveDrag(object sender,MouseEventArgs e)
    {
        if(InToolbar(e.OriginalSource as DependencyObject)&&drag==""){Cursor=Cursors.Arrow;return;}
        var p=Clamp(e.GetPosition(canvas));
        if(drag==""){string h=Hit(p);Cursor=h=="move"?Cursors.SizeAll:h=="l"||h=="r"?Cursors.SizeWE:h=="t"||h=="b"?Cursors.SizeNS:h=="lt"||h=="rb"?Cursors.SizeNWSE:h=="rt"||h=="lb"?Cursors.SizeNESW:Cursors.Cross;return;}
        DragSelection(p);
    }
    internal void DragSelection(Point point)
    {
        var p=Clamp(point);if(drag=="")return;
        if(drag=="new")box=new Rect(down,p);
        else if(drag=="move")box=new Rect(Math.Clamp(original.Left+p.X-down.X,0,Math.Max(0,canvas.ActualWidth-original.Width)),Math.Clamp(original.Top+p.Y-down.Y,0,Math.Max(0,canvas.ActualHeight-original.Height)),original.Width,original.Height);
        else
        {
            double l=original.Left,r=original.Right,t=original.Top,b=original.Bottom;
            if(drag.Contains('l'))l=Math.Min(p.X,r-16);if(drag.Contains('r'))r=Math.Max(p.X,l+16);
            if(drag.Contains('t'))t=Math.Min(p.Y,b-16);if(drag.Contains('b'))b=Math.Max(p.Y,t+16);
            box=new Rect(new Point(l,t),new Point(r,b));
        }
        Draw();
    }
    private void EndDrag(object sender,MouseButtonEventArgs e)
    {
        if(drag=="")return;EndSelection();e.Handled=true;
    }
    internal void EndSelection(){drag="";canvas.ReleaseMouseCapture();if(box.Width<16||box.Height<16)box=Rect.Empty;Draw();}
    private void Draw()
    {
        if(canvas.ActualWidth<=0||canvas.ActualHeight<=0)return;
        var mask=new GeometryGroup{FillRule=FillRule.EvenOdd};mask.Children.Add(new RectangleGeometry(new Rect(0,0,canvas.ActualWidth,canvas.ActualHeight)));
        bool has=!box.IsEmpty&&box.Width>=1&&box.Height>=1;
        if(has)mask.Children.Add(new RectangleGeometry(box));shade.Data=mask;
        selection.Visibility=has?Visibility.Visible:Visibility.Collapsed;
        foreach(var h in handles)h.Visibility=has?Visibility.Visible:Visibility.Collapsed;
        toolbar.Visibility=has&&drag==""?Visibility.Visible:Visibility.Collapsed;
        if(!has)return;
        Canvas.SetLeft(selection,box.Left);Canvas.SetTop(selection,box.Top);selection.Width=box.Width;selection.Height=box.Height;
        Point[] points={box.TopLeft,new(box.Left+box.Width/2,box.Top),box.TopRight,new(box.Right,box.Top+box.Height/2),box.BottomRight,new(box.Left+box.Width/2,box.Bottom),box.BottomLeft,new(box.Left,box.Top+box.Height/2)};
        for(int i=0;i<8;i++){Canvas.SetLeft(handles[i],points[i].X-4);Canvas.SetTop(handles[i],points[i].Y-4);}
        var selected=CalculateSelected();dimensions.Text=selected.Width+" × "+selected.Height;
        toolbar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double left=Math.Clamp(box.Right-toolbar.DesiredSize.Width,0,Math.Max(0,canvas.ActualWidth-toolbar.DesiredSize.Width));
        double top=box.Bottom+14;if(top+toolbar.DesiredSize.Height>canvas.ActualHeight)top=box.Top-toolbar.DesiredSize.Height-14;
        Canvas.SetLeft(toolbar,left);Canvas.SetTop(toolbar,Math.Max(0,top));
    }
    internal DrawingRect CalculateSelected()
    {
        if(box.IsEmpty)return DrawingRect.Empty;
        var a=canvas.PointToScreen(box.TopLeft);var b=canvas.PointToScreen(box.BottomRight);
        int left=Math.Clamp((int)Math.Round(a.X)-screen.Bounds.Left,0,screen.Bounds.Width-1),top=Math.Clamp((int)Math.Round(a.Y)-screen.Bounds.Top,0,screen.Bounds.Height-1);
        int width=Math.Min(screen.Bounds.Width-left,(int)Math.Round(b.X-a.X)),height=Math.Min(screen.Bounds.Height-top,(int)Math.Round(b.Y-a.Y));
        return new DrawingRect(left,top,width-width%2,height-height%2);
    }
    internal void Confirm(bool start)
    {
        var rect=CalculateSelected();if(rect.Width<16||rect.Height<16)return;Selected=rect;StartRequested=start;Complete(true);
    }
    internal void Complete(bool accepted){if(SelectionFinished!=null)SelectionFinished(this,accepted);else DialogResult=accepted;}
    internal void ClearSelection(){box=Rect.Empty;drag="";Draw();}
    internal void SetScreenHint(int number)=>hint.Text=$"显示器 {number} · 可直接在任意屏幕框选 · 拖动边角调整 · Esc 取消";
    internal Point ScreenToLocal(Point point)=>canvas.PointFromScreen(point);
    internal void PreviewRegion(Rect rect){box=rect;Draw();}
}
