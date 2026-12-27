using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class SpeechKeyEditForm : Form
{
    internal TextBox KeyName { get; } = new() { AccessibleName = "名称", Dock = DockStyle.Top, MaxLength = 64, TabIndex = 1 };
    internal CheckBox EnabledKey { get; } = new() { Text = "启用密钥(&E)", AccessibleName = "启用密钥", AutoSize = true, TabIndex = 2 };
    internal Button Submit { get; } = new() { Text = "继续(&S)", AccessibleName = "继续", AutoSize = true, TabIndex = 0 };
    internal SpeechKeyEditDraft? Draft { get; private set; }

    public SpeechKeyEditForm(SpeechKeyChange operation)
    {
        SuspendLayout();
        Text = "编辑豆包语音密钥";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(680, 320);
        MinimumSize = new(480, 300);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false; MaximizeBox = false;
        KeyName.Text = operation.Initial.Name;
        EnabledKey.Checked = !operation.Initial.Disabled;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new(12), ColumnCount = 1, TabStop = false };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "名称(&N)", AutoSize = true, TabIndex = 0, TabStop = false });
        layout.Controls.Add(KeyName);
        layout.Controls.Add(EnabledKey);
        layout.Controls.Add(new Label { Text = $"项目：{operation.Record.SpeechKey!.Project}\r\n停用后，使用这把密钥的应用将无法调用语音服务。", AutoSize = true, TabStop = false, TabIndex = 3 });
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, TabStop = false, TabIndex = 4 };
        var cancel = new Button { Text = "取消(&C)", AccessibleName = "取消", AutoSize = true, TabIndex = 1, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([Submit, cancel]);
        layout.Controls.Add(buttons);
        var error = new StatusLabel();
        layout.Controls.Add(error);
        Controls.Add(layout);
        CancelButton = cancel;
        Submit.Click += (_, _) =>
        {
            try
            {
                var draft = new SpeechKeyEditDraft(KeyName.Text.Trim(), !EnabledKey.Checked);
                new SpeechKeyDraft(draft.Name, operation.Record.SpeechKey.Project).Validate();
                if (draft == operation.Initial) throw new UserFacingException("名称和启用状态未改变。");
                Draft = draft; DialogResult = DialogResult.OK; Close();
            }
            catch (UserFacingException ex) { error.Announce(ex.Message); KeyName.Focus(); }
        };
        Shown += (_, _) => { KeyName.Focus(); KeyName.Select(0, 0); };
        ResumeLayout(true);
    }
}
