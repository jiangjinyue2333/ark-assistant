using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed partial class MainForm
{
    private bool keyAuthorizationPromptRunning;
    internal Func<Form, string, DialogResult> ConfirmKeyAuthorization = (owner, message) =>
        MessageBox.Show(owner, message + "\r\n\r\n是否前往密钥管理授权？\r\n授权完成后请重新发起当前操作；已有订单请查询原订单。",
            "需要密钥管理授权", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

    private async Task OfferKeyAuthorizationAsync(UserFacingException error, Form? owner = null)
    {
        if (IsDisposed) return;
        Status.Announce(error.Message);
        owner ??= this;
        if (!error.RequiresKeyAuthorization || owner.IsDisposed || authenticationRunning || keyAuthorizationPromptRunning || CurrentScope.Length == 0) return;
        var requestGeneration = generation;
        keyAuthorizationPromptRunning = true;
        try
        {
            if (ConfirmKeyAuthorization(owner, error.Message) != DialogResult.Yes || IsDisposed || owner.IsDisposed || requestGeneration != generation) return;
            await AuthorizeKeysAsync(owner);
            if (!IsDisposed && requestGeneration == generation)
                Status.Announce("刚才的操作未完成：" + error.Message + "\r\n" + Status.Text);
        }
        finally { keyAuthorizationPromptRunning = false; }
    }

    internal Task AuthorizeKeysAsync() => keyRequestRunning || keyAuthorizationPromptRunning ? Task.CompletedTask : AuthorizeKeysAsync(this);

    private async Task AuthorizeKeysAsync(Form owner)
    {
        if (authenticationRunning || CurrentScope.Length == 0) return;
        var requestGeneration = generation;
        var returnFocus = owner.ActiveControl;
        authenticationRunning = true;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        using var dialog = new DeviceCodeForm("", cancellation.Cancel);
        Task authorization = Task.CompletedTask;
        // Start inside the modal loop; a progress callback must never own a nested modal loop.
        dialog.Shown += (_, _) => authorization = AuthorizeAsync();
        dialog.ShowDialog(owner);
        await authorization;
        if (!IsDisposed && !owner.IsDisposed && requestGeneration == generation)
        {
            if (Form.ActiveForm != owner) owner.Activate();
            if (returnFocus is { CanFocus: true, Focused: false }) returnFocus.Focus();
        }

        async Task AuthorizeAsync()
        {
            var outcome = "已取消授权等待。";
            Status.Announce("正在获取密钥管理设备码，可在授权窗口取消等待。");
            try
            {
                var updated = await source.AuthorizeKeysAsync(CurrentScope, cancellation.Token, new Progress<string>(code =>
                {
                    if (IsDisposed || requestGeneration != generation || !authenticationRunning || cancellation.IsCancellationRequested || dialog.IsDisposed || !dialog.Visible) return;
                    dialog.SetCode(code);
                }));
                cancellation.Token.ThrowIfCancellationRequested();
                if (IsDisposed || requestGeneration != generation) return;
                settingsStore.Save(updated); setSettings(updated);
                outcome = "密钥管理授权完成，已核对账户。关闭后可重新发起刚才的操作；已有充值订单请查询原订单。";
            }
            catch (UserFacingException ex) { outcome = ex.Message; }
            catch (AccountChangedException) { outcome = "账户已改变，未启用密钥管理。"; if (!IsDisposed && requestGeneration == generation) ClearContext(); }
            catch (OperationCanceledException) { }
            finally
            {
                authenticationRunning = false;
                if (!IsDisposed && requestGeneration == generation) Status.Announce(outcome);
                if (!dialog.IsDisposed && dialog.Visible) dialog.Complete(outcome);
            }
        }
    }

    internal async Task CreateKeyAsync()
    {
        if (CurrentPage != PageId.Keys || CurrentScope.Length == 0 || authenticationRunning || keyRequestRunning) return;
        var requestGeneration = generation;
        var scope = CurrentScope;
        keyRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        try
        {
            if (getSettings().KeyProfile.Length == 0)
                throw new UserFacingException("新建密钥需要密钥管理授权。", requiresKeyAuthorization: true);
            var project = scope.Split('|').Last();
            using var input = new KeyCreationForm(project == "账号全部资源" ? "default" : project, source, scope, lifetime.Token);
            var result = input.ShowDialog(this);
            if (input.ContextChanged) throw new AccountChangedException();
            if (!Current()) return;
            if (result != DialogResult.OK || input.Draft is not { } draft) { Status.Announce("已取消新建密钥。"); return; }
            var operation = await PreparationForm.RunAsync(this, "准备新建密钥",
                $"名称：{draft.Name}\r\n正在核对身份与权限预览，尚未创建。按 Esc 取消。",
                token => source.PrepareCreateKeyAsync(draft, scope, token), lifetime.Token);
            if (!Current()) return;
            using var confirm = new ConfirmationForm("确认新建密钥", operation.Description, async token =>
            {
                var created = await source.CreateKeyAsync(operation, token);
                return $"已创建并回读确认：{created.Name}。\r\nID：{created.CloudKey!.Id}";
            }, OfferKeyAuthorizationAsync);
            confirm.ShowDialog(this);
            if (Current() && !Content.Focused) Content.Focus();
            if (confirm.Succeeded && Current())
            {
                Status.Announce("创建已确认，正在刷新密钥列表。");
                await RefreshAsync();
            }
            else if (confirm.Outcome is { Length: > 0 } outcome && Current()) Status.Announce(outcome);
            else if (Current()) Status.Announce("已关闭新建确认，未执行创建。");
        }
        catch (UserFacingException ex) { if (Current()) await OfferKeyAuthorizationAsync(ex); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，未继续创建密钥。"); } }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消新建准备，未创建密钥。"); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { if (Current()) Status.Announce("密钥或模型数据不完整，未继续创建；请刷新核对。"); }
        finally { keyRequestRunning = false; }
        bool Current() => !IsDisposed && requestGeneration == generation && CurrentPage == PageId.Keys && CurrentScope == scope;
    }

    internal async Task DeleteKeyAsync(ContentRecord row)
    {
        if (row.SpeechKey is not null) { await ChangeSpeechKeyAsync(row, editing: false); return; }
        if (CurrentPage != PageId.Keys || Selected != row || row.CloudKey is null && row.SecretId is null || authenticationRunning || keyRequestRunning) return;
        var requestGeneration = generation;
        var revision = selectionRevision;
        keyRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        try
        {
            if (row.SecretId is { } localId)
            {
                var scope = CurrentScope;
                var present = secrets.List(scope).SingleOrDefault(r => r.SecretId == localId);
                if (present?.Name != row.Name) throw new UserFacingException("本地密钥记录已改变，请刷新后再删除。");
                using var localConfirm = new ConfirmationForm("确认删除本地密钥",
                    $"名称：{row.Name}\r\n本地标识：{localId}\r\n\r\n只删除本机保存的完整值，不会撤销云端密钥。需要时可重新导入。", _ =>
                    {
                        if (IsDisposed || requestGeneration != generation || CurrentScope != scope || revision != selectionRevision || Selected != row) throw new AccountChangedException();
                        secrets.Delete(localId, scope);
                        return Task.FromResult("本地密钥已删除。关闭后按 F5 刷新密钥列表。");
                    });
                localConfirm.ShowDialog(this);
                Status.Announce("已关闭删除确认，可按 F5 刷新密钥列表。");
                return;
            }
            Status.Announce("正在核对所选密钥；尚未删除。");
            var scopeForDeletion = CurrentScope;
            var operation = await PreparationForm.RunAsync(this, "准备删除密钥",
                $"名称：{row.Name}\r\n正在核对所选密钥。完成后显示删除确认，尚未删除。\r\n可按 Esc 取消。",
                token => source.PrepareDeleteKeyAsync(row, scopeForDeletion, token), lifetime.Token);
            if (!Current()) return;
            using var confirm = new ConfirmationForm("确认删除密钥", operation.Description, async token =>
            {
                await source.DeleteKeyAsync(operation, token);
                return "已删除并回读确认该密钥消失。关闭后按 F5 刷新密钥列表。";
            }, OfferKeyAuthorizationAsync);
            confirm.ShowDialog(this);
            Status.Announce("已关闭删除确认，可按 F5 刷新密钥列表。");
        }
        catch (UserFacingException ex) { if (Current()) await OfferKeyAuthorizationAsync(ex); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，未继续删除密钥。"); } }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消删除准备，未删除密钥。"); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { if (Current()) Status.Announce("密钥数据不完整，未继续删除；请刷新核对。"); }
        finally { keyRequestRunning = false; }
        bool Current() => !IsDisposed && requestGeneration == generation && revision == selectionRevision && CurrentPage == PageId.Keys && Selected == row && Content.Focused;
    }

    internal async Task EditKeyAsync(ContentRecord row)
    {
        if (row.SpeechKey is not null) { await ChangeSpeechKeyAsync(row, editing: true); return; }
        if (CurrentPage != PageId.Keys || Selected != row || row.CloudKey is null || authenticationRunning || keyRequestRunning) return;
        var requestGeneration = generation;
        var revision = selectionRevision;
        var scope = CurrentScope;
        keyRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        try
        {
            Status.Announce("正在核对密钥权限和模型目录；尚未修改。");
            var (operation, models) = await PreparationForm.RunAsync(this, "准备编辑密钥",
                $"名称：{row.Name}\r\n正在读取密钥权限和模型目录，完成后打开编辑窗口。\r\n可按 Esc 取消。",
                async token =>
                {
                    var permissions = source.PrepareEditKeyAsync(row, scope, token);
                    var catalog = KeyCreationForm.LoadResourcesAsync(source, PageId.Catalog, scope, row.CloudKey.Project, token);
                    await Task.WhenAll(permissions, catalog);
                    return (await permissions, await catalog);
                }, lifetime.Token);
            if (!Current()) return;
            using var input = new KeyCreationForm(row.CloudKey.Project, source, scope, lifetime.Token, operation.InitialDraft, models);
            var result = input.ShowDialog(this);
            if (input.ContextChanged) throw new AccountChangedException();
            if (!Current()) return;
            if (result != DialogResult.OK || input.Draft is not { } draft) { Status.Announce("已取消编辑密钥。"); return; }
            _ = operation.Payload(draft);
            using var confirm = new ConfirmationForm("确认编辑密钥", operation.Description(draft), async token =>
            {
                await source.EditKeyAsync(operation, draft, token);
                return "已编辑并回读确认名称与权限。关闭后按 F5 刷新密钥列表。";
            }, OfferKeyAuthorizationAsync);
            confirm.ShowDialog(this);
            Status.Announce("已关闭编辑确认，可按 F5 刷新密钥列表。");
        }
        catch (UserFacingException ex) { if (Current()) await OfferKeyAuthorizationAsync(ex); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，未继续编辑密钥。"); } }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消编辑准备，未修改密钥。"); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { if (Current()) Status.Announce("密钥数据不完整，未继续编辑；请刷新核对。"); }
        finally { keyRequestRunning = false; }
        bool Current() => !IsDisposed && requestGeneration == generation && revision == selectionRevision && CurrentPage == PageId.Keys && CurrentScope == scope && Selected == row && Content.Focused;
    }
}
