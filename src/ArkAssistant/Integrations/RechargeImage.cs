using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using ArkAssistant.Features;

namespace ArkAssistant.Integrations;

internal static class RechargeImage
{
    private const int Limit = 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(20) };

    public static async Task<byte[]> ReadAsync(string address, CancellationToken token, HttpClient? client = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            byte[] bytes;
            const string prefix = "data:image/png;base64,";
            if (address.StartsWith(prefix, StringComparison.Ordinal))
            {
                if (address.Length > Limit * 4 / 3 + 64) throw new UserFacingException("二维码图片过大。");
                bytes = Convert.FromBase64String(address[prefix.Length..]);
            }
            else
            {
                if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Port != 443 ||
                    uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
                    !(uri.IdnHost.Equals("tp-pay.snssdk.com", StringComparison.OrdinalIgnoreCase) ||
                    new[] { "volcengine.com", "volcengineapi.com", "volccdn.com", "volces.com" }.Any(h =>
                        uri.IdnHost.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith("." + h, StringComparison.OrdinalIgnoreCase))))
                    throw new UserFacingException("二维码图片地址不是已支持的官方 HTTPS 地址，未加载。");
                using var response = await (client ?? Client).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType != "image/png")
                    throw new UserFacingException("二维码图片响应不是 PNG 图片，未加载。");
                var length = response.Content.Headers.ContentLength;
                if (length is > Limit or <= 24) throw new UserFacingException("二维码图片大小异常。");
                using var output = new MemoryStream();
                await using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
                var buffer = new byte[8192]; int read;
                while ((read = await input.ReadAsync(buffer, deadline.Token)) > 0)
                {
                    if (output.Length + read > Limit) throw new UserFacingException("二维码图片超过大小限制。");
                    output.Write(buffer, 0, read);
                }
                bytes = output.ToArray();
                if (length.HasValue && length != bytes.Length) throw new UserFacingException("二维码图片未完整下载。");
            }
            if (bytes.Length is < 24 or > Limit || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
                !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)) throw new UserFacingException("二维码图片格式无效。");
            var width = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4));
            var height = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4));
            if (width is < 64 or > 2048 || height != width) throw new UserFacingException("二维码图片尺寸异常。");
            using var stream = new MemoryStream(bytes);
            using var decoded = Image.FromStream(stream, false, true);
            if (decoded.Width != width || decoded.Height != height) throw new UserFacingException("二维码图片校验失败。");
            token.ThrowIfCancellationRequested();
            return bytes;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        { throw new UserFacingException("无法安全读取官方二维码图片，请保留订单号查询。不会重新下单。"); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new UserFacingException("读取二维码图片超时，请查询原订单。"); }
    }
}
