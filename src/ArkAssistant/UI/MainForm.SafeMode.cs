using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed partial class MainForm
{
    private bool safeModeRequestRunning;

    internal async Task ManageSafeModeAsync()
    {
        if (safeModeRequestRunning || authenticationRunning || CurrentScope.Length == 0 ||
            CurrentPage is not (PageId.Fees or PageId.Balance or PageId.FreeQuota or PageId.Bills or PageId.Models or PageId.Catalog)) return;
        var scope = CurrentScope;
        var page = CurrentPage;
        var requestGeneration = generation;
        safeModeRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        try
        {
            var operation = await PreparationForm.RunAsync(this, "查询安心用",
                "正在核对账户与安心用状态，按 Esc 取消。", token => source.PrepareSafeModeAsync(scope, token), lifetime.Token);
            if (!Current()) return;
            using var editor = new SafeModeForm(operation);
            if (editor.ShowDialog(this) != DialogResult.OK || !Current()) return;
            using var confirm = new ConfirmationForm(operation.Initial.Enabled ? "确认关闭安心用" : "确认开启安心用",
                operation.Confirmation, async token =>
                {
                    if (!Current()) throw new AccountChangedException();
                    var result = await source.ChangeSafeModeAsync(operation, token);
                    return "已回读核对：安心用" + result.Caption + "。";
                }, (error, owner) => OfferKeyAuthorizationAsync(error, owner));
            confirm.ShowDialog(this);
            if (Current() && confirm.Outcome is { } outcome) Status.Announce(outcome);
        }
        catch (UserFacingException ex)
        {
            if (Current())
            {
                Status.Announce(ex.Message);
                if (ex.RequiresKeyAuthorization) await OfferKeyAuthorizationAsync(ex);
                else ShowHelp("查询安心用失败", ex.Message);
            }
        }
        catch (AccountChangedException)
        {
            if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，请重新查询安心用状态。"); }
        }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消安心用查询，未提交修改。"); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            if (Current()) ShowHelp("查询安心用失败", "安心用数据无法核对，未提交修改。请重新查询或到官网核对。");
        }
        finally
        {
            safeModeRequestRunning = false;
            if (Current() && !Content.Focused) Content.Focus();
        }
        bool Current() => !IsDisposed && requestGeneration == generation && CurrentPage == page && CurrentScope == scope;
    }
}
