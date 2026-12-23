using System.Runtime.InteropServices;

namespace ArkAssistant.UI;

internal sealed record MenuEntry(string Text, Action? Invoke = null, bool Enabled = true,
    Func<IReadOnlyList<MenuEntry>>? Children = null);

// .NET 10 removed MainMenu/ContextMenu; native HMENU keeps Windows menu semantics for screen readers.
internal sealed class NativeMenus : IDisposable
{
    private sealed class Node(nint handle, Func<IReadOnlyList<MenuEntry>> entries)
    {
        public nint Handle { get; } = handle != 0 ? handle : throw new InvalidOperationException("无法创建原生菜单。");
        public Func<IReadOnlyList<MenuEntry>> Entries { get; } = entries;
        public List<Node> Children { get; } = [];
        public List<uint> Commands { get; } = [];
    }

    private readonly Form owner;
    private readonly Func<IReadOnlyList<MenuEntry>> contextEntries;
    private readonly Node root;
    private readonly Dictionary<nint, Node> nodes = [];
    private readonly Dictionary<uint, Action?> commands = [];
    public bool IsOpen { get; private set; }
    internal nint Handle => root.Handle;

    public NativeMenus(Form owner, Func<IReadOnlyList<MenuEntry>> mainEntries, Func<IReadOnlyList<MenuEntry>> contextEntries)
    {
        this.owner = owner;
        this.contextEntries = contextEntries;
        root = new(CreateMenu(), mainEntries);
        try
        {
            Refresh(root);
            if (!SetMenu(owner.Handle, root.Handle)) throw new InvalidOperationException("无法挂载原生菜单。");
            DrawMenuBar(owner.Handle);
        }
        catch { DestroyMenu(root.Handle); throw; }
    }

    private void Refresh(Node node)
    {
        Forget(node);
        while (GetMenuItemCount(node.Handle) > 0)
            if (!DeleteMenu(node.Handle, 0, 0x400)) throw new InvalidOperationException("无法更新原生菜单。");
        nodes[node.Handle] = node;
        foreach (var entry in node.Entries())
        {
            var flags = entry.Enabled ? 0u : 1u;
            if (entry.Children is not null)
            {
                var child = new Node(CreatePopupMenu(), entry.Children);
                if (!AppendMenu(node.Handle, flags | 0x10, child.Handle, entry.Text))
                { DestroyMenu(child.Handle); throw new InvalidOperationException("无法创建原生子菜单。"); }
                node.Children.Add(child);
                Refresh(child);
            }
            else
            {
                uint id = 100;
                while (commands.ContainsKey(id)) id++;
                node.Commands.Add(id);
                commands[id] = entry.Enabled ? entry.Invoke : null;
                if (!AppendMenu(node.Handle, flags, (nint)id, entry.Text)) throw new InvalidOperationException("无法创建原生菜单命令。");
            }
        }
    }

    private void Forget(Node node)
    {
        foreach (var child in node.Children) Forget(child);
        foreach (var id in node.Commands) commands.Remove(id);
        nodes.Remove(node.Handle);
        node.Children.Clear(); node.Commands.Clear();
    }

    public bool ProcessMessage(ref Message message)
    {
        switch (message.Msg)
        {
            case 0x0117: // WM_INITMENUPOPUP
                if (nodes.TryGetValue(message.WParam, out var node)) Refresh(node);
                break;
            case 0x0211: IsOpen = true; break; // WM_ENTERMENULOOP
            case 0x0212: IsOpen = false; break; // WM_EXITMENULOOP
            case 0x0111 when message.LParam == 0: // WM_COMMAND
                if (commands.TryGetValue(unchecked((uint)message.WParam) & 0xFFFF, out var action) && action is not null)
                { owner.BeginInvoke(action); return true; }
                break;
        }
        return false;
    }

    public void ShowContext(Point screenPosition)
    {
        var popup = new Node(CreatePopupMenu(), contextEntries);
        try
        {
            Refresh(popup);
            var selected = TrackPopupMenuEx(popup.Handle, 0x0102, screenPosition.X, screenPosition.Y, owner.Handle, 0);
            if (commands.TryGetValue(selected, out var action) && action is not null) owner.BeginInvoke(action);
        }
        finally { Forget(popup); DestroyMenu(popup.Handle); }
    }

    public void Dispose()
    {
        if (owner.IsHandleCreated) SetMenu(owner.Handle, 0);
        DestroyMenu(root.Handle);
        commands.Clear(); nodes.Clear();
    }

    [DllImport("user32.dll")] private static extern nint CreateMenu();
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nint id, string text);
    [DllImport("user32.dll")] private static extern bool DeleteMenu(nint menu, uint item, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool SetMenu(nint window, nint menu);
    [DllImport("user32.dll")] private static extern bool DrawMenuBar(nint window);
    [DllImport("user32.dll")] internal static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] internal static extern nint GetSubMenu(nint menu, int index);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint parameters);
}
