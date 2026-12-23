namespace ArkAssistant.UI;

internal sealed class ContentListView : ListView
{
    internal event Action<Point>? ContextMenuRequested;

    public ContentListView()
    {
        AccessibleName = "内容";
        AccessibleRole = AccessibleRole.List; // .NET Details defaults to UIA Table unless the standard role is explicit.
        View = View.Details;
        HeaderStyle = ColumnHeaderStyle.None;
        Columns.Add("名称与状态", 560);
        FullRowSelect = true;
        MultiSelect = false;
        HideSelection = false;
        Dock = DockStyle.Fill;
        TabIndex = 1;
        Resize += (_, _) => Columns[0].Width = Math.Max(100, ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x007B && ContextMenuRequested is not null) // WM_CONTEXTMENU, mouse or Application/Shift+F10
        {
            ShowRecordMenu(message.LParam);
            message.Result = 0;
            return;
        }
        base.WndProc(ref message);
    }

    internal void ShowRecordMenu(nint location)
    {
        var raw = unchecked((int)location);
        var point = raw == -1 ? PointToScreen(FocusedItem?.Bounds.Location ?? new Point(8, 8)) : new Point((short)raw, (short)(raw >> 16));
        ContextMenuRequested?.Invoke(point);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData is (Keys.Shift | Keys.F10) or Keys.Apps && ContextMenuRequested is not null)
        { ShowRecordMenu(-1); return true; }
        return base.ProcessCmdKey(ref message, keyData);
    }
}
