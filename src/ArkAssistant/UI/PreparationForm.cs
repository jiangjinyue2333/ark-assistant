namespace ArkAssistant.UI;

internal sealed class PreparationForm : Form
{
    internal TextBox ProgressText { get; } = TextViews.ReadOnly("准备状态", 0);
    internal Button Cancel { get; } = new() { Text = "取消(&C)", AccessibleName = "取消", AutoSize = true, TabIndex = 0 };

    internal PreparationForm(string title, string description)
    {
        SuspendLayout();
        Text = title;
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(580, 220); MinimumSize = new(400, 200);
        StartPosition = FormStartPosition.CenterParent;
        ProgressText.Text = description;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, TabIndex = 1, TabStop = false };
        buttons.Controls.Add(Cancel);
        Controls.Add(ProgressText); Controls.Add(buttons);
        Cancel.Click += (_, _) => Close(); CancelButton = Cancel;
        ActiveControl = ProgressText;
        ResumeLayout(true);
    }

    public static async Task<T> RunAsync<T>(Form owner, string title, string description,
        Func<CancellationToken, Task<T>> prepare, CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var dialog = new PreparationForm(title, description);
        Task<T>? work = null;
        dialog.Shown += (_, _) => work = ReadAsync();
        dialog.FormClosing += (_, _) => cancellation.Cancel();
        dialog.ShowDialog(owner);
        cancellation.Cancel();
        return await (work ?? Task.FromCanceled<T>(new CancellationToken(true)));

        async Task<T> ReadAsync()
        {
            // Show the modal and its readable status before starting any external query.
            await Task.Yield();
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                return await prepare(cancellation.Token).WaitAsync(cancellation.Token);
            }
            finally { if (dialog.Visible) dialog.Close(); }
        }
    }
}
