param(
    [Parameter(Mandatory = $true)]
    [int]$ProcessId
)

$ErrorActionPreference = 'Stop'
$target = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
if ($null -eq $target -or $target.ProcessName -ne 'FirefallClient') {
    [Console]::Error.WriteLine('Target PID does not identify a running FirefallClient.exe')
    exit 2
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;

public static class FirefallEnterWorldInput {
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public IntPtr ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT {
        public uint Type;
        public MOUSEINPUT Mouse;
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref POINT point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    public static string Click(IntPtr window, int expectedPid) {
        if (window == IntPtr.Zero || !IsWindowVisible(window))
            throw new InvalidOperationException("Firefall window is missing or hidden");
        uint actualPid;
        GetWindowThreadProcessId(window, out actualPid);
        if (actualPid != (uint)expectedPid)
            throw new InvalidOperationException("Firefall window ownership changed");
        RECT rect;
        if (!GetClientRect(window, out rect))
            throw new InvalidOperationException("Cannot read Firefall client bounds");
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width < 800 || height < 600)
            throw new InvalidOperationException("Firefall client window is too small for a safe click");
        POINT point = new POINT { X = width - 108, Y = height - 45 };
        if (!ClientToScreen(window, ref point))
            throw new InvalidOperationException("Cannot locate Firefall button on screen");
        SetForegroundWindow(window);
        Thread.Sleep(250);
        if (GetForegroundWindow() != window)
            throw new InvalidOperationException("Firefall client is not foreground; input withheld");
        if (!SetCursorPos(point.X, point.Y))
            throw new InvalidOperationException("Cannot position pointer over Firefall button");
        INPUT down = new INPUT { Type = 0, Mouse = new MOUSEINPUT { Flags = 0x0002 } };
        INPUT up = new INPUT { Type = 0, Mouse = new MOUSEINPUT { Flags = 0x0004 } };
        uint sent = SendInput(2, new INPUT[] { down, up }, Marshal.SizeOf(typeof(INPUT)));
        if (sent != 2)
            throw new InvalidOperationException("SendInput did not deliver both mouse events");
        return String.Format("Sent Enter World click to PID {0} at screen ({1}, {2})", expectedPid, point.X, point.Y);
    }
}
'@

try {
    $target.Refresh()
    [Console]::Out.WriteLine([FirefallEnterWorldInput]::Click($target.MainWindowHandle, $ProcessId))
    exit 0
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 3
}
