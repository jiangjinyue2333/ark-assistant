using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArkAssistant.Features;
using ArkAssistant.Infrastructure;

namespace ArkAssistant.Integrations;

internal static class ArkJson
{
    public static void VerifyPreview(JsonElement data, string target, string payload)
    {
        try
        {
            var effects = data.GetProperty("effects");
            var steps = data.GetProperty("steps");
            var step = steps[0];
            if (!data.GetProperty("dry_run").GetBoolean() || data.GetProperty("schema_version").GetString() != "preview.v1" ||
                effects.GetProperty("network").GetString() != "blocked" || effects.GetProperty("filesystem").GetString() != "read_only" ||
                effects.GetProperty("subprocess").GetString() != "blocked" || steps.GetArrayLength() != 1 ||
                step.GetProperty("target").GetString() != target ||
                !JsonNode.DeepEquals(JsonNode.Parse(step.GetProperty("payload").GetRawText()), JsonNode.Parse(payload)))
                throw new UserFacingException("官方工具的本地预览与确认目标不一致，不能执行。");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        { throw new UserFacingException("官方工具的本地预览缺少必需字段，不能执行。"); }
    }

    public static JsonElement Parse(ProcessResult result, bool keyList = false, bool keyAuthorization = false)
    {
        try
        {
            using var document = JsonDocument.Parse(result.Output);
            var root = document.RootElement;
            using var errorDocument = keyList && result.ExitCode == 2 ? JsonDocument.Parse(result.Error) : null;
            var special = keyList && result.ExitCode == 2 &&
                errorDocument!.RootElement.GetProperty("error").GetProperty("type").GetString() == "non_interactive_select" &&
                root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array;
            if (result.ExitCode != 0 && !special) throw Failure(result, keyAuthorization);
            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False ||
                root.TryGetProperty("error", out var error) && error.ValueKind is not JsonValueKind.Null ||
                root.TryGetProperty("ResponseMetadata", out var metadata) && metadata.TryGetProperty("Error", out _))
                throw Failure(result, keyAuthorization);
            return root.Clone();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw result.ExitCode != 0 ? Failure(result, keyAuthorization) : new UserFacingException("后台返回无效数据，未更新当前内容。"); }
    }

    private static UserFacingException Failure(ProcessResult result, bool keyAuthorization)
    {
        string text = "", code = "", trace = "";
        int? httpStatus = null;
        var structured = false;
        foreach (var stream in new[] { result.Error, result.Output })
        {
            try
            {
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                JsonElement error;
                if (!root.TryGetProperty("error", out error) || error.ValueKind != JsonValueKind.Object)
                {
                    if (!root.TryGetProperty("ResponseMetadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object ||
                        !metadata.TryGetProperty("Error", out error) || error.ValueKind != JsonValueKind.Object) continue;
                }
                structured = true;
                text += error.Text("message", error.Text("Message", ""));
                var data = error.TryGetProperty("data", out var details) && details.ValueKind == JsonValueKind.Object ? details : error;
                var candidate = data.Text("code", error.Text("code", error.Text("Code", "")));
                if (candidate.Length is > 0 and <= 96 && Regex.IsMatch(candidate, @"\A[A-Za-z][A-Za-z0-9]*(?:[._][A-Za-z][A-Za-z0-9]*)*\z", RegexOptions.CultureInvariant)) code = candidate;
                var traceCandidate = error.Text("trace_id", "");
                if (Regex.IsMatch(traceCandidate, @"\A[a-fA-F0-9]{16,64}\z", RegexOptions.CultureInvariant)) trace = traceCandidate;
                if (error.TryGetProperty("status_code", out var status) && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var value) && value is >= 100 and <= 599)
                    httpStatus = value;
            }
            catch (JsonException) { }
        }
        // Recovery hints describe several causes; only the actual error message may guide fallback classification.
        if (!structured) text = result.Error + result.Output;
        string message = code switch
        {
            "KeyManagementLoginRequired" => "尚未完成密钥管理授权，或授权已经失效。",
            "KeyManagementFailed" => "密钥管理请求未通过，请核对官方授权及网络连接，并先刷新确认云端状态。",
            "RechargeFailed" => "充值请求未通过，请核对官方授权及网络连接；如已取得订单号，请查询原订单，不要重复下单。",
            "BillingQueryFailed" => "账单查询未完成，请核对官方授权、所选账期及网络连接后刷新；查询失败不代表没有费用。",
            "SpeechServiceFailed" => "豆包语音服务请求未通过，请核对官方授权及网络连接，并先查询服务状态。",
            "InternalServerError" => "官方接口返回内部错误，本次结果未确认。请保留已返回的订单或记录标识，不要重复提交。",
            "AccountOverdueError" or "OperationDenied.ServiceOverdue" or "InsufficientBalance" => "平台因账户余额或费用状态拒绝请求。请在官方费用中心核对；应用不会自动付款。",
            "InvalidApiKey" => "当前调用密钥未通过验证，请核对当前配置的密钥；管理登录成功不代表调用密钥有效。",
            "AccessDenied" or "OperationDenied.PermissionDenied" or "ModelAccessDenied" => "当前调用凭证无权访问目标资源，请核对密钥的模型和资源范围；不会自动扩大权限。",
            "OperationDenied.ServiceNotOpen" or "ModelNotOpen" => "平台报告模型服务未开通，请先核对模型状态；不会隐式开通。",
            "InvalidParameter.AccessControlInfo" => "平台未接受模型权限参数或接入点权限参数，请核对两项设置及所选数量。",
            "InvalidParameter" or "InvalidParameterValue" => "平台未接受请求参数，请核对输入内容和功能支持范围。",
            _ => ""
        };
        if (message.Length == 0 && Contains(text, "Split billing is not enabled"))
            message = "当前账户尚未启用分账。请在官方费用中心启用并等待初始化，再明确刷新；此处没有可核实的账单金额。";
        if (message.Length == 0 && code.Length == 0)
        {
            if (Regex.IsMatch(text, "\\Amodel \"[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\" has no available versions\\z", RegexOptions.CultureInvariant))
                message = "官方工具报告所选模型没有可用版本，未能取得开通状态与价格。公共目录中的记录不代表已提供可调用版本；请在该模型的官方产品页面核对可用性与开通入口。";
            else if (Contains(text, "unauthorized", "not logged", "not configured", "expired", "login_required"))
                message = "认证未通过或已经失效，请核对当前登录与调用凭证。";
            else if (Contains(text, "AccessDenied", "Forbidden", "permission", "权限"))
                message = "后台返回权限相关错误；请核对当前调用凭证与目标资源的访问权限。本次请求未确认成功。";
            else if (Contains(text, "timeout", "deadline", "network", "dial tcp"))
                message = "网络请求失败，请检查连接；本次结果未验证。";
        }
        if (message.Length == 0) message = result.ExitCode == 2
            ? "官方工具未接受当前参数或调用方式，请核对所选资源和模型支持范围；本次结果未验证。"
            : "后台请求失败，未将失败当作空记录或零余额。";
        var diagnostic = new List<string> { $"退出码 {result.ExitCode}" };
        if (httpStatus.HasValue) diagnostic.Add($"HTTP {httpStatus}");
        if (code.Length > 0) diagnostic.Add("错误码 " + code);
        if (trace.Length > 0) diagnostic.Add("CLI 跟踪标识 " + trace);
        var requiresKeys = code == "KeyManagementLoginRequired" || keyAuthorization && code is
            "ExpiredToken" or "InvalidSecurityToken" or "InvalidAccessKeyId" or "CliConfigLoginSessionMissing" or
            "CliConsoleLoginRefreshTokenMissing" or "CliConsoleLoginRefreshTokenExpired" or "CliConsoleLoginClientIDMissing" or
            "CliConsoleLoginAccessTokenInvalid" or "CliConsoleLoginCacheMissing";
        if (requiresKeys && code != "KeyManagementLoginRequired") message = "密钥管理授权未通过验证，请重新授权当前账户。";
        return new(message + "\r\n" + string.Join("；", diagnostic), requiresKeys);
    }

    private static bool Contains(string text, params string[] terms) => terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
    public static string Text(this JsonElement value, string property, string fallback = "未取得") =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var p) && p.ValueKind is JsonValueKind.String or JsonValueKind.Number
            ? p.ToString() : fallback;
    public static int Number(this JsonElement value, string property) =>
        value.TryGetProperty(property, out var p) && p.TryGetInt32(out var n) && n >= 0 ? n : throw new UserFacingException("分页总数无效，未将结果标为完整。");
    public static IReadOnlyList<JsonElement> Items(this JsonElement value, string property = "items") =>
        value.TryGetProperty(property, out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray().ToArray() :
            throw new UserFacingException("后台缺少记录数组，无法确认查询结果。");
    public static string Money(this JsonElement value, string property)
    {
        var text = value.Text(property, "");
        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount.ToString(CultureInfo.InvariantCulture) : "未取得";
    }
}
