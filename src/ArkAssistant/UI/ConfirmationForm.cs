using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class ConfirmationForm : Form
{
    private readonly CancellationTokenSource cancellation = new();
    private bool running;
    internal bool Succeeded { get; private set; }
    internal string? Outcome { get; private set; }

    public ConfirmationForm(string title, string description, Func<CancellationToken, Task<string>> execute,
        Func<UserFacingException, Form, Task>? authorizationRequired = null)
    {
        SuspendLayout();
        Text = title;
        ClientSize = new(760, 550);
        MinimumSize = new(440, 320);
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        var details = TextViews.ReadOnly("操作详情", 1);
        details.Text = description;
        var label = new Label { Text = "操作详情(&D)", TabIndex = 0, AutoSize = true, TabStop = false, Dock = DockStyle.Top };
        var submit = new Button { Text = "确认执行(&E)", AccessibleName = "确认执行", AutoSize = true, TabIndex = 0 };
        var cancel = new Button { Text = "取消(&C)", AccessibleName = "取消", AutoSize = true, TabIndex = 1 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, TabIndex = 2, TabStop = false };
        buttons.Controls.AddRange([submit, cancel]);
        var status = new StatusLabel();
        string? resultText = null;
        void PresentResult()
        {
            if (details.Focused || resultText is null) return;
            var start = details.SelectionStart;
            var length = details.SelectionLength;
            details.AppendText("\r\n\r\n执行结果：" + resultText);
            details.Select(start, length);
            resultText = null;
        }
        details.Leave += (_, _) => PresentResult();
        Controls.Add(details);
        Controls.Add(label);
        Controls.Add(buttons);
        Controls.Add(status);
        CancelButton = cancel;
        Shown += (_, _) => { details.Focus(); details.Select(0, 0); };
        submit.Click += async (_, _) =>
        {
            running = true;
            submit.Enabled = false;
            cancel.Text = "取消等待(&C)";
            cancel.AccessibleName = "取消等待";
            status.Announce("正在执行；取消等待不会撤销云端已经接受的请求。");
            try
            {
                Outcome = await execute(cancellation.Token);
                Succeeded = true;
                status.Announce(Outcome);
            }
            catch (UserFacingException ex)
            {
                Outcome = ex.Message; status.Announce(Outcome);
                if (ex.RequiresKeyAuthorization && !cancellation.IsCancellationRequested && authorizationRequired is not null)
                    await authorizationRequired(ex, this);
            }
            catch (AccountChangedException) { Outcome = "账户上下文已改变，未执行请求。请关闭后重新查询。"; status.Announce(Outcome); }
            catch (OperationCanceledException) { Outcome = "已取消，请关闭后核对状态。"; status.Announce(Outcome); }
            finally
            {
                running = false;
                cancel.Text = "关闭(&C)";
                cancel.AccessibleName = "关闭";
                resultText = status.Text;
                PresentResult();
            }
        };
        cancel.Click += (_, _) => { if (running) cancellation.Cancel(); else Close(); };
        FormClosing += (_, e) => { if (running) { cancellation.Cancel(); e.Cancel = true; } };
        FormClosed += (_, _) => cancellation.Dispose();
        ResumeLayout(true);
    }
}
