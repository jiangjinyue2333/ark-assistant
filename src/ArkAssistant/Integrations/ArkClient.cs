using System.Text.Json;
using ArkAssistant.Features;
using ArkAssistant.Infrastructure;

namespace ArkAssistant.Integrations;

internal sealed class ArkClient(IProcessRunner runner)
{
    public async Task<JsonElement> QueryAsync(AppSettings settings, string[] arguments, CancellationToken token, bool keys = false, TimeSpan? timeout = null)
    {
        var args = new List<string>(arguments);
        var options = new List<string> { "--format", "json" };
        if (keys) options.Add("--debug");
        if (settings.Profile.Length > 0) options.AddRange(["--profile", settings.Profile]);
        var separator = args.IndexOf("--");
        args.InsertRange(separator < 0 ? args.Count : separator, options);
        var result = await runner.RunAsync(settings.ResolveArkPath(), args, timeout ?? TimeSpan.FromSeconds(60), token);
        return keys ? ArkKeyMetadata.ParseList(result) : ArkJson.Parse(result);
    }

    public async Task<string> ReadKeyAsync(AppSettings settings, CloudKeyIdentity key, CancellationToken token)
    {
        var result = await runner.RunAsync(settings.ResolveArkPath(),
            ["profile", "apikey", "get", "--profile", settings.Profile, "--format", "json", "--debug"], TimeSpan.FromSeconds(60), token);
        return ArkKeyMetadata.ReadMatchedValue(result, key, settings.Profile);
    }

    public Task<JsonElement> StatusAsync(AppSettings settings, CancellationToken token) => QueryAsync(settings, ["auth", "status"], token);

    public static bool IsLoggedIn(JsonElement status) =>
        status.ValueKind == JsonValueKind.Object && status.TryGetProperty("logged_in", out var logged) &&
        logged.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? logged.GetBoolean() : throw new UserFacingException("未取得可核对的登录状态，请重新检查。");

    public static string Scope(JsonElement status)
    {
        if (status.ValueKind != JsonValueKind.Object || !status.TryGetProperty("logged_in", out var logged) || logged.ValueKind != JsonValueKind.True ||
            !status.TryGetProperty("active_profile", out var profile) ||
            new[] { "owner_trn", "name", "region", "project" }.Any(field => string.IsNullOrWhiteSpace(profile.Text(field, "")) || profile.Text(field, "").Contains('|')))
            throw new UserFacingException("未取得可核对的登录身份，请通过官方登录后刷新。");
        return string.Join("|", profile.Text("owner_trn"), profile.Text("name"), profile.Text("region"), profile.Text("project"));
    }

    public async Task<string> VersionAsync(AppSettings settings, CancellationToken token)
    {
        var result = await runner.RunAsync(settings.ResolveArkPath(), ["--version"], TimeSpan.FromSeconds(10), token);
        if (result.ExitCode != 0 || !result.Output.Trim().StartsWith("arkcli version ", StringComparison.Ordinal))
            throw new UserFacingException("工具版本检查失败，请选择官方 Ark CLI。");
        return result.Output.Trim();
    }

    public async Task LoginAsync(AppSettings settings, CancellationToken token)
    {
        var result = await runner.RunAsync(settings.ResolveArkPath(), ["auth", "login", "--format", "json"], TimeSpan.FromMinutes(15), token);
        ArkJson.Parse(result);
    }

    public async Task LogoutAsync(AppSettings settings, CancellationToken token) =>
        _ = await QueryAsync(settings, ["auth", "logout"], token);
}
