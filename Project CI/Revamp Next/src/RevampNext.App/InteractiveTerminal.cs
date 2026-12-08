using System.Diagnostics;
using System.IO;

namespace RevampNext.App;

// The OS owns console rendering, keyboard, VT support and shell lifetime.
// This class deliberately has no Core, transcript, authority or execution dependency.
public static class InteractiveTerminal
{
    public static Process Start(string targetPath)
        => Process.Start(CreateStartInfo(targetPath)) ?? throw new IOException("Không khởi tạo được terminal.");

    public static ProcessStartInfo CreateStartInfo(string targetPath)
    {
        if (!Directory.Exists(targetPath)) throw new DirectoryNotFoundException("Cần thư mục target hiện hữu để mở terminal.");
        var spec = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "conhost.exe"))
        {
            WorkingDirectory = Path.GetFullPath(targetPath), UseShellExecute = false,
            CreateNoWindow = false
        };
        spec.ArgumentList.Add(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        spec.ArgumentList.Add("-NoLogo");
        // Keep independent CLI credentials, but do not leak the API provider's environment key.
        foreach (var key in spec.Environment.Keys.Where(k => k.Contains("API_KEY", StringComparison.OrdinalIgnoreCase)).ToArray())
            spec.Environment.Remove(key);
        return spec;
    }
}
