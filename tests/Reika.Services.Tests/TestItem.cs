// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Reika.Services.Tests.Items;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>How a test item behaves (the misbehaving items of the tray spike, and more).</summary>
public enum Behavior
{
    /// <summary>A menu with entries, a submenu, a check entry, a radio pair, and a separator.</summary>
    Normal,

    /// <summary>GetLayout never answers.</summary>
    MenuHangs,

    /// <summary>GetLayout answers after 300 ms.</summary>
    MenuSlow,

    /// <summary>GetLayout answers with the wrong signature.</summary>
    MenuMalformed,

    /// <summary>Properties.GetAll never answers.</summary>
    PropertiesHang,

    /// <summary>Properties.GetAll does not answer the first time, then does.</summary>
    PropertiesLate,

    /// <summary>Properties.GetAll answers with the wrong signature.</summary>
    PropertiesMalformed,

    /// <summary>Like Steam: registers only an object path that is not the usual one, and has no Activate.</summary>
    Steam,

    /// <summary>No menu the tray shows: it shows its own on ContextMenu.</summary>
    NoMenu,

    /// <summary>A click opens the menu (ItemIsMenu), and GetLayout answers after 300 ms.</summary>
    IsSlowMenu,

    /// <summary>
    /// Like fcitx5: AboutToShow answers that the menu needs an update, and
    /// the full menu comes 100 ms later with LayoutUpdated; before that,
    /// GetLayout gives two entries.
    /// </summary>
    LazyMenu,

    /// <summary>Properties as Electron's items send them (Vesktop, Claude): more than the spec's, and no title.</summary>
    ElectronProperties,

    /// <summary>Properties as Steam sends them: no tooltip, pixmap, or ItemIsMenu, and Ayatana's own.</summary>
    SteamProperties,
}

/// <summary>A program with one tray item, on a connection of its own.</summary>
sealed class TestItem : IAsyncDisposable
{
    readonly DBusConnection _connection;
    readonly string _path;

    TestItem(DBusConnection connection, Behavior behavior, string path)
    {
        _connection = connection;
        Behavior = behavior;
        _path = path;
    }

    public Behavior Behavior { get; }

    /// <summary>As the watcher has it.</summary>
    public string Service { get; private set; } = "";

    public string Title => $"Test {Behavior}";

    /// <summary>What the host asked of it, in order.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    internal int PropertyReads;
    internal bool Checked;

    public static async Task<TestItem> StartAsync(string busAddress, Behavior behavior, int number = 1)
    {
        var connection = new DBusConnection(busAddress);
        await connection.ConnectAsync();
        var path = behavior == Behavior.Steam ? "/org/ayatana/NotificationItem/steam" : "/StatusNotifierItem";
        var item = new TestItem(connection, behavior, path);
        connection.AddMethodHandler(new ItemHandler(item, path));
        connection.AddMethodHandler(new MenuHandler(item));
        string registers;
        if (behavior == Behavior.Steam)
        {
            registers = path;
            item.Service = connection.UniqueName + path;
        }
        else
        {
            registers = $"org.kde.StatusNotifierItem-{Environment.ProcessId}-{number}-{behavior}";
            await connection.RequestNameAsync(registers, RequestNameOptions.None);
            item.Service = registers;
        }
        var watcher = new StatusNotifierWatcher(connection, "org.kde.StatusNotifierWatcher", "/StatusNotifierWatcher");
        for (var tries = 0; ; tries++)
        {
            try
            {
                await watcher.RegisterStatusNotifierItemAsync(registers);
                break;
            }
            catch (Exception) when (tries < 50)
            {
                await Task.Delay(100);
            }
        }
        return item;
    }

    /// <summary>Change signals, as fast as they go.</summary>
    public void EmitNewIcon(int count)
    {
        for (var i = 0; i < count; i++)
            StatusNotifierItemSignal.EmitNewIcon(_connection, _path);
    }

    /// <summary>The program leaves the bus without unregistering.</summary>
    public ValueTask DisposeAsync()
    {
        _connection.Dispose();
        return default;
    }

    static VariantValue NoPixmaps() => new Array<Struct<int, int, Array<byte>>>().AsVariantValue();

    static Dictionary<string, VariantValue> ElectronSet() => new()
    {
        ["AttentionIconName"] = VariantValue.String(""),
        ["AttentionIconPixmap"] = NoPixmaps(),
        ["AttentionMovieName"] = VariantValue.String(""),
        ["Category"] = VariantValue.String("ApplicationStatus"),
        ["IconPixmap"] = new Array<Struct<int, int, Array<byte>>>
        {
            new Struct<int, int, Array<byte>>(2, 2, new Array<byte>(new byte[16])),
        }.AsVariantValue(),
        ["Id"] = VariantValue.String("vesktop_status_icon_1"),
        ["ItemIsMenu"] = VariantValue.Bool(false),
        ["Menu"] = VariantValue.ObjectPath("/Menu"),
        ["OverlayIconName"] = VariantValue.String(""),
        ["OverlayIconPixmap"] = NoPixmaps(),
        ["Status"] = VariantValue.String("Active"),
        ["Title"] = VariantValue.String(""),
        ["ToolTip"] = new Struct<string, Array<Struct<int, int, Array<byte>>>, string, string>(
            "", new Array<Struct<int, int, Array<byte>>>(), "Vesktop", "").AsVariantValue(),
        ["WindowId"] = VariantValue.Int32(0),
    };

    static Dictionary<string, VariantValue> SteamSet() => new()
    {
        ["Id"] = VariantValue.String("steam"),
        ["Category"] = VariantValue.String("ApplicationStatus"),
        ["Status"] = VariantValue.String("Active"),
        ["IconName"] = VariantValue.String("steam_tray_mono"),
        ["IconAccessibleDesc"] = VariantValue.String(""),
        ["AttentionIconName"] = VariantValue.String(""),
        ["AttentionAccessibleDesc"] = VariantValue.String(""),
        ["Title"] = VariantValue.String("Steam"),
        ["IconThemePath"] = VariantValue.String("/nonexistent/Steam/public"),
        ["Menu"] = VariantValue.ObjectPath("/Menu"),
        ["XAyatanaLabel"] = VariantValue.String(""),
        ["XAyatanaLabelGuide"] = VariantValue.String(""),
        ["XAyatanaOrderingIndex"] = VariantValue.UInt32(0),
    };

    sealed class Properties(TestItem item) : IStatusNotifierItemProperties
    {
        public string Category => "ApplicationStatus";
        public string Id => $"test-{item.Behavior}";
        public string Title => item.Title;
        public string Status => "Active";
        public string IconName => "dialog-information";
        public (int, int, byte[])[] IconPixmap => [(2, 1, [255, 255, 0, 0, 255, 0, 0, 255]), (3, 3, [1, 2, 3])];
        public (string, (int, int, byte[])[], string, string) ToolTip => ("", [], item.Title, "A test item");
        public bool ItemIsMenu => item.Behavior == Behavior.IsSlowMenu;
        public ObjectPath Menu => item.Behavior == Behavior.NoMenu ? "/" : "/Menu";
    }

    sealed class ItemHandler(TestItem item, string path)
        : DBusHandler(item._connection, path, false, handleOnCapturedContext: false), IStatusNotifierItemHandler
    {
        protected override bool SupportsInterface(DBusInterface i, ReadOnlySpan<char> path) => i == DBusInterface.OrgKdeStatusNotifierItem;

        protected override async ValueTask InvokeAsync(DBusMethod method, MethodContext context)
        {
            var member = context.Request.MemberAsString;
            if (member == "GetAll")
            {
                var read = Interlocked.Increment(ref item.PropertyReads);
                if (item.Behavior == Behavior.PropertiesHang || (item.Behavior == Behavior.PropertiesLate && read == 1))
                    await Task.Delay(Timeout.Infinite);
                if (item.Behavior is Behavior.ElectronProperties or Behavior.SteamProperties)
                {
                    using var writer = context.CreateReplyWriter("a{sv}");
                    writer.WriteDictionary(item.Behavior == Behavior.ElectronProperties ? ElectronSet() : SteamSet());
                    context.Reply(writer.CreateMessage());
                    return;
                }
                if (item.Behavior == Behavior.PropertiesMalformed)
                {
                    using var writer = context.CreateReplyWriter("s");
                    writer.WriteString("these are not properties");
                    context.Reply(writer.CreateMessage());
                    return;
                }
            }
            if (member == "Activate" && item.Behavior == Behavior.Steam)
            {
                item.Calls.Enqueue("Activate (unknown)");
                context.ReplyUnknownMethodError();
                return;
            }
            await base.InvokeAsync(method, context);
        }

        public ValueTask HandleGetPropertyAsync(IStatusNotifierItemHandler.GetPropertyContext context) => context.Handle(new Properties(item));
        public ValueTask HandleGetAllPropertiesAsync(IStatusNotifierItemHandler.GetAllPropertiesContext context) => context.Handle(new Properties(item));

        public ValueTask ActivateAsync(int x, int y) => Record($"Activate {x} {y}");
        public ValueTask SecondaryActivateAsync(int x, int y) => Record("SecondaryActivate");
        public ValueTask ContextMenuAsync(int x, int y) => Record("ContextMenu");
        public ValueTask ScrollAsync(int delta, string orientation) => Record($"Scroll {delta} {orientation}");

        ValueTask Record(string what)
        {
            item.Calls.Enqueue(what);
            return default;
        }
    }

    sealed class MenuHandler(TestItem item)
        : DBusHandler(item._connection, "/Menu", false, handleOnCapturedContext: false), IdbusmenuHandler
    {
        int _radio = 1;
        volatile bool _built;

        sealed class MenuProperties : IdbusmenuProperties
        {
            public uint Version => 3;
            public string Status => "normal";
        }

        protected override bool SupportsInterface(DBusInterface i, ReadOnlySpan<char> path) => i == DBusInterface.ComCanonicalDbusmenu;

        protected override async ValueTask InvokeAsync(DBusMethod method, MethodContext context)
        {
            if (item.Behavior == Behavior.MenuMalformed && context.Request.MemberAsString == "GetLayout")
            {
                using var writer = context.CreateReplyWriter("s");
                writer.WriteString("this is not a layout");
                context.Reply(writer.CreateMessage());
                return;
            }
            await base.InvokeAsync(method, context);
        }

        public ValueTask HandleGetPropertyAsync(IdbusmenuHandler.GetPropertyContext context) => context.Handle(new MenuProperties());
        public ValueTask HandleGetAllPropertiesAsync(IdbusmenuHandler.GetAllPropertiesContext context) => context.Handle(new MenuProperties());

        static VariantValue Entry(int id, Dictionary<string, VariantValue> properties, params VariantValue[] children)
        {
            var array = new Array<VariantValue>();
            foreach (var child in children)
                array.Add(child);
            return VariantValue.Struct(VariantValue.Int32(id), new Dict<string, VariantValue>(properties).AsVariantValue(), array.AsVariantValue());
        }

        static Dictionary<string, VariantValue> P(params (string Key, VariantValue Value)[] pairs) =>
            pairs.ToDictionary(p => p.Key, p => p.Value);

        public async ValueTask<(uint Revision, (int, Dictionary<string, VariantValue>, VariantValue[]) Layout)> GetLayoutAsync(
            int parentId, int recursionDepth, string[] propertyNames)
        {
            item.Calls.Enqueue("GetLayout");
            if (item.Behavior == Behavior.MenuHangs)
                await Task.Delay(Timeout.Infinite);
            if (item.Behavior is Behavior.MenuSlow or Behavior.IsSlowMenu)
                await Task.Delay(300);
            if (item.Behavior == Behavior.LazyMenu && !_built)
                return (1, (0, P(("children-display", VariantValue.String("submenu"))),
                    [Entry(1, P(("label", VariantValue.String("Old one")))), Entry(2, P(("label", VariantValue.String("Old two"))))]));
            VariantValue[] entries =
            [
                Entry(1, P(("label", VariantValue.String($"_Open {item.Title}")))),
                Entry(2, P(("label", VariantValue.String("Mute")), ("toggle-type", VariantValue.String("checkmark")),
                    ("toggle-state", VariantValue.Int32(item.Checked ? 1 : 0)))),
                Entry(3, P(("type", VariantValue.String("separator")))),
                Entry(4, P(("label", VariantValue.String("Mode A")), ("toggle-type", VariantValue.String("radio")),
                    ("toggle-state", VariantValue.Int32(_radio == 1 ? 1 : 0)))),
                Entry(5, P(("label", VariantValue.String("Mode B")), ("toggle-type", VariantValue.String("radio")),
                    ("toggle-state", VariantValue.Int32(_radio == 2 ? 1 : 0)))),
                Entry(6, P(("label", VariantValue.String("More")), ("children-display", VariantValue.String("submenu"))),
                    Entry(7, P(("label", VariantValue.String("Nested action")), ("icon-name", VariantValue.String("go-next")))),
                    Entry(8, P(("label", VariantValue.String("Disabled action")), ("enabled", VariantValue.Bool(false))))),
                Entry(9, P(("label", VariantValue.String("日本語のラベル")))),
                Entry(10, P(("label", VariantValue.String("Hidden")), ("visible", VariantValue.Bool(false)))),
                // A property of the wrong type is ignored, not the whole menu.
                Entry(11, P(("label", VariantValue.Int32(42)), ("enabled", VariantValue.String("yes")))),
                Entry(12, P(("label", VariantValue.String("_Quit")))),
            ];
            return (1, (0, P(("children-display", VariantValue.String("submenu"))), entries));
        }

        public ValueTask EventAsync(int id, string eventId, VariantValue data, uint timestamp)
        {
            item.Calls.Enqueue($"Event {id} {eventId}");
            if (eventId == "clicked")
            {
                if (id == 2)
                    item.Checked = !item.Checked;
                if (id is 4 or 5)
                    _radio = id - 3;
            }
            return default;
        }

        public ValueTask<bool> AboutToShowAsync(int id)
        {
            item.Calls.Enqueue($"AboutToShow {id}");
            if (item.Behavior != Behavior.LazyMenu)
                return ValueTask.FromResult(false);
            _ = Task.Delay(100).ContinueWith(_ =>
            {
                _built = true;
                dbusmenuSignal.EmitLayoutUpdated(item._connection, "/Menu", 2, 0);
            }, TaskScheduler.Default);
            return ValueTask.FromResult(true);
        }
    }
}
