using System.Text.Json;
using System.Globalization;
using ArkAssistant.Features;

namespace ArkAssistant.Infrastructure;

internal sealed record AppSettings
{
    public string ArkPath { get; init; } = "tools/arkcli.exe";
    public string Profile { get; init; } = "";
    public string KeyProfile { get; init; } = "";
    public string BillingMonth { get; init; } = "";
    public string ResolveBillingMonth(DateTime today) => BillingMonth.Length == 0 ? today.ToString("yyyy-MM", CultureInfo.InvariantCulture) : BillingMonth;
    public string ResolveArkPath() => Path.GetFullPath(ArkPath, AppContext.BaseDirectory);
}

internal sealed class SettingsStore(string directory)
{
    public string DirectoryPath { get; } = directory;
    public AppSettings Load()
    {
        var path = Path.Combine(DirectoryPath, "settings.json");
        if (!File.Exists(path)) return new();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? throw new JsonException();
            if (string.IsNullOrWhiteSpace(settings.ArkPath) || settings.Profile is null || settings.Profile.Length > 512 ||
                settings.KeyProfile is null || settings.KeyProfile.Length > 100 || settings.KeyProfile.Any(char.IsControl) ||
                settings.BillingMonth is null || settings.BillingMonth.Length > 0 && !DateTime.TryParseExact(settings.BillingMonth, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new JsonException();
            _ = settings.ResolveArkPath();
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        { throw new UserFacingException($"本地设置无法读取。原文件已保留，请检查 {path}。"); }
    }

    public void Save(AppSettings settings) => AtomicFile.Write(Path.Combine(DirectoryPath, "settings.json"),
        JsonSerializer.SerializeToUtf8Bytes(settings, new JsonSerializerOptions { WriteIndented = true }));
}

internal static class AtomicFile
{
    public static void Write(string path, byte[] data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { file.Write(data); file.Flush(flushToDisk: true); }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new UserFacingException("本地保存失败；原数据仍保留。请检查目录写入权限和可用空间。"); }
        finally { if (File.Exists(temp)) { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } } }
    }
}
