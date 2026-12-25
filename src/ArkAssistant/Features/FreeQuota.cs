using System.Globalization;
using System.Text;
using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed partial class PlatformContentSource
{
    private async Task<PageResult> LoadFreeQuotaAsync(AppSettings config, string scope, int offset, CancellationToken token)
    {
        PageResult result;
        do
        {
            token.ThrowIfCancellationRequested();
            var data = await client.QueryAsync(config,
                ["usage", "balance", "--type", "free-quota", "--page-size", FreeQuota.PageSize.ToString(CultureInfo.InvariantCulture),
                    "--page-number", (offset / FreeQuota.PageSize + 1).ToString(CultureInfo.InvariantCulture)], token);
            result = FreeQuota.Read(data, scope, offset);
            offset = result.NextOffset;
        } while (result.HasMore && result.Items.Count == 0);
        return result;
    }
}

internal static class FreeQuota
{
    internal const int PageSize = 20;
    internal const string Notice = "免费额度按模型计算，主账号下共享。数据可能有小时级延迟；未返回额度的模型不在此列，不能视为零额度。";

    internal static PageResult Read(JsonElement data, string scope, int offset)
    {
        if (offset < 0 || offset % PageSize != 0 || data.ValueKind != JsonValueKind.Object ||
            data.Number("page_number") != offset / PageSize + 1 || data.Number("page_size") != PageSize)
            throw new UserFacingException("免费额度分页与请求不一致，未覆盖已有数据。");
        var total = data.Number("total_count");
        var items = data.Items();
        if (items.Count > PageSize || items.Count > Math.Max(0, total - offset))
            throw new UserFacingException("免费额度记录数量与分页不一致，未覆盖已有数据。");
        var next = offset <= int.MaxValue - PageSize ? offset + PageSize : int.MaxValue;
        return new(items.Select(ReadModel).ToArray(), scope, next < total, next, Notice);
    }

    private static ContentRecord ReadModel(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(item.Text("model", "")))
            throw new UserFacingException("免费额度记录缺少模型标识，未覆盖已有数据。");
        var model = item.Text("model");
        var name = item.Text("display_name", model);
        var detail = new StringBuilder();
        detail.AppendLine($"模型：{name}\r\n模型标识：{model}\r\n供应商：{item.Text("vendor")}");
        detail.AppendLine("开通状态：" + (item.Text("state", "") switch { "Available" => "已开通", "Unavailable" => "未开通", _ => "未取得" }));
        var summary = new List<string>();
        if (item.TryGetProperty("free_usage", out var usage) && usage.ValueKind != JsonValueKind.Null)
        {
            RequireObject(usage);
            summary.Add(Amounts(usage));
            detail.AppendLine("\r\n免费推理额度：" + summary[0]);
        }
        if (item.TryGetProperty("resource_packs", out var packs) && packs.ValueKind != JsonValueKind.Null)
        {
            if (packs.ValueKind != JsonValueKind.Array) throw new UserFacingException("免费额度资源包格式无效，未覆盖已有数据。");
            var index = 0;
            foreach (var pack in packs.EnumerateArray())
            {
                RequireObject(pack);
                var type = pack.Text("type", "");
                var label = type switch { "FreeInference" => "免费推理", "DataPermission" => "协作奖励", "" => "类型未取得", _ => type };
                var amounts = Amounts(pack);
                detail.AppendLine($"\r\n资源包 {++index}：{label}\r\n{amounts}\r\n同步时间：{pack.Text("sync_time")}");
                if (pack.TryGetProperty("reclaimed", out _)) detail.AppendLine("回收量：" + pack.Money("reclaimed"));
                if (usage.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null && type == "FreeInference")
                    summary.Add($"免费推理包 {index}：{amounts}");
            }
        }
        detail.AppendLine("\r\n" + Notice);
        detail.AppendLine("免费推理额度与资源包分别列示，不相加。剩余额度不保证下一次调用免费。");
        return new(model, name, summary.Count > 0 ? string.Join("；", summary) : "免费推理额度未取得，按 Enter 查看资源包", detail.ToString());
    }

    private static string Amounts(JsonElement value) => $"剩余 {value.Money("remaining")}，已用 {value.Money("consumed")}，总量 {value.Money("total")}";

    private static void RequireObject(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new UserFacingException("免费额度数值格式无效，未覆盖已有数据。");
    }
}
