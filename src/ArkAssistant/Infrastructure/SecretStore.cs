using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArkAssistant.Features;

namespace ArkAssistant.Infrastructure;

internal sealed record ImportedKey(string Id, string Name, string Project, string Scope, string Value);

internal sealed class SecretStore(string directory)
{
    private readonly string path = Path.Combine(directory, "keys.dpapi");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ArkAssistant/ImportedKeys/v1");

    private List<ImportedKey> Load()
    {
        if (!File.Exists(path)) return [];
        byte[]? plaintext = null;
        try
        {
            plaintext = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            var keys = JsonSerializer.Deserialize<List<ImportedKey>>(plaintext) ?? throw new JsonException();
            if (keys.Any(k => k is null || string.IsNullOrWhiteSpace(k.Id) || string.IsNullOrWhiteSpace(k.Scope) ||
                    string.IsNullOrWhiteSpace(k.Name) || k.Project is null || k.Value is null || k.Value.Length < 16) ||
                keys.Select(k => (k.Scope, k.Id)).Distinct().Count() != keys.Count)
                throw new JsonException();
            return keys;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        { throw new UserFacingException("本地密钥库无法读取。请使用保存它的 Windows 用户；原文件已保留。"); }
        finally { if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext); }
    }

    public IReadOnlyList<ContentRecord> List(string scope) => Load().Where(k => k.Scope == scope)
        .Select(k => new ContentRecord("local:" + k.Id, k.Name, "本地导入",
            $"名称：{k.Name}\r\n类型：用户导入的完整值\r\n项目：{k.Project}\r\n云端对应记录：未核实\r\n模型权限：未核实\r\n来源：用户手动导入，仅供本地查看和复制。", SecretId: k.Id)).ToArray();

    public void Import(string name, string project, string scope, string value)
    {
        if (string.IsNullOrWhiteSpace(scope)) throw new UserFacingException("尚未确定账户上下文，不能保存此密钥。");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
            throw new UserFacingException("请输入不超过 100 个字符的本地名称。");
        if (value.Length is < 16 or > 8192 || value.Any(char.IsWhiteSpace) || value.Contains('*') || value.Contains('…'))
            throw new UserFacingException("请输入完整密钥，不能包含空白或掩码。");
        var keys = Load();
        keys.Add(new(Guid.NewGuid().ToString("N"), name.Trim(), project.Trim(), scope, value));
        Save(keys);
    }

    public void Delete(string id, string scope)
    {
        var keys = Load();
        if (keys.RemoveAll(k => k.Id == id && k.Scope == scope) != 1)
            throw new UserFacingException("本地密钥已改变或不属于当前账户，未删除其他记录。");
        Save(keys);
    }

    private void Save(List<ImportedKey> keys)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(keys);
        try { AtomicFile.Write(path, ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser)); }
        catch (CryptographicException) { throw new UserFacingException("Windows 凭证保护失败，密钥未保存。"); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public string Get(string id, string scope)
    {
        var key = Load().SingleOrDefault(k => k.Id == id && k.Scope == scope);
        return key?.Value ?? throw new UserFacingException("未取得这条记录的完整值；没有读取其他默认密钥。");
    }
}
