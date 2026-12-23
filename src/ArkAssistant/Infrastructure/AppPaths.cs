namespace ArkAssistant.Infrastructure;

internal static class AppPaths
{
    public static string DataDirectory => ResolveDataDirectory(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string ResolveDataDirectory(string applicationDirectory, string localApplicationData) =>
        File.Exists(Path.Combine(applicationDirectory, "installed.flag"))
            ? Path.Combine(localApplicationData, "ArkAssistant")
            : Path.Combine(applicationDirectory, "data");
}
