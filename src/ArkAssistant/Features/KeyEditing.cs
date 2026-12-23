using System.Text.Json;
using System.Text.Json.Nodes;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed class KeyEdit(ContentRecord record, KeyContext context, JsonElement metadata)
{
    private int submitted;
    public ContentRecord Record { get; } = record;
    public KeyContext Context { get; } = context;
    private readonly JsonElement snapshot = Snapshot(metadata);
    public KeyDraft InitialDraft { get; } = ReadDraft(record, metadata);

    private static KeyDraft ReadDraft(ContentRecord row, JsonElement metadata)
    {
        try
        {
            var access = metadata.GetProperty("AccessControlInfo");
            return new(row.Name, row.CloudKey!.Project, KeyPermission.Read(access, "model"), KeyPermission.Read(access, "endpoint"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        { throw new UserFacingException("该密钥的模型或接入点规则无法完整读取，暂不能安全编辑；原配置保持不变。"); }
    }

    public string Payload(KeyDraft draft)
    {
        draft.Validate(InitialDraft);
        if (draft.Project != Record.CloudKey!.Project) throw new UserFacingException("编辑密钥不能改变所属项目。");
        var payload = new JsonObject { ["Id"] = long.Parse(Record.CloudKey.Id), ["Name"] = draft.Name };
        var modelsChanged = !draft.Models.Matches(InitialDraft.Models);
        var endpointsChanged = !draft.Endpoints.Matches(InitialDraft.Endpoints);
        if (modelsChanged || endpointsChanged)
        {
            var access = JsonNode.Parse(snapshot.GetProperty("AccessControlInfo").GetRawText())!.AsObject();
            var rules = access["AccessRules"]?.AsObject() ?? new JsonObject();
            var global = access["AllowAll"]!.GetValue<bool>();
            if (global && rules.Any(r => r.Key is not ("model" or "endpoint")))
                throw new UserFacingException("该密钥有当前表单不支持的资源规则，请仅修改名称。");
            if (global || modelsChanged) rules["model"] = JsonSerializer.SerializeToNode(draft.Models.Rule);
            if (global || endpointsChanged) rules["endpoint"] = JsonSerializer.SerializeToNode(draft.Endpoints.Rule);
            access["AllowAll"] = false;
            if (access["AccessRules"] is null) access["AccessRules"] = rules;
            payload["AccessControlInfo"] = access;
        }
        return payload.ToJsonString();
    }

    public string Description(KeyDraft draft)
    {
        static string Change(string label, KeyPermission before, KeyPermission after) =>
            $"{label}权限：" + (before.Matches(after) ? "保持原样，" : "改为") + after.Describe(label);
        return $"{Context.Description}\r\nID：{Record.CloudKey!.Id}\r\nSID：{Record.CloudKey.Sid}\r\n项目：{Record.CloudKey.Project}\r\n原名称：{Record.Name}\r\n新名称：{draft.Name}\r\n" +
            Change("模型", InitialDraft.Models, draft.Models) + "\r\n" + Change("接入点", InitialDraft.Endpoints, draft.Endpoints) +
            "\r\nIP 限制保持原样。\r\n\r\n权限变更会影响使用这把密钥的应用。完整值和默认密钥不变。";
    }

    public void VerifyUnchanged(JsonElement current)
    {
        if (!JsonNode.DeepEquals(JsonNode.Parse(snapshot.GetRawText()), JsonNode.Parse(Snapshot(current).GetRawText())))
            throw new UserFacingException("密钥在编辑期间已被修改，请刷新后重新编辑；未覆盖云端变更。");
    }

    public void VerifyUpdated(JsonElement current, string payload)
    {
        using var request = JsonDocument.Parse(payload);
        var target = request.RootElement;
        if (current.Text("Name", "") != target.Text("Name", "") || current.Text("Status", "") != snapshot.Text("Status", "") ||
            !SameRules(current.GetProperty("AccessControlInfo"), target.TryGetProperty("AccessControlInfo", out var access) ? access : snapshot.GetProperty("AccessControlInfo")) ||
            !JsonNode.DeepEquals(JsonNode.Parse(Snapshot(current).GetRawText())!["IPWhiteListInfo"], JsonNode.Parse(snapshot.GetRawText())!["IPWhiteListInfo"]))
            throw new UserFacingException("编辑后的名称、权限或限制回读不一致，未确认成功。");
    }

    private static bool SameRules(JsonElement current, JsonElement expected)
    {
        JsonNode Normalize(JsonElement value)
        {
            var node = JsonNode.Parse(value.GetRawText())!;
            if (node["AccessRules"] is JsonObject rules)
                foreach (var entry in rules)
                    if (entry.Value is JsonObject rule)
                        rule["Ids"] = new JsonArray((rule["Ids"]?.AsArray().Select(v => v!.GetValue<string>()) ?? []).Order().Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
            return node;
        }
        return JsonNode.DeepEquals(Normalize(current), Normalize(expected));
    }

    private static JsonElement Snapshot(JsonElement metadata) => JsonSerializer.SerializeToElement(new
    {
        Id = metadata.Text("Id"), SID = metadata.Text("SID"), Name = metadata.Text("Name"),
        ProjectName = metadata.Text("ProjectName"), Status = metadata.Text("Status"),
        AccessControlInfo = metadata.GetProperty("AccessControlInfo"),
        IPWhiteListInfo = metadata.TryGetProperty("IPWhiteListInfo", out var ip) ? (JsonElement?)ip : null
    });

    public void SubmitOnce()
    { if (Interlocked.Exchange(ref submitted, 1) != 0) throw new UserFacingException("此编辑请求已提交过，请刷新核对结果。"); }
}

internal sealed partial class PlatformContentSource
{
    public async Task<KeyEdit> PrepareEditKeyAsync(ContentRecord row, string scope, CancellationToken token)
    {
        if (row.CloudKey is not { } key) throw new UserFacingException("请选择一把云端普通密钥。");
        var context = await KeyContextAsync(scope, token);
        var found = MatchKey(await ListManagedKeysAsync(context, key.Project, token), key);
        if (found.Text("Name", "") != row.Name) throw new UserFacingException("密钥名称已改变，请刷新后编辑。");
        await CheckKeyContextAsync(context, token);
        try { return new(row, context, found); }
        catch (KeyNotFoundException) { throw new UserFacingException("密钥权限未完整读取，不能安全编辑。"); }
    }

    public async Task EditKeyAsync(KeyEdit operation, KeyDraft draft, CancellationToken token)
    {
        var payload = operation.Payload(draft);
        var key = operation.Record.CloudKey!;
        await CheckKeyContextAsync(operation.Context, token);
        operation.VerifyUnchanged(MatchKey(await ListManagedKeysAsync(operation.Context, key.Project, token), key));
        token.ThrowIfCancellationRequested(); operation.SubmitOnce();
        try
        {
            await KeyApi.QueryAsync(operation.Context.Settings, "UpdateApiKey", payload, token);
            operation.VerifyUpdated(MatchKey(await ListManagedKeysAsync(operation.Context, key.Project, token), key), payload);
            await CheckKeyContextAsync(operation.Context, token);
        }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or InvalidOperationException or KeyNotFoundException)
        { throw new UserFacingException("编辑结果尚未完成核对，请刷新 ID " + key.Id + " 检查名称与权限；不会自动重试。" + (ex is UserFacingException ? "\r\n" + ex.Message : ""), ex is UserFacingException { RequiresKeyAuthorization: true }); }
    }
}
