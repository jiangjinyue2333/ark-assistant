using ArkAssistant.Features;
using ArkAssistant.Infrastructure;

namespace ArkAssistant.UI;

internal sealed partial class MainForm
{
    private async Task ChangeSpeechKeyAsync(ContentRecord row, bool editing)
    {
        if (CurrentPage != PageId.Keys || Selected != row || row.SpeechKey is null || CurrentScope.Length == 0 || authenticationRunning || keyRequestRunning) return;
        var requestGeneration = generation;
        var revision = selectionRevision;
        var scope = CurrentScope;
        var action = editing ? "编辑" : "删除";
        keyRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        try
        {
            var operation = await PreparationForm.RunAsync(this, "准备" + action + "语音密钥",
                $"名称：{row.Name}\r\n正在核对账户、项目和所选语音密钥，尚未{action}。按 Esc 取消。",
                token => source.PrepareSpeechKeyChangeAsync(row, scope, token), lifetime.Token);
            if (!Current()) return;
            SpeechKeyEditDraft? draft = null;
            if (editing)
            {
                using var input = new SpeechKeyEditForm(operation);
                if (input.ShowDialog(this) != DialogResult.OK || input.Draft is null || !Current())
                { if (Current()) Status.Announce("已取消编辑语音密钥。"); return; }
                draft = input.Draft;
            }
            var description = operation.Description + (draft is null
                ? "\r\n\r\n将从云端删除这把语音密钥，无法恢复。使用它的应用将失去访问能力。"
                : $"\r\n新名称：{draft.Name}\r\n新状态：{(draft.Disabled ? "停用" : "启用")}\r\n\r\n停用后，使用这把密钥的应用将无法调用语音服务。");
            using var confirm = new ConfirmationForm("确认" + action + "语音密钥", description, async token =>
            {
                if (!Current()) throw new UserFacingException("所选语音密钥已改变，请刷新后重新操作。");
                if (draft is null) await source.DeleteSpeechKeyAsync(operation, token);
                else await source.EditSpeechKeyAsync(operation, draft, token);
                return "已" + action + "并回读确认。关闭后刷新列表。";
            }, OfferKeyAuthorizationAsync);
            confirm.ShowDialog(this);
            if (Current() && confirm.Succeeded) await RefreshAsync();
            else if (Current()) Status.Announce(confirm.Outcome ?? "已取消" + action + "语音密钥。");
        }
        catch (UserFacingException ex) { if (Current()) await OfferKeyAuthorizationAsync(ex); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，请重新查询。"); } }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消" + action + "准备。"); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { if (Current()) Status.Announce("语音密钥数据无法核对，请刷新后检查。"); }
        finally
        {
            keyRequestRunning = false;
            if (!IsDisposed && requestGeneration == generation && CurrentPage == PageId.Keys && CurrentScope == scope && !Content.Focused) Content.Focus();
        }
        bool Current() => !IsDisposed && requestGeneration == generation && revision == selectionRevision && CurrentPage == PageId.Keys && CurrentScope == scope && Selected == row;
    }

    internal async Task CreateSpeechKeyAsync()
    {
        if (CurrentPage != PageId.Keys || CurrentScope.Length == 0 || authenticationRunning || keyRequestRunning) return;
        var requestGeneration = generation;
        var scope = CurrentScope;
        keyRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        try
        {
            if (getSettings().KeyProfile.Length == 0)
                throw new UserFacingException("请先完成密钥管理授权。", requiresKeyAuthorization: true);
            var project = scope.Split('|').Last();
            SpeechKeyDraft? draft = null;
            using var input = new InputForm("新建豆包语音密钥",
                [new("名称(&N)", "名称", "音频1.0"), new("项目(&P)", "项目", project == "账号全部资源" ? "default" : project)], values =>
                {
                    var candidate = new SpeechKeyDraft(values[0].Trim(), values[1].Trim());
                    candidate.Validate(); draft = candidate;
                });
            input.Submit.Text = "继续(&S)"; input.Submit.AccessibleName = "继续";
            input.Inputs[1].ReadOnly = project != "账号全部资源";
            if (input.ShowDialog(this) != DialogResult.OK || draft is null || !Current()) return;
            var operation = await PreparationForm.RunAsync(this, "准备语音密钥", "正在核对账户和项目。按 Esc 取消。",
                token => source.PrepareCreateSpeechKeyAsync(draft, scope, token), lifetime.Token);
            if (!Current()) return;
            string? value = null;
            using var confirm = new ConfirmationForm("确认新建豆包语音密钥", operation.Description, async token =>
            {
                value = await source.CreateSpeechKeyAsync(operation, token);
                return "已创建。关闭后查看密钥。";
            }, OfferKeyAuthorizationAsync);
            confirm.ShowDialog(this);
            if (Current() && confirm.Succeeded && value is not null)
            {
                using var detail = SpeechKeyDetails(value);
                detail.ShowDialog(this);
                if (Current())
                {
                    Status.Announce("语音密钥已创建，正在刷新列表。");
                    await RefreshAsync();
                }
            }
            else if (Current() && confirm.Outcome is { } outcome) Status.Announce(outcome);
        }
        catch (UserFacingException ex) { if (Current()) await OfferKeyAuthorizationAsync(ex); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，请重新查询。"); } }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消。"); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { if (Current()) Status.Announce("语音密钥数据无法核对，请刷新后检查。"); }
        finally
        {
            keyRequestRunning = false;
            if (Current() && !Content.Focused) Content.Focus();
        }
        bool Current() => !IsDisposed && requestGeneration == generation && CurrentPage == PageId.Keys && CurrentScope == scope;
    }

    internal static DetailForm SpeechKeyDetails(string value)
    {
        var detail = new DetailForm("豆包语音密钥", value);
        detail.ReadingText.AccessibleName = "密钥";
        var copy = new Button { Text = "复制密钥(&C)", AccessibleName = "复制密钥", AutoSize = true, Dock = DockStyle.Bottom, TabIndex = 1 };
        copy.Click += (_, _) => TextViews.Copy(detail.ReadingText.Text, detail);
        detail.Controls.Add(copy);
        return detail;
    }
}
