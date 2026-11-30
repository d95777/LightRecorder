using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace LightRecorder;
internal static class WindowIcons
{
    private static readonly Dictionary<string,ImageSource?> cache=new();
    internal static ImageSource? For(CaptureTarget target)
    {
        if(cache.TryGetValue(target.ProcessName,out var existing))return existing;
        ImageSource? result=null;
        try
        {
            using var process=Process.GetProcessById((int)target.ProcessId);
            var path=process.MainModule?.FileName;
            using var icon=path==null?null:System.Drawing.Icon.ExtractAssociatedIcon(path);
            if(icon!=null){result=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(32,32));result.Freeze();}
        }
        catch { }
        cache[target.ProcessName]=result;return result;
    }
}
