namespace ArkAssistant.UI;

internal sealed class ModelListView : ListView
{
    // Keep native checked states and item IDs, without the managed CheckedListBox's Boolean text value.
    protected override AccessibleObject CreateAccessibilityInstance() => new ControlAccessibleObject(this);

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x003D && unchecked((int)message.LParam) == -25)
        {
            DefWndProc(ref message);
            return;
        }
        base.WndProc(ref message);
    }
}
