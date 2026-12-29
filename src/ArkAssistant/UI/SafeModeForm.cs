using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class SafeModeForm : Form
{
    internal TextBox Details { get; } = TextViews.ReadOnly("安心用状态", 0);
    internal CheckBox Mode { get; } = new() { Text = "安心用(&U)", AccessibleName = "安心用", AutoSize = true, TabIndex = 0 };
    internal Button Continue { get; } = new() { AutoSize = true, TabIndex = 1, Enabled = false };

    public SafeModeForm(SafeModeChange operation)
    {
        SuspendLayout();
        Text = "安心用（安心体验模式）";
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(700, 420); MinimumSize = new(480, 300);
        StartPosition = FormStartPosition.CenterParent;
        Details.Text = operation.Description + "\r\n\r\n" + SafeModeState.CloseWarning;
        Mode.Checked = operation.Initial.Enabled;
        Mode.Enabled = operation.Initial.CanChange;
        Continue.Text = operation.Initial.Enabled ? "关闭安心用(&S)" : "开启安心用(&S)";
        Continue.AccessibleName = operation.Initial.Enabled ? "关闭安心用" : "开启安心用";
        Mode.CheckedChanged += (_, _) => Continue.Enabled = operation.Initial.CanChange && Mode.Checked != operation.Initial.Enabled;
        Continue.Click += (_, _) => { if (Continue.Enabled) { DialogResult = DialogResult.OK; Close(); } };
        var cancel = new Button { Text = "取消(&C)", AccessibleName = "取消", AutoSize = true, TabIndex = 2, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(8), TabIndex = 1, TabStop = false };
        buttons.Controls.AddRange([Mode, Continue, cancel]);
        Controls.Add(Details); Controls.Add(buttons);
        CancelButton = cancel;
        Shown += (_, _) => { Details.Focus(); Details.Select(0, 0); };
        ResumeLayout(true);
    }
}
