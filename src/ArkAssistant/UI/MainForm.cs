using ArkAssistant.Features;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.UI;

internal sealed partial class MainForm : Form
{
    internal static readonly (string Name, PageId Page, char Key)[] Categories =
        [("账户", PageId.Account, 'A'), ("密钥", PageId.Keys, 'K'), ("模型", PageId.Models, 'M'), ("费用", PageId.Fees, 'B'), ("设置", PageId.Settings, 'S')];
    internal ListBox Navigation { get; } = new NavigationListBox { AccessibleName = "导航", AccessibleRole = AccessibleRole.List, Dock = DockStyle.Fill, TabIndex = 0, IntegralHeight = false };
    internal ContentListView Content { get; } = new();
    internal TextBox Summary { get; } = TextViews.ReadOnly("摘要", 2);
    internal StatusLabel Status { get; } = new();
    internal PageId? CurrentPage { get; private set; }
    internal string CurrentScope { get; private set; } = "";
    private readonly IContentSource source;
    private readonly SettingsStore settingsStore;
    private readonly SecretStore secrets;
    private readonly ArkClient client;
    private readonly Func<AppSettings> getSettings;
    private readonly Action<AppSettings> setSettings;
    private readonly Dictionary<PageId, PageState> pages = [];
    private readonly Dictionary<PageId, Task> pending = [];
    private readonly Stack<PageId> parents = [];
    private CancellationTokenSource lifetime = new();
    private int generation;
    private int selectionRevision;
    private bool rendering;
    private bool readingDetails;
    private NativeMenus? menus;
    internal nint MenuHandle => menus?.Handle ?? 0;

    public MainForm(IContentSource source, SettingsStore settingsStore, SecretStore secrets, ArkClient client,
        Func<AppSettings> getSettings, Action<AppSettings> setSettings)
    {
        SuspendLayout();
        this.source = source;
        this.settingsStore = settingsStore;
        this.secrets = secrets;
        this.client = client;
        this.getSettings = getSettings;
        this.setSettings = setSettings;
        Text = "方舟助手 0.7.1";
        ClientSize = new(1000, 700);
        MinimumSize = new(600, 440);
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, TabStop = false, Padding = new(8) };
        body.ColumnStyles.Add(new(SizeType.Percent, 22));
        body.ColumnStyles.Add(new(SizeType.Percent, 78));
        body.RowStyles.Add(new(SizeType.Percent, 65));
        body.RowStyles.Add(new(SizeType.Percent, 35));
        body.Controls.Add(Navigation, 0, 0);
        body.SetRowSpan(Navigation, 2);
        body.Controls.Add(Content, 1, 0);
        body.Controls.Add(Summary, 1, 1);
        Controls.Add(body);
        Controls.Add(Status);
        foreach (var category in Categories) Navigation.Items.Add(category.Name);
        Navigation.SelectedIndex = 0;
        Content.ContextMenuRequested += point => menus?.ShowContext(point);
        Navigation.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None)
            { e.SuppressKeyPress = true; await NavigateAsync(Categories[Navigation.SelectedIndex].Page); }
        };
        Content.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None)
            { e.SuppressKeyPress = true; await OpenSelectedAsync(); }
        };
        Content.DoubleClick += async (_, _) => await OpenSelectedAsync();
        Content.SelectedIndexChanged += (_, _) => { selectionRevision++; if (!rendering) { RememberPosition(); UpdateSummary(); } };
        Summary.Leave += (_, _) => { if (!IsDisposed) BeginInvoke(UpdateSummary); };
        Shown += async (_, _) => { Navigation.Focus(); await CheckLoginStateAsync(); };
        FormClosed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
        Status.Announce("就绪。");
        ResumeLayout(true);
    }

    private PageState State(PageId page)
    {
        if (!pages.TryGetValue(page, out var state)) pages[page] = state = new();
        return state;
    }

    internal async Task NavigateAsync(PageId page, bool child = false)
    {
        RememberPosition();
        if (child && CurrentPage.HasValue) parents.Push(CurrentPage.Value);
        else
        {
            parents.Clear();
            var index = Array.FindIndex(Categories, c => c.Page == page);
            if (index >= 0) Navigation.SelectedIndex = index;
        }
        CurrentPage = page;
        Render(State(page));
        if (!Content.Focused) Content.Focus();
        await RefreshAsync();
    }

    internal Task RefreshAsync(bool more = false)
    {
        if (authenticationRunning) { Status.Announce("请先完成当前认证操作。"); return Task.CompletedTask; }
        if (CurrentPage is not { } page) return Task.CompletedTask;
        if (pending.TryGetValue(page, out var running)) return running;
        if (more && !State(page).HasMore) return Task.CompletedTask;
        var task = RefreshCoreAsync(page, more, generation, lifetime.Token);
        pending[page] = task;
        _ = RemovePendingAsync(page, task);
        return task;
    }

    private async Task RemovePendingAsync(PageId page, Task task)
    {
        await task;
        if (pending.TryGetValue(page, out var registered) && ReferenceEquals(registered, task)) pending.Remove(page);
    }

    private async Task RefreshCoreAsync(PageId page, bool more, int requestGeneration, CancellationToken token)
    {
        var state = State(page);
        Status.Announce(state.RefreshedAt.HasValue ? "正在刷新，当前显示上次数据。" : "正在刷新。");
        try
        {
            var result = await source.LoadAsync(page, more ? state.NextOffset : 0, token);
            if (token.IsCancellationRequested || requestGeneration != generation || IsDisposed) return;
            if (page != PageId.Settings && result.Scope != CurrentScope)
            {
                if (CurrentPage != page) return;
                generation++;
                lifetime.Cancel();
                lifetime.Dispose();
                lifetime = new();
                pending.Clear();
                pages.Clear();
                state = State(page);
                CurrentScope = result.Scope;
                Summary.Clear();
                if (CurrentPage is { } active && active != PageId.Settings) Render(State(active));
            }
            if (page != PageId.Settings) loggedIn = result.Scope != "logged-out";
            if (CurrentPage == page) RememberPosition();
            var before = state.SelectedId;
            state.Items = more ? state.Items.Concat(result.Items).DistinctBy(r => r.Id).ToArray() : result.Items;
            state.HasMore = result.HasMore;
            state.NextOffset = result.NextOffset;
            state.RefreshedAt = DateTimeOffset.Now;
            state.Notice = result.Notice;
            if (CurrentPage == page)
            {
                Render(state);
                var removed = before is not null && !state.Items.Any(r => r.Id == before) ? "原记录已不存在，已选择邻近条目。" : "";
                var reading = Summary.Focused || readingDetails ? " 数据已更新，当前阅读保持原文；返回内容后更新摘要。" : "";
                Status.Announce($"{(state.Items.Count == 0 ? "暂无记录。" : $"已加载 {state.Items.Count} 条，{(state.HasMore ? "还有更多" : "当前范围已加载完毕")}。")} {removed} 最近成功刷新 {state.RefreshedAt:HH:mm:ss}。{state.Notice}{reading}");
            }
        }
        catch (OperationCanceledException) { if (requestGeneration == generation && !IsDisposed && CurrentPage == page) Status.Announce("已取消，保留已有数据。"); }
        catch (AccountChangedException)
        {
            if (requestGeneration != generation || IsDisposed) return;
            CancelRequests();
            pages.Clear(); CurrentScope = ""; loggedIn = null;
            Summary.Clear();
            if (!IsDisposed && CurrentPage is { } current) { Render(State(current)); Status.Announce("账户上下文改变，旧数据已清除，请重新进入分类。"); }
        }
        catch (UserFacingException ex) when (ex.RequiresKeyAuthorization)
        {
            if (!token.IsCancellationRequested && requestGeneration == generation && !IsDisposed && CurrentPage == page)
                await OfferKeyAuthorizationAsync(ex);
        }
        catch (Exception ex) when (ex is UserFacingException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (requestGeneration == generation && !IsDisposed && CurrentPage == page)
            {
                state.Notice = $"查询失败：{(ex is UserFacingException ? ex.Message : "无法读取本地数据。")} {(state.RefreshedAt.HasValue ? $"保留上次数据，时间 {state.RefreshedAt:yyyy-MM-dd HH:mm:ss}。" : "尚无成功数据。")}";
                Status.Announce(state.Notice);
                UpdateSummary();
            }
        }
    }

    private void RememberPosition()
    {
        if (CurrentPage is not { } page || rendering) return;
        var state = State(page);
        if (Content.SelectedItems.Count > 0)
        {
            state.SelectedId = ((ContentRecord)Content.SelectedItems[0].Tag!).Id;
            state.SelectedIndex = Content.SelectedItems[0].Index;
        }
        state.TopId = (Content.TopItem?.Tag as ContentRecord)?.Id;
    }

    private void Render(PageState state)
    {
        rendering = true;
        Content.BeginUpdate();
        try
        {
            Content.Items.Clear();
            foreach (var row in state.Items) Content.Items.Add(new ListViewItem(row.Caption) { Tag = row });
            if (Content.Items.Count > 0)
            {
                var index = state.Items.ToList().FindIndex(r => r.Id == state.SelectedId);
                if (index < 0) index = Math.Clamp(state.SelectedIndex, 0, Content.Items.Count - 1);
                Content.Items[index].Selected = true;
                Content.Items[index].Focused = true;
                var top = state.Items.ToList().FindIndex(r => r.Id == state.TopId);
                if (top >= 0) Content.TopItem = Content.Items[top];
            }
        }
        finally { Content.EndUpdate(); rendering = false; }
        UpdateSummary();
    }

    internal ContentRecord? Selected => Content.SelectedItems.Count > 0 ? Content.SelectedItems[0].Tag as ContentRecord : null;

    private void UpdateSummary()
    {
        if (Summary.Focused || readingDetails) return;
        Summary.Text = Selected?.Details ?? (CurrentPage is { } page ? "当前没有可阅读的记录。\r\n" + State(page).Notice : "");
        Summary.Select(0, 0);
    }

    internal async Task OpenSelectedAsync()
    {
        var row = Selected;
        if (row is null) return;
        if (row.Child.HasValue) { await NavigateAsync(row.Child.Value, child: true); return; }
        var details = row.Details;
        if (CurrentPage == PageId.Keys && (row.CloudKey is not null || row.SecretId is not null || row.SpeechKey is not null))
        {
            if (keyRequestRunning || authenticationRunning) return;
            var requestGeneration = generation;
            var revision = selectionRevision;
            var snapshot = State(PageId.Keys).Items;
            var value = await ReadSelectedKeyAsync();
            if (IsDisposed || generation != requestGeneration || selectionRevision != revision || CurrentPage != PageId.Keys ||
                !ReferenceEquals(snapshot, State(PageId.Keys).Items) || !ReferenceEquals(Selected, row) || !Content.Focused) return;
            details += value is null ? "\r\n完整值：未取得。\r\n" + Status.Text : "\r\n完整值：" + value;
        }
        RememberPosition();
        readingDetails = true;
        using (var detail = new DetailForm(row.Name, details)) detail.ShowDialog(this);
        readingDetails = false;
        if (!Content.Focused) Content.Focus();
        UpdateSummary();
    }

    internal void GoBack()
    {
        if (Summary.Focused) { Content.Focus(); UpdateSummary(); return; }
        if (Navigation.Focused) return;
        RememberPosition();
        if (parents.TryPop(out var parent))
        {
            CurrentPage = parent;
            var state = State(parent);
            Render(state);
            if (!Content.Focused) Content.Focus();
            Status.Announce($"已返回上一层，保留阅读位置。最近成功刷新 {state.RefreshedAt:HH:mm:ss}。{state.Notice}");
        }
        else Navigation.Focus();
    }

    private bool MenuVisible => menus?.IsOpen == true || Summary.ContextMenuStrip?.Visible == true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        menus = new(this, MainEntries, RecordEntries);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        menus?.Dispose(); menus = null;
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x007B && Content.IsHandleCreated && message.WParam == Content.Handle)
        { Content.ShowRecordMenu(message.LParam); message.Result = 0; return; }
        if (menus?.ProcessMessage(ref message) == true) { message.Result = 0; return; }
        base.WndProc(ref message);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!MenuVisible)
        {
            if (keyData == (Keys.Control | Keys.C) && Content.Focused && CurrentPage == PageId.Keys &&
                (Selected?.CloudKey is not null || Selected?.SecretId is not null || Selected?.SpeechKey is not null))
            { _ = RevealKeyAsync(true); return true; }
            if (keyData == Keys.Delete && Content.Focused && CurrentPage == PageId.Keys &&
                Selected is { } row && (row.CloudKey is not null || row.SecretId is not null || row.SpeechKey is not null))
            { _ = DeleteKeyAsync(row); return true; }
            if (keyData is Keys.Escape or Keys.Back) { GoBack(); return true; }
            if (keyData == Keys.F5) { _ = RefreshAsync(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
