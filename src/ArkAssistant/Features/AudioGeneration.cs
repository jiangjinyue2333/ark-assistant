using System.Text.Json;
using System.Net.Http;
using System.Text.RegularExpressions;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record AudioGeneration(AppSettings Settings, string Scope, string ResourceId, string Project, string Prompt, string DirectoryPath, string Description)
{
    public const string ModelId = "doubao-seed-audio-1-5-261128";
    public static bool CanSelect(ContentRecord? resource) => resource is not null &&
        (resource.Id.StartsWith("ep-", StringComparison.Ordinal) || resource.Id == ModelId ||
         resource.Id == "doubao-seed-audio-1-5" && resource.ModelVersion == "261128");

    public static string VerifyEndpoint(JsonElement endpoint, string id, string project)
    {
        if (endpoint.ValueKind != JsonValueKind.Object || endpoint.Text("Id") != id || endpoint.Text("Status") != "Running" ||
            !endpoint.TryGetProperty("ModelReference", out var reference) || reference.ValueKind != JsonValueKind.Object ||
            !reference.TryGetProperty("FoundationModel", out var binding) || binding.Text("Name") != "doubao-seed-audio-1-5" || binding.Text("ModelVersion") != "261128" ||
            string.IsNullOrWhiteSpace(endpoint.Text("ProjectName", "")) || project != "账号全部资源" && project != endpoint.Text("ProjectName"))
            throw new UserFacingException("该接入点尚未确认为当前项目下运行中的 Seed Audio 1.5 / 261128，未提交生成。");
        return endpoint.Text("ProjectName");
    }

    public string Payload => JsonSerializer.Serialize(new
        { model = ModelId, content = new[] { new { type = "text", text = Prompt } }, output_format = "wav" });

    // CLI 1.0.97 +gen forces Platform calls through endpoints, whose permissions differ from model permissions.
    public string[] Arguments(bool preview) => ["api", "arkruntime.create_contents_generations", "--params", Payload,
        .. (preview ? new[] { "--dry-run" } : [])];

    public void VerifyPreview(JsonElement data) => ArkJson.VerifyPreview(data, "CreateContentsGenerations", Payload);

    public async Task<string> ReadResultAsync(JsonElement data, CancellationToken token, HttpClient? downloadClient = null)
    {
        if (data.Text("model") != ModelId || data.Text("output_format") != "wav" ||
            !Regex.IsMatch(data.Text("id", ""), @"\A[A-Za-z0-9_-]{1,128}\z", RegexOptions.CultureInvariant))
            throw new UserFacingException("生成响应与已确认的模型或任务不一致。");
        if (!data.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
            throw new UserFacingException("生成响应没有音频内容。");
        var tracks = content.Items("audios");
        if (tracks.Count != 1) throw new UserFacingException("文本生成响应未返回预期的单条音轨。");
        var path = await AudioDownload.SaveAsync(tracks[0].Text("url", ""), DirectoryPath, token, downloadClient);
        var duration = data.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object ? usage.Money("duration_ms") : "未取得";
        var finalDuration = usage.ValueKind == JsonValueKind.Object ? usage.Money("final_duration_ms") : "未取得";
        return "已取得音频并检查本地 WAV 文件。\r\n请求标识：" + data.Text("id") +
            "\r\n调用模型：" + ModelId + "\r\n计费用量（毫秒）：" + duration + "\r\n输出时长（毫秒）：" + finalDuration +
            "\r\n实际费用请核对官方账单。\r\n保存位置：\r\n" + path;
    }
}

internal sealed partial class PlatformContentSource
{
    public async Task<AudioGeneration> PrepareAudioAsync(ContentRecord resource, string prompt, string outputDirectory, string expectedScope, CancellationToken token)
    {
        if (!AudioGeneration.CanSelect(resource)) throw new UserFacingException("请选择 Seed Audio 1.5 / 261128 或绑定该版本的音频接入点。");
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 10000) throw new UserFacingException("请填写包含完整台词的生成内容，最多 10000 个字符。");
        if (!Path.IsPathFullyQualified(outputDirectory)) throw new UserFacingException("请填写音频保存目录的绝对路径。");
        var directory = Path.Combine(Path.GetFullPath(outputDirectory), "audio-" + Guid.NewGuid().ToString("N"));
        var config = settings();
        var status = await client.StatusAsync(config, token);
        if (ArkClient.Scope(status) != expectedScope) throw new AccountChangedException();
        var profile = status.GetProperty("active_profile");
        config = config with { Profile = profile.Text("name") };
        var project = profile.Text("project");
        if (resource.Id.StartsWith("ep-", StringComparison.Ordinal))
            project = AudioGeneration.VerifyEndpoint(await client.QueryAsync(config, ["infer", "endpoint", "get", resource.Id], token), resource.Id, project);
        var model = new ContentRecord("doubao-seed-audio-1-5", "Seed Audio 1.5", "", "", ModelVersion: "261128");
        if ((await GetModelAsync(model, expectedScope, token)).State != "已开通")
            throw new UserFacingException("模型尚未确认开通；生成流程不会隐式开通。");
        var description = $"调用方式：模型直接调用\r\n模型：{AudioGeneration.ModelId}\r\n所选记录：{resource.Id}\r\n账户：{profile.Text("owner_trn")}\r\n配置：{config.Profile}\r\n地域：{profile.Text("region")}\r\n项目范围：{project}\r\n保存目录：{directory}\r\n格式：WAV\r\n\r\n生成内容：\r\n{prompt}\r\n\r\n确认后发起一次付费生成，按平台返回的输出用量计费；提示词中的时长不是硬性上限。预览未验证数据面凭证，不能保证调用可用。取消等待不能撤销已被平台接受的请求；结果不明不会自动重试。";
        var operation = new AudioGeneration(config, expectedScope, resource.Id, project, prompt, directory, description);
        operation.VerifyPreview(await client.QueryAsync(config, operation.Arguments(true), token));
        return operation;
    }

    public async Task<string> GenerateAudioAsync(AudioGeneration operation, CancellationToken token)
    {
        if (ArkClient.Scope(await client.StatusAsync(operation.Settings, token)) != operation.Scope) throw new AccountChangedException();
        if (operation.ResourceId.StartsWith("ep-", StringComparison.Ordinal))
            AudioGeneration.VerifyEndpoint(await client.QueryAsync(operation.Settings, ["infer", "endpoint", "get", operation.ResourceId], token), operation.ResourceId, operation.Project);
        token.ThrowIfCancellationRequested();
        try
        {
            Directory.CreateDirectory(operation.DirectoryPath);
            using var marker = new FileStream(Path.Combine(operation.DirectoryPath, ".generation-started"), FileMode.CreateNew, FileAccess.Write);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new UserFacingException("音频目录无法写入或该请求已提交过，本次未提交生成。"); }
        string? requestId = null;
        try
        {
            var data = await client.QueryAsync(operation.Settings, operation.Arguments(false), token, timeout: TimeSpan.FromMinutes(5));
            var candidate = data.Text("id", "");
            if (!Regex.IsMatch(candidate, @"\A[A-Za-z0-9_-]{1,128}\z", RegexOptions.CultureInvariant))
                throw new UserFacingException("生成响应未提供可核对的请求标识。");
            requestId = candidate;
            return await operation.ReadResultAsync(data, token, audioDownloadClient);
        }
        catch (Exception ex) when (ex is UserFacingException or OperationCanceledException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            throw new UserFacingException("音频生成或保存未完成核对，平台可能已处理并计费，请勿直接重复生成。\r\n保存目录：" + operation.DirectoryPath +
                (string.IsNullOrEmpty(requestId) ? "" : "\r\n请求标识：" + requestId) + (ex is UserFacingException ? "\r\n" + ex.Message : ""));
        }
    }
}
