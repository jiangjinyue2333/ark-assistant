using System.Globalization;
using System.Text.Json;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed partial class PlatformContentSource
{
    private async Task<(IReadOnlyList<ContentRecord> Items, string Notice)> LoadSpeechKeyRecordsAsync(string scope, CancellationToken token)
    {
        var context = await KeyContextAsync(scope, token);
        var project = scope.Split('|').Last();
        var projects = project == "账号全部资源" ? await SpeechKeyProjectsAsync(context, token) : new[] { project };
        var rows = new List<ContentRecord>();
        var failures = new List<string>();
        foreach (var name in projects)
        {
            KeyDraft.ValidateProject(name);
            try { rows.AddRange((await ListSpeechKeysAsync(context, name, token)).Select(item => SpeechKeyRecord(item, name)).ToArray()); }
            catch (UserFacingException ex) { failures.Add($"语音项目 {name} 未加载：{ex.Message}"); }
        }
        await CheckKeyContextAsync(context, token);
        token.ThrowIfCancellationRequested();
        return (rows, string.Join(" ", failures));
    }

    private async Task<string[]> SpeechKeyProjectsAsync(KeyContext context, CancellationToken token)
    {
        var projects = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int? total = null;
        for (var offset = 0; offset < 10000; offset += 100)
        {
            var result = await KeyApi.QueryAsync(context.Settings, "ListProjects", JsonSerializer.Serialize(new { Offset = offset, Limit = 100 }), token);
            if (!result.TryGetProperty("Projects", out var items) || items.ValueKind != JsonValueKind.Array ||
                !result.TryGetProperty("Total", out var countValue) || countValue.ValueKind != JsonValueKind.Number || !countValue.TryGetInt32(out var count) || count < 0 ||
                result.Number("Offset") != offset || result.Number("Limit") != 100 || total.HasValue && total != count)
                throw new UserFacingException("项目列表不完整，请重新刷新。");
            total = count;
            var page = items.EnumerateArray().ToArray();
            if (page.Length > 100 || page.Length == 0 && seen.Count < count)
                throw new UserFacingException("项目列表不完整，请重新刷新。");
            foreach (var item in page)
            {
                var name = item.Text("ProjectName", "");
                KeyDraft.ValidateProject(name);
                if (item.Text("AccountID", "") != context.Account || !seen.Add(name) ||
                    !item.TryGetProperty("HasPermission", out var allowed) || allowed.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new UserFacingException("项目归属或权限无法核对。");
                if (allowed.GetBoolean()) projects.Add(name);
            }
            if (seen.Count > count) throw new UserFacingException("项目列表不完整，请重新刷新。");
            if (seen.Count == count)
            {
                // The platform's built-in default project may be absent from the IAM project list.
                if (!seen.Contains("default")) projects.Insert(0, "default");
                return projects.ToArray();
            }
        }
        throw new UserFacingException("项目数量超出本次查询上限。");
    }

    private static ContentRecord SpeechKeyRecord(JsonElement item, string project)
    {
        if (!item.TryGetProperty("Disable", out var disabled) || disabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new UserFacingException("语音密钥状态无法核对。");
        var id = item.Text("ID");
        var state = disabled.GetBoolean() ? "已停用" : "已启用";
        return new("speech:" + project + ":" + id, item.Text("Name"), "豆包语音，" + state,
            $"名称：{item.Text("Name")}\r\n类型：豆包语音密钥\r\n标识：{id}\r\n项目：{project}\r\n状态：{state}\r\n创建时间：{item.Text("CreateTime")}\r\n更新时间：{item.Text("UpdateTime")}\r\n适用：本项目已开通的豆包语音服务（含音频1.0）。",
            SpeechKey: new(id, project));
    }

    public async Task<string> ReadSpeechKeyAsync(SpeechKeyIdentity key, string expectedScope, CancellationToken token)
    {
        KeyDraft.ValidateProject(key.Project);
        if (!long.TryParse(key.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            throw new UserFacingException("语音密钥标识无效，请刷新列表。");
        var project = expectedScope.Split('|').Last();
        if (project != "账号全部资源" && project != key.Project)
            throw new UserFacingException("所选语音密钥不属于当前项目。");
        var context = await KeyContextAsync(expectedScope, token);
        var value = Match(await ListSpeechKeysAsync(context, key.Project, token));
        if (Match(await ListSpeechKeysAsync(context, key.Project, token)) != value)
            throw new UserFacingException("所选语音密钥已改变，请刷新列表。");
        await CheckKeyContextAsync(context, token);
        token.ThrowIfCancellationRequested();
        return value;

        string Match(IEnumerable<JsonElement> rows)
        {
            var matches = rows.Where(r => r.Text("ID", "") == key.Id).ToArray();
            if (matches.Length != 1 || !matches[0].TryGetProperty("Disable", out var disabled) || disabled.ValueKind != JsonValueKind.False)
                throw new UserFacingException("所选语音密钥已不存在或已停用，请刷新列表。");
            var raw = matches[0].Text("APIKey", "");
            if (raw.Length is < 16 or > 4096 || raw.Any(c => c is <= ' ' or > '~') || raw.Contains('*'))
                throw new UserFacingException("平台未返回完整语音密钥。");
            return raw;
        }
    }
}
