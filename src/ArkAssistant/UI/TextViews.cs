namespace ArkAssistant.UI;

internal static class TextViews
{
    public static TextBox ReadOnly(string name, int tabIndex) => AttachMenu(new TextBox
    {
        AccessibleName = name, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill, TabIndex = tabIndex, TabStop = true, AcceptsTab = false,
        BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText
    });

    public static TextBox AttachMenu(TextBox text)
    {
        var menu = new ContextMenuStrip { AccessibleName = "文本操作" };
        var copy = new ToolStripMenuItem("复制(&C)", null, (_, _) => Copy(text.SelectedText, text));
        menu.Items.Add(copy);
        menu.Items.Add(new ToolStripMenuItem("全选(&A)", null, (_, _) => text.SelectAll()));
        menu.Opening += (_, _) => copy.Enabled = text.SelectionLength > 0;
        text.ContextMenuStrip = menu;
        text.Disposed += (_, _) => menu.Dispose();
        return text;
    }

    public static bool Copy(string value, IWin32Window owner)
    {
        try { if (value.Length > 0) Clipboard.SetText(value); return true; }
        catch (System.Runtime.InteropServices.ExternalException)
        { MessageBox.Show(owner, "剪贴板正被占用，请稍后重试。", "复制失败", MessageBoxButtons.OK, MessageBoxIcon.Information); return false; }
    }
}

internal sealed class DetailForm : Form
{
    internal TextBox ReadingText { get; } = TextViews.ReadOnly("详细信息", 0);

    public DetailForm(string title, string details)
    {
        SuspendLayout();
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(700, 500);
        MinimumSize = new(360, 280);
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ReadingText.Text = details;
        Controls.Add(ReadingText);
        Shown += (_, _) => { ReadingText.Focus(); ReadingText.Select(0, 0); };
        ResumeLayout(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Escape or Keys.Back && ReadingText.ContextMenuStrip?.Visible != true)
        { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

internal sealed class StatusLabel : Label
{
    public StatusLabel()
    {
        AccessibleRole = AccessibleRole.StatusBar;
        TabStop = false;
        AutoSize = true;
        Dock = DockStyle.Bottom;
        Padding = new(8);
    }

    public void Announce(string text)
    {
        Text = text;
        AccessibleName = text;
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
    }
}
