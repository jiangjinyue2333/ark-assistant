using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class RechargeForm : Form
{
    internal ComboBox Amount { get; } = new() { AccessibleName = "充值金额", DropDownStyle = ComboBoxStyle.DropDown, MaxLength = 12, Dock = DockStyle.Fill, TabIndex = 1 };
    internal ComboBox Method { get; } = new() { AccessibleName = "扫码应用", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, TabIndex = 3 };
    internal TextBox ExistingOrder { get; } = new() { AccessibleName = "原订单号", Dock = DockStyle.Fill, MaxLength = 71, TabIndex = 5 };
    internal TextBox Status { get; } = TextViews.ReadOnly("充值信息", 1);
    internal Button Prepare { get; } = new() { Text = "核对账户与金额(&N)", AccessibleName = "核对账户与金额", AutoSize = true, TabIndex = 0 };
    internal Button Generate { get; } = new() { Text = "确认生成二维码(&G)", AccessibleName = "确认生成二维码", AutoSize = true, TabIndex = 1, Enabled = false };
    internal Button Query { get; } = new() { Text = "查询原订单(&Q)", AccessibleName = "查询原订单", AutoSize = true, TabIndex = 2, Enabled = false };
    private readonly CancellationTokenSource cancellation = new();
    private RechargeOperation? operation;
    private RechargeCode? cachedCode;
    private bool running;

    internal RechargeForm(IContentSource source, string scope, Func<UserFacingException, Form, Task>? authorizationRequired = null)
    {
        SuspendLayout();
        Text = "充值"; StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(680, 430); MinimumSize = new(560, 360);
        Amount.Items.AddRange(["20", "50", "100", "200", "500", "1000", "10000"]); Amount.Text = "20";
        Method.Items.AddRange(["微信", "支付宝"]); Method.SelectedIndex = 0;
        var fields = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, TabIndex = 0, TabStop = false, Padding = new(12) };
        fields.ColumnStyles.Add(new(SizeType.AutoSize)); fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        fields.Controls.Add(new Label { Text = "金额，人民币元(&A)", AutoSize = true, TabIndex = 0, TabStop = false }, 0, 0);
        fields.Controls.Add(Amount, 1, 0);
        fields.Controls.Add(new Label { Text = "扫码应用(&M)", AutoSize = true, TabIndex = 2, TabStop = false }, 0, 1);
        fields.Controls.Add(Method, 1, 1);
        fields.Controls.Add(new Label { Text = "原订单号，继续时填写(&R)", AutoSize = true, TabIndex = 4, TabStop = false }, 0, 2);
        fields.Controls.Add(ExistingOrder, 1, 2);
        Status.Text = "新充值：选择金额和扫码应用，先核对再确认。\r\n已有订单未显示二维码：填写原订单号后核对，金额以官方查询为准，不会再创建充值单。";
        var close = new Button { Text = "关闭(&C)", AccessibleName = "关闭", AutoSize = true, TabIndex = 3 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, TabStop = false, TabIndex = 2 };
        buttons.Controls.AddRange([Prepare, Generate, Query, close]);
        Controls.Add(Status); Controls.Add(fields); Controls.Add(buttons);
        CancelButton = close; ActiveControl = Amount;
        close.Click += (_, _) => Close();
        Amount.TextChanged += (_, _) => InvalidatePreparation();
        Method.SelectedIndexChanged += (_, _) => InvalidatePreparation();
        ExistingOrder.TextChanged += (_, _) => InvalidatePreparation();
        Prepare.Click += async (_, _) =>
        {
            if (running || operation?.Submitted == true) return;
            try
            {
                operation = null;
                var payNo = ExistingOrder.Text.Trim();
                var channel = Method.SelectedIndex == 0 ? "WECHAT" : "ALIPAY";
                var draft = payNo.Length == 0 ? RechargeDraft.Parse(Amount.Text, channel) : null;
                SetBusy(true); SetStatus("正在核对充值账户与金额，尚未创建订单。可按 Esc 取消。");
                operation = await (draft is not null ? source.PrepareRechargeAsync(draft, scope, cancellation.Token) :
                    source.PrepareExistingRechargeAsync(payNo, channel, scope, cancellation.Token)).WaitAsync(cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                Amount.Text = operation.Draft.AmountText;
                SetStatus(operation.Description + (operation.PayNo is null
                    ? "\r\n\r\n确认生成二维码后会创建充值订单；扫码并在手机确认才会付款。"
                    : "\r\n\r\n确认后只为上述待付款原订单请求二维码，不会创建新充值单。"));
            }
            catch (UserFacingException ex) { await HandleFailureAsync(ex); }
            catch (AccountChangedException) { SetStatus("账户已改变，请关闭后重新加载账户。"); }
            catch (OperationCanceledException) { operation = null; SetStatus("已取消核对，请关闭此窗口。"); }
            finally { SetBusy(false); }
        };
        Generate.Click += async (_, _) =>
        {
            if (running || operation is null || operation.Submitted) return;
            SetBusy(true); SetStatus("正在生成充值二维码。取消等待不会撤销已创建的订单。");
            try
            {
                var code = await source.CreateRechargeAsync(operation, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                cachedCode = code;
                SetStatus(operation.Description + "\r\n二维码已生成，请查询原订单，勿重复下单。");
                using var qr = new RechargeQrForm(source, operation, code, authorizationRequired);
                qr.ShowDialog(this);
            }
            catch (UserFacingException ex) { await HandleFailureAsync(ex); }
            catch (AccountChangedException) { SetStatus("账户已改变，已停止。请核对原订单。"); }
            catch (OperationCanceledException) { SetStatus("已取消等待，请核对原订单；不会自动重新生成。"); }
            finally { SetBusy(false); }
        };
        Query.Click += (_, _) =>
        {
            if (operation?.PayNo is null || running) return;
            using var qr = new RechargeQrForm(source, operation, cachedCode, authorizationRequired); qr.ShowDialog(this);
        };
        FormClosing += (_, e) => { if (running) { cancellation.Cancel(); e.Cancel = true; } };
        FormClosed += (_, _) => cancellation.Dispose();
        ResumeLayout(true);

        async Task HandleFailureAsync(UserFacingException error)
        {
            SetStatus(error.Message);
            if (error.RequiresKeyAuthorization && !cancellation.IsCancellationRequested && authorizationRequired is not null)
                await authorizationRequired(error, this);
        }
    }

    private void InvalidatePreparation()
    { if (!running && operation?.Submitted != true) { operation = null; Generate.Enabled = false; } }
    private void SetBusy(bool value)
    {
        running = value;
        var editable = !value && operation?.Submitted != true && !cancellation.IsCancellationRequested;
        Amount.Enabled = Method.Enabled = ExistingOrder.Enabled = Prepare.Enabled = editable;
        Generate.Enabled = editable && operation is not null;
        Query.Enabled = !value && operation?.PayNo is not null;
    }
    private void SetStatus(string text)
    {
        Status.Text = text; Status.Select(0, 0);
        Status.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.ActionCompleted,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, text);
    }
}
