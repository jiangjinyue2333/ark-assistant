using System.Text.Json;
using System.Text.RegularExpressions;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record KeyPermission(IReadOnlyList<string> Ids, bool All = false, bool Deny = false)
{
    public static KeyPermission Read(JsonElement access, string resource)
    {
        if (access.GetProperty("AllowAll").GetBoolean()) return new([], true);
        var rule = access.GetProperty("AccessRules").GetProperty(resource);
        var effect = rule.Text("Effect", "");
        var all = rule.GetProperty("EffectToAll").GetBoolean();
        var ids = rule.TryGetProperty("Ids", out var values) ? values.EnumerateArray().Select(id => id.GetString()!).ToArray() : [];
        if (effect is not ("allow" or "deny") || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct().Count() != ids.Length)
            throw new InvalidOperationException();
        return new(all ? [] : ids, all, effect == "deny");
    }

    public bool Matches(KeyPermission other) => All == other.All && Deny == other.Deny &&
        Ids.Order(StringComparer.Ordinal).SequenceEqual(other.Ids.Order(StringComparer.Ordinal));

    public void Validate(string resource)
    {
        if (Deny || All && Ids.Count != 0 || Ids.Distinct().Count() != Ids.Count ||
            Ids.Any(id => !Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z", RegexOptions.CultureInvariant)))
            throw new UserFacingException($"{resource}权限无效，请重新选择。");
    }

    public object Rule => new { Effect = "allow", EffectToAll = All, Ids };

    public string Describe(string label) => Deny ? (All ? "拒绝全部" + label : "拒绝列表：" + string.Join("、", Ids)) :
        All ? $"全部{label}（含以后新增的{label}）" : Ids.Count == 0 ? "不允许任何" + label : "仅允许：" + string.Join("、", Ids);
}
