using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace LightRecorder;
internal static class Native
{
    [DllImport("user32.dll",SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] internal static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr hwnd);
    internal static string CaptureWindowInfo(IntPtr hwnd)=>$"handle={hwnd.ToInt64()}, root={GetAncestor(hwnd,2).ToInt64()}, parent={GetParent(hwnd).ToInt64()}, style=0x{GetWindowLongPtr(hwnd,-16).ToInt64():X}, exstyle=0x{GetWindowLongPtr(hwnd,-20).ToInt64():X}";
    [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd,int index,IntPtr value);
    internal static void MakeClickThrough(Window window)
    {
        var handle=new WindowInteropHelper(window).Handle;
        SetWindowLongPtr(handle,-20,new IntPtr(GetWindowLongPtr(handle,-20).ToInt64()|0x20|0x80|0x08000000));
    }
    [DllImport("dwmapi.dll", EntryPoint="DwmGetWindowAttribute")] private static extern int GetCloaked(IntPtr hwnd,int attribute,out int value,int size);
    [DllImport("dwmapi.dll", EntryPoint="DwmGetWindowAttribute")] private static extern int GetFrame(IntPtr hwnd,int attribute,out RECT value,int size);
    [DllImport("dwmapi.dll")] internal static extern int DwmRegisterThumbnail(IntPtr destination,IntPtr source,out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] internal static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] internal static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail,out SIZE size);
    [DllImport("dwmapi.dll")] internal static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref ThumbnailProperties properties);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct SIZE { public int Width,Height; }
    [StructLayout(LayoutKind.Sequential)] internal struct ThumbnailProperties
    {
        public uint Flags; public RECT Destination; public RECT Source; public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }
    internal static void Exclude(Window window) => SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, 0x11);
    internal static List<CaptureTarget> Windows()=>VisibleWindows(true);
    internal static List<CaptureTarget> VisibleWindows(bool requireCapturable)
    {
        var result = new List<CaptureTarget>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || (GetWindowLongPtr(hwnd,-20).ToInt64() & 0x80)!=0) return true;
            if(GetCloaked(hwnd,14,out var cloaked,4)==0 && cloaked!=0) return true;
            var target=DescribeWindow(hwnd);
            if(target!=null && (!requireCapturable || WindowCaptureSupport.Check(target,out var captureError))) result.Add(target);
            return true;
        }, IntPtr.Zero);
        return result;
    }
    internal static bool SameWindow(CaptureTarget target)
    {
        if(!IsWindow(target.Handle)) return false;
        GetWindowThreadProcessId(target.Handle,out var pid);
        return pid==target.ProcessId;
    }
    internal static CaptureTarget? DescribeWindow(IntPtr hwnd,bool includeOwn=false)
    {
        if(!IsWindow(hwnd)) return null;
        GetWindowThreadProcessId(hwnd,out var pid);
        if(pid==0 || (!includeOwn && pid==Environment.ProcessId)) return null;
        var title=new StringBuilder(1024); GetWindowText(hwnd,title,title.Capacity);
        if(title.Length==0) return null;
        if(GetFrame(hwnd,9,out var bounds,Marshal.SizeOf<RECT>())!=0) GetWindowRect(hwnd,out bounds);
        string app="应用";
        try { using var process=Process.GetProcessById((int)pid); app=process.ProcessName; } catch { }
        return new CaptureTarget(title.ToString(),null,hwnd) { ProcessId=pid,ProcessName=app,Width=Math.Max(0,bounds.Right-bounds.Left),Height=Math.Max(0,bounds.Bottom-bounds.Top),Minimized=IsIconic(hwnd) };
    }
}
internal record CaptureTarget(string Label, System.Windows.Forms.Screen? Screen, IntPtr Handle)
{
    public uint ProcessId {get;init;}
    public string ProcessName {get;init;}="";
    public int Width {get;init;}
    public int Height {get;init;}
    public bool Minimized {get;init;}
    public string Details=>$"{ProcessName} · {(Minimized?"已最小化":$"{Width} × {Height}")}";
    public override string ToString()=>Label;
}
