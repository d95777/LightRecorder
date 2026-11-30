using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace LightRecorder;
internal static class WindowCaptureSupport
{
    [ComImport,Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window,ref Guid iid,out IntPtr item);
        [PreserveSig] int CreateForMonitor(IntPtr monitor,ref Guid iid,out IntPtr item);
    }
    [DllImport("combase.dll")] private static extern int RoInitialize(uint type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll",CharSet=CharSet.Unicode)] private static extern int WindowsCreateString(string value,int length,out IntPtr result);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr name,ref Guid iid,out IntPtr factory);
    private static readonly Dictionary<(IntPtr,uint),(DateTime Time,int Result)> cache=new();
    internal static bool Check(CaptureTarget target,out string error,bool refresh=false)
    {
        var key=(target.Handle,target.ProcessId);int result;
        if(!Native.SameWindow(target))result=unchecked((int)0x80070006);
        else if(!refresh&&cache.TryGetValue(key,out var previous)&&(DateTime.UtcNow-previous.Time).TotalSeconds<5)result=previous.Result;
        else
        {
            result=Probe(target.Handle);
            if(cache.Count>512)cache.Clear();cache[key]=(DateTime.UtcNow,result);
        }
        error=result>=0?"":$"此窗口无法由 Windows 窗口捕获接口录制（0x{result:X8}）。请重新选择可预览的外层窗口。";
        return result>=0;
    }
    private static int Probe(IntPtr window)
    {
        int initialized=RoInitialize(0);IntPtr name=IntPtr.Zero,factory=IntPtr.Zero,item=IntPtr.Zero;object? interop=null;
        try
        {
            const string className="Windows.Graphics.Capture.GraphicsCaptureItem";
            int hr=WindowsCreateString(className,className.Length,out name);if(hr<0)return hr;
            var factoryId=new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
            hr=RoGetActivationFactory(name,ref factoryId,out factory);if(hr<0)return hr;
            interop=Marshal.GetObjectForIUnknown(factory);
            var itemId=new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            return ((ICaptureItemInterop)interop).CreateForWindow(window,ref itemId,out item);
        }
        catch(COMException ex){return ex.HResult;}
        catch(Exception){return unchecked((int)0x80004005);}
        finally
        {
            if(item!=IntPtr.Zero)Marshal.Release(item);
            if(interop!=null&&Marshal.IsComObject(interop))Marshal.ReleaseComObject(interop);
            if(factory!=IntPtr.Zero)Marshal.Release(factory);
            if(name!=IntPtr.Zero)WindowsDeleteString(name);
            if(initialized>=0)RoUninitialize();
        }
    }
}
