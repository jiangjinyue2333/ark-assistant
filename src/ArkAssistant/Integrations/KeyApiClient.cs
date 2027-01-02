using System.Text.Json;
using System.Text.RegularExpressions;
using ArkAssistant.Features;
using ArkAssistant.Infrastructure;

namespace ArkAssistant.Integrations;

internal sealed class KeyApiClient(IProcessRunner runner)
{
    internal static string Tool(AppSettings settings, string file) => Path.Combine(Path.GetDirectoryName(settings.ResolveArkPath())!, file);

    public async Task<JsonElement> QueryAsync(AppSettings settings, string action, string body, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(settings.KeyProfile))
            throw new UserFacingException("此操作需要密钥管理授权。", requiresKeyAuthorization: true);
        var result = await runner.RunAsync(Tool(settings, "ArkKeyApi.exe"),
            [action, settings.KeyProfile, body], TimeSpan.FromSeconds(60), token);
        var data = ArkJson.Parse(result, keyAuthorization: true);
        if (!data.TryGetProperty("ResponseMetadata", out var metadata) || metadata.Text("Action", "") != action)
            throw new UserFacingException("官方接口返回缺少可核对的操作标识，未确认成功。");
        if (action == "ListProjects" && (metadata.Text("Service", "") != "iam" || metadata.Text("Version", "") != "2021-08-01"))
            throw new UserFacingException("项目查询响应的服务或版本不一致。");
        if (action == "ListBill" && (metadata.Text("Service", "") != "billing" || metadata.Text("Version", "") != "2022-01-01" || metadata.Text("Region", "") != "cn-north-1"))
            throw new UserFacingException("账单响应的服务、版本或地域不一致，未显示金额。");
        if (action is "GetAutoSetFreeLimit" or "OpenAutoSetFreeLimit" or "CloseAutoSetFreeLimit" &&
            (metadata.Text("Service", "") != "ark" || metadata.Text("Version", "") != "2024-01-01" || metadata.Text("Region", "") != "cn-beijing"))
            throw new UserFacingException("安心用响应的服务、版本或地域不一致，未确认成功。");
        if (action is "ServiceStatus" or "ActivateService" or "ListAPIKeys" or "CreateAPIKey" or "UpdateAPIKey" or "DeleteAPIKey" &&
            (metadata.Text("Service", "") != "speech_saas_prod" || metadata.Text("Version", "") != "2025-05-20" || metadata.Text("Region", "") != "cn-beijing"))
            throw new UserFacingException("豆包语音响应的服务、版本或地域不一致，未确认成功。");
        if (!data.TryGetProperty("Result", out var value))
        {
            if (action is "DeleteApiKey" or "UpdateApiKey" or "ActivateService" or "UpdateAPIKey" or "DeleteAPIKey" or "OpenAutoSetFreeLimit" or "CloseAutoSetFreeLimit") return JsonSerializer.SerializeToElement(new { });
            throw new UserFacingException("官方接口未返回结果，未确认成功。");
        }
        return value.Clone();
    }

    public async Task<string> IdentityAsync(AppSettings settings, string account, CancellationToken token)
    {
        var result = await QueryAsync(settings, "GetCallerIdentity", "{}", token);
        var trn = result.Text("Trn", "");
        if (result.Text("AccountId", "") != account || !trn.StartsWith("trn:iam::" + account + ":", StringComparison.Ordinal))
            throw new UserFacingException("密钥管理授权的账户与当前方舟账户不一致，未执行操作。请重新授权正确账户。", requiresKeyAuthorization: true);
        return trn;
    }

    public async Task LoginAsync(AppSettings settings, CancellationToken token, IProgress<string>? deviceCode = null)
    {
        var pending = new System.Text.StringBuilder();
        var reported = false;
        var result = await runner.RunAsync(Tool(settings, "ve.exe"),
            ["login", "--profile", settings.KeyProfile, "--region", "cn-beijing"], TimeSpan.FromMinutes(6), token, chunk =>
            {
                if (reported || deviceCode is null) return;
                pending.Append(chunk);
                var match = Regex.Match(pending.ToString(), @"(?:\A|\n)[ \t]*([A-Z0-9]{4}-[A-Z0-9]{4})[ \t]*\r?\n", RegexOptions.CultureInvariant);
                if (!match.Success) return;
                reported = true; pending.Clear(); deviceCode.Report(match.Groups[1].Value);
            });
        if (result.ExitCode != 0) throw new UserFacingException("密钥管理官方授权未完成。请完成浏览器中的授权后重新检查；未创建或删除密钥。");
    }

    public async Task LogoutAsync(AppSettings settings, CancellationToken token)
    {
        if (settings.KeyProfile.Length == 0) return;
        var result = await runner.RunAsync(Tool(settings, "ve.exe"), ["logout", "--profile", settings.KeyProfile], TimeSpan.FromSeconds(30), token);
        if (result.ExitCode != 0) throw new UserFacingException("密钥管理登录未能退出，请核对后重试退出登录。");
    }

    internal static string Account(string scope)
    {
        var parts = scope.Split('|');
        var match = Regex.Match(parts[0], @"\Atrn:iam::([0-9]+):.+\z", RegexOptions.CultureInvariant);
        if (parts.Length != 4 || !match.Success || parts[2] != "cn-beijing")
            throw new UserFacingException("密钥管理当前支持北京地域的明确账户，请先加载对应账户。");
        return match.Groups[1].Value;
    }
}
