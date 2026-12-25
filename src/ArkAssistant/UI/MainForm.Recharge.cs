using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed partial class MainForm
{
    private bool rechargeRunning;
    internal void Recharge()
    {
        if (rechargeRunning || authenticationRunning || CurrentScope.Length == 0 || CurrentPage is not (PageId.Fees or PageId.Balance or PageId.FreeQuota or PageId.Bills)) return;
        rechargeRunning = true;
        var returnFocus = ActiveControl;
        try
        {
            using var dialog = new RechargeForm(source, CurrentScope, OfferKeyAuthorizationAsync);
            dialog.ShowDialog(this);
        }
        finally
        {
            rechargeRunning = false;
            if (!IsDisposed && returnFocus is { CanFocus: true, Focused: false }) returnFocus.Focus();
        }
    }
}
