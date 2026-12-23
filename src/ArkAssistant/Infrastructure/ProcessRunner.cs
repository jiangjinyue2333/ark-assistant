using System.Diagnostics;
using System.Text;
using ArkAssistant.Features;

namespace ArkAssistant.Infrastructure;

internal sealed record ProcessResult(int ExitCode, string Output, string Error);

internal interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        TimeSpan timeout, CancellationToken cancellationToken, Action<string>? onOutput = null);
}

internal sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        TimeSpan timeout, CancellationToken cancellationToken, Action<string>? onOutput = null)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) ||
            !string.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException("未找到后台工具，请在设置中选择官方工具的 exe 文件。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        // The official CLI flag disables implicit checks and automatic updates for this child only.
        start.Environment["ARKCLI_NO_UPDATE_NOTIFIER"] = "1";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        var started = false;
        try
        {
            if (!process.Start()) throw new UserFacingException("后台工具无法启动。");
            started = true;
            process.StandardInput.Close();
            var output = ReadBoundedAsync(process.StandardOutput, linked.Token, onOutput);
            var error = ReadBoundedAsync(process.StandardError, linked.Token);
            // A full pipe must never block cancellation or the other output stream.
            var exit = process.WaitForExitAsync(linked.Token);
            var pending = new List<Task> { output, error, exit };
            while (pending.Count > 0)
            {
                var finished = await Task.WhenAny(pending).ConfigureAwait(false);
                await finished.ConfigureAwait(false);
                pending.Remove(finished);
            }
            return new(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new UserFacingException("后台请求超时；未自动重试。请检查网络后明确刷新。"); }
        catch (System.ComponentModel.Win32Exception)
        { throw new UserFacingException("无法启动后台工具，请检查路径、架构和文件权限。"); }
        finally
        {
            if (started)
            {
                try { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync().ConfigureAwait(false); } }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken token, Action<string>? onOutput = null)
    {
        var buffer = new char[4096];
        var result = new StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            if (result.Length + count > 8 * 1024 * 1024)
                throw new UserFacingException("后台输出超过安全上限，请缩小查询范围。");
            result.Append(buffer, 0, count);
            onOutput?.Invoke(new string(buffer, 0, count));
        }
        return result.ToString();
    }
}
