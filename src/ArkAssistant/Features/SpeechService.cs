using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal static class SpeechService
{
    public const string ModelId = "doubao-seed-audio-1-0";
    // Product 10047 maps to the creation service 10074 in the official service catalog.
    public const string ResourceId = "volc.service_type.10074";
    public const string PriceUrl = "https://docs.volcengine.com/docs/6561/1359370";
    public const string Pricing = "官网参考价格（2026-12-26）：推理服务-API调用 1元/分钟。支持资源包预付费和按调用量后付费。\r\n实时价格、资源包优惠及试用规则请以官方说明为准：" + PriceUrl;
    public static bool IsModel(ContentRecord? model) => model?.Id == ModelId;

    public static string Project(ContentRecord model, string scope)
    {
        var current = scope.Split('|').Last();
        var project = model.ServiceProject ?? current;
        KeyDraft.ValidateProject(project);
        if (current != "账号全部资源" && current != project)
            throw new UserFacingException("所选语音项目与当前账户配置不一致，请切换到对应项目后操作。");
        return project;
    }

    public static string Payload(string project) => JsonSerializer.Serialize(new { ProjectName = project, ResourceID = ResourceId });

    public static ContentRecord Read(JsonElement result, ContentRecord model, string project)
    {
        var fields = new[] { "Status", "ResourceID", "InstanceNumber", "Level", "BillingRules", "ProductDoc" };
        if (result.ValueKind != JsonValueKind.Object || fields.Any(f => !result.TryGetProperty(f, out var v) || v.ValueKind != JsonValueKind.String))
            throw new UserFacingException("豆包语音响应缺少服务状态字段，未将未知结果当作未开通。");
        // The official API returns these six empty strings when this project has no service instance.
        var absent = fields.All(f => result.GetProperty(f).GetString() == "");
        var rawState = result.Text("Status");
        if (!absent && (result.Text("ResourceID") != ResourceId || result.Text("InstanceNumber").Length == 0 || rawState.Length == 0))
            throw new UserFacingException("豆包语音返回的服务标识或实例状态无法核对，请在官方服务管理页检查。");
        var state = absent ? "未开通" : rawState == "active" ? "已开通" : "待核对（" + rawState + "）";
        var details = $"服务：豆包音频生成模型1.0\r\n所属平台：豆包语音\r\n项目：{project}\r\n状态：{state}\r\n";
        if (!absent) details += $"服务版本：{result.Text("Level")}\r\n实例：{result.Text("InstanceNumber")}\r\n";
        details += "\r\n" + Pricing + "\r\n\r\n调用密钥：豆包语音API Key（非方舟密钥）。\r\n服务管理：https://console.volcengine.com/speech/new/setting/activate?projectName=" + Uri.EscapeDataString(project);
        return model with { State = state, Details = details, ServiceProject = project };
    }
}

internal sealed class SpeechActivation(KeyContext context, AppSettings initialSettings, string project)
{
    private int submitted;
    public KeyContext Context { get; } = context;
    public AppSettings InitialSettings { get; } = initialSettings;
    public string Project { get; } = project;
    public void SubmitOnce()
    {
        if (Interlocked.Exchange(ref submitted, 1) != 0)
            throw new UserFacingException("本次语音服务开通已提交过，请先查询状态，不能重复执行。");
    }
}

internal sealed partial class PlatformContentSource
{
    private async Task<ContentRecord> GetSpeechServiceAsync(ContentRecord model, string scope, CancellationToken token)
    {
        var project = SpeechService.Project(model, scope);
        var context = await KeyContextAsync(scope, token);
        var detail = await ReadSpeechServiceAsync(model, context, project, token);
        await CheckKeyContextAsync(context, token);
        token.ThrowIfCancellationRequested();
        return detail;
    }

    private async Task<ContentRecord> ReadSpeechServiceAsync(ContentRecord model, KeyContext context, string project, CancellationToken token) =>
        SpeechService.Read(await KeyApi.QueryAsync(context.Settings, "ServiceStatus", SpeechService.Payload(project), token), model, project);

    private async Task<ModelActivation> PrepareSpeechActivationAsync(ContentRecord model, string scope, CancellationToken token)
    {
        var initial = settings();
        var project = SpeechService.Project(model, scope);
        var context = await KeyContextAsync(scope, token);
        var detail = await ReadSpeechServiceAsync(model, context, project, token);
        await CheckKeyContextAsync(context, token);
        if (settings() != initial) throw new AccountChangedException();
        RequireUnopenedSpeech(detail);
        token.ThrowIfCancellationRequested();
        var description = $"开通服务：豆包音频生成模型1.0\r\n{context.Description}\r\n目标项目：{project}\r\n当前状态：{detail.State}\r\n\r\n{SpeechService.Pricing}\r\n\r\n确认后向豆包语音申请开通此项目的音频生成1.0。服务版本、试用权益和后续调用费用以官方结果为准；本次不购买资源包、不发起音频生成。";
        return new(detail, context.Settings, scope, description, new(context, initial, project));
    }

    private static void RequireUnopenedSpeech(ContentRecord detail)
    {
        if (detail.State != "未开通")
            throw new UserFacingException(detail.State == "已开通"
                ? "此项目的豆包音频生成1.0已开通，无需重复开通。\r\n" + detail.Details
                : "此项目的语音服务状态需核对，请在官方服务管理页处理，尚未提交开通。\r\n" + detail.Details);
    }

    private async Task<ContentRecord> ActivateSpeechAsync(ModelActivation activation, CancellationToken token)
    {
        var operation = activation.Speech ?? throw new UserFacingException("缺少语音服务开通确认，请重新准备。");
        var context = operation.Context;
        if (!SpeechService.IsModel(activation.Model) || activation.Scope != context.Scope || activation.Settings != context.Settings ||
            SpeechService.Project(activation.Model, context.Scope) != operation.Project || settings() != operation.InitialSettings)
            throw new AccountChangedException();
        await CheckKeyContextAsync(context, token);
        RequireUnopenedSpeech(await ReadSpeechServiceAsync(activation.Model, context, operation.Project, token));
        await CheckKeyContextAsync(context, token);
        if (settings() != operation.InitialSettings) throw new AccountChangedException();
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        UserFacingException? submissionError = null;
        try
        {
            try { await KeyApi.QueryAsync(context.Settings, "ActivateService", SpeechService.Payload(operation.Project), token); }
            catch (UserFacingException ex) { submissionError = ex; }
            token.ThrowIfCancellationRequested();
            await CheckKeyContextAsync(context, token);
            var verified = await ReadSpeechServiceAsync(activation.Model, context, operation.Project, token);
            await CheckKeyContextAsync(context, token);
            if (settings() != operation.InitialSettings) throw new AccountChangedException();
            token.ThrowIfCancellationRequested();
            if (verified.State != "已开通") throw new UserFacingException("开通后的服务状态尚未确认可用。");
            return verified;
        }
        catch (Exception ex) when (ex is UserFacingException or OperationCanceledException or AccountChangedException)
        {
            throw new UserFacingException($"本次语音服务开通结果尚未完成核对。请先查询项目 {operation.Project} 的音频生成1.0状态，不要直接重复开通。" +
                (submissionError is not null ? "\r\n" + submissionError.Message : ex is UserFacingException ? "\r\n" + ex.Message : ""),
                submissionError?.RequiresKeyAuthorization == true || ex is UserFacingException { RequiresKeyAuthorization: true });
        }
    }
}
