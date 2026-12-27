using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class KeyCreationForm : Form
{
    internal TextBox KeyName { get; } = new() { AccessibleName = "名称", MaxLength = 64, TabIndex = 1, Dock = DockStyle.Top };
    internal TextBox Project { get; } = new() { AccessibleName = "项目", MaxLength = 64, TabIndex = 3, Dock = DockStyle.Top };
    internal KeyPermissionEditor Models { get; }
    internal KeyPermissionEditor Endpoints { get; }
    internal Button Submit { get; } = new() { Text = "准备预览(&S)", AccessibleName = "准备预览", AutoSize = true, TabIndex = 0 };
    public KeyDraft? Draft { get; private set; }

    public KeyCreationForm(string project, IContentSource source, string scope, CancellationToken lifetime,
        KeyDraft? initial = null, IReadOnlyList<ContentRecord>? models = null)
    {
        SuspendLayout();
        Text = initial is null ? "新建方舟密钥" : "编辑方舟密钥";
        ClientSize = new(720, 620); MinimumSize = new(570, 480);
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        Project.Text = project;
        Project.ReadOnly = initial is not null || scope.Split('|').Last() != "账号全部资源";
        KeyName.Text = initial?.Name ?? "";
        Models = new(true, initial?.Models ?? new([]), models, 4);
        Endpoints = new(false, initial?.Endpoints ?? new([]), null, 5);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new(12), TabStop = false };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (var row = 0; row < 8; row++) layout.RowStyles.Add(row is 4 or 5 ? new(SizeType.Percent, 50) : new(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = "名称(&N)", AutoSize = true, TabStop = false, TabIndex = 0 });
        layout.Controls.Add(KeyName);
        layout.Controls.Add(new Label { Text = "项目(&P)", AutoSize = true, TabStop = false, TabIndex = 2 });
        layout.Controls.Add(Project);
        layout.Controls.Add(Models); layout.Controls.Add(Endpoints);
        var cancel = new Button { Text = "取消(&C)", AccessibleName = "取消", AutoSize = true, TabIndex = 1 };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, TabIndex = 6, TabStop = false };
        buttons.Controls.AddRange([Submit, cancel]); layout.Controls.Add(buttons);
        var status = new StatusLabel(); layout.Controls.Add(status); Controls.Add(layout);
        status.Announce("空格勾选，全选仅影响当前列表。音频1.0请用“新建豆包语音密钥”。");
        Project.TextChanged += (_, _) => Endpoints.ResetProject();
        Models.LoadButton.Click += async (_, _) => await LoadAsync(Models, PageId.Catalog, "模型");
        Endpoints.LoadButton.Click += async (_, _) => await LoadAsync(Endpoints, PageId.Endpoints, "接入点");
        async Task LoadAsync(KeyPermissionEditor editor, PageId page, string label)
        {
            try
            {
                var target = Project.Text.Trim();
                if (page == PageId.Endpoints) KeyDraft.ValidateProject(target);
                var items = await PreparationForm.RunAsync(this, "加载" + label, $"正在读取{label}，按 Esc 取消。尚未提交密钥。",
                    token => LoadResourcesAsync(source, page, scope, target, token), lifetime);
                if (IsDisposed || lifetime.IsCancellationRequested) return;
                if (items.Length == 0) { status.Announce($"没有查到可选的{label}，已保留现有选择。"); return; }
                editor.SetCatalog(items);
                status.Announce($"已加载 {editor.List.Items.Count} 个{label}，用空格勾选。" +
                    (page == PageId.Catalog ? "音频1.0需豆包语音密钥。" : ""));
                editor.List.Focus();
            }
            catch (AccountChangedException) { ContextChanged = true; Close(); }
            catch (OperationCanceledException) { if (!IsDisposed) status.Announce($"已取消加载{label}。"); }
            catch (UserFacingException ex) { status.Announce(ex.Message); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            { status.Announce($"{label}目录数据不完整，未改变选择。"); }
        }
        Submit.Click += (_, _) =>
        {
            var draft = new KeyDraft(KeyName.Text.Trim(), Project.Text.Trim(), Models.Value, Endpoints.Value);
            try { draft.Validate(initial); Draft = draft; DialogResult = DialogResult.OK; Close(); }
            catch (UserFacingException ex)
            {
                status.Announce(ex.Message);
                if (draft.Models.Ids.Count > KeyDraft.MaxExplicitModels || draft.Name.Length > 0 && draft.Models.Ids.Count == 0 && !draft.Models.All)
                    Models.Mode.Focus();
                else KeyName.Focus();
            }
        };
        cancel.Click += (_, _) => Close(); CancelButton = cancel;
        FormClosing += (_, e) =>
        {
            if (!ContextChanged && Draft is null && (KeyName.Text != (initial?.Name ?? "") || Project.Text != project ||
                !Models.Value.Matches(initial?.Models ?? new([])) || !Endpoints.Value.Matches(initial?.Endpoints ?? new([]))) &&
                MessageBox.Show(this, "有未保存的输入，是否放弃？", "保留输入", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) e.Cancel = true;
        };
        Shown += (_, _) => KeyName.Focus();
        ResumeLayout(true);
    }

    internal bool ContextChanged { get; private set; }

    internal static async Task<ContentRecord[]> LoadResourcesAsync(IContentSource source, PageId page, string scope, string project, CancellationToken token)
    {
        var items = new List<ContentRecord>();
        var offset = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var result = await source.LoadAsync(page, offset, token);
            token.ThrowIfCancellationRequested();
            if (result.Scope != scope) throw new AccountChangedException();
            if (page == PageId.Endpoints && result.Items.Any(r => string.IsNullOrWhiteSpace(r.EndpointProject) || r.EndpointProject == "未取得"))
                throw new UserFacingException("无法核对接入点项目，未改变选择。");
            items.AddRange(result.Items.Where(r => page != PageId.Endpoints || r.EndpointProject == project));
            if (!result.HasMore) break;
            if (result.NextOffset <= offset || result.NextOffset > 1000) throw new UserFacingException("资源目录未完整取得，请重新加载。");
            offset = result.NextOffset;
        }
        return items.DistinctBy(r => r.Id).ToArray();
    }
}
