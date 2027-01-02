using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed record InputField(string Caption, string Name, string Initial = "", bool Secret = false);
internal sealed class FieldException(int index, string message) : Exception(message)
{ public int Index { get; } = index; }

internal sealed class InputForm : Form
{
    internal TextBox[] Inputs { get; }
    internal Button Submit { get; } = new() { Text = "保存(&S)", AccessibleName = "保存", AutoSize = true };
    internal Button Cancel { get; } = new() { Text = "取消(&C)", AccessibleName = "取消", AutoSize = true };
    private readonly StatusLabel error = new();
    private readonly string[] original;
    private bool saved;

    public InputForm(string title, IReadOnlyList<InputField> fields, Action<string[]> save)
    {
        SuspendLayout();
        Text = title;
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(680, 170 + fields.Count * 72);
        MinimumSize = new(420, 300);
        MaximizeBox = false;
        MinimizeBox = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new(12), TabStop = false };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        Inputs = new TextBox[fields.Count];
        original = fields.Select(f => f.Initial).ToArray();
        for (int i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            layout.Controls.Add(new Label { Text = field.Caption, AutoSize = true, UseMnemonic = true, TabIndex = i * 2, TabStop = false });
            Inputs[i] = new TextBox { AccessibleName = field.Name, Text = field.Initial, TabIndex = i * 2 + 1, Dock = DockStyle.Top, UseSystemPasswordChar = field.Secret, MaxLength = field.Secret ? 8192 : 512 };
            layout.Controls.Add(Inputs[i]);
        }
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, TabIndex = fields.Count * 2, TabStop = false };
        Submit.TabIndex = 0;
        Cancel.TabIndex = 1;
        buttons.Controls.AddRange([Submit, Cancel]);
        layout.Controls.Add(buttons);
        layout.Controls.Add(error);
        Controls.Add(layout);
        Submit.Click += (_, _) =>
        {
            try { save(Inputs.Select(t => t.Text).ToArray()); saved = true; DialogResult = DialogResult.OK; Close(); }
            catch (Exception ex) when (ex is FieldException or UserFacingException)
            {
                error.Announce(ex.Message);
                using (var details = new DetailForm("无法保存", ex.Message)) details.ShowDialog(this);
                Inputs[ex is FieldException field ? field.Index : 0].Focus();
            }
        };
        Cancel.Click += (_, _) => Close();
        CancelButton = Cancel;
        FormClosing += (_, e) =>
        {
            if (!saved && !Inputs.Select(t => t.Text).SequenceEqual(original) &&
                MessageBox.Show(this, "有未保存的输入，是否放弃？选择“否”可继续编辑。", "保留输入", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                e.Cancel = true;
        };
        Shown += (_, _) => { Inputs[0].Focus(); Inputs[0].Select(0, 0); };
        ResumeLayout(true);
    }
}
