using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed class KeyPermissionEditor : TableLayoutPanel
{
    internal ComboBox Mode { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, TabIndex = 1 };
    internal Button LoadButton { get; } = new() { AutoSize = true, TabIndex = 2 };
    internal Button SelectAll { get; } = new() { Text = "全选(&A)", AccessibleName = "全选", AutoSize = true, TabIndex = 3 };
    internal ModelListView List { get; } = new()
    {
        AccessibleRole = AccessibleRole.List, TabIndex = 4, Dock = DockStyle.Fill, View = View.Details,
        HeaderStyle = ColumnHeaderStyle.None, CheckBoxes = true, MultiSelect = false, FullRowSelect = true, HideSelection = false
    };
    private readonly KeyPermission initial;
    private readonly bool models;
    private bool loaded;
    private bool updating;
    private string[] CheckedIds => List.CheckedItems.Cast<ListViewItem>().Select(item => (string)item.Tag!).ToArray();

    internal KeyPermission Value => Mode.SelectedIndex switch
    {
        0 => new(CheckedIds),
        1 => new([], true),
        2 => new([]),
        3 when initial.Deny => initial,
        _ => throw new UserFacingException("请选择权限范围。")
    };

    internal KeyPermissionEditor(bool models, KeyPermission initial, IReadOnlyList<ContentRecord>? catalog, int index)
    {
        this.initial = initial;
        this.models = models;
        SuspendLayout();
        TabIndex = index; TabStop = false; Dock = DockStyle.Fill;
        ColumnCount = 4; RowCount = 2;
        ColumnStyles.Add(new(SizeType.AutoSize)); ColumnStyles.Add(new(SizeType.Percent, 100));
        ColumnStyles.Add(new(SizeType.AutoSize)); ColumnStyles.Add(new(SizeType.AutoSize));
        RowStyles.Add(new(SizeType.AutoSize)); RowStyles.Add(new(SizeType.Percent, 100));
        var label = models ? "模型" : "接入点";
        Mode.AccessibleName = label + "权限";
        Mode.Items.AddRange([models ? $"指定模型（最多 {KeyDraft.MaxExplicitModels} 个）" : "指定接入点",
            $"全部{(models ? "方舟模型" : label)}（含以后新增）", $"不允许任何{label}"]);
        if (initial.Deny) Mode.Items.Add("保留原规则：" + initial.Describe(label));
        Mode.SelectedIndex = initial.Deny ? 3 : initial.All ? 1 : initial.Ids.Count == 0 && !models ? 2 : 0;
        LoadButton.Text = models ? "加载模型(&L)" : "加载接入点(&R)";
        LoadButton.AccessibleName = "加载" + label;
        List.AccessibleName = "允许" + label;
        List.Columns.Add(label);
        List.SizeChanged += (_, _) => List.Columns[0].Width = Math.Max(0, List.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
        Controls.Add(new Label { Text = models ? "模型权限(&M)" : "接入点权限(&E)", AutoSize = true, TabStop = false, TabIndex = 0, Anchor = AnchorStyles.Left }, 0, 0);
        Controls.Add(Mode, 1, 0); Controls.Add(LoadButton, 2, 0);
        if (models) Controls.Add(SelectAll, 3, 0);
        Controls.Add(List, 0, 1); SetColumnSpan(List, 4);
        Mode.SelectedIndexChanged += (_, _) => UpdateState();
        List.ItemChecked += (_, _) => { if (!updating) UpdateState(); };
        SelectAll.Click += (_, _) =>
        {
            var check = List.CheckedItems.Count != List.Items.Count;
            updating = true;
            try { foreach (ListViewItem item in List.Items) item.Checked = check; }
            finally { updating = false; UpdateState(); }
        };
        Fill(catalog, initial.Deny ? [] : initial.Ids);
        ResumeLayout(true);
    }

    internal void SetCatalog(IReadOnlyList<ContentRecord> catalog) => Fill(catalog, CheckedIds);

    internal void ResetProject()
    {
        if (!loaded) return;
        Fill(null, []);
    }

    private void Fill(IReadOnlyList<ContentRecord>? catalog, IReadOnlyList<string> ids)
    {
        loaded = catalog is not null;
        var selected = ids.ToHashSet(StringComparer.Ordinal);
        updating = true;
        List.BeginUpdate();
        try
        {
            List.Items.Clear();
            foreach (var row in catalog ?? [])
            {
                if (models && row.Id == SpeechService.ModelId) continue;
                var caption = models || row.Name == row.Id ? row.Name : $"{row.Name}，{row.Id}";
                List.Items.Add(new ListViewItem(caption) { Tag = row.Id, Checked = selected.Remove(row.Id) });
            }
            foreach (var id in selected)
                List.Items.Add(new ListViewItem(models && id == SpeechService.ModelId
                    ? "音频1.0（旧授权，需语音密钥）" : id) { Tag = id, Checked = true });
            if (List.Items.Count > 0) List.Items[0].Selected = List.Items[0].Focused = true;
        }
        finally { List.EndUpdate(); updating = false; UpdateState(); }
    }

    private void UpdateState()
    {
        LoadButton.Enabled = Mode.SelectedIndex == 0 && !loaded;
        List.Enabled = Mode.SelectedIndex == 0 && List.Items.Count > 0;
        if (!models) return;
        SelectAll.Enabled = List.Enabled;
        var all = List.Items.Count > 0 && List.CheckedItems.Count == List.Items.Count;
        SelectAll.Text = all ? "取消全选(&A)" : "全选(&A)";
        SelectAll.AccessibleName = all ? "取消全选" : "全选";
    }
}
