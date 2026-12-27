using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record SpeechKeyEditDraft(string Name, bool Disabled);

internal sealed class SpeechKeyChange(ContentRecord record, KeyContext context, JsonElement metadata)
{
    private int submitted;
    public ContentRecord Record { get; } = record;
    public KeyContext Context { get; } = context;
    private readonly JsonElement snapshot = Snapshot(metadata);
    public SpeechKeyEditDraft Initial { get; } = new(metadata.Text("Name"), metadata.GetProperty("Disable").GetBoolean());
    public string Description => $"类型：豆包语音密钥\r\n账户：{Context.Account}\r\n项目：{Record.SpeechKey!.Project}\r\nID：{Record.SpeechKey.Id}\r\n名称：{Initial.Name}\r\n状态：{(Initial.Disabled ? "已停用" : "已启用")}";

    public void VerifyUnchanged(JsonElement current)
    {
        if (!JsonElement.DeepEquals(snapshot, Snapshot(current)))
            throw new UserFacingException("语音密钥已被修改，请刷新后重新确认；未覆盖云端变更。");
    }

    private static JsonElement Snapshot(JsonElement value) => JsonSerializer.SerializeToElement(new
    {
        ID = value.Text("ID"), Name = value.Text("Name"), Disable = value.GetProperty("Disable").GetBoolean(),
        CreateTime = value.Text("CreateTime", ""), UpdateTime = value.Text("UpdateTime", "")
    });

    public void SubmitOnce()
    {
        if (Interlocked.Exchange(ref submitted, 1) != 0)
            throw new UserFacingException("此请求已提交过，请刷新核对结果，不能重复执行。");
    }
}

internal sealed partial class PlatformContentSource
{
    public async Task<SpeechKeyChange> PrepareSpeechKeyChangeAsync(ContentRecord row, string scope, CancellationToken token)
    {
        if (row.SpeechKey is not { } key) throw new UserFacingException("请选择一把豆包语音密钥。");
        KeyDraft.ValidateProject(key.Project);
        if (!int.TryParse(key.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
            id.ToString(CultureInfo.InvariantCulture) != key.Id)
            throw new UserFacingException("语音密钥标识无效，请刷新列表。");
        var project = scope.Split('|').Last();
        if (project != "账号全部资源" && project != key.Project)
            throw new UserFacingException("所选语音密钥不属于当前项目。");
        var context = await KeyContextAsync(scope, token);
        var found = MatchSpeechKey(await ListSpeechKeysAsync(context, key.Project, token), key);
        if (found.Text("Name", "") != row.Name) throw new UserFacingException("语音密钥名称已改变，请刷新后操作。");
        var operation = new SpeechKeyChange(row, context, found);
        await CheckKeyContextAsync(context, token);
        token.ThrowIfCancellationRequested();
        return operation;
    }

    public Task EditSpeechKeyAsync(SpeechKeyChange operation, SpeechKeyEditDraft draft, CancellationToken token) =>
        SubmitSpeechKeyChangeAsync(operation, draft, token);

    public Task DeleteSpeechKeyAsync(SpeechKeyChange operation, CancellationToken token) =>
        SubmitSpeechKeyChangeAsync(operation, null, token);

    private async Task SubmitSpeechKeyChangeAsync(SpeechKeyChange operation, SpeechKeyEditDraft? draft, CancellationToken token)
    {
        var key = operation.Record.SpeechKey!;
        if (draft is not null)
        {
            new SpeechKeyDraft(draft.Name, key.Project).Validate();
            if (draft == operation.Initial) throw new UserFacingException("名称和启用状态未改变。");
        }
        var payload = new JsonObject { ["ID"] = int.Parse(key.Id, CultureInfo.InvariantCulture), ["ProjectName"] = key.Project };
        if (draft is not null)
        {
            if (draft.Name != operation.Initial.Name) payload["Name"] = draft.Name;
            if (draft.Disabled != operation.Initial.Disabled) payload["Disable"] = draft.Disabled;
        }
        await CheckKeyContextAsync(operation.Context, token);
        var rows = await ListSpeechKeysAsync(operation.Context, key.Project, token);
        operation.VerifyUnchanged(MatchSpeechKey(rows, key));
        if (draft is not null && draft.Name != operation.Initial.Name) RequireNewSpeechKeyName(rows, draft.Name);
        await CheckKeyContextAsync(operation.Context, token);
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        var authorizationRequired = false;
        try
        {
            try
            {
                await KeyApi.QueryAsync(operation.Context.Settings, draft is null ? "DeleteAPIKey" : "UpdateAPIKey", payload.ToJsonString(), token);
            }
            catch (Exception ex) when (ex is UserFacingException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                authorizationRequired = ex is UserFacingException { RequiresKeyAuthorization: true };
                // A lost write response is resolved only by reading the same identity and record.
            }
            await CheckKeyContextAsync(operation.Context, token);
            rows = await ListSpeechKeysAsync(operation.Context, key.Project, token);
            if (draft is null)
            {
                if (rows.Any(r => r.Text("ID", "") == key.Id)) throw new UserFacingException("回读仍找到该密钥。");
            }
            else
            {
                var current = MatchSpeechKey(rows, key);
                if (current.Text("Name", "") != draft.Name || current.GetProperty("Disable").GetBoolean() != draft.Disabled)
                    throw new UserFacingException("名称或启用状态回读不一致。");
            }
            await CheckKeyContextAsync(operation.Context, token);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new UserFacingException($"{(draft is null ? "删除" : "编辑")}结果未确认，请刷新核对项目 {key.Project} 中的 ID {key.Id}；不会自动重复提交。",
                authorizationRequired || ex is UserFacingException { RequiresKeyAuthorization: true });
        }
    }

    private static JsonElement MatchSpeechKey(IEnumerable<JsonElement> rows, SpeechKeyIdentity key)
    {
        var matches = rows.Where(r => r.Text("ID", "") == key.Id).ToArray();
        if (matches.Length != 1 || !matches[0].TryGetProperty("Disable", out var disabled) || disabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new UserFacingException("所选语音密钥不存在或状态无法核对，请刷新列表。");
        return matches[0];
    }
}
