using System.Text.Json;

namespace RevampNext.Core;

public sealed class CodexExecutionClient(string executable, string windowsSandbox = "elevated") : IExecutionCliClient
{
    public string Identity => "Codex CLI / bounded local execution / " + windowsSandbox;
    public InspectionProcessSpec Prepare(ExecutionBinding binding, string compiledHandoff)
    {
        binding = ExecutionTargetState.Freeze(binding);
        const ExecutionPermission supported = ExecutionPermission.Inspect | ExecutionPermission.Edit | ExecutionPermission.Test;
        var actions = binding.Authority?.Actions ?? ExecutionPermission.None;
        if (!actions.HasFlag(ExecutionPermission.Edit) || (actions & ~supported) != 0)
            throw new InvalidOperationException("EXECUTION_AUTHORITY_UNSUPPORTED: chỉ hỗ trợ local inspect/edit/test đã được cấp.");
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) || !OperatingSystem.IsWindows()
            || windowsSandbox is not ("elevated" or "mxc"))
            throw new InvalidOperationException("Chưa cấu hình runtime execution có giới hạn trên Windows.");
        var filesystem = "{" + string.Join(",", binding.ScopePaths.Select(path =>
            JsonSerializer.Serialize(ExecutionTargetState.PathUnder(binding, path).Replace('\\', '/')) + "=\"write\"")) + "}";
        // Do not combine named profiles with --sandbox: that would override the scoped profile.
        return new(executable, new[] { "exec", "--ignore-user-config", "--ephemeral",
            "-c", "default_permissions=\"revamp_execution\"", "-c", "permissions.revamp_execution.extends=\":read-only\"",
            "-c", "permissions.revamp_execution.filesystem=" + filesystem,
            "-c", "approval_policy=\"never\"", "-c", "windows.sandbox=\"" + windowsSandbox + "\"",
            "-c", "mcp_servers={}", "-c", "hooks={}", "-c", "features.multi_agent=false",
            "--skip-git-repo-check", "--json", "--color", "never", "-C", binding.Target.RootPath, "-" },
            binding.Target.RootPath, compiledHandoff,
            "Windows " + windowsSandbox + "; read-only base; scoped writes; commands offline; approvals=never; Git metadata read-only");
    }

    public CliExecutionReport Parse(string stdout) => ExecutionContract.ParseReport(CodexReadOnlyInspectionClient.ExtractFinalText(stdout));
}
