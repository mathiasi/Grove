using System.Runtime.InteropServices;

namespace Grove.Core.VisualStudio;

/// <summary>A Visual Studio instance with a solution open.</summary>
public sealed record RunningSolution(int ProcessId, string SolutionPath, nint MainWindow);

/// <summary>
/// Finds running Visual Studio instances through the Running Object Table ("!VisualStudio.DTE.x.y:pid")
/// and reads <c>DTE.Solution.FullName</c> / <c>DTE.MainWindow.HWnd</c> via IDispatch. COM is called
/// through vtable function pointers because built-in <c>dynamic</c> COM does not survive trimming.
/// An elevated Visual Studio is not visible from a non-elevated process.
/// </summary>
public static unsafe partial class VsInstanceLocator
{
    private const string DtePrefix = "!VisualStudio.DTE.";
    private const int RpcCallRejected = unchecked((int)0x80010001);
    private const int RpcServerCallRetryLater = unchecked((int)0x8001010A);
    private const int MaxAttempts = 5;
    private const int RetryDelayMs = 100;
    private const ushort DispatchPropertyGet = 2;
    private const ushort VtI4 = 3;
    private const ushort VtBstr = 8;
    private const ushort VtDispatch = 9;
    private const ushort VtI8 = 20;
    private const ushort VtInt = 22;

    private static readonly Guid IidDispatch = new("00020400-0000-0000-C000-000000000046");

    /// <summary>All Visual Studio instances that have a solution open.</summary>
    public static IReadOnlyList<RunningSolution> FindRunning()
    {
        var result = new List<RunningSolution>();
        nint rot = 0, enumerator = 0, bindContext = 0;
        try
        {
            if (GetRunningObjectTable(0, out rot) < 0 || CreateBindCtx(0, out bindContext) < 0)
            {
                return result;
            }

            // IRunningObjectTable::EnumRunning (slot 9)
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(rot)[9])(rot, &enumerator) < 0)
            {
                return result;
            }

            while (true)
            {
                nint moniker = 0;
                uint fetched = 0;

                // IEnumMoniker::Next (slot 3)
                if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Vtbl(enumerator)[3])(enumerator, 1, &moniker, &fetched) != 0 || fetched == 0)
                {
                    break;
                }

                try
                {
                    if (TryReadInstance(rot, bindContext, moniker) is { } running)
                    {
                        result.Add(running);
                    }
                }
                finally
                {
                    Release(moniker);
                }
            }
        }
        finally
        {
            Release(enumerator);
            Release(bindContext);
            Release(rot);
        }

        return result;
    }

    /// <summary>The instance that has <paramref name="solutionPath"/> open, or null.</summary>
    public static RunningSolution? Find(string solutionPath)
    {
        var target = PathUtil.Normalize(solutionPath);
        return FindRunning().FirstOrDefault(r => PathUtil.Comparer.Equals(r.SolutionPath, target));
    }

    /// <summary>Restores and brings a window to the front, working around the foreground lock where possible.</summary>
    public static bool Activate(nint window)
    {
        if (window == 0 || !IsWindow(window))
        {
            return false;
        }

        if (IsIconic(window))
        {
            ShowWindow(window, 9); // SW_RESTORE
        }

        if (SetForegroundWindow(window) && GetForegroundWindow() == window)
        {
            return true;
        }

        // A background process may not take the foreground; borrow the foreground thread's input state.
        var foreground = GetForegroundWindow();
        var foregroundThread = GetWindowThreadProcessId(foreground, null);
        var currentThread = GetCurrentThreadId();
        if (foregroundThread != 0 && foregroundThread != currentThread && AttachThreadInput(currentThread, foregroundThread, true))
        {
            BringWindowToTop(window);
            SetForegroundWindow(window);
            AttachThreadInput(currentThread, foregroundThread, false);
        }

        if (GetForegroundWindow() == window)
        {
            return true;
        }

        SwitchToThisWindow(window, true);
        return GetForegroundWindow() == window;
    }

    private static RunningSolution? TryReadInstance(nint rot, nint bindContext, nint moniker)
    {
        nint namePtr = 0;

        // IMoniker::GetDisplayName (slot 20)
        if (((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Vtbl(moniker)[20])(moniker, bindContext, 0, &namePtr) < 0 || namePtr == 0)
        {
            return null;
        }

        var name = Marshal.PtrToStringUni(namePtr) ?? string.Empty;
        Marshal.FreeCoTaskMem(namePtr);
        if (!name.StartsWith(DtePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var colon = name.LastIndexOf(':');
        _ = int.TryParse(colon >= 0 ? name[(colon + 1)..] : string.Empty, out var processId);

        nint unknown = 0;

        // IRunningObjectTable::GetObject (slot 6)
        if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Vtbl(rot)[6])(rot, moniker, &unknown) < 0 || unknown == 0)
        {
            return null;
        }

        nint dte = 0;
        try
        {
            if (QueryInterface(unknown, IidDispatch, out dte) < 0)
            {
                return null;
            }

            var solutionPath = string.Empty;
            if (TryGetDispatch(dte, "Solution", out var solution))
            {
                try
                {
                    solutionPath = TryGetString(solution, "FullName") ?? string.Empty;
                }
                finally
                {
                    Release(solution);
                }
            }

            if (solutionPath.Length == 0)
            {
                return null;
            }

            nint window = 0;
            if (TryGetDispatch(dte, "MainWindow", out var mainWindow))
            {
                try
                {
                    window = TryGetInteger(mainWindow, "HWnd") ?? 0;
                }
                finally
                {
                    Release(mainWindow);
                }
            }

            return new RunningSolution(processId, PathUtil.Normalize(solutionPath), window);
        }
        catch (Exception ex) when (ex is ArgumentException or COMException)
        {
            return null;
        }
        finally
        {
            Release(dte);
            Release(unknown);
        }
    }

    private static bool TryGetDispatch(nint dispatch, string name, out nint result)
    {
        result = 0;
        if (!TryInvoke(dispatch, name, DispatchPropertyGet, out var value))
        {
            return false;
        }

        if (value.Type == VtDispatch && value.Pointer != 0)
        {
            // Keep the reference VariantClear would release.
            AddRef(value.Pointer);
            result = value.Pointer;
        }

        _ = VariantClear(&value);
        return result != 0;
    }

    private static string? TryGetString(nint dispatch, string name)
    {
        if (!TryInvoke(dispatch, name, DispatchPropertyGet, out var value))
        {
            return null;
        }

        var text = value.Type == VtBstr ? Marshal.PtrToStringBSTR(value.Pointer) : null;
        _ = VariantClear(&value);
        return text;
    }

    private static nint? TryGetInteger(nint dispatch, string name)
    {
        if (!TryInvoke(dispatch, name, DispatchPropertyGet, out var value))
        {
            return null;
        }

        nint? number = value.Type switch
        {
            VtI4 or VtInt => (int)(long)value.Pointer,
            VtI8 => value.Pointer,
            _ => null,
        };
        _ = VariantClear(&value);
        return number;
    }

    private static bool TryInvoke(nint dispatch, string name, ushort flags, out Variant result)
    {
        result = default;
        var iidNull = Guid.Empty;
        var dispId = 0;
        var hr = 0;
        fixed (char* namePtr = name)
        {
            var names = (nint)namePtr;
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                // IDispatch::GetIDsOfNames (slot 5)
                hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, uint, uint, int*, int>)Vtbl(dispatch)[5])(dispatch, &iidNull, &names, 1, 0, &dispId);
                if (!IsBusy(hr))
                {
                    break;
                }

                Thread.Sleep(RetryDelayMs);
            }
        }

        if (hr < 0)
        {
            return false;
        }

        var parameters = default(DispParams);
        Variant value = default;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            // IDispatch::Invoke (slot 6)
            hr = ((delegate* unmanaged[Stdcall]<nint, int, Guid*, uint, ushort, DispParams*, Variant*, nint, uint*, int>)Vtbl(dispatch)[6])(
                dispatch, dispId, &iidNull, 0, flags, &parameters, &value, 0, null);
            if (!IsBusy(hr))
            {
                break;
            }

            Thread.Sleep(RetryDelayMs);
        }

        result = value;
        return hr >= 0;
    }

    /// <summary>Visual Studio rejects calls while it is busy (e.g. a modal dialog); such calls are retried briefly.</summary>
    private static bool IsBusy(int hr) => hr is RpcCallRejected or RpcServerCallRetryLater;

    private static nint* Vtbl(nint comObject) => *(nint**)comObject;

    private static void AddRef(nint comObject) =>
        ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(comObject)[1])(comObject);

    private static void Release(nint comObject)
    {
        if (comObject != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(comObject)[2])(comObject);
        }
    }

    private static int QueryInterface(nint comObject, Guid iid, out nint result)
    {
        nint found = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Vtbl(comObject)[0])(comObject, &iid, &found);
        result = found;
        return hr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Variant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public nint Pointer;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispParams
    {
        public nint Args;
        public nint NamedArgs;
        public uint ArgCount;
        public uint NamedArgCount;
    }

    [LibraryImport("ole32.dll")]
    private static partial int GetRunningObjectTable(uint reserved, out nint runningObjectTable);

    [LibraryImport("ole32.dll")]
    private static partial int CreateBindCtx(uint reserved, out nint bindContext);

    [LibraryImport("oleaut32.dll")]
    private static partial int VariantClear(Variant* variant);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BringWindowToTop(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, uint* processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool doAttach);

    [LibraryImport("user32.dll")]
    private static partial void SwitchToThisWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool altTab);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
