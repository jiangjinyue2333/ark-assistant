using System.Text;
using System.Text.Json;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal static class ModelDetails
{
    public static ContentRecord Read(JsonElement data, ContentRecord model)
    {
        if (data.ValueKind != JsonValueKind.Object || data.Text("name", "") != model.Id || string.IsNullOrWhiteSpace(data.Text("version", "")) ||
            !string.IsNullOrEmpty(model.ModelVersion) && data.Text("version", "") != model.ModelVersion)
            throw new UserFacingException("模型详情的名称或版本与所选记录不一致，未覆盖原记录。");
        var text = new StringBuilder();
        text.AppendLine($"名称：{data.Text("display_name", model.Name)}");
        text.AppendLine($"基础模型：{model.Id}");
        text.AppendLine($"调用标识：{data.Text("id")}");
        text.AppendLine($"精确版本：{data.Text("version")}");
        text.AppendLine($"供应商：{data.Text("vendor")}");
        text.AppendLine($"说明：{data.Text("description")}");
        var state = "开通状态未取得";
        if (data.TryGetProperty("pricing", out var pricing) && pricing.ValueKind == JsonValueKind.Object)
        {
            var rawState = pricing.Text("state", "");
            state = rawState switch { "Available" => "已开通", "" => "开通状态未取得", _ => "开通状态：" + rawState };
            text.AppendLine($"当前账户状态：{state}");
            text.AppendLine("价格查询范围：模型广场 global 默认维度，不按 Profile 的物理地域推断价格。");
            if (pricing.TryGetProperty("prices", out var prices) && prices.ValueKind == JsonValueKind.Array && prices.GetArrayLength() > 0)
            {
                var index = 0;
                foreach (var price in prices.EnumerateArray())
                {
                    if (price.ValueKind != JsonValueKind.Object) throw new UserFacingException("模型价格记录结构无效，未覆盖原记录。");
                    text.AppendLine($"\r\n计费项 {++index}：{price.Text("label")}");
                    text.AppendLine($"服务：{price.Text("service_type")}；组别：{price.Text("group_index")}");
                    text.AppendLine($"价格：{price.Money("price")}；原价：{price.Money("original_price")}；币种：{price.Text("currency")}");
                    text.AppendLine($"价格单位：{price.Text("unit_code")}；用量单位：{price.Text("usage_unit")}；周期：{price.Text("usage_period")}");
                    text.AppendLine($"折扣起止：{price.Text("discount_price_start_time")} 至 {price.Text("discount_price_end_time")}");
                    text.AppendLine("完整适用条件：" + (price.TryGetProperty("dimensions", out var dimensions) ? dimensions.GetRawText() : "未取得"));
                }
            }
            else text.AppendLine("价格：未取得。不能据此认定免费。");
            if (pricing.TryGetProperty("dimension_attributes", out var attributes))
                text.AppendLine("模型价格维度属性：" + attributes.GetRawText());
        }
        else text.AppendLine("开通状态与价格：未取得。");
        text.AppendLine("\r\n状态来自官方权益查询，不是特定密钥的权限证明；未执行模型调用。不估算缺少条件或币种的费用。");
        return model with { State = state, Details = text.ToString(), ModelVersion = data.Text("version", "") };
    }
}
