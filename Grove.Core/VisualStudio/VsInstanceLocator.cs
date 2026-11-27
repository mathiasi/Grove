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
    public static IReadOnlyList<RunningSolution> FindRunning() => FindRunning(null);

    /// <summary>All Visual Studio instances that have a solution open; <paramref name="notes"/> collects what was seen.</summary>
    public static IReadOnlyList<RunningSolution> FindRunning(List<string>? notes)
    {
        var result = new List<RunningSolution>();
        nint rot = 0, enumerator = 0, bindContext = 0;
        var entries = 0;
        try
        {
            var hr = GetRunningObjectTable(0, out rot);
            if (hr < 0 || CreateBindCtx(0, out bindContext) < 0)
            {
                notes?.Add($"GetRunningObjectTable failed: 0x{hr:X8}");
                return result;
            }

            // IRunningObjectTable::EnumRunning (slot 9)
            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(rot)[9])(rot, &enumerator);
            if (hr < 0)
            {
                notes?.Add($"EnumRunning failed: 0x{hr:X8}");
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

                entries++;
                try
                {
                    if (TryReadInstance(rot, bindContext, moniker, notes) is { } running)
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

        notes?.Add($"{entries} ROT entries; open solutions: {(result.Count == 0 ? "none" : string.Join(", ", result.Select(r => $"[{r.ProcessId}] {r.SolutionPath}")))}");
        return result;
    }

    /// <summary>The instance that has <paramref name="solutionPath"/> open, or null. Logs what it saw.</summary>
    public static RunningSolution? Find(string solutionPath)
    {
        var target = PathUtil.Normalize(solutionPath);
        var notes = new List<string>();
        var match = FindRunning(notes).FirstOrDefault(r => PathUtil.Comparer.Equals(r.SolutionPath, target));
        GroveLog.Write($"VS lookup for {target}: {string.Join(" | ", notes)} → {(match is null ? "no match" : $"match in [{match.ProcessId}]")}");
        return match;
    }

    /// <summary>True if <paramref name="window"/> is the foreground window.</summary>
    public static bool IsForeground(nint window) => window != 0 && GetForegroundWindow() == window;

    /// <summary>
    /// Restores and brings a window to the front. A background process is normally not allowed to
    /// take the foreground, so this tries, in order: SetForegroundWindow, borrowing the foreground
    /// thread's input state (AttachThreadInput), and an Alt key tap through SendInput (which makes this
    /// process the last one to produce input). Each step is logged.
    /// </summary>
    public static bool Activate(nint window, string context = "")
    {
        if (window == 0 || !IsWindow(window))
        {
            GroveLog.Write($"Activate{context}: window 0x{window:X} is gone");
            return false;
        }

        var steps = new List<string> { $"foreground before: {Describe(GetForegroundWindow())}" };
        if (IsIconic(window))
        {
            ShowWindow(window, 9); // SW_RESTORE
            steps.Add("restored");
        }

        var ok = TryStep(steps, "SetForegroundWindow", window, () => SetForegroundWindow(window))
            || TryStep(steps, "AttachThreadInput", window, () => SetForegroundWithAttachedInput(window))
            || TryStep(steps, "Alt+SetForegroundWindow", window, () =>
            {
                TapAlt();
                return SetForegroundWindow(window);
            })
            || TryStep(steps, "SwitchToThisWindow", window, () =>
            {
                SwitchToThisWindow(window, true);
                return true;
            });

        GroveLog.Write($"Activate{context} 0x{window:X}: {string.Join("; ", steps)} → {(ok ? "foreground" : "NOT foreground")}");
        return ok;
    }

    private static bool TryStep(List<string> steps, string name, nint window, Func<bool> step)
    {
        var returned = step();
        var isForeground = GetForegroundWindow() == window;
        steps.Add($"{name}={returned}/{(isForeground ? "fg" : "not fg")}");
        return isForeground;
    }

    private static bool SetForegroundWithAttachedInput(nint window)
    {
        var foreground = GetForegroundWindow();
        var foregroundThread = GetWindowThreadProcessId(foreground, null);
        var currentThread = GetCurrentThreadId();
        if (foregroundThread == 0 || foregroundThread == currentThread || !AttachThreadInput(currentThread, foregroundThread, true))
        {
            return false;
        }

        try
        {
            BringWindowToTop(window);
            return SetForegroundWindow(window);
        }
        finally
        {
            AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    private static void TapAlt()
    {
        const ushort VkMenu = 0x12;
        const uint InputKeyboard = 1;
        const uint KeyUp = 0x0002;
        var inputs = stackalloc Input[2];
        inputs[0] = new Input { Type = InputKeyboard, Data = new InputData { Keyboard = new KeyboardInput { VirtualKey = VkMenu } } };
        inputs[1] = new Input { Type = InputKeyboard, Data = new InputData { Keyboard = new KeyboardInput { VirtualKey = VkMenu, Flags = KeyUp } } };
        _ = SendInput(2, inputs, sizeof(Input));
    }

    private static string Describe(nint window)
    {
        if (window == 0)
        {
            return "none";
        }

        uint processId = 0;
        _ = GetWindowThreadProcessId(window, &processId);
        string process;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)processId);
            process = p.ProcessName;
        }
        catch (ArgumentException)
        {
            process = "?";
        }

        return $"0x{window:X} ({process} {processId})";
    }

    private static RunningSolution? TryReadInstance(nint rot, nint bindContext, nint moniker, List<string>? notes)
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
        var getObject = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Vtbl(rot)[6])(rot, moniker, &unknown);
        if (getObject < 0 || unknown == 0)
        {
            notes?.Add($"{name}: GetObject failed 0x{getObject:X8}");
            return null;
        }

        nint dte = 0;
        try
        {
            var qi = QueryInterface(unknown, IidDispatch, out dte);
            if (qi < 0)
            {
                notes?.Add($"{name}: no IDispatch 0x{qi:X8}");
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
                notes?.Add($"{name}: no solution open (or VS did not answer)");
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
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    /// <summary>The INPUT union; the mouse member is the largest, so it sets the size.</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, Input* inputs, int size);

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
