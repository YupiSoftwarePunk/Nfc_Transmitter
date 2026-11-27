using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace server.Services
{
    public interface IClipboardService
    {
        Task SetTextAsync(string text, CancellationToken cancellationToken = default);
    }

    public static class ClipboardServiceFactory
    {
        public static IClipboardService Create()
        {
            if (OperatingSystem.IsWindows())
            {
                return new WindowsClipboardService();
            }

            if (OperatingSystem.IsLinux())
            {
                return new LinuxClipboardService();
            }

            if (OperatingSystem.IsMacOS())
            {
                return new MacClipboardService();
            }

            throw new PlatformNotSupportedException($"Unsupported OS: {RuntimeInformation.OSDescription}");
        }
    }
