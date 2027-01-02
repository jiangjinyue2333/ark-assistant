using System.Globalization;
using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed partial class PlatformContentSource
{
    private async Task<PageResult> LoadBillsAsync(AppSettings config, string scope, int offset, CancellationToken token)
    {
        var context = await KeyContextAsync(scope, token);
        if (offset < 0 || offset % 50 != 0 || offset > int.MaxValue - 50 ||
            !long.TryParse(context.Account, NumberStyles.None, CultureInfo.InvariantCulture, out var account))
            throw new UserFacingException("账单账户或分页参数无效，请重新刷新。");
        var data = await KeyApi.QueryAsync(context.Settings, "ListBill", JsonSerializer.Serialize(new {
            BillPeriod = config.BillingMonth, Offset = offset, Limit = 50, NeedRecordNum = 1, OwnerID = new[] { account }
        }), token);
        await CheckKeyContextAsync(context, token);
        if (settings().ResolveBillingMonth(DateTime.Today) != config.BillingMonth) throw new UserFacingException("账期已改变，请重新刷新账单。");
        token.ThrowIfCancellationRequested();
        return Billing.Read(data, scope, offset, config.BillingMonth, context.Account);
    }
}

internal static class Billing
{
    internal static PageResult Read(JsonElement data, string scope, int offset, string month, string account)
    {
        if (data.ValueKind != JsonValueKind.Object || data.Number("Offset") != offset || data.Number("Limit") != 50)
            throw new UserFacingException("账单分页与请求不一致，未更新当前内容。");
        var total = data.Number("Total");
        var rows = data.Items("List");
        if (offset > total || rows.Count != Math.Min(50, total - offset))
            throw new UserFacingException("账单记录数量与分页不一致，请重新刷新。");
        var items = rows.Select(row =>
        {
            var id = row.Text("BillID", "");
            if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl) || row.Text("BillPeriod", "") != month ||
                row.Text("OwnerID", "") != account || string.IsNullOrWhiteSpace(row.Text("Product", "")))
                throw new UserFacingException("账单标识、账期或所属账户无法核对，未显示金额。");
            return new ContentRecord(id, row.Text("ProductZh", row.Text("Product")),
                row.Money("PayableAmount") + " " + row.Text("Currency", "币种未取得") + "，" + row.Text("PayStatus"),
                $"账期：{month}\r\n账单编号：{id}\r\n产品：{row.Text("ProductZh", row.Text("Product"))}\r\n计费方式：{row.Text("BillingMode")}\r\n应付：{row.Money("PayableAmount")}\r\n已付：{row.Money("PaidAmount")}\r\n未付：{row.Money("UnpaidAmount")}\r\n币种：{row.Text("Currency")}\r\n支付状态：{row.Text("PayStatus")}\r\n消费开始：{row.Text("ExpenseBeginTime")}\r\n消费结束：{row.Text("ExpenseEndTime")}\r\n交易时间：{row.Text("TradeTime")}");
        }).ToArray();
        return new(items, scope, offset + items.Length < total, offset + items.Length,
            $"账期 {month}；当前账户各产品账单，含豆包语音，不按项目筛选。新近用量可能尚未出账；未将当前页汇总为月度总额。");
    }
}
