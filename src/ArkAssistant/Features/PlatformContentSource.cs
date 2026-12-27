using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed partial class PlatformContentSource(Func<AppSettings> settings, ArkClient client, SecretStore secrets, HttpClient? audioDownloadClient = null, KeyApiClient? keyClient = null, HttpClient? rechargeImageClient = null) : IContentSource
{
    public async Task<string> ReadCloudKeyAsync(CloudKeyIdentity key, string expectedScope, CancellationToken token)
    {
        if (settings().KeyProfile.Length > 0) return await ReadManagedKeyAsync(key, expectedScope, token);
        var config = settings();
        var before = await client.StatusAsync(config, token);
        if (ArkClient.Scope(before) != expectedScope) throw new AccountChangedException();
        config = config with { Profile = before.GetProperty("active_profile").Text("name") };
        var records = await client.QueryAsync(config, ["auth", "apikey"], token, keys: true);
        var matches = records.Items().Where(item => item.Text("id") == key.Id && item.Text("sid") == key.Sid && item.Text("project_name") == key.Project).ToArray();
        if (matches.Length != 1 || matches[0].Text("status") != "Active")
            throw new UserFacingException("所选密钥已改变、不可用或无法唯一核对，请刷新密钥列表。");
        var value = await client.ReadKeyAsync(config, key, token);
        if (ArkClient.Scope(await client.StatusAsync(config, token)) != expectedScope) throw new AccountChangedException();
        token.ThrowIfCancellationRequested();
        return value;
    }

    public async Task<ContentRecord> GetModelAsync(ContentRecord model, string expectedScope, CancellationToken cancellationToken)
    {
        if (SpeechService.IsModel(model)) return await GetSpeechServiceAsync(model, expectedScope, cancellationToken);
        var config = settings();
        var before = await client.StatusAsync(config, cancellationToken);
        if (ArkClient.Scope(before) != expectedScope) throw new AccountChangedException();
        config = config with { Profile = before.GetProperty("active_profile").Text("name") };
        var args = new List<string> { "models", "get", model.Id };
        if (!string.IsNullOrEmpty(model.ModelVersion)) args.Add(model.ModelVersion);
        var result = await client.QueryAsync(config, args.ToArray(), cancellationToken);
        if (ArkClient.Scope(await client.StatusAsync(config, cancellationToken)) != expectedScope) throw new AccountChangedException();
        return ModelDetails.Read(result, model);
    }

    public async Task<ModelActivation> PrepareActivationAsync(ContentRecord model, string expectedScope, CancellationToken cancellationToken)
    {
        if (SpeechService.IsModel(model)) return await PrepareSpeechActivationAsync(model, expectedScope, cancellationToken);
        var detail = await GetModelAsync(model, expectedScope, cancellationToken);
        if (detail.State == "已开通") throw new UserFacingException("当前基础模型已开通，无需重复开通。可查询状态与价格查看权益。");
        var config = settings();
        var before = await client.StatusAsync(config, cancellationToken);
        if (ArkClient.Scope(before) != expectedScope) throw new AccountChangedException();
        var profile = before.GetProperty("active_profile");
        config = config with { Profile = profile.Text("name") };
        var description = $"基础模型：{model.Id}\r\n所选版本：{model.ModelVersion}\r\n账户：{profile.Text("owner_trn")}\r\n配置：{config.Profile}\r\n项目：{profile.Text("project")}\r\n地域：{profile.Text("region")}\r\n子服务：基础服务（推理与精调），作用于基础模型，不是单版本白名单。\r\n\r\n确认执行后向官方申请开通。平台可能要求余额或预留金额，实际以平台结果为准；此操作不会发起推理。";
        var activation = new ModelActivation(model, config, expectedScope, description);
        activation.VerifyPreview(await client.QueryAsync(config, activation.Arguments(preview: true), cancellationToken));
        return activation;
    }

    public async Task<ContentRecord> ActivateAsync(ModelActivation activation, CancellationToken cancellationToken)
    {
        if (SpeechService.IsModel(activation.Model) || activation.Speech is not null) return await ActivateSpeechAsync(activation, cancellationToken);
        if (ArkClient.Scope(await client.StatusAsync(activation.Settings, cancellationToken)) != activation.Scope)
            throw new AccountChangedException();
        var sent = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            sent = true;
            var result = await client.QueryAsync(activation.Settings, activation.Arguments(preview: false), cancellationToken);
            if (result.Text("foundation_model", "") != activation.Model.Id || result.Text("state", "") != "Available")
                throw new UserFacingException("平台尚未确认开通可用。");
            var verified = await GetModelAsync(activation.Model, activation.Scope, cancellationToken);
            if (verified.State != "已开通") throw new UserFacingException("开通后的权益回读尚未确认可用。");
            return verified;
        }
        catch (Exception ex) when (sent && ex is UserFacingException or OperationCanceledException or AccountChangedException)
        {
            throw new UserFacingException("本次开通结果尚未完成核对；请求可能尚未发出，也可能已被平台接受。请先查询该模型状态，不要因超时或取消而直接重复开通。" +
                (ex is UserFacingException ? "\r\n" + ex.Message : ""));
        }
    }

    public async Task<EndpointDeployment> PrepareDeploymentAsync(ContentRecord model, string name, string project, string expectedScope, CancellationToken cancellationToken)
    {
        if (SpeechService.IsModel(model)) throw new UserFacingException("音频生成1.0通过豆包语音接口调用，无需创建方舟推理接入点。");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || name.Any(char.IsControl))
            throw new UserFacingException("接入点名称须为 1 至 64 个字符，不能含控制字符。");
        if (string.IsNullOrWhiteSpace(project) || project.Any(char.IsControl))
            throw new UserFacingException("请明确填写接入点所属项目。");
        var detail = await GetModelAsync(model, expectedScope, cancellationToken);
        if (detail.State != "已开通") throw new UserFacingException("请先明确开通该模型基础服务；部署流程不会隐式开通。");
        var config = settings();
        var before = await client.StatusAsync(config, cancellationToken);
        if (ArkClient.Scope(before) != expectedScope) throw new AccountChangedException();
        var profile = before.GetProperty("active_profile");
        config = config with { Profile = profile.Text("name") };
        if (profile.Text("project") is var selectedProject && selectedProject != "账号全部资源" && selectedProject != project)
            throw new UserFacingException("所填项目与当前配置不一致，请先切换到对应项目配置。");
        var capability = await client.QueryAsync(config, ["infer", "endpoint", "capability", "get", "--model", model.Id, "--version", detail.ModelVersion!], cancellationToken);
        EndpointDeployment.VerifyCapability(capability, detail);
        var description = $"账户：{profile.Text("owner_trn")}\r\n配置：{config.Profile}\r\n地域：{profile.Text("region")}\r\n目标项目：{project}\r\n新接入点名称：{name}\r\n基础模型：{model.Id}\r\n精确版本：{detail.ModelVersion}\r\n\r\n确认后只创建一个共享推理接入点，使用官方默认配置，不开通其他模型、不修改默认调用资源、不发起推理。接入点是云端计费资源，实际费用以官方规则为准；本地预览不是服务端创建成功证明。";
        var deployment = new EndpointDeployment(detail, config, expectedScope, name, project, description);
        var preview = await client.QueryAsync(config, ["api", "infer_endpoint.create_endpoint", "--params", deployment.Payload, "--dry-run"], cancellationToken);
        ArkJson.VerifyPreview(preview, "CreateEndpoint", deployment.Payload);
        return deployment;
    }

    public async Task<ContentRecord> DeployAsync(EndpointDeployment deployment, CancellationToken cancellationToken)
    {
        if (ArkClient.Scope(await client.StatusAsync(deployment.Settings, cancellationToken)) != deployment.Scope)
            throw new AccountChangedException();
        cancellationToken.ThrowIfCancellationRequested();
        string? createdId = null;
        try
        {
            var result = await client.QueryAsync(deployment.Settings, ["api", "infer_endpoint.create_endpoint", "--params", deployment.Payload], cancellationToken);
            var id = result.GetProperty("Result").Text("Id", "");
            if (!id.StartsWith("ep-", StringComparison.Ordinal)) throw new UserFacingException("创建响应缺少可核对的接入点 ID。");
            createdId = id;
            var endpoint = await client.QueryAsync(deployment.Settings, ["infer", "endpoint", "get", id], cancellationToken);
            if (ArkClient.Scope(await client.StatusAsync(deployment.Settings, cancellationToken)) != deployment.Scope)
                throw new AccountChangedException();
            return deployment.VerifyCreated(endpoint, id);
        }
        catch (Exception ex) when (ex is UserFacingException or OperationCanceledException or AccountChangedException or KeyNotFoundException or InvalidOperationException)
        {
            throw new UserFacingException("接入点创建结果尚未完成核对，可能已在云端创建。请按名称与模型版本查询接入点列表，不要直接重复创建。" +
                (createdId is null ? "" : "\r\n已取得接入点 ID：" + createdId) +
                (ex is UserFacingException ? "\r\n" + ex.Message : ""));
        }
    }

    public async Task<PageResult> LoadAsync(PageId page, int offset, CancellationToken cancellationToken)
    {
        var config = settings();
        if (page == PageId.Settings) return LocalSettings(config);
        var status = await client.StatusAsync(config, cancellationToken);
        if (page == PageId.Account) return Account(status);
        var scope = ArkClient.Scope(status);
        var profile = status.GetProperty("active_profile");
        // Pin the effective profile so changing the CLI default cannot redirect a request.
        config = config with { Profile = profile.Text("name") };
        PageResult result = page switch
        {
            PageId.Keys => await KeysAsync(config, scope, cancellationToken),
            PageId.Models => new([
                Group("catalog", "公共模型目录", PageId.Catalog, "公共目录不代表账户已开通。"),
                Group("endpoints", "推理接入点", PageId.Endpoints, "当前账户与项目中的接入点。"),
                Group("text", "可用文本资源", PageId.TextModels, "当前 Profile 可访问资源；不是额度或模型调用验证。"),
                Group("audio", "可用音频资源", PageId.AudioModels, "当前 Profile 可访问资源；无结果不证明模型未开通。"),
                Group("image", "可用图像资源", PageId.ImageModels, "当前 Profile 可访问资源。"),
                Group("video", "可用视频资源", PageId.VideoModels, "当前 Profile 可访问资源。")], scope),
            PageId.Catalog => Catalog(await Query(["models", "list", "--no-cache", "--page-size", "50", "--page-number", (offset / 50 + 1).ToString(CultureInfo.InvariantCulture)]), scope, offset),
            PageId.Endpoints => Endpoints(await Query(["infer", "endpoint", "list", "--page-size", "50", "--page-number", (offset / 50 + 1).ToString(CultureInfo.InvariantCulture)]), scope, offset),
            PageId.TextModels or PageId.AudioModels or PageId.ImageModels or PageId.VideoModels => Resources(await Query(["resources", "list", "--modality", page switch { PageId.AudioModels => "audio", PageId.ImageModels => "image", PageId.VideoModels => "video", _ => "text" }]), scope),
            PageId.Fees => new([
                Group("balance", "账户余额", PageId.Balance, "可用余额、现金余额、欠费和冻结金额；不混同套餐配额。"),
                Group("free-quota", "免费额度", PageId.FreeQuota, "各模型免费额度的剩余、已用、总量与资源包；数据可能延迟。"),
                Group("bills", $"方舟账单 {config.BillingMonth}", PageId.Bills, "按账期分页查询方舟分账明细，不包含订阅产品；当日可能尚未出账。")], scope),
            PageId.Balance => Balance(await Query(["api", "billing.query_balance_acct", "--params", "{}"]), scope, profile),
            PageId.FreeQuota => await LoadFreeQuotaAsync(config, scope, offset, cancellationToken),
            PageId.Bills => Bills(await Query(["billing", "list", "--start", config.BillingMonth, "--limit", "50", "--offset", offset.ToString(CultureInfo.InvariantCulture)]), scope, offset, config.BillingMonth),
            _ => throw new UserFacingException("此页面尚未接入。")
        };
        if (scope != ArkClient.Scope(await client.StatusAsync(config, cancellationToken)))
            throw new AccountChangedException();
        if (result.Items.Any(r => r.Id.Length == 0 || r.Id.Contains("未取得", StringComparison.Ordinal)) ||
            result.Items.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != result.Items.Count)
            throw new UserFacingException("记录缺少可区分的稳定标识，未覆盖当前列表。");
        if (result.HasMore && result.Items.Count == 0)
            throw new UserFacingException("分页响应为空但仍标记有更多，无法确认覆盖范围。");
        return result;

        Task<JsonElement> Query(string[] args, bool keys = false) => client.QueryAsync(config, args, cancellationToken, keys);
    }

    private static ContentRecord Group(string id, string name, PageId child, string details) => new(id, name, "", details, child);

    private static PageResult Account(JsonElement status)
    {
        var logged = ArkClient.IsLoggedIn(status);
        var rows = new List<ContentRecord>();
        if (status.TryGetProperty("active_profile", out var profile))
            rows.Add(new("identity", "当前账户", logged ? "已登录" : "未登录",
                $"身份：{profile.Text("owner_trn")}\r\n配置：{profile.Text("name")}\r\n项目：{profile.Text("project")}\r\n地域：{profile.Text("region")}\r\n身份类型：{status.Text("identity_type")}\r\n登录来源：{status.Text("auth_method")}\r\n模型调用：未验证"));
        else rows.Add(new("identity", "当前账户", "未登录", "使用应用菜单中的官方登录。"));
        if (status.TryGetProperty("profiles_summary", out var profiles) && profiles.ValueKind == JsonValueKind.Array)
            foreach (var item in profiles.EnumerateArray())
                rows.Add(new("profile:" + item.Text("name"), item.Text("name"), "账户配置",
                    $"配置：{item.Text("name")}\r\n项目：{item.Text("project")}\r\n地域：{item.Text("region")}\r\n类型：{item.Text("type")}\r\n使用操作菜单可切换应用上下文。", Profile: item.Text("name")));
        return new(rows, logged ? ArkClient.Scope(status) : "logged-out");
    }

    private async Task<PageResult> KeysAsync(AppSettings config, string scope, CancellationToken token)
    {
        var rows = new List<ContentRecord>();
        var notices = new List<string>();
        try
        {
            var data = await client.QueryAsync(config, ["auth", "apikey"], token, keys: true);
            rows.AddRange(data.Items().Select(item => new ContentRecord("ark:" + item.Text("id"), item.Text("name"), "方舟，" + item.Text("status"),
            $"名称：{item.Text("name")}\r\n类型：方舟普通 Key（非 IAM Key）\r\n标识：{item.Text("id")}\r\n状态：{item.Text("status")}\r\n项目：{item.Text("project_name")}\r\nSID：{item.Text("sid")}\r\n模型权限：{item.Text("model_permissions")}\r\n接入点权限：{item.Text("endpoint_permissions")}",
            CloudKey: new(item.Text("id"), item.Text("sid"), item.Text("project_name")))));
        }
        catch (UserFacingException ex) { notices.Add("方舟密钥未加载：" + ex.Message); }
        if (config.KeyProfile.Length == 0) notices.Add("语音密钥需先授权密钥管理。");
        else
        {
            try
            {
                var speech = await LoadSpeechKeyRecordsAsync(scope, token);
                rows.AddRange(speech.Items);
                if (speech.Notice.Length > 0) notices.Add(speech.Notice);
            }
            catch (UserFacingException ex) { notices.Add("语音密钥未加载：" + ex.Message); }
        }
        token.ThrowIfCancellationRequested();
        rows.AddRange(secrets.List(scope));
        return new(rows, scope, Notice: string.Join(" ", notices));
    }

    private static PageResult Catalog(JsonElement data, string scope, int offset)
    {
        var items = data.Items().Select(item => new ContentRecord(item.Text("name"), item.Text("display_name", item.Text("name")), "公共目录",
            $"名称：{item.Text("display_name")}\r\n标识：{item.Text("name")}\r\n供应商：{item.Text("vendor_name")}\r\n版本：{item.Text("primary_version")}\r\n说明：{item.Text("display_description")}\r\n账户开通状态：未取得；可从操作菜单查询开通状态与价格。", ModelVersion: item.Text("primary_version", "") )).ToArray();
        return new(items, scope, offset + items.Length < data.Number("total_count"), offset + items.Length);
    }

    private static PageResult Endpoints(JsonElement data, string scope, int offset)
    {
        var items = data.Items("Items").Select(item => new ContentRecord(item.Text("Id"), item.Text("Name", item.Text("Id")), item.Text("Status"),
            $"标识：{item.Text("Id")}\r\n名称：{item.Text("Name")}\r\n状态：{item.Text("Status")}\r\n项目：{item.Text("ProjectName")}\r\n创建时间：{item.Text("CreateTime")}",
            EndpointProject: item.Text("ProjectName", ""))).ToArray();
        return new(items, scope, offset + items.Length < data.Number("TotalCount"), offset + items.Length);
    }

    private static PageResult Resources(JsonElement data, string scope)
    {
        var items = data.Items().Select(item => new ContentRecord(item.Text("id"), item.Text("name", item.Text("id")),
            item.TryGetProperty("invocable", out var invocable) && invocable.ValueKind == JsonValueKind.True ? "配置类型兼容" : "兼容性待核实",
            $"标识：{item.Text("id")}\r\n资源类型：{item.Text("resource_kind")}\r\n数据面：{item.Text("data_plane")}\r\n凭证类型：{item.Text("credential_kind")}\r\n来源：{data.Text("source")}\r\n调用权限：此列表仅说明配置与资源类型兼容，不验证密钥有效期、权限、额度或实际调用结果。" )).ToArray();
        return new(items, scope, Notice: "仅当前 Profile 和所选模态的资源发现结果，不能作为任何密钥的调用权限证明。");
    }

    internal static PageResult Balance(JsonElement data, string scope, JsonElement profile)
    {
        if (!data.TryGetProperty("Result", out var value) || value.Text("AccountID", "").Length == 0)
            throw new UserFacingException("余额响应缺少账户归属，无法确认查询结果。");
        var account = value.Text("AccountID");
        if (!profile.Text("owner_trn").Split(':').Contains(account))
            throw new UserFacingException("余额账户与当前身份不匹配，未显示金额。");
        var currency = value.Text("Currency", "币种未取得");
        return new(new[] { ("AvailableBalance", "可用余额"), ("CashBalance", "现金余额"), ("ArrearsBalance", "欠费"), ("FreezeAmount", "冻结金额"), ("CreditLimit", "信控额度") }
            .Select(field => new ContentRecord(field.Item1, field.Item2, value.Money(field.Item1) + " " + currency,
                $"项目：{field.Item2}\r\n金额：{value.Money(field.Item1)}\r\n币种：{currency}\r\n账户：{account}\r\n范围：账户资金，不是项目额度或套餐配额。" )).ToArray(), scope);
    }

    internal static PageResult Bills(JsonElement data, string scope, int offset, string month)
    {
        if (data.TryGetProperty("partial_failures", out var failures) && failures.ValueKind == JsonValueKind.Array &&
            failures.EnumerateArray().Any(f => !f.Text("reason", "").StartsWith("windowed sample (", StringComparison.Ordinal)))
            throw new UserFacingException("账单包含未完成的分片，未将部分返回标记为完整账单。请缩小范围后重试。");
        var items = data.Items().Select(item => new ContentRecord(BillIdentity(item, month), item.Text("ProductZh", item.Text("Product")), item.Money("PayableAmount") + " " + item.Text("Currency", "币种未取得"),
            $"账期：{item.Text("BillPeriod")}\r\n日期：{item.Text("BillingDate")}\r\n产品：{item.Text("Product")}\r\n拆分项：{item.Text("SplitItemID")}\r\n应付：{item.Money("PayableAmount")}\r\n币种：{item.Text("Currency")}\r\n计量：{item.Text("Count")} {item.Text("Unit")}\r\n范围：方舟产品分账，不含订阅；当日可能尚未出账。" )).ToArray();
        return new(items, scope, offset + items.Length < data.Number("total_records"), offset + items.Length,
            "按账期加载部分分账明细；未汇总为全账户总账。费用缺失不按零处理。");
    }

    private static string BillIdentity(JsonElement item, string month)
    {
        var id = item.Text("BillID", "");
        if (id.Length > 0) return id;
        // shortcut: aggregation rows have no universal ID; reject ambiguous rows until the account provides a documented bill ID.
        var fields = new[] { "BillPeriod", "BillingDate", "Product", "SplitItemID", "BillingMode", "InstanceNo", "UsageStartTime", "UsageEndTime", "CostItemID", "OwnerID", "PayerID" };
        return month + ":" + JsonSerializer.Serialize(fields.Select(f => item.Text(f, "")).ToArray());
    }

    private static PageResult LocalSettings(AppSettings config) => new([
        new("tools", "后台工具", File.Exists(config.ResolveArkPath()) ? "已配置" : "未找到", $"Ark CLI：{config.ResolveArkPath()}\r\n已验证兼容版本：1.0.97\r\n使用操作菜单检查实际版本；更新需明确打开官方发布页。"),
        new("context", "账户上下文", config.Profile.Length == 0 ? "使用 CLI 默认配置" : config.Profile, $"配置：{config.Profile}\r\n项目与地域：由官方 Profile 决定，在账户页可读取。\r\n账期：{config.BillingMonth}"),
        new("storage", "本地存储", "Windows 用户保护", $"设置和导入密钥目录：{AppPaths.DataDirectory}\r\n密钥使用 Windows DPAPI；迁移电脑或 Windows 用户后不能解密，需重新导入。")], "local");
}

internal sealed class AccountChangedException() : Exception("账户上下文已改变，请重新进入分类。");
