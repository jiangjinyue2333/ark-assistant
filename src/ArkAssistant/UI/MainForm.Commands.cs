using System.Diagnostics;
using System.Globalization;
using ArkAssistant.Features;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.UI;

internal sealed partial class MainForm
{
    private bool authenticationRunning;
    private bool? loggedIn;
    private bool modelRequestRunning;
    private bool keyRequestRunning;

    private static MenuEntry Command(string text, Action action, bool enabled = true) => new(text, action, enabled);

    internal IReadOnlyList<MenuEntry> MainEntries()
    {
        return [
            new("应用(&A)", Children: () => [
                LoginCommand(),
                Command("取消当前请求(&C)", CancelRequests),
                Command("本地设置(&S)", EditSettings), Command("退出应用(&Q)", Close)]),
            new("导航(&N)", Children: () => Categories.Select(category => Command($"{category.Name}(&{category.Key})", () => _ = NavigateAsync(category.Page))).ToArray()),
            new("操作(&O)", Children: RecordEntries),
            new("帮助(&H)", Children: () => [
                Command("键盘说明(&K)", () => ShowHelp("键盘说明", "Tab / Shift+Tab：切换导航、内容和摘要。\r\n方向键：浏览列表。\r\nEnter：打开选中项。\r\nF5：刷新。\r\nEsc / Backspace：返回。\r\nAlt / F10：打开菜单。\r\nShift+F10：打开选中项菜单。\r\n密钥列表中 Ctrl+C 复制密钥，Delete 删除选中密钥。\r\n说明窗口按 Esc 关闭。")),
                Command("阅读当前状态(&T)", () => { using var d = new DetailForm("当前状态", Status.Text); d.ShowDialog(this); }),
                Command("关于(&A)", ShowAbout)])];
    }

    private MenuEntry LoginCommand()
    {
        var state = loggedIn;
        return Command(state switch { true => "退出登录(&X)", false => "官方登录(&L)", null => "检查登录状态(&L)" },
            () => { if (state.HasValue) _ = AuthenticateAsync(state.Value); else _ = CheckLoginStateAsync(); }, !authenticationRunning);
    }

    internal IReadOnlyList<MenuEntry> RecordEntries()
    {
        var items = new List<MenuEntry>();
        items.Add(Command("打开(&O)", () => _ = OpenSelectedAsync(), Selected is not null));
        items.Add(Command("刷新(&R)", () => _ = RefreshAsync(), CurrentPage.HasValue));
        items.Add(Command("加载更多(&L)", () => _ = RefreshAsync(true), CurrentPage.HasValue && State(CurrentPage.Value).HasMore));
        if (CurrentPage == PageId.Keys)
        {
            var canManage = CurrentScope.Length > 0 && !keyRequestRunning && !authenticationRunning;
            items.Add(Command("新建方舟密钥(&N)", () => _ = CreateKeyAsync(), canManage));
            items.Add(Command("新建豆包语音密钥(&B)", () => _ = CreateSpeechKeyAsync(), canManage));
            items.Add(Command("导入已有密钥(&I)", ImportKey, CurrentScope.Length > 0));
            var selected = Selected;
            var canRead = !keyRequestRunning && !authenticationRunning && (selected?.SecretId is not null || selected?.CloudKey is not null || selected?.SpeechKey is not null);
            void Reveal(bool copy)
            {
                if (CurrentPage == PageId.Keys && selected is not null && Selected?.Id == selected.Id &&
                    Selected.CloudKey == selected.CloudKey && Selected.SecretId == selected.SecretId && Selected.SpeechKey == selected.SpeechKey) _ = RevealKeyAsync(copy);
                else Status.Announce("所选密钥已改变，请重新打开记录菜单。");
            }
            items.Add(Command("查看完整值(&V)", () => Reveal(false), canRead));
            items.Add(Command("复制密钥(&C)", () => Reveal(true), canRead));
            items.Add(Command("编辑密钥(&E)", () =>
            {
                if (selected is not null && ReferenceEquals(Selected, selected)) _ = EditKeyAsync(selected);
                else Status.Announce("所选密钥已改变，请重新打开记录菜单。");
            }, canManage && (selected?.CloudKey is not null || selected?.SpeechKey is not null)));
            items.Add(Command("删除密钥(&D)", () =>
            {
                if (selected is not null && ReferenceEquals(Selected, selected)) _ = DeleteKeyAsync(selected);
                else Status.Announce("所选密钥已改变，请重新打开记录菜单。");
            }, canManage && (selected?.CloudKey is not null || selected?.SecretId is not null || selected?.SpeechKey is not null)));
            items.Add(Command("授权密钥管理(&K)", () => _ = AuthorizeKeysAsync(), canManage));
        }
        if (CurrentPage == PageId.Account)
            items.Add(Command("使用此账户配置(&S)", SwitchProfile, Selected?.Profile is not null));
        if (CurrentPage == PageId.Catalog)
        {
            items.Add(Command("查询开通状态与价格(&Q)", () => _ = RefreshModelAsync(), Selected is not null && !authenticationRunning && !modelRequestRunning));
            items.Add(Command(SpeechService.IsModel(Selected) ? "开通音频服务(&A)" : "开通基础服务(&A)", () => _ = ActivateModelAsync(), Selected is not null && (Selected.State != "已开通" || SpeechService.IsModel(Selected)) && !authenticationRunning && !modelRequestRunning));
            items.Add(Command("创建推理接入点(&D)", () => _ = DeployModelAsync(), Selected is not null && !SpeechService.IsModel(Selected) && !modelRequestRunning));
        }
        if (CurrentPage is PageId.AudioModels or PageId.Catalog)
            items.Add(Command("生成音频(&G)", () => _ = GenerateAudioAsync(), AudioGeneration.CanSelect(Selected) && !modelRequestRunning));
        if (CurrentPage is PageId.Fees or PageId.Balance or PageId.FreeQuota or PageId.Bills)
        {
            items.Add(Command("选择账期(&M)", EditSettings));
            items.Add(Command("充值(&P)", Recharge, CurrentScope.Length > 0 && !rechargeRunning && !authenticationRunning));
        }
        if (CurrentPage is PageId.Fees or PageId.Balance or PageId.FreeQuota or PageId.Bills or PageId.Models or PageId.Catalog)
            items.Add(Command("安心用(&U)", () => _ = ManageSafeModeAsync(), CurrentScope.Length > 0 && !safeModeRequestRunning && !authenticationRunning));
        items.Add(new("其他(&T)", Children: () => [
            Command("本地设置(&S)", EditSettings),
            Command("检查工具版本(&V)", () => _ = CheckVersionAsync()),
            Command("官方工具下载与升级(&D)", () => OpenOfficial("https://github.com/volcengine/ark-cli/releases"))]));
        return items;
    }

    private void ShowHelp(string title, string text)
    {
        using var detail = new DetailForm(title, text);
        detail.ShowDialog(this);
    }

    private void ShowAbout()
    {
        const string repository = "https://github.com/jiangjinyue2333/ark-assistant";
        using var detail = new DetailForm("关于方舟助手", $"方舟助手 0.7.1\r\nWindows x64\r\n许可证：GPL-3.0\r\n项目仓库：{repository}");
        detail.SuspendLayout();
        var link = new LinkLabel
        {
            Text = "打开项目仓库(&R)", AccessibleName = "项目仓库", AutoSize = true,
            Dock = DockStyle.Bottom, Padding = new(8), TabIndex = 1, TabStop = true
        };
        link.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(repository) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception)
            { MessageBox.Show(detail, "无法打开默认浏览器，可复制上方仓库地址。", "打开仓库", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        };
        detail.Controls.Add(link);
        detail.ResumeLayout(true);
        detail.ShowDialog(this);
    }

    private void OpenOfficial(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); Status.Announce("已交接官方页面，请在浏览器完成后返回；使用 F5 明确刷新。"); }
        catch (System.ComponentModel.Win32Exception) { Status.Announce("无法打开默认浏览器。"); }
    }

    private void CancelRequests()
    {
        generation++;
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        pending.Clear();
        Status.Announce("已请求取消；未自动重试任何操作。");
    }

    private void ClearContext()
    {
        CancelRequests();
        pages.Clear();
        parents.Clear();
        CurrentScope = "";
        loggedIn = null;
        if (CurrentPage.HasValue) Render(State(CurrentPage.Value));
    }

    private void EditSettings()
    {
        var settings = getSettings();
        using var form = new InputForm("本地设置", [
            new("Ark CLI 路径(&T)", "Ark CLI 路径", settings.ArkPath),
            new("账户配置名称，留空使用默认(&P)", "账户配置", settings.Profile),
            new("账期，如 2026-12 或 202612；留空自动使用本月(&M)", "账期", settings.BillingMonth)], values =>
        {
            if (string.IsNullOrWhiteSpace(values[0])) throw new FieldException(0, "请选择官方 Ark CLI 可执行文件。");
            string executable;
            try { executable = Path.GetFullPath(values[0], AppContext.BaseDirectory); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { throw new FieldException(0, "工具路径无效。"); }
            if (!File.Exists(executable) || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new FieldException(0, "该路径不是现有的 exe 文件。");
            var billingMonth = values[2].Trim();
            if (billingMonth.Length > 0)
            {
                if (!DateTime.TryParseExact(billingMonth, ["yyyy-MM", "yyyyMM"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ||
                    month > new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1) || month < DateTime.Today.AddMonths(-24).AddDays(1 - DateTime.Today.Day))
                    throw new FieldException(2, "请输入最近 24 个月内的账期，例如 2026-12 或 202612；留空自动使用本月。");
                billingMonth = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            }
            var updated = settings with { ArkPath = values[0], Profile = values[1].Trim(), BillingMonth = billingMonth };
            settingsStore.Save(updated);
            setSettings(updated);
        });
        if (form.ShowDialog(this) == DialogResult.OK) { ClearContext(); Status.Announce("本地设置已保存。"); _ = CheckLoginStateAsync(); }
    }

    private void SwitchProfile()
    {
        if (Selected?.Profile is not { } profile) return;
        try
        {
            var updated = getSettings() with { Profile = profile };
            settingsStore.Save(updated);
            setSettings(updated);
            ClearContext();
            _ = NavigateAsync(PageId.Account);
        }
        catch (UserFacingException ex) { Status.Announce(ex.Message); }
    }

    private void ImportKey()
    {
        if (CurrentPage != PageId.Keys || CurrentScope.Length == 0) return;
        var scope = CurrentScope;
        using var form = new InputForm("导入已有密钥", [new("本地名称(&N)", "本地名称"), new("所属项目(&P)", "所属项目"), new("完整值(&V)", "完整值", Secret: true)], values =>
        {
            if (string.IsNullOrWhiteSpace(values[0]) || values[0].Length > 100) throw new FieldException(0, "请输入不超过 100 字的本地名称。");
            if (values[2].Length < 16 || values[2].Any(char.IsWhiteSpace) || values[2].Contains('*')) throw new FieldException(2, "请输入完整密钥，不能使用掩码。");
            secrets.Import(values[0], values[1], scope, values[2]);
        });
        if (form.ShowDialog(this) == DialogResult.OK) _ = RefreshAsync();
    }

    private async Task RevealKeyAsync(bool copy)
    {
        if (await ReadSelectedKeyAsync() is not { } value) return;
        if (copy) { if (TextViews.Copy(value, this)) Status.Announce("已复制选中密钥的完整值。剪贴板由用户管理。"); }
        else { using var detail = new DetailForm("完整密钥", value); detail.ShowDialog(this); }
    }

    internal async Task<string?> ReadSelectedKeyAsync()
    {
        if (CurrentPage != PageId.Keys || Selected is not { } row || keyRequestRunning || authenticationRunning) return null;
        var requestGeneration = generation;
        var revision = selectionRevision;
        var scope = CurrentScope;
        var snapshot = State(PageId.Keys).Items;
        keyRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        bool Current() => !IsDisposed && requestGeneration == generation && revision == selectionRevision &&
            CurrentPage == PageId.Keys && CurrentScope == scope && ReferenceEquals(snapshot, State(PageId.Keys).Items) &&
            ReferenceEquals(Selected, row) && Content.Focused;
        try
        {
            string value;
            if (row.SecretId is { } id) value = secrets.Get(id, scope);
            else if (row.CloudKey is { } key)
            {
                Status.Announce("正在核对所选密钥并读取完整值。");
                value = await source.ReadCloudKeyAsync(key, scope, lifetime.Token);
            }
            else if (row.SpeechKey is { } speechKey)
            {
                Status.Announce("正在核对所选密钥并读取完整值。");
                value = await source.ReadSpeechKeyAsync(speechKey, scope, lifetime.Token);
            }
            else throw new UserFacingException("这条记录未取得完整值。");
            if (!Current()) return null;
            Status.Announce("所选密钥的完整值已核对。");
            return value;
        }
        catch (UserFacingException ex) { if (Current()) await OfferKeyAuthorizationAsync(ex); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        { if (Current()) Status.Announce("密钥返回数据无效，未显示或复制完整值。"); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，未显示或复制密钥。"); } }
        catch (OperationCanceledException) { }
        finally
        {
            keyRequestRunning = false;
            if (!IsDisposed && requestGeneration == generation && Status.Text == "正在核对所选密钥并读取完整值。")
                Status.Announce("已放弃本次完整值读取。");
        }
        return null;
    }

    private async Task CheckVersionAsync()
    {
        try { Status.Announce(await client.VersionAsync(getSettings(), lifetime.Token)); }
        catch (UserFacingException ex) { Status.Announce(ex.Message); }
        catch (OperationCanceledException) { }
    }

    internal async Task RefreshModelAsync()
    {
        if (CurrentPage != PageId.Catalog || Selected is not { } model || authenticationRunning || modelRequestRunning) return;
        var requestGeneration = generation;
        var state = State(PageId.Catalog);
        var snapshot = state.Items;
        var scope = CurrentScope;
        modelRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        Status.Announce("正在查询所选模型的开通状态与价格。");
        try
        {
            var target = SelectSpeechProject(model, scope);
            if (target is null || !Current()) return;
            var updated = await PreparationForm.RunAsync(this, "查询模型状态与价格",
                $"模型：{model.Name}\r\n正在查询开通状态与价格。按 Esc 取消。",
                token => source.GetModelAsync(target, scope, token), lifetime.Token);
            if (!Current()) return;
            RememberPosition();
            state.Items = state.Items.Select(r => r.Id == model.Id ? updated : r).ToArray();
            Render(state);
            Status.Announce("模型状态与价格已更新。");
            if (Selected?.Id == model.Id) ShowHelp("模型开通状态与价格", updated.Details);
        }
        catch (AccountChangedException)
        {
            if (!IsDisposed && requestGeneration == generation)
            {
                ClearContext();
                Status.Announce("账户上下文改变，已清除旧数据，请重新进入分类。");
                ShowHelp("查询模型失败", Status.Text);
            }
        }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消模型状态与价格查询。"); }
        catch (Exception ex) when (ex is UserFacingException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            if (Current() && Selected?.Id == model.Id)
            {
                Status.Announce(ex is UserFacingException ? ex.Message : "模型返回数据无效，已保留原记录。");
                if (ex is UserFacingException { RequiresKeyAuthorization: true } authorization) await OfferKeyAuthorizationAsync(authorization);
                else ShowHelp("查询模型失败", Status.Text);
            }
        }
        finally { modelRequestRunning = false; }
        bool Current() => !IsDisposed && requestGeneration == generation && CurrentPage == PageId.Catalog &&
            CurrentScope == scope && ReferenceEquals(snapshot, state.Items);
    }

    internal async Task ActivateModelAsync()
    {
        if (CurrentPage != PageId.Catalog || Selected is not { } model || authenticationRunning || modelRequestRunning) return;
        var requestGeneration = generation;
        var scope = CurrentScope;
        var revision = selectionRevision;
        var snapshot = State(PageId.Catalog).Items;
        modelRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        Status.Announce("正在核对模型并准备官方开通预览；尚未提交开通。");
        try
        {
            var target = SelectSpeechProject(model, scope);
            if (target is null || !Current()) return;
            var title = SpeechService.IsModel(model) ? "开通音频服务" : "开通模型基础服务";
            var activation = await PreparationForm.RunAsync(this, "准备" + title,
                $"模型：{model.Name}\r\n正在核对状态并准备开通预览，尚未提交开通。完成后显示确认窗口。\r\n按 Esc 取消。",
                token => source.PrepareActivationAsync(target, scope, token), lifetime.Token);
            if (!Current()) return;
            using var dialog = new ConfirmationForm(title, activation.Description, async token =>
            {
                var verified = await source.ActivateAsync(activation, token);
                return "开通成功，已回读确认状态为可用。关闭后可查询状态与价格。" + (SpeechService.IsModel(verified) ? "\r\n\r\n" + verified.Details : "");
            }, (error, owner) => OfferKeyAuthorizationAsync(error, owner));
            dialog.ShowDialog(this);
        }
        catch (Exception ex) when (ex is UserFacingException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            if (Current())
            {
                Status.Announce((ex is UserFacingException ? ex.Message : "模型返回数据无效，请刷新核对。") + "\r\n尚未提交开通。");
                if (ex is UserFacingException { RequiresKeyAuthorization: true } authorization) await OfferKeyAuthorizationAsync(authorization);
                else ShowHelp("开通模型失败", Status.Text);
            }
        }
        catch (AccountChangedException)
        {
            if (!IsDisposed && requestGeneration == generation)
            {
                ClearContext();
                Status.Announce("账户发生变化，尚未提交开通。请重新进入分类。");
                ShowHelp("开通模型失败", Status.Text);
            }
        }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消开通准备，尚未提交开通。"); }
        finally { modelRequestRunning = false; }
        bool Current() => !IsDisposed && requestGeneration == generation && CurrentPage == PageId.Catalog &&
            CurrentScope == scope && revision == selectionRevision && ReferenceEquals(Selected, model) &&
            ReferenceEquals(snapshot, State(PageId.Catalog).Items);
    }

    private ContentRecord? SelectSpeechProject(ContentRecord model, string scope)
    {
        if (!SpeechService.IsModel(model)) return model;
        var current = scope.Split('|').Last();
        if (current != "账号全部资源") return model with { ServiceProject = current };
        var project = model.ServiceProject ?? "default";
        using var input = new InputForm("音频生成1.0 所属项目",
            [new("豆包语音项目名称(&P)", "项目名称", project)], values =>
            {
                KeyDraft.ValidateProject(values[0].Trim());
                project = values[0].Trim();
            });
        input.Submit.Text = "继续(&S)";
        input.Submit.AccessibleName = "继续";
        if (input.ShowDialog(this) != DialogResult.OK) { Status.Announce("已取消，尚未查询或开通服务。"); return null; }
        return model with { ServiceProject = project };
    }

    private async Task DeployModelAsync()
    {
        if (CurrentPage != PageId.Catalog || Selected is not { } model || authenticationRunning || modelRequestRunning) return;
        string name = "", project = "";
        using (var input = new InputForm("创建推理接入点", [new("接入点名称(&N)", "接入点名称"), new("目标项目(&P)", "目标项目", "default")], values =>
        {
            if (string.IsNullOrWhiteSpace(values[0]) || values[0].Length > 64 || values[0].Any(char.IsControl)) throw new FieldException(0, "名称须为 1 至 64 个字符。");
            if (string.IsNullOrWhiteSpace(values[1]) || values[1].Any(char.IsControl)) throw new FieldException(1, "请填写目标项目。");
            name = values[0].Trim(); project = values[1].Trim();
        }))
        {
            input.Submit.Text = "准备预览(&S)";
            input.Submit.AccessibleName = "准备预览";
            if (input.ShowDialog(this) != DialogResult.OK) return;
        }
        var requestGeneration = generation;
        modelRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        Status.Announce("正在核对精确版本、开通状态和部署能力，尚未创建资源。");
        try
        {
            var deployment = await source.PrepareDeploymentAsync(model, name, project, CurrentScope, lifetime.Token);
            if (IsDisposed || requestGeneration != generation || CurrentPage != PageId.Catalog || Selected?.Id != model.Id || !Content.Focused) return;
            using var dialog = new ConfirmationForm("确认创建接入点", deployment.Description, async token =>
            {
                var endpoint = await source.DeployAsync(deployment, token);
                return "创建已回读确认。\r\n" + endpoint.Details;
            });
            dialog.ShowDialog(this);
        }
        catch (UserFacingException ex) { if (!IsDisposed && requestGeneration == generation && CurrentPage == PageId.Catalog) Status.Announce(ex.Message); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，请重新进入分类。"); } }
        catch (OperationCanceledException) { }
        finally { modelRequestRunning = false; }
    }

    internal async Task CheckLoginStateAsync()
    {
        if (authenticationRunning) return;
        var requestGeneration = generation;
        var settings = getSettings();
        authenticationRunning = true;
        loggedIn = null;
        Status.Announce("正在核对登录状态。");
        bool Current() => !IsDisposed && requestGeneration == generation && settings == getSettings();
        try
        {
            var status = await client.StatusAsync(settings, lifetime.Token);
            if (!Current()) return;
            var confirmed = ArkClient.IsLoggedIn(status);
            if (!confirmed && CurrentScope.Length > 0) ClearContext();
            loggedIn = confirmed;
            Status.Announce(confirmed ? "已登录。" : "尚未登录，可从应用菜单选择官方登录。");
        }
        catch (OperationCanceledException) { if (Current()) Status.Announce("已取消登录状态检查。"); }
        catch (Exception ex) when (ex is UserFacingException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        { if (Current()) Status.Announce("登录状态未能核对，可从应用菜单重新检查。" + (ex is UserFacingException ? "\r\n" + ex.Message : "")); }
        finally { authenticationRunning = false; }
    }

    private async Task AuthenticateAsync(bool logout)
    {
        if (authenticationRunning) { Status.Announce("认证操作正在进行，请完成当前操作或取消。"); return; }
        if (loggedIn != logout) { Status.Announce("登录状态已改变，请重新打开应用菜单。"); return; }
        if (logout && MessageBox.Show(this, "将退出登录，其他使用此登录的工具也会受影响。继续？", "退出登录", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        ClearContext();
        var requestGeneration = generation;
        var completed = false;
        authenticationRunning = true;
        Status.Announce(logout ? "正在退出登录。" : "官方登录正在进行，请在浏览器完成授权；不要重复发起。可从应用菜单取消。");
        try
        {
            if (logout) { await source.LogoutKeysAsync(lifetime.Token); await client.LogoutAsync(getSettings(), lifetime.Token); }
            else await client.LoginAsync(getSettings(), lifetime.Token);
            completed = true;
        }
        catch (UserFacingException ex) { if (!IsDisposed && requestGeneration == generation) Status.Announce(ex.Message); }
        catch (OperationCanceledException) { if (!IsDisposed && requestGeneration == generation) Status.Announce("已取消认证，请核对官方登录状态后继续。"); }
        finally { authenticationRunning = false; }
        if (completed && !IsDisposed && requestGeneration == generation) await CheckLoginStateAsync();
    }
}
