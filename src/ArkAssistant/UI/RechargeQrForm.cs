using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class RechargeQrForm : Form
{
    internal PictureBox Qr { get; } = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, AccessibleName = "付款二维码", TabStop = false };
    internal TextBox Status { get; } = TextViews.ReadOnly("支付状态", 0);
    internal Button Maximize { get; } = new() { Text = "最大化二维码(&M)", AccessibleName = "最大化二维码", AutoSize = true, TabIndex = 0 };
    internal Button Query { get; } = new() { Text = "查询支付结果(&Q)", AccessibleName = "查询支付结果", AutoSize = true, TabIndex = 1 };
    private readonly CancellationTokenSource cancellation = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private bool querying, terminal, expired, poll = true;
    private int ticks;

    internal RechargeQrForm(IContentSource source, RechargeOperation operation, RechargeCode? code,
        Func<UserFacingException, Form, Task>? authorizationRequired = null)
    {
        SuspendLayout();
        Text = "充值二维码"; StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(800, 720); MinimumSize = new(480, 460); MaximizeBox = true;
        terminal = operation.State != RechargeState.Waiting;
        if (terminal) code = null;
        Status.Dock = DockStyle.Bottom; Status.Height = 112;
        Status.Text = operation.Description + (code is null ? "\r\n请选择查询支付结果。" :
            (code.ExpiryFromServer ? $"\r\n等待扫码付款；有效至 {code.ExpiresAt.ToLocalTime():HH:mm:ss}。" :
                $"\r\n官方未提供有效期；本窗口最多展示至 {code.ExpiresAt.ToLocalTime():HH:mm:ss}，以手机提示为准。") + "支付后会自动查询，也可手动查询。");
        if (terminal) Status.Text = operation.Description + (operation.State == RechargeState.Paid ? "\r\n付款成功，官方已确认。" : "\r\n充值订单已关闭，请勿付款。");
        Query.Enabled = !terminal;
        Image? picture = null;
        if (code is not null)
        {
            using var stream = new MemoryStream(code.Png);
            using var decoded = Image.FromStream(stream);
            picture = new Bitmap(decoded); Qr.Image = picture;
        }
        var imagePanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new(16), TabStop = false };
        imagePanel.Controls.Add(Qr);
        var close = new Button { Text = "关闭(&C)", AccessibleName = "关闭", AutoSize = true, TabIndex = 2 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, TabIndex = 1, TabStop = false };
        buttons.Controls.AddRange([Maximize, Query, close]);
        Controls.Add(imagePanel); Controls.Add(Status); Controls.Add(buttons);
        CancelButton = close; ActiveControl = Status;
        Maximize.Click += (_, _) => WindowState = FormWindowState.Maximized;
        close.Click += (_, _) => Close();
        Query.Click += async (_, _) => await ReadAsync();
        timer.Tick += async (_, _) =>
        {
            Expire();
            if (!expired && poll && ++ticks % 10 == 0) await ReadAsync();
        };
        Shown += (_, _) => { Expire(); if (code is not null && !expired) timer.Start(); };
        FormClosed += (_, _) => { cancellation.Cancel(); timer.Stop(); timer.Dispose(); picture?.Dispose(); cancellation.Dispose(); };
        ResumeLayout(true);

        void Expire()
        {
            if (code is null || expired || terminal || DateTimeOffset.UtcNow < code.ExpiresAt) return;
            expired = true; Qr.Image = null; timer.Stop();
            Announce(code.ExpiryFromServer ? "二维码已过期，已隐藏。可查询原订单，不会自动重新生成。" :
                "二维码已到本地展示时限，已隐藏。官方有效期未知，可查询原订单，不会自动重新生成。");
        }

        async Task ReadAsync()
        {
            if (querying || terminal || operation.PayNo is null) return;
            querying = true; Query.Enabled = false;
            try
            {
                var state = await source.QueryRechargeAsync(operation, cancellation.Token).WaitAsync(cancellation.Token);
                if (IsDisposed || !Visible) return;
                if (state is RechargeState.Paid or RechargeState.Closed)
                {
                    operation.State = state;
                    terminal = true; timer.Stop(); Qr.Image = null;
                    Announce(state == RechargeState.Paid ? "付款成功，官方已确认。关闭后可按 F5 刷新余额。" : "充值订单已关闭，请勿付款。");
                }
                else if (!expired) Announce("订单尚未完成付款。请勿重复支付；付款后可再次查询。");
            }
            catch (OperationCanceledException) { }
            catch (UserFacingException ex)
            {
                if (!IsDisposed && Visible && !cancellation.IsCancellationRequested)
                {
                    poll = false; Announce(ex.Message + "\r\n自动查询已暂停，可手动查询。");
                    if (ex.RequiresKeyAuthorization && authorizationRequired is not null) await authorizationRequired(ex, this);
                }
            }
            catch (AccountChangedException)
            { if (!IsDisposed && Visible) { poll = false; terminal = true; timer.Stop(); Qr.Image = null; Announce("账户已改变，已隐藏二维码并停止查询。请保留订单号核对。"); } }
            finally { querying = false; if (!IsDisposed) Query.Enabled = !terminal; }
        }
        void Announce(string message)
        {
            var text = operation.Description + "\r\n" + message;
            if (Status.Text == text) return;
            var start = Status.SelectionStart; var length = Status.SelectionLength;
            Status.Text = text; Status.Select(Math.Min(start, text.Length), Math.Min(length, Math.Max(0, text.Length - start)));
            Status.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.ActionCompleted,
                System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, message);
        }
    }
}
