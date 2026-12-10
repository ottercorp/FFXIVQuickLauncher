using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;

namespace XIVLauncher.Common;

/// <summary>
/// Class allowing the creation of a Process object based on an already held handle.
/// </summary>
public class ExistingProcess : Process
{
    public ExistingProcess(IntPtr handle)
    {
        SetHandle(handle);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetProcessHandle")]
    private static extern void SetProcessHandleInternal(Process process, SafeProcessHandle handle);

    private void SetHandle(IntPtr handle)
    {
        SetProcessHandleInternal(this, new SafeProcessHandle(handle, true));
    }
}