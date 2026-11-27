using System.ComponentModel;
using System.Runtime.InteropServices;

namespace server.Services
{
    public sealed class WindowsClipboardService : IClipboardService
    {
        private const uint CfUnicodeText = 13;
        private const uint GmemMoveable = 0x0002;
        private const int MaxOpenAttempts = 10;
        private const int RetryDelayMs = 25;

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

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        public async Task SetTextAsync(string text, CancellationToken cancellationToken = default)
        {
            text ??= string.Empty;

            // Win32 буфер обмена потоко- и UI-зависим; выделяем под него отдельный STA-поток
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var staThread = new Thread(() =>
            {
                try
                {
                    SetTextOnStaThread(text, cancellationToken);
                    tcs.SetResult();
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            })
            {
                IsBackground = true,
                Name = "OpenShare.WindowsClipboardThread"
            };

            if (OperatingSystem.IsWindows())
            {
                staThread.SetApartmentState(ApartmentState.STA);
            }

            staThread.Start();
            await tcs.Task.WaitAsync(cancellationToken);
        }

        private static void SetTextOnStaThread(string text, CancellationToken cancellationToken)
        {
            bool opened = false;
            for (int attempt = 0; attempt < MaxOpenAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (OpenClipboard(IntPtr.Zero))
                {
                    opened = true;
                    break;
                }
                Thread.Sleep(RetryDelayMs);
            }

            if (!opened)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to open Windows clipboard.");
            }

            try
            {
                if (!EmptyClipboard())
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to empty Windows clipboard.");
                }

                // Строка в .NET UTF-16; добавляем нулевой терминатор (2 байта для wchar_t)
                int byteCount = (text.Length + 1) * sizeof(char);
                IntPtr hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)byteCount);
                if (hGlobal == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalAlloc failed for clipboard data.");
                }

                IntPtr targetPtr = GlobalLock(hGlobal);
                if (targetPtr == IntPtr.Zero)
                {
                    GlobalFree(hGlobal);
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalLock failed for clipboard data.");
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

                // После успешного SetClipboardData владение hGlobal переходит системе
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
    }
}
