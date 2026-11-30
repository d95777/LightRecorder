using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightRecorder;
internal partial class WindowPicker : Window
{
    private sealed class Card
    {
        public required CaptureTarget Target; public required Border Host; public IntPtr Thumbnail;
    }
    private readonly Func<List<CaptureTarget>> provider;
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(500)};
    private readonly List<Card> cards=new();
    private List<CaptureTarget> all=new();
    private string appFilter="";
    private bool ready;
    private int ticks;
    private IntPtr preferred;
    public CaptureTarget? SelectedTarget {get;private set;}
    internal bool HasLivePreview=>cards.Any(c=>c.Thumbnail!=IntPtr.Zero);
    public WindowPicker(CaptureTarget? current=null,Func<List<CaptureTarget>>? sourceProvider=null)
    {
        provider=sourceProvider??Native.Windows;preferred=current?.Handle??IntPtr.Zero;InitializeComponent();
        Loaded+=(_,_)=>{ready=true;RefreshList();timer.Start();};
        timer.Tick+=(_,_)=>{if(++ticks%4==0)RefreshList();UpdatePreviews();};
        SizeChanged+=(_,_)=>{if(ready){LayoutCards();UpdatePreviews();}};
        Closed+=(_,_)=>{timer.Stop();ReleasePreviews();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)Close();};
    }
    private void RefreshList(bool force=false)
    {
        if(!ready)return;
        var next=provider().Where(t=>t!=null).OrderBy(t=>t.Minimized).ToList();
        bool changed=force || !next.Select(t=>(t.Handle,t.ProcessId,t.Label,t.Minimized)).SequenceEqual(all.Select(t=>(t.Handle,t.ProcessId,t.Label,t.Minimized)));
        all=next;if(changed){BuildFilters();BuildCards();}else UpdatePreviews();
    }
    private void BuildFilters()
    {
        if(appFilter!="" && !all.Any(t=>t.ProcessName==appFilter))appFilter="";
        AppFilters.Children.Clear();
        void Add(string name,string label,ImageSource? icon)
        {
            var content=new StackPanel{Orientation=Orientation.Horizontal};
            if(icon!=null)content.Children.Add(new Image{Source=icon,Width=22,Height=22,Margin=new Thickness(0,0,7,0)});
            content.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
            var button=new Button{Content=content,Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,0,7,0),ToolTip=name==""?"所有窗口":name,BorderBrush=appFilter==name?Brushes.LightSkyBlue:new SolidColorBrush(Color.FromRgb(75,91,110))};
            button.Click+=(_,_)=>{appFilter=name;BuildFilters();BuildCards();};AppFilters.Children.Add(button);
        }
        Add("","全部",null);
        foreach(var group in all.GroupBy(t=>t.ProcessName))Add(group.Key,group.Key,WindowIcons.For(group.First()));
    }
    private void BuildCards()
    {
        ReleasePreviews();CardsPanel.Children.Clear();cards.Clear();
        string query=SearchBox.Text.Trim();
        var shown=all.Where(t=>(appFilter==""||t.ProcessName==appFilter)&&(t.Label.Contains(query,StringComparison.OrdinalIgnoreCase)||t.ProcessName.Contains(query,StringComparison.OrdinalIgnoreCase))).ToList();
        foreach(var target in shown)
        {
            var stack=new StackPanel();
            var host=new Border{Height=134,Background=new SolidColorBrush(Color.FromRgb(19,26,35)),CornerRadius=new CornerRadius(4),Child=new TextBlock{Text=target.Minimized?"已最小化 · 点击恢复":"预览加载中",Foreground=Brushes.LightSlateGray,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            stack.Children.Add(host);
            var row=new Grid{Margin=new Thickness(0,10,0,0)};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(30)});row.ColumnDefinitions.Add(new ColumnDefinition());
            var icon=WindowIcons.For(target);if(icon!=null)row.Children.Add(new Image{Source=icon,Width=23,Height=23,HorizontalAlignment=HorizontalAlignment.Left});
            var title=new TextBlock{Text=target.Label,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};Grid.SetColumn(title,1);row.Children.Add(title);stack.Children.Add(row);
            var button=new Button{Content=stack,Padding=new Thickness(10),Margin=new Thickness(0,0,12,14),ToolTip=target.Label+"\n"+target.Details,BorderBrush=target.Handle==preferred?Brushes.MediumAquamarine:new SolidColorBrush(Color.FromRgb(82,99,119))};
            button.Click+=(_,_)=>Choose(target);CardsPanel.Children.Add(button);cards.Add(new Card{Target=target,Host=host});
        }
        EmptyList.Visibility=shown.Count==0?Visibility.Visible:Visibility.Collapsed;
        PickerStatus.Text=shown.Count+" 个窗口 · 点击卡片选择；Esc 取消";
        LayoutCards();Dispatcher.BeginInvoke(new Action(UpdatePreviews),DispatcherPriority.Loaded);
    }
    private void LayoutCards()
    {
        double width=Math.Max(220,(Math.Max(720,GalleryScroll.ViewportWidth)-38)/3);
        foreach(Button button in CardsPanel.Children){button.Width=width;((StackPanel)button.Content).Width=width-26;}
    }
    private void SearchChanged(object sender,TextChangedEventArgs e){if(ready)BuildCards();}
    private void RefreshClick(object sender,RoutedEventArgs e)=>RefreshList(true);
    private void GalleryScrolled(object sender,ScrollChangedEventArgs e){if(ready){LayoutCards();UpdatePreviews();}}
    private void ReleasePreviews(){foreach(var card in cards)if(card.Thumbnail!=IntPtr.Zero){Native.DwmUnregisterThumbnail(card.Thumbnail);card.Thumbnail=IntPtr.Zero;}}
    private void UpdatePreviews()
    {
        if(!ready || PresentationSource.FromVisual(this)?.CompositionTarget is not { } composition)return;
        var matrix=composition.TransformToDevice;
        var viewportOrigin=GalleryScroll.TranslatePoint(new Point(),PickerRoot);
        var viewport=new Rect(viewportOrigin,new Size(GalleryScroll.ActualWidth-18,GalleryScroll.ActualHeight));
        foreach(var card in cards)
        {
            if(!Native.SameWindow(card.Target)||Native.IsIconic(card.Target.Handle)){HidePreview(card);continue;}
            var origin=card.Host.TranslatePoint(new Point(),PickerRoot);
            var box=new Rect(origin,new Size(Math.Max(1,card.Host.ActualWidth),Math.Max(1,card.Host.ActualHeight)));
            if(!viewport.IntersectsWith(box)){HidePreview(card);continue;}
            if(card.Thumbnail==IntPtr.Zero && Native.DwmRegisterThumbnail(new WindowInteropHelper(this).Handle,card.Target.Handle,out card.Thumbnail)!=0){((TextBlock)card.Host.Child).Text="暂无预览 · 点击选择";continue;}
            if(Native.DwmQueryThumbnailSourceSize(card.Thumbnail,out var size)!=0 || size.Width<1||size.Height<1)continue;
            double ratio=Math.Min(box.Width/size.Width,box.Height/size.Height);
            var full=new Rect(box.Left+(box.Width-size.Width*ratio)/2,box.Top+(box.Height-size.Height*ratio)/2,size.Width*ratio,size.Height*ratio);
            var visible=Rect.Intersect(full,viewport);if(visible.IsEmpty){HidePreview(card);continue;}
            var p=matrix.Transform(new Point(visible.Left+PickerRoot.Margin.Left,visible.Top+PickerRoot.Margin.Top));
            var end=matrix.Transform(new Point(visible.Right+PickerRoot.Margin.Left,visible.Bottom+PickerRoot.Margin.Top));
            var properties=new Native.ThumbnailProperties{Flags=1|2|4|8|16,Destination=new Native.RECT{Left=(int)p.X,Top=(int)p.Y,Right=(int)end.X,Bottom=(int)end.Y},Source=new Native.RECT{Left=(int)((visible.Left-full.Left)/ratio),Top=(int)((visible.Top-full.Top)/ratio),Right=(int)((visible.Right-full.Left)/ratio),Bottom=(int)((visible.Bottom-full.Top)/ratio)},Opacity=255,Visible=true,ClientOnly=false};
            if(Native.DwmUpdateThumbnailProperties(card.Thumbnail,ref properties)==0)card.Host.Child.Visibility=Visibility.Hidden;
        }
    }
    private void HidePreview(Card card)
    {
        if(card.Thumbnail==IntPtr.Zero)return;var props=new Native.ThumbnailProperties{Flags=8,Visible=false};Native.DwmUpdateThumbnailProperties(card.Thumbnail,ref props);
    }
    private void Choose(CaptureTarget target)
    {
        if(!Native.SameWindow(target)){PickerStatus.Text="这个窗口已关闭，请选择其他窗口。";RefreshList(true);return;}
        if(Native.IsIconic(target.Handle)){Native.ShowWindowAsync(target.Handle,9);PickerStatus.Text="已恢复窗口，请确认画面后再次点击选择。";return;}
        var current=Native.DescribeWindow(target.Handle,true);
        if(current==null||!Native.IsWindowVisible(target.Handle)||current.Width<=16||current.Height<=16){PickerStatus.Text="窗口暂时不可用，请重新选择。";return;}
        if(!WindowCaptureSupport.Check(current,out var error,true)){PickerStatus.Text=error;return;}
        SelectedTarget=current;DialogResult=true;
    }
}
