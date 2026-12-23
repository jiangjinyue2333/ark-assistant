using System.Text.Json;
using ArkAssistant.Features;
using ArkAssistant.Infrastructure;

namespace ArkAssistant.Integrations;

internal static class ArkKeyMetadata
{
    public static string ReadMatchedValue(ProcessResult process, CloudKeyIdentity key, string profile)
    {
        const string failure = "未取得与所选记录对应的完整值。当前 Profile 密钥未通过 SID、项目和有效状态核对；请从官方控制台取得该记录的值后导入。";
        try
        {
            if (process.ExitCode != 0) throw new UserFacingException(failure);
            using var document = JsonDocument.Parse(process.Output);
            var output = document.RootElement;
            var value = output.GetProperty("api_key").GetString();
            if (output.Text("profile", "") != profile || profile.Length == 0 || output.Text("key_status", "") != "active" ||
                output.GetProperty("refreshed").ValueKind != JsonValueKind.False ||
                string.IsNullOrWhiteSpace(key.Id) || string.IsNullOrWhiteSpace(key.Sid) || string.IsNullOrWhiteSpace(key.Project) ||
                value is null || value.Length < 16 || value.Any(char.IsWhiteSpace) || value.Contains('*')) throw new UserFacingException(failure);
            var trace = TraceObjects(process.Error);
            var requests = trace.Where(o => o.TryGetProperty("ApiKey", out _)).ToArray();
            var responses = trace.Where(o => o.TryGetProperty("ResponseMetadata", out _)).ToArray();
            if (requests.Length != 1 || responses.Length != 1 || requests[0].Text("ApiKey", "") != value ||
                trace.IndexOf(requests[0]) >= trace.IndexOf(responses[0]) || !IsResponse(responses[0], "OpenGetApiKeySID"))
                throw new UserFacingException(failure);
            var result = responses[0].GetProperty("Result");
            if (result.Text("SID", "").Length == 0 || result.Text("ProjectName", "").Length == 0) throw new UserFacingException(failure);
            if (result.Text("SID", "") != key.Sid || result.Text("ProjectName", "") != key.Project)
                throw new UserFacingException("当前 Profile 未提供所选密钥的完整值。请完成密钥管理授权后按所选 ID 读取。", requiresKeyAuthorization: true);
            if (result.Text("Status", "") != "Active") throw new UserFacingException(failure);
            return value;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new UserFacingException(failure); }
    }

    // shortcut: CLI 1.0.97 exposes these official responses through debug; replace when structured commands expose the same fields.
    public static JsonElement ParseList(ProcessResult process)
    {
        var errorStart = process.Error.LastIndexOf("\n{", StringComparison.Ordinal);
        var data = ArkJson.Parse(process with { Error = errorStart < 0 ? process.Error : process.Error[(errorStart + 1)..] }, keyList: true);
        var responses = TraceObjects(process.Error).Where(o => IsResponse(o, "ListApiKeys")).ToArray();
        JsonElement[] cloud = [];
        if (responses.Length == 1 && responses[0].TryGetProperty("Result", out var result) && result.ValueKind == JsonValueKind.Object &&
            result.TryGetProperty("Items", out var items) && items.ValueKind == JsonValueKind.Array &&
            Integer(result, "PageNumber") == 1 && Integer(result, "TotalCount") == items.GetArrayLength() &&
            Integer(result, "PageSize") >= items.GetArrayLength())
        {
            var candidates = items.EnumerateArray().ToArray();
            if (candidates.All(i => i.Text("Id", "").Length > 0) && candidates.Select(i => i.Text("Id")).Distinct().Count() == candidates.Length)
                cloud = candidates;
        }
        return JsonSerializer.SerializeToElement(new
        {
            items = data.Items().Select(item =>
            {
                var match = cloud.SingleOrDefault(c => c.Text("Id", "") == item.Text("id", "") &&
                    c.Text("SID", "") == item.Text("sid", "") && c.Text("ProjectName", "") == item.Text("project_name", "") &&
                    item.Text("sid", "").Length > 0 && item.Text("project_name", "").Length > 0);
                return new
                {
                    id = item.Text("id"), sid = item.Text("sid"), name = item.Text("name"),
                    status = item.Text("status"), project_name = item.Text("project_name"),
                    model_permissions = Permissions(match, "model", "模型"),
                    endpoint_permissions = Permissions(match, "endpoint", "接入点")
                };
            }).ToArray()
        });
    }

    private static string Permissions(JsonElement item, string resource, string label)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("AccessControlInfo", out var access) || access.ValueKind != JsonValueKind.Object ||
            !access.TryGetProperty("AllowAll", out var all)) return "未取得";
        if (all.ValueKind == JsonValueKind.True) return "全部" + label;
        if (all.ValueKind != JsonValueKind.False || !access.TryGetProperty("AccessRules", out var rules) || rules.ValueKind != JsonValueKind.Object ||
            !rules.TryGetProperty(resource, out var rule) || rule.ValueKind != JsonValueKind.Object ||
            !rule.TryGetProperty("EffectToAll", out var toAll) || toAll.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return "未取得";
        var effect = rule.Text("Effect", "");
        if (effect is not ("allow" or "deny")) return "未取得";
        if (toAll.ValueKind == JsonValueKind.True) return (effect == "allow" ? "全部" : "拒绝全部") + label;
        var ids = Array.Empty<string>();
        if (rule.TryGetProperty("Ids", out var values))
        {
            if (values.ValueKind != JsonValueKind.Array || values.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString())))
                return "未取得";
            ids = values.EnumerateArray().Select(v => v.GetString()!).Distinct().ToArray();
        }
        if (ids.Length == 0) return effect == "allow" ? "不允许任何" + label : "未设置拒绝列表";
        return (effect == "allow" ? "仅允许：" : "拒绝：") + string.Join("、", ids);
    }

    private static int Integer(JsonElement value, string name) => value.TryGetProperty(name, out var number) &&
        number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var result) ? result : -1;

    private static bool IsResponse(JsonElement value, string action) =>
        value.TryGetProperty("ResponseMetadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object &&
        !metadata.TryGetProperty("Error", out _) && metadata.Text("Action", "") == action &&
        metadata.Text("Version", "") == "2024-01-01" && metadata.Text("Service", "") == "ark";

    private static List<JsonElement> TraceObjects(string trace)
    {
        var values = new List<JsonElement>();
        using var reader = new StringReader(trace);
        while (reader.ReadLine() is { } line)
        {
            if (!line.TrimStart().StartsWith('{')) continue;
            try
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind == JsonValueKind.Object) values.Add(document.RootElement.Clone());
            }
            catch (JsonException) { }
        }
        return values;
    }
}
