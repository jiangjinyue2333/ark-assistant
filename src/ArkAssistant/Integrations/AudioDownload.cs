using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using ArkAssistant.Features;

namespace ArkAssistant.Integrations;

internal static class AudioDownload
{
    private const long MaximumBytes = 128 * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(90) };

    public static async Task<string> SaveAsync(string address, string directory, CancellationToken token, HttpClient? client = null)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.EndsWith(".volces.com", StringComparison.OrdinalIgnoreCase) || uri.Port != 443 ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new UserFacingException("音频地址不是受支持的官方 HTTPS 下载地址，未下载。");
        var path = Path.Combine(directory, "audio.wav");
        var partial = path + ".part";
        var callerToken = token;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        token = deadline.Token; // ResponseHeadersRead alone does not bound the response-body download.
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new UserFacingException("音频下载未成功。请保留请求标识，不要重新生成。");
            var expectedLength = response.Content.Headers.ContentLength;
            if (expectedLength is > MaximumBytes or <= 44)
                throw new UserFacingException("音频下载大小无效或超过 128 MiB，未保存为成品。");
            long count = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                int read;
                while ((read = await input.ReadAsync(buffer, token)) > 0)
                {
                    count += read;
                    if (count > MaximumBytes) throw new UserFacingException("音频超过 128 MiB，已停止下载；请保留现场，不要重新生成。");
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
            }
            if (count <= 44 || expectedLength.HasValue && count != expectedLength.Value)
                throw new UserFacingException("音频未完整下载，未保存为成品。");
            using (var file = File.OpenRead(partial))
            {
                Span<byte> header = stackalloc byte[12];
                file.ReadExactly(header);
                if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8) ||
                    BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]) + 8L != count)
                    throw new UserFacingException("下载文件的 WAV 容器或长度不正确，未保存为成品。");
            }
            File.Move(partial, path, overwrite: false);
            return path;
        }
        catch (HttpRequestException)
        { throw new UserFacingException("音频下载连接失败，请保留请求标识，不要重新生成。"); }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        { throw new UserFacingException("音频下载超时，请保留请求标识，不要重新生成。"); }
    }
}
