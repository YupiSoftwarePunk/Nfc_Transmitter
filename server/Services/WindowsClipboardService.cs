using System.ComponentModel;
using System.Runtime.InteropServices;

namespace OpenShareBridge.Services;

public sealed class WindowsClipboardService : IClipboardService
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;
    private const int MaxOpenAttempts = 10;
    private const int RetryDelayMs = 25;

    #region P/Invoke

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    #endregion

    public async Task SetTextAsync(string text, CancellationToken ct = default)
    {
        text ??= string.Empty;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var staThread = new Thread(() =>
        {
            try
            {
                SetTextOnStaThread(text, ct);
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "OpenShare.ClipboardWriter"
        };

        if (OperatingSystem.IsWindows())
            staThread.SetApartmentState(ApartmentState.STA);

        staThread.Start();
        await tcs.Task.WaitAsync(ct);
    }

    public async Task<string> GetTextAsync(CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var staThread = new Thread(() =>
        {
            try
            {
                var text = GetTextOnStaThread(ct);
                tcs.SetResult(text);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "OpenShare.ClipboardReader"
        };

        if (OperatingSystem.IsWindows())
            staThread.SetApartmentState(ApartmentState.STA);

        staThread.Start();
        return await tcs.Task.WaitAsync(ct);
    }

    private static void SetTextOnStaThread(string text, CancellationToken ct)
    {
        bool opened = false;
        for (int attempt = 0; attempt < MaxOpenAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (OpenClipboard(IntPtr.Zero)) { opened = true; break; }
            Thread.Sleep(RetryDelayMs);
        }

        if (!opened)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to open Windows clipboard.");

        try
        {
            if (!EmptyClipboard())
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to empty Windows clipboard.");

            int byteCount = (text.Length + 1) * sizeof(char);
            IntPtr hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)byteCount);
            if (hGlobal == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalAlloc failed.");

            IntPtr targetPtr = GlobalLock(hGlobal);
            if (targetPtr == IntPtr.Zero)
            {
                GlobalFree(hGlobal);
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalLock failed.");
            }

            try
            {
                char[] charsWithNull = new char[text.Length + 1];
                text.CopyTo(0, charsWithNull, 0, text.Length);
                charsWithNull[text.Length] = '\0';
                Marshal.Copy(charsWithNull, 0, targetPtr, charsWithNull.Length);
            }
            finally
            {
                GlobalUnlock(hGlobal);
            }

            if (SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                GlobalFree(hGlobal);
                throw new Win32Exception(err, "SetClipboardData failed.");
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static string GetTextOnStaThread(CancellationToken ct)
    {
        bool opened = false;
        for (int attempt = 0; attempt < MaxOpenAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (OpenClipboard(IntPtr.Zero)) { opened = true; break; }
            Thread.Sleep(RetryDelayMs);
        }

        if (!opened)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to open Windows clipboard.");

        try
        {
            if (!IsClipboardFormatAvailable(CfUnicodeText))
                return string.Empty;

            IntPtr hData = GetClipboardData(CfUnicodeText);
            if (hData == IntPtr.Zero)
                return string.Empty;

            IntPtr lockedPtr = GlobalLock(hData);
            if (lockedPtr == IntPtr.Zero)
                return string.Empty;

            try
            {
                return Marshal.PtrToStringUni(lockedPtr) ?? string.Empty;
            }
            finally
            {
                GlobalUnlock(hData);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }
}
