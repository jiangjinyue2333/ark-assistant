using System.Globalization;
using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record SpeechKeyDraft(string Name, string Project)
{
    public void Validate()
    {
        if (Name.Length is < 1 or > 64 || Name.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_' and not '.'))
            throw new UserFacingException("名称须为1至64个中英文、数字、点、短横线或下划线。");
        KeyDraft.ValidateProject(Project);
    }
    public string Payload => JsonSerializer.Serialize(new { Name, ProjectName = Project });
}

internal sealed class SpeechKeyCreation(SpeechKeyDraft draft, KeyContext context)
{
    private int submitted;
    public SpeechKeyDraft Draft { get; } = draft;
    public KeyContext Context { get; } = context;
    public string Description => $"类型：豆包语音密钥\r\n账户：{Context.Account}\r\n名称：{Draft.Name}\r\n项目：{Draft.Project}\r\n可调用本项目已开通的豆包语音服务（含音频1.0）。";
    public void SubmitOnce()
    {
        if (Interlocked.Exchange(ref submitted, 1) != 0)
            throw new UserFacingException("已提交过，请先核对结果。");
    }
}

internal sealed partial class PlatformContentSource
{
    public async Task<SpeechKeyCreation> PrepareCreateSpeechKeyAsync(SpeechKeyDraft draft, string scope, CancellationToken token)
    {
        draft.Validate();
        var project = scope.Split('|').Last();
        if (project != "账号全部资源" && project != draft.Project)
            throw new UserFacingException("项目与当前账户配置不一致。");
        var context = await KeyContextAsync(scope, token);
        RequireNewSpeechKeyName(await ListSpeechKeysAsync(context, draft.Project, token), draft.Name);
        await CheckKeyContextAsync(context, token);
        token.ThrowIfCancellationRequested();
        return new(draft, context);
    }

    public async Task<string> CreateSpeechKeyAsync(SpeechKeyCreation operation, CancellationToken token)
    {
        var draft = operation.Draft;
        draft.Validate();
        await CheckKeyContextAsync(operation.Context, token);
        RequireNewSpeechKeyName(await ListSpeechKeysAsync(operation.Context, draft.Project, token), draft.Name);
        await CheckKeyContextAsync(operation.Context, token);
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        try
        {
            var result = await KeyApi.QueryAsync(operation.Context.Settings, "CreateAPIKey", draft.Payload, token);
            if (!result.TryGetProperty("APIKey", out var raw) || raw.ValueKind != JsonValueKind.String)
                throw new UserFacingException("未取得完整语音密钥。");
            var value = raw.GetString()!;
            if (value.Length is < 16 or > 4096 || value.Any(c => c is <= ' ' or > '~') || value.Contains('*'))
                throw new UserFacingException("未取得完整语音密钥。");
            var rows = await ListSpeechKeysAsync(operation.Context, draft.Project, token);
            var matches = rows.Where(r => r.Text("APIKey", "") == value && r.Text("Name", "") == draft.Name).ToArray();
            if (matches.Length != 1 || !matches[0].TryGetProperty("Disable", out var disabled) || disabled.ValueKind != JsonValueKind.False)
                throw new UserFacingException("密钥回读不一致。");
            await CheckKeyContextAsync(operation.Context, token);
            token.ThrowIfCancellationRequested();
            return value;
        }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or InvalidOperationException or KeyNotFoundException or JsonException or FormatException)
        {
            var hint = "";
            if (!token.IsCancellationRequested)
            {
                try
                {
                    await CheckKeyContextAsync(operation.Context, token);
                    var found = (await ListSpeechKeysAsync(operation.Context, draft.Project, token)).Where(r => r.Text("Name", "") == draft.Name).ToArray();
                    await CheckKeyContextAsync(operation.Context, token);
                    if (found.Length == 1) hint = "\r\n待核对ID：" + found[0].Text("ID");
                }
                catch (Exception recovery) when (recovery is UserFacingException or AccountChangedException or OperationCanceledException or InvalidOperationException or KeyNotFoundException or JsonException or FormatException) { }
            }
            throw new UserFacingException("创建结果未确认，请到豆包语音控制台核对，勿重复创建。" + hint,
                ex is UserFacingException { RequiresKeyAuthorization: true });
        }
    }

    private static void RequireNewSpeechKeyName(IEnumerable<JsonElement> rows, string name)
    {
        if (rows.Any(r => r.Text("Name", "") == name)) throw new UserFacingException("已有同名语音密钥，请换一个名称。");
    }

    private async Task<JsonElement[]> ListSpeechKeysAsync(KeyContext context, string project, CancellationToken token)
    {
        var all = new List<JsonElement>();
        int? total = null;
        for (var page = 1; page <= 100; page++)
        {
            var result = await KeyApi.QueryAsync(context.Settings, "ListAPIKeys",
                JsonSerializer.Serialize(new { ProjectName = project, PageNumber = page, PageSize = 100 }), token);
            if (!result.TryGetProperty("APIKeys", out var items) || items.ValueKind != JsonValueKind.Array ||
                !result.TryGetProperty("TotalCount", out var totalCount) || totalCount.ValueKind != JsonValueKind.Number)
                throw new UserFacingException("语音密钥列表不完整，请重试查询。");
            var count = result.Number("TotalCount");
            var rows = result.Items("APIKeys");
            if (result.Number("PageNumber") != page || result.Number("PageSize") != 100 || total.HasValue && total != count ||
                rows.Count > 100 || rows.Count == 0 && count > all.Count)
                throw new UserFacingException("语音密钥列表不完整，请重试查询。");
            total = count;
            all.AddRange(rows);
            if (all.Any(r => !long.TryParse(r.Text("ID", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
                    !r.TryGetProperty("Name", out var name) || name.ValueKind != JsonValueKind.String) ||
                all.Select(r => r.Text("ID")).Distinct().Count() != all.Count || all.Count > count)
                throw new UserFacingException("语音密钥标识无法核对。");
            if (all.Count == count) return all.ToArray();
        }
        throw new UserFacingException("语音密钥数量超出本次查询上限。");
    }
}
