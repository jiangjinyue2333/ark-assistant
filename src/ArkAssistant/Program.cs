using ArkAssistant.Features;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;
using ArkAssistant.UI;

namespace ArkAssistant;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var store = new SettingsStore(AppPaths.DataDirectory);
        AppSettings settings;
        try { settings = store.Load(); }
        catch (UserFacingException ex)
        { MessageBox.Show(ex.Message, "方舟助手", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        var secrets = new SecretStore(store.DirectoryPath);
        var client = new ArkClient(new ProcessRunner());
        var source = new PlatformContentSource(() => settings, client, secrets);
        Application.Run(new MainForm(source, store, secrets, client, () => settings, value => settings = value));
    }
}
