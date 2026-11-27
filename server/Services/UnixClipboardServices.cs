using System.Diagnostics;
using System.Text;

namespace server.Services
{
    public sealed class LinuxClipboardService : IClipboardService
    {
        private static readonly (string FileName, string[] Arguments)[] Candidates =
        [
            ("wl-copy", []),
        ("xclip", ["-selection", "clipboard"]),
        ("xsel", ["-b"])
        ];

        public async Task SetTextAsync(string text, CancellationToken cancellationToken = default)
        {
            text ??= string.Empty;
            Exception? lastError = null;

            foreach (var (fileName, args) in Candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await RunClipboardUtilityAsync(fileName, args, text, cancellationToken);
                    return;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                }
            }

            throw new InvalidOperationException(
                "No supported Linux clipboard utility found (wl-copy, xclip, or xsel).",
                lastError
            );
        }

        private static async Task RunClipboardUtilityAsync(
            string fileName,
            string[] args,
            string text,
            CancellationToken cancellationToken)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start {fileName}.");

            byte[] utf8Bytes = Encoding.UTF8.GetBytes(text);
            await process.StandardInput.BaseStream.WriteAsync(utf8Bytes, cancellationToken);
            await process.StandardInput.BaseStream.FlushAsync(cancellationToken);
            process.StandardInput.Close();

            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0)
            {
                string stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
                throw new InvalidOperationException($"{fileName} exited with code {process.ExitCode}: {stderr}");
            }
        }
    }

    public sealed class MacClipboardService : IClipboardService
    {
        public async Task SetTextAsync(string text, CancellationToken cancellationToken = default)
        {
            text ??= string.Empty;

            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/pbcopy",
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start pbcopy.");

            byte[] utf8Bytes = Encoding.UTF8.GetBytes(text);
            await process.StandardInput.BaseStream.WriteAsync(utf8Bytes, cancellationToken);
            await process.StandardInput.BaseStream.FlushAsync(cancellationToken);
            process.StandardInput.Close();

            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0)
            {
                string stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
                throw new InvalidOperationException($"pbcopy exited with code {process.ExitCode}: {stderr}");
            }
        }
    }
}
