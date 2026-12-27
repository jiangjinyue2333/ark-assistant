using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record KeyDraft(string Name, string Project, KeyPermission Models, KeyPermission Endpoints)
{
    internal const int MaxExplicitModels = 50;

    public KeyDraft(string name, string project, IReadOnlyList<string> models) : this(name, project, new(models), new([])) { }

    public static void ValidateProject(string project)
    {
        if (!Regex.IsMatch(project, @"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant))
            throw new UserFacingException("请填写有效的项目名称。");
    }

    public void Validate(KeyDraft? initial = null)
    {
        if (Name.Length is < 1 or > 64 || Name.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_'))
            throw new UserFacingException("名称须为 1 至 64 个中英文、数字、短横线或下划线字符。");
        ValidateProject(Project);
        if (initial is null || !Models.Matches(initial.Models))
        {
            Models.Validate("模型");
            if (Models.Ids.Contains(SpeechService.ModelId) &&
                (initial is null || initial.Models.Deny || !initial.Models.Ids.Contains(SpeechService.ModelId)))
                throw new UserFacingException("音频1.0需豆包语音密钥，请使用“新建豆包语音密钥”。");
            if (Models.Ids.Count > MaxExplicitModels)
                throw new UserFacingException($"指定模型最多 {MaxExplicitModels} 个，已勾选 {Models.Ids.Count} 个。请减少勾选，或明确选择“全部模型”（含以后新增的模型）。");
        }
        if (initial is null || !Endpoints.Matches(initial.Endpoints)) Endpoints.Validate("接入点");
        if (initial is null && !Models.All && Models.Ids.Count == 0 && !Endpoints.All && Endpoints.Ids.Count == 0)
            throw new UserFacingException("请至少授权一个模型或接入点。");
    }

    public string Payload => JsonSerializer.Serialize(new
    {
        Name, ProjectName = Project,
        ResourceInstances = new[] { new { ResourceId = "*", ResourceType = "all" } },
        AccessControlInfo = new
        {
            AllowAll = false,
            AccessRules = new { model = Models.Rule, endpoint = Endpoints.Rule }
        }
    });

    internal void Verify(JsonElement item)
    {
        try
        {
            var access = item.GetProperty("AccessControlInfo");
            if (item.Text("Name", "") != Name || item.Text("ProjectName", "") != Project || item.Text("Status", "") != "Active" ||
                access.GetProperty("AllowAll").GetBoolean() ||
                !Models.Matches(KeyPermission.Read(access, "model")) || !Endpoints.Matches(KeyPermission.Read(access, "endpoint")))
                throw new UserFacingException("新密钥的名称、项目、状态或权限回读不一致，未确认成功；请按已返回 ID 核对。");
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        { throw new UserFacingException("新密钥缺少可核对的权限字段，请按已返回 ID 核对。"); }
    }
}

internal sealed record KeyContext(AppSettings Settings, string Scope, string Identity)
{
    public string Account => KeyApiClient.Account(Scope);
    public string Description => $"账户：{Account}\r\n方舟配置：{Settings.Profile}\r\n地域：cn-beijing";
}

internal sealed class KeyCreation(KeyDraft draft, KeyContext context)
{
    private int submitted;
    public KeyDraft Draft { get; } = draft with
    {
        Models = draft.Models with { Ids = draft.Models.Ids.ToArray() },
        Endpoints = draft.Endpoints with { Ids = draft.Endpoints.Ids.ToArray() }
    };
    public KeyContext Context { get; } = context;
    public string Description => $"{Context.Description}\r\n名称：{Draft.Name}\r\n项目：{Draft.Project}\r\n模型权限：{Draft.Models.Describe("模型")}\r\n接入点权限：{Draft.Endpoints.Describe("接入点")}\r\n\r\n确认后创建一把普通方舟密钥；不修改当前默认密钥，不发起模型调用。";
    public void SubmitOnce()
    { if (Interlocked.Exchange(ref submitted, 1) != 0) throw new UserFacingException("此创建请求已提交过。请先刷新核对，不能重复执行。"); }
}

internal sealed class KeyDeletion(ContentRecord record, KeyContext context)
{
    private int submitted;
    public ContentRecord Record { get; } = record;
    public KeyContext Context { get; } = context;
    public string Description => $"{Context.Description}\r\n名称：{Record.Name}\r\n项目：{Record.CloudKey!.Project}\r\nID：{Record.CloudKey.Id}\r\nSID：{Record.CloudKey.Sid}\r\n\r\n删除后不能恢复，使用这把密钥的应用会失去访问能力。只删除上述一把云端密钥。";
    public void SubmitOnce()
    { if (Interlocked.Exchange(ref submitted, 1) != 0) throw new UserFacingException("此删除请求已提交过，请刷新列表核对结果。"); }
}

internal sealed partial class PlatformContentSource
{
    private KeyApiClient KeyApi => keyClient ??= new(new ProcessRunner());

    public async Task<AppSettings> AuthorizeKeysAsync(string scope, CancellationToken token, IProgress<string>? deviceCode = null)
    {
        var config = settings();
        if (ArkClient.Scope(await client.StatusAsync(config, token)) != scope) throw new AccountChangedException();
        config = config with { KeyProfile = "ark-assistant-" + KeyApiClient.Account(scope) };
        await KeyApi.LoginAsync(config, token, deviceCode);
        if (await KeyApi.IdentityAsync(config, KeyApiClient.Account(scope), token) != scope.Split('|')[0])
            throw new UserFacingException("密钥管理授权主体与当前方舟登录不一致，未启用此授权。");
        if (ArkClient.Scope(await client.StatusAsync(config, token)) != scope) throw new AccountChangedException();
        return config;
    }

    private async Task<KeyContext> KeyContextAsync(string scope, CancellationToken token)
    {
        var config = settings();
        var status = await client.StatusAsync(config, token);
        if (ArkClient.Scope(status) != scope) throw new AccountChangedException();
        config = config with { Profile = status.GetProperty("active_profile").Text("name") };
        var identity = await KeyApi.IdentityAsync(config, KeyApiClient.Account(scope), token);
        if (identity != scope.Split('|')[0]) throw new UserFacingException("密钥管理授权主体与当前方舟登录不一致，请授权同一身份。", requiresKeyAuthorization: true);
        return new(config, scope, identity);
    }

    private async Task CheckKeyContextAsync(KeyContext context, CancellationToken token)
    {
        if (settings().KeyProfile != context.Settings.KeyProfile ||
            ArkClient.Scope(await client.StatusAsync(context.Settings, token)) != context.Scope ||
            await KeyApi.IdentityAsync(context.Settings, context.Account, token) != context.Identity)
            throw new AccountChangedException();
    }

    private async Task<JsonElement[]> ListManagedKeysAsync(KeyContext context, string project, CancellationToken token)
    {
        var all = new List<JsonElement>();
        int? total = null;
        for (var page = 1; page <= 100; page++)
        {
            var result = await KeyApi.QueryAsync(context.Settings, "ListApiKeys",
                JsonSerializer.Serialize(new { ProjectName = project, PageNumber = page, PageSize = 100 }), token);
            var count = result.Number("TotalCount");
            var rows = result.Items("Items");
            if (result.Number("PageNumber") != page || result.Number("PageSize") != 100 || total.HasValue && total != count ||
                rows.Count > 100 || rows.Count == 0 && count > all.Count)
                throw new UserFacingException("密钥分页不完整或查询中有变化，请重新刷新后操作。");
            total = count;
            all.AddRange(rows);
            if (all.Any(r => !long.TryParse(r.Text("Id", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) ||
                all.Select(r => r.Text("Id")).Distinct().Count() != all.Count || all.Count > count)
                throw new UserFacingException("密钥标识重复或无效，未执行操作。");
            if (all.Count == count) return all.ToArray();
        }
        throw new UserFacingException("密钥数量超出本次核对上限，未执行操作。");
    }

    private static JsonElement MatchKey(IEnumerable<JsonElement> rows, CloudKeyIdentity key)
    {
        var matches = rows.Where(r => r.Text("Id", "") == key.Id && r.Text("SID", "") == key.Sid && r.Text("ProjectName", "") == key.Project).ToArray();
        if (matches.Length != 1) throw new UserFacingException("所选密钥已改变或不存在，请刷新列表；未操作其他密钥。");
        return matches[0];
    }

    public Task LogoutKeysAsync(CancellationToken token) => KeyApi.LogoutAsync(settings(), token);

    public async Task<KeyCreation> PrepareCreateKeyAsync(KeyDraft draft, string scope, CancellationToken token)
    {
        draft.Validate();
        var context = await KeyContextAsync(scope, token);
        var selectedProject = scope.Split('|')[3];
        if (selectedProject != "账号全部资源" && selectedProject != draft.Project)
            throw new UserFacingException("目标项目与当前配置不一致，请先切换对应账户配置。");
        var preview = await client.QueryAsync(context.Settings,
            ["api", "apikey.create", "--params", draft.Payload, "--dry-run"], token);
        ArkJson.VerifyPreview(preview, "CreateApiKey", draft.Payload);
        await CheckKeyContextAsync(context, token);
        return new(draft, context);
    }

    public async Task<ContentRecord> CreateKeyAsync(KeyCreation operation, CancellationToken token)
    {
        operation.Draft.Validate();
        await CheckKeyContextAsync(operation.Context, token);
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        string? id = null;
        try
        {
            var result = await KeyApi.QueryAsync(operation.Context.Settings, "CreateApiKey", operation.Draft.Payload, token);
            id = result.Text("Id", "");
            if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            { id = null; throw new UserFacingException("创建响应没有有效 ID。"); }
            var rows = await ListManagedKeysAsync(operation.Context, operation.Draft.Project, token);
            var found = rows.Where(r => r.Text("Id", "") == id).ToArray();
            if (found.Length != 1) throw new UserFacingException("新密钥尚未在列表中得到唯一确认。");
            operation.Draft.Verify(found[0]);
            var sid = found[0].Text("SID", "");
            if (sid.Length == 0) throw new UserFacingException("新密钥缺少 SID。");
            await CheckKeyContextAsync(operation.Context, token);
            return new("ark:" + id, operation.Draft.Name, "Active", "已核对创建结果与模型和接入点权限。",
                CloudKey: new(id, sid, operation.Draft.Project));
        }
        catch (UserFacingException ex) when (id is null && ex.Message.Contains("错误码 InvalidParameter.AccessControlInfo", StringComparison.Ordinal))
        { throw; }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or InvalidOperationException or KeyNotFoundException)
        {
            throw new UserFacingException("创建结果尚未完成核对，可能已在云端创建。请按名称刷新查找，不要直接重复创建。" +
                (id is null ? "" : "\r\n已取得 ID：" + id) + (ex is UserFacingException ? "\r\n" + ex.Message : ""), ex is UserFacingException { RequiresKeyAuthorization: true });
        }
    }

    public async Task<KeyDeletion> PrepareDeleteKeyAsync(ContentRecord row, string scope, CancellationToken token)
    {
        if (row.CloudKey is not { } key) throw new UserFacingException("请选择一把云端普通密钥。");
        var context = await KeyContextAsync(scope, token);
        var found = MatchKey(await ListManagedKeysAsync(context, key.Project, token), key);
        if (found.Text("Name", "") != row.Name) throw new UserFacingException("密钥名称已改变，请刷新后再删除。");
        await CheckKeyContextAsync(context, token);
        return new(row, context);
    }

    public async Task DeleteKeyAsync(KeyDeletion operation, CancellationToken token)
    {
        var key = operation.Record.CloudKey!;
        await CheckKeyContextAsync(operation.Context, token);
        var found = MatchKey(await ListManagedKeysAsync(operation.Context, key.Project, token), key);
        if (found.Text("Name", "") != operation.Record.Name) throw new UserFacingException("密钥名称已改变，未删除，请刷新后重新确认。");
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        try
        {
            await KeyApi.QueryAsync(operation.Context.Settings, "DeleteApiKey", JsonSerializer.Serialize(new { Id = long.Parse(key.Id, CultureInfo.InvariantCulture) }), token);
            var rows = await ListManagedKeysAsync(operation.Context, key.Project, token);
            if (rows.Any(r => r.Text("Id", "") == key.Id || r.Text("SID", "") == key.Sid))
                throw new UserFacingException("回读仍找到该密钥。");
            await CheckKeyContextAsync(operation.Context, token);
        }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or InvalidOperationException or KeyNotFoundException)
        { throw new UserFacingException("删除结果尚未完成核对。请刷新查找 ID " + key.Id + "，不会自动重试。" + (ex is UserFacingException ? "\r\n" + ex.Message : ""), ex is UserFacingException { RequiresKeyAuthorization: true }); }
    }

    private async Task<string> ReadManagedKeyAsync(CloudKeyIdentity key, string scope, CancellationToken token)
    {
        var context = await KeyContextAsync(scope, token);
        MatchKey(await ListManagedKeysAsync(context, key.Project, token), key);
        var result = await KeyApi.QueryAsync(context.Settings, "GetRawApiKey",
            JsonSerializer.Serialize(new { Id = long.Parse(key.Id, CultureInfo.InvariantCulture), ProjectName = key.Project }), token);
        var value = result.Text("ApiKey", "");
        if (value.Length < 16 || value.Any(char.IsWhiteSpace) || value.Contains('*'))
            throw new UserFacingException("平台未返回可核对的完整值，未显示或复制密钥。");
        MatchKey(await ListManagedKeysAsync(context, key.Project, token), key);
        await CheckKeyContextAsync(context, token);
        token.ThrowIfCancellationRequested();
        return value;
    }
}
