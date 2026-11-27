using System.Diagnostics;
using System.Text;

namespace OpenShareBridge.Services;

// ── Linux ──
public sealed class LinuxClipboardService : IClipboardService
{
    private static readonly (string FileName, string[] Arguments)[] WriteCandidates =
    [
        ("wl-copy", []),
        ("xclip", ["-selection", "clipboard"]),
        ("xsel", ["-b"])
    ];

    private static readonly (string FileName, string[] Arguments)[] ReadCandidates =
    [
        ("wl-paste", []),
        ("xclip", ["-selection", "clipboard", "-o"]),
        ("xsel", ["-b", "-o"])
    ];

    public async Task SetTextAsync(string text, CancellationToken ct = default)
    {
        text ??= string.Empty;
        Exception? lastError = null;

        foreach (var (fileName, args) in WriteCandidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await RunWithStdinAsync(fileName, args, text, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            "No supported Linux clipboard utility found (wl-copy, xclip, or xsel).", lastError);
    }

    public async Task<string> GetTextAsync(CancellationToken ct = default)
    {
        Exception? lastError = null;

        foreach (var (fileName, args) in ReadCandidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await RunReadAsync(fileName, args, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            "No supported Linux clipboard utility found (wl-paste, xclip, or xsel).", lastError);
    }

    private static async Task RunWithStdinAsync(string fileName, string[] args, string text, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {fileName}.");

        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        await process.StandardInput.BaseStream.WriteAsync(utf8, ct);
        await process.StandardInput.BaseStream.FlushAsync(ct);
        process.StandardInput.Close();
        await process.WaitForExitAsync(ct);

        if (process.ExitCode != 0)
        {
            string stderr = await process.StandardError.ReadToEndAsync(ct);
            throw new InvalidOperationException($"{fileName} exited with code {process.ExitCode}: {stderr}");
        }
    }

    private static async Task<string> RunReadAsync(string fileName, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {fileName}.");

        string output = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return output;
    }
}

// ── macOS ──
public sealed class MacClipboardService : IClipboardService
{
    public async Task SetTextAsync(string text, CancellationToken ct = default)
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

        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        await process.StandardInput.BaseStream.WriteAsync(utf8, ct);
        await process.StandardInput.BaseStream.FlushAsync(ct);
        process.StandardInput.Close();
        await process.WaitForExitAsync(ct);

        if (process.ExitCode != 0)
        {
            string stderr = await process.StandardError.ReadToEndAsync(ct);
            throw new InvalidOperationException($"pbcopy exited with code {process.ExitCode}: {stderr}");
        }
    }

    public async Task<string> GetTextAsync(CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "/usr/bin/pbpaste",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start pbpaste.");

        string output = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return output;
    }
}
