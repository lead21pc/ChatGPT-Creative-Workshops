using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace RevampNext.Core;

public sealed class InspectionProcessRunner
{
    public async Task<InspectionProcessResult> RunAsync(InspectionProcessSpec spec, TimeSpan timeout,
        int maxOutputChars, CancellationToken cancellationToken)
    {
        if (timeout <= TimeSpan.Zero || maxOutputChars < 1024) throw new ArgumentOutOfRangeException(nameof(timeout));
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var limitCts = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken, limitCts.Token);
        using var process = new Process { StartInfo = new ProcessStartInfo(spec.Executable)
        {
            WorkingDirectory = spec.WorkingDirectory, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false)
        }};
        foreach (var arg in spec.Arguments) process.StartInfo.ArgumentList.Add(arg);
        // Do not pass the API provider's credential to an independent CLI process.
        foreach (var key in process.StartInfo.Environment.Keys.Where(k => k.Contains("API_KEY", StringComparison.OrdinalIgnoreCase)).ToArray())
            process.StartInfo.Environment.Remove(key);
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var remaining = maxOutputChars;
        async Task Drain(StreamReader reader, StringBuilder destination)
        {
            var buffer = new char[4096];
            try
            {
                while (true)
                {
                    var count = await reader.ReadAsync(buffer.AsMemory(), linked.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    var prior = Interlocked.Add(ref remaining, -count) + count;
                    destination.Append(buffer, 0, Math.Min(count, Math.Max(0, prior)));
                    if (prior < count) { limitCts.Cancel(); break; }
                }
            }
            catch (OperationCanceledException) { }
        }
        Task outTask = Task.CompletedTask, errTask = Task.CompletedTask;
        string? error = null;
        int? exit = null;
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (!process.Start()) throw new IOException("Không khởi động được CLI.");
            // Register immediately, including while writing stdin. No detached inspection descendants.
            using var registration = linked.Token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            });
            outTask = Drain(process.StandardOutput, stdout);
            errTask = Drain(process.StandardError, stderr);
            await process.StandardInput.WriteAsync(spec.StandardInput.AsMemory(), linked.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            exit = process.ExitCode;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            error = SecretSanitizer.Sanitize(ex.Message).SanitizedText;
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                exit = process.ExitCode;
            }
            catch (Exception cleanup) when (cleanup is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
        }
        finally
        {
            linked.Cancel();
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
        }
        return new(exit, SecretSanitizer.Sanitize(stdout.ToString()).SanitizedText,
            SecretSanitizer.Sanitize(stderr.ToString()).SanitizedText, timeoutCts.IsCancellationRequested,
            cancellationToken.IsCancellationRequested, limitCts.IsCancellationRequested, error);
    }
}

// A concrete client binding, not a domain assumption. Other clients implement the same small boundary.
public sealed class CodexReadOnlyInspectionClient(string executable, string windowsSandbox = "elevated") : IInspectionCliClient
{
    public string Identity => "Codex CLI / read-only / " + windowsSandbox;
    public InspectionProcessSpec Prepare(InspectionTarget target, TargetEvidenceRequest request)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) || !OperatingSystem.IsWindows()
            || windowsSandbox is not ("elevated" or "mxc"))
            throw new InvalidOperationException("Chưa cấu hình client/runtime chỉ đọc được hỗ trợ trên Windows.");
        return new(executable, new[] { "exec", "--ignore-user-config", "--ephemeral", "--sandbox", "read-only",
            "-c", "approval_policy=\"never\"", "-c", "windows.sandbox=\"" + windowsSandbox + "\"",
            "-c", "mcp_servers={}", "-c", "hooks={}", "-c", "features.multi_agent=false",
            "--skip-git-repo-check", "--json", "--color", "never", "-C", target.RootPath, "-" },
            target.RootPath, InspectionContract.Prompt(request), "Codex read-only sandbox; approvals=never; Windows=" + windowsSandbox);
    }

    public InspectionFindings Parse(string stdout) => InspectionContract.ParseFindings(ExtractFinalText(stdout));

    internal static string ExtractFinalText(string stdout)
    {
        string? final = null;
        var completed = false;
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            if (type is "error" or "turn.failed") throw new InvalidDataException("CLI báo lỗi trong event stream.");
            if (type == "turn.completed") completed = true;
            if (type == "item.completed" && root.TryGetProperty("item", out var item)
                && item.TryGetProperty("type", out var itemType) && itemType.GetString() == "agent_message")
                final = item.GetProperty("text").GetString();
        }
        if (!completed || string.IsNullOrWhiteSpace(final)) throw new InvalidDataException("CLI thiếu turn.completed hoặc report cuối.");
        return final;
    }
}
