using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record RechargeDraft(decimal Amount, string Channel)
{
    public string AmountText => Amount.ToString("0.00", CultureInfo.InvariantCulture);
    public string Method => Channel == "WECHAT" ? "微信" : "支付宝";
    public static RechargeDraft Parse(string amount, string channel)
    {
        if (!Regex.IsMatch(amount.Trim(), @"\A(?:0|[1-9][0-9]{0,6})(?:\.[0-9]{1,2})?\z") ||
            !decimal.TryParse(amount.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            throw new UserFacingException("请输入人民币金额，最多两位小数，不使用千位分隔符。");
        var draft = new RechargeDraft(value, channel); draft.Validate(); return draft;
    }
    public void Validate()
    {
        if (Amount <= 0 || Amount >= 10000000 || decimal.Round(Amount, 2) != Amount || Channel is not ("WECHAT" or "ALIPAY"))
            throw new UserFacingException("充值金额须大于 0 且小于 1000 万元，最多两位小数；请选择微信或支付宝。");
    }
}

internal sealed class RechargeOperation(RechargeDraft draft, KeyContext context)
{
    private int submitted;
    public RechargeDraft Draft { get; } = draft;
    public KeyContext Context { get; } = context;
    public string? PayNo { get; private set; }
    public bool Submitted => submitted != 0;
    public RechargeState State { get; internal set; } = RechargeState.Waiting;
    public string Description => $"充值账户：{Context.Account}\r\n金额：人民币 {Draft.AmountText} 元\r\n扫码应用：{Draft.Method}\r\n" +
        (PayNo is null ? "" : $"订单号：{PayNo}\r\n") + "官方二维码可能支持多种扫码应用。请在手机上再次核对收款方和金额后付款。";
    public void SubmitOnce()
    { if (Interlocked.Exchange(ref submitted, 1) != 0) throw new UserFacingException("此充值请求已提交，请查询原订单，不要重复生成。"); }
    internal void SetPayNo(string value)
    {
        if (!ValidId(value) || PayNo is not null) throw new UserFacingException("充值订单号无法核对。");
        PayNo = value;
    }
    internal static bool ValidId(string value) => Regex.IsMatch(value, @"\A[A-Za-z0-9_-]{1,128}\z");
    internal void VerifyOrder(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object ||
            result.TryGetProperty("PayNo", out _) && result.Text("PayNo", "") != PayNo ||
            result.TryGetProperty("PayerID", out _) && result.Text("PayerID", "") != Context.Account)
            throw new UserFacingException("返回的充值订单或账户不匹配，已停止。");
    }
}

internal sealed record RechargeCode(byte[] Png, DateTimeOffset ExpiresAt, bool ExpiryFromServer = true);
internal enum RechargeState { Waiting, Paid, Closed }

internal sealed partial class PlatformContentSource
{
    public async Task<RechargeOperation> PrepareRechargeAsync(RechargeDraft draft, string scope, CancellationToken token)
    {
        draft.Validate();
        var context = await KeyContextAsync(scope, token);
        token.ThrowIfCancellationRequested();
        return new(draft, context);
    }

    public async Task<RechargeOperation> PrepareExistingRechargeAsync(string payNo, string channel, string scope, CancellationToken token)
    {
        if (!Regex.IsMatch(payNo, @"\AFunding[0-9]{1,64}\z"))
            throw new UserFacingException("请填写原充值订单号，以 Funding 开头；不会创建新订单。");
        var context = await KeyContextAsync(scope, token);
        var transaction = await KeyApi.QueryAsync(context.Settings, "QueryPayWithMethod", JsonSerializer.Serialize(new { PayNo = payNo }), token);
        var draft = new RechargeDraft(ReadAmount(transaction, "TradeAmount"), channel); draft.Validate();
        var operation = new RechargeOperation(draft, context); operation.SetPayNo(payNo);
        VerifyRechargeTransaction(operation, transaction);
        if (await QueryRechargeAsync(operation, token) != RechargeState.Waiting)
            throw new UserFacingException("原订单已支付或关闭，不能继续生成二维码。请核对订单记录。");
        token.ThrowIfCancellationRequested();
        return operation;
    }

    private async Task CheckRechargeContextAsync(RechargeOperation operation, CancellationToken token)
    {
        if (settings().Profile != operation.Context.Settings.Profile && settings().Profile.Length > 0)
            throw new AccountChangedException();
        await CheckKeyContextAsync(operation.Context, token);
    }

    public async Task<RechargeCode> CreateRechargeAsync(RechargeOperation operation, CancellationToken token)
    {
        operation.Draft.Validate();
        await CheckRechargeContextAsync(operation, token);
        token.ThrowIfCancellationRequested();
        operation.SubmitOnce();
        var stage = operation.PayNo is null ? "创建充值订单" : "核对原订单支付状态";
        try
        {
            var config = operation.Context.Settings;
            if (operation.PayNo is null)
            {
                var created = await KeyApi.QueryAsync(config, "OnlineRecharge", JsonSerializer.Serialize(new
                {
                    FundSubjectNo = "3423", SettlementCurrency = "CNY", SettlementAmount = operation.Draft.AmountText,
                    PayDDL = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                }), token);
                operation.SetPayNo(created.Text("PaymentID", ""));
            }
            else if (await QueryRechargeAsync(operation, token) != RechargeState.Waiting)
                throw new UserFacingException("原订单已支付或关闭，未再次请求付款码。");
            stage = "读取原订单的付款信息";
            var transaction = await KeyApi.QueryAsync(config, "QueryPayWithMethod", JsonSerializer.Serialize(new { operation.PayNo }), token);
            VerifyRechargeTransaction(operation, transaction);
            var nonce = transaction.Text("RepayAmountNonce", "");
            if (nonce.Length > 512) throw new UserFacingException("充值校验字段异常。");
            await CheckRechargeContextAsync(operation, token);
            token.ThrowIfCancellationRequested();
            stage = "请求官方付款二维码";
            var pay = await KeyApi.QueryAsync(config, "Pay", JsonSerializer.Serialize(new
            {
                CashierType = "qrcode", operation.PayNo, PayerID = RechargePayerId(transaction, operation.Context.Account), BizNo = transaction.Text("BizNo", ""),
                ReturnUrl = "https://console.volcengine.com/finance/fund/recharge",
                PayMethodAmountList = new[] { new { PayMethod = 3, Amount = operation.Draft.AmountText } }, OsType = "pc",
                BizAmount = operation.Draft.AmountText, RepayAmountNonce = nonce, RepayAmount = "0", QrImgSize = 512
            }), token);
            operation.VerifyOrder(pay);
            if (pay.Text("ErrMsg", "") == "PaymentAlreadySuccess" || pay.Text("Status", "") == "1")
                throw new UserFacingException("平台提示订单可能已支付，请查询本订单的支付结果。");
            if (pay.Text("Status", "") != "3")
                throw new UserFacingException("官方付款码请求未被接受，未显示二维码。请查询原订单。");
            var channelSource = pay.TryGetProperty("SupportedPIChannels", out var channels) && channels.ValueKind != JsonValueKind.Null &&
                (channels.ValueKind != JsonValueKind.Array || channels.GetArrayLength() != 0) ? pay : transaction;
            if (!SupportsRechargeChannel(channelSource, operation.Draft.Channel))
                throw new UserFacingException("平台未提供支持所选扫码应用的二维码，未显示付款码。");
            var expiryText = pay.Text("PIChannelExpireUnix", "");
            var expiryFromServer = expiryText.Length > 0 && expiryText != "0";
            // The official PC cashier uses a five-minute display limit when the optional expiry is absent.
            var expiry = expiryFromServer ? RechargeExpiry(expiryText) : DateTimeOffset.UtcNow.AddMinutes(5);
            stage = "读取官方二维码图片";
            var image = await RechargeImage.ReadAsync(pay.Text("Cashier", ""), token, rechargeImageClient);
            await CheckRechargeContextAsync(operation, token);
            token.ThrowIfCancellationRequested();
            if (expiry <= DateTimeOffset.UtcNow) throw new UserFacingException("二维码已过期，请先查询本订单。");
            return new(image, expiry, expiryFromServer);
        }
        catch (Exception ex) when (ex is UserFacingException or AccountChangedException or OperationCanceledException or InvalidOperationException or KeyNotFoundException or JsonException)
        {
            throw new UserFacingException("未完成“" + stage + "”，不会自动重新下单。" +
                (operation.PayNo is null ? "尚未取得订单号，请先核对官方充值记录。" : "\r\n订单号：" + operation.PayNo + "，可查询支付结果。") +
                (ex is UserFacingException ? "\r\n" + ex.Message : ""), ex is UserFacingException { RequiresKeyAuthorization: true });
        }
    }

    internal static JsonElement RechargePayerId(JsonElement transaction, string account)
    {
        if (!transaction.TryGetProperty("PayerID", out var id) || id.ValueKind != JsonValueKind.Number ||
            id.GetRawText() != account || !id.TryGetUInt64(out var number) || number == 0)
            throw new UserFacingException("付款账户 ID 类型或身份无法核对，未请求付款码。");
        return id.Clone();
    }

    private static void VerifyRechargeTransaction(RechargeOperation operation, JsonElement transaction)
    {
        operation.VerifyOrder(transaction);
        _ = RechargePayerId(transaction, operation.Context.Account);
        if (!RechargeOperation.ValidId(transaction.Text("BizNo", "")) || ReadAmount(transaction, "TradeAmount") != operation.Draft.Amount ||
            transaction.Text("Currency", "") != "CNY" || transaction.Text("Status", "") != "3" || transaction.Text("BizType", "") != "recharge")
            throw new UserFacingException("原订单的交易号、金额、币种或待付款状态无法核对，未请求付款码。");
        if (!SupportsRechargeChannel(transaction, operation.Draft.Channel))
            throw new UserFacingException("原订单不支持所选扫码应用，未请求付款码。");
        // shortcut: zero-repayment orders only, add repayment when its amount contract is verified.
        if (ReadAmount(transaction, "RepayAmount") != 0)
            throw new UserFacingException("此订单涉及还款，当前充值尚不支持，未请求付款码。");
    }

    private static bool SupportsRechargeChannel(JsonElement value, string channel) =>
        value.TryGetProperty("SupportedPIChannels", out var channels) && channels.ValueKind == JsonValueKind.Array &&
        channels.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == channel);

    public async Task<RechargeState> QueryRechargeAsync(RechargeOperation operation, CancellationToken token)
    {
        if (operation.PayNo is null) throw new UserFacingException("尚未取得订单号，无法查询。");
        await CheckRechargeContextAsync(operation, token);
        var result = await KeyApi.QueryAsync(operation.Context.Settings, "QueryPay", JsonSerializer.Serialize(new { operation.PayNo }), token);
        operation.VerifyOrder(result);
        if (result.TryGetProperty("TradeAmount", out _) && ReadAmount(result, "TradeAmount") != operation.Draft.Amount)
            throw new UserFacingException("原订单查询金额不一致，未确认支付结果。");
        await CheckRechargeContextAsync(operation, token);
        token.ThrowIfCancellationRequested();
        if (result.Text("Code", "") != "PAY1000") throw new UserFacingException("平台尚未返回可确认的支付结果。请保留订单号，稍后查询。");
        return operation.State = result.Text("Status", "") switch
        {
            "1" => RechargeState.Paid, "3" => RechargeState.Waiting, "5" => RechargeState.Closed,
            _ => throw new UserFacingException("支付状态未知，请保留订单号核对，不要重复付款。")
        };
    }

    private static decimal ReadAmount(JsonElement value, string name)
    {
        if (!decimal.TryParse(value.Text(name, ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount < 0)
            throw new UserFacingException("平台没有返回可核对的充值金额。");
        return amount;
    }

    internal static DateTimeOffset RechargeExpiry(string value)
    {
        try
        {
            DateTimeOffset expiry;
            if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                expiry = number < 100000000000 ? DateTimeOffset.FromUnixTimeSeconds(number) : DateTimeOffset.FromUnixTimeMilliseconds(number);
            else if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out expiry))
                throw new UserFacingException("平台没有返回可核对的二维码有效期，未显示付款码。");
            if (expiry <= DateTimeOffset.UtcNow || expiry > DateTimeOffset.UtcNow.AddDays(1))
                throw new UserFacingException("二维码有效期异常或已过期，请查询本订单。");
            return expiry;
        }
        catch (ArgumentOutOfRangeException) { throw new UserFacingException("二维码有效期无效。"); }
    }
}
