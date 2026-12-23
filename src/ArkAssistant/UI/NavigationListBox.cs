namespace ArkAssistant.UI;

internal sealed class NavigationListBox : ListBox
{
    private const int WmGetObject = 0x003D;
    private const int UiaRootObjectId = -25;
    // Use the Windows ListBox child IDs for MSAA item statistics, retaining the standard control name and role.
    protected override AccessibleObject CreateAccessibilityInstance() => new ControlAccessibleObject(this);

    protected override void WndProc(ref Message message)
    {
        // Keep the Windows UIA proxy as well; the generic managed object has no ListBox children.
        if (message.Msg == WmGetObject && unchecked((int)message.LParam) == UiaRootObjectId)
        {
            DefWndProc(ref message);
            return;
        }
        base.WndProc(ref message);
    }
}
