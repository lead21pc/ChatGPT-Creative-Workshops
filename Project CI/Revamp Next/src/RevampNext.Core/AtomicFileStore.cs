using System.Text;
using System.Text.Json;

namespace RevampNext.Core;

public static class AtomicFileStore
{
    public static T WriteJsonAtomic<T>(string path, T value)
    {
        value = SecretSanitizer.Protect(value);
        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException($"Đường dẫn không hợp lệ: '{path}'.");
        Directory.CreateDirectory(dir);

        var tempPath = Path.Combine(dir, $"{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonDefaults.Options);

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            return value;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Preserve original write exception without masking it.
            }

            throw;
        }
    }

    public static T ReadJson<T>(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        return JsonSerializer.Deserialize<T>(text, JsonDefaults.Options)
            ?? throw new InvalidDataException($"Tệp JSON rỗng hoặc không hợp lệ: '{path}'.");
    }
}
