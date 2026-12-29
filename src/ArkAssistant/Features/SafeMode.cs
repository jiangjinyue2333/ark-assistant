using System.Text.Json;
using ArkAssistant.Infrastructure;

namespace ArkAssistant.Features;

internal sealed record SafeModeState(string Value)
{
    public bool Enabled => Value == "Available";
    public bool CanChange => Value != "Unavailable";
    public string Caption => Enabled ? "已开启" : CanChange ? "未开启" : "未开启，当前账户不可开启";
    public const string Notice = "安心用即官网的安心体验模式，按账户生效，覆盖账户下支持此模式的模型，不限于当前项目。开启时，在线推理免费额度用尽后服务暂停；插件、知识库等费用不受此模式保护。";
    public const string CloseWarning = "关闭后不能重新开启。关闭会解除账户下的模型用量上限；之后调用模型超出免费额度的部分将按实际用量计费。免费额度显示可能延迟。";

    public static SafeModeState Read(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("States", out var state) ||
            state.ValueKind != JsonValueKind.String || state.GetString() is not ("Available" or "Unavailable" or ""))
            throw new UserFacingException("安心用状态未能核对，不能修改。请在官网开通管理中核对。");
        return new(state.GetString()!);
    }
}

internal sealed class SafeModeChange(KeyContext context, AppSettings initialSettings, SafeModeState initial)
{
    private int submitted;
    public KeyContext Context { get; } = context;
    public AppSettings InitialSettings { get; } = initialSettings;
    public SafeModeState Initial { get; } = initial;
    public string Description => $"{Context.Description}\r\n安心用：{Initial.Caption}\r\n\r\n{SafeModeState.Notice}";
    public string Confirmation => Description + "\r\n\r\n" + (Initial.Enabled ? SafeModeState.CloseWarning :
        "开启后，免费额度用尽会暂停模型服务，可能影响正在使用该账户的应用。关闭此模式后无法再次开启。");
    public void SubmitOnce()
    {
        if (Interlocked.Exchange(ref submitted, 1) != 0)
            throw new UserFacingException("此修改已提交过，请重新查询安心用状态，不能重复执行。");
    }
}

internal sealed partial class PlatformContentSource
{
    public async Task<SafeModeChange> PrepareSafeModeAsync(string scope, CancellationToken token)
    {
        var initial = settings();
        var context = await KeyContextAsync(scope, token);
        var state = await ReadSafeModeAsync(context, token);
        await CheckKeyContextAsync(context, token);
        if (settings() != initial) throw new AccountChangedException();
        token.ThrowIfCancellationRequested();
        return new(context, initial, state);
    }

    private async Task<SafeModeState> ReadSafeModeAsync(KeyContext context, CancellationToken token) =>
        SafeModeState.Read(await KeyApi.QueryAsync(context.Settings, "GetAutoSetFreeLimit", "{}", token));

    public async Task<SafeModeState> ChangeSafeModeAsync(SafeModeChange operation, CancellationToken token)
    {
        if (!operation.Initial.CanChange) throw new UserFacingException("平台不允许当前账户开启安心用。");
        await CheckContext();
        if (await ReadSafeModeAsync(operation.Context, token) != operation.Initial)
            throw new UserFacingException("安心用状态已改变，请重新查询并确认；未覆盖云端变更。");
        await CheckContext();
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        var authorizationRequired = false;
        try
        {
            try
            {
                await KeyApi.QueryAsync(operation.Context.Settings,
                    operation.Initial.Enabled ? "CloseAutoSetFreeLimit" : "OpenAutoSetFreeLimit",
                    operation.Initial.Enabled ? "{\"StopAllModelTokenLimit\":true}" : "{}", token);
            }
            catch (Exception ex) when (ex is UserFacingException or JsonException or InvalidOperationException or KeyNotFoundException)
            { authorizationRequired = ex is UserFacingException { RequiresKeyAuthorization: true }; }
            await CheckContext();
            var current = await ReadSafeModeAsync(operation.Context, token);
            if (current.Value != (operation.Initial.Enabled ? "Unavailable" : "Available"))
                throw new UserFacingException("安心用修改后的状态尚未确认。");
            await CheckContext();
            token.ThrowIfCancellationRequested();
            return current;
        }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new UserFacingException("安心用修改结果未确认，可能已在云端生效。请重新查询或到官网核对；不会自动重复提交。",
                authorizationRequired || ex is UserFacingException { RequiresKeyAuthorization: true });
        }

        async Task CheckContext()
        {
            if (settings() != operation.InitialSettings) throw new AccountChangedException();
            await CheckKeyContextAsync(operation.Context, token);
            if (settings() != operation.InitialSettings) throw new AccountChangedException();
        }
    }
}
