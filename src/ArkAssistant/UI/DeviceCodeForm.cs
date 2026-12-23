namespace ArkAssistant.UI;

internal sealed class DeviceCodeForm : Form
{
    internal TextBox Code { get; } = TextViews.AttachMenu(new TextBox
    {
        AccessibleName = "设备码", ReadOnly = true, TabIndex = 1, Dock = DockStyle.Top,
        BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText
    });
    internal Button CopyCode { get; } = new() { Text = "复制设备码(&C)", AccessibleName = "复制设备码", AutoSize = true, TabIndex = 0 };
    internal Button CloseButton { get; } = new() { Text = "取消授权(&X)", AccessibleName = "取消授权", AutoSize = true, TabIndex = 1 };
    internal TextBox Status { get; } = TextViews.ReadOnly("授权状态", 2);
    internal string? Outcome { get; private set; }

    public DeviceCodeForm(string deviceCode, Action cancel)
    {
        SuspendLayout();
        Text = "密钥管理授权";
        ClientSize = new(580, 250); MinimumSize = new(400, 230);
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new(12), TabStop = false };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (var row = 0; row < 4; row++) layout.RowStyles.Add(new(row == 2 ? SizeType.Percent : SizeType.AutoSize, row == 2 ? 100 : 0));
        layout.Controls.Add(new Label { Text = "设备码(&D)", AutoSize = true, TabStop = false, TabIndex = 0 });
        layout.Controls.Add(Code);
        layout.Controls.Add(Status);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, TabIndex = 3, TabStop = false };
        buttons.Controls.AddRange([CopyCode, CloseButton]); layout.Controls.Add(buttons); Controls.Add(layout);
        CopyCode.Enabled = false;
        Status.Text = "正在获取设备码，请稍候。可随时取消授权等待。";
        SetCode(deviceCode);
        CopyCode.Click += (_, _) =>
        {
            if (Outcome is null && Code.Text.Length > 0 && TextViews.Copy(Code.Text, this))
                Status.Text = "设备码已复制，请粘贴到官方授权页。正在等待授权完成。";
        };
        CloseButton.Click += (_, _) => Close(); CancelButton = CloseButton;
        FormClosing += (_, _) => { if (Outcome is null) cancel(); };
        ActiveControl = Code;
        Code.SelectAll();
        ResumeLayout(true);
    }

    public void SetCode(string deviceCode)
    {
        if (Outcome is not null || Code.Text.Length != 0 || deviceCode.Length == 0) return;
        Code.Text = deviceCode;
        Code.SelectAll();
        CopyCode.Enabled = true;
        Status.Text = "请在已打开的官方授权页输入设备码，约五分钟内有效。完成后此窗口会显示账户核对结果。";
    }

    public void Complete(string outcome)
    {
        Outcome = outcome;
        Text = "密钥管理授权结果";
        CopyCode.Enabled = false;
        CloseButton.Text = "关闭(&X)";
        CloseButton.AccessibleName = "关闭";
        Status.Text = outcome;
        Status.AccessibleName = "授权结果";
        Status.AccessibilityObject.RaiseAutomationNotification(
            System.Windows.Forms.Automation.AutomationNotificationKind.ActionCompleted,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, outcome);
    }
}
