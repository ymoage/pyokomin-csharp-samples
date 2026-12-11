using Pyokomin.Client;

namespace Pyokomin.Tray;

/// <summary>
/// 設定の窓の「Pyokomin の様子」の欄（解説 docs/events-and-properties.md）。プロパティの写しをそのまま見せ、
/// ［読み直す］で properties.get を頼む（頼みと返事の見本・仕様書 §4-3・§7）
/// </summary>
public sealed class PropertiesPage : UserControl
{
    private readonly TextBox _text = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        BackColor = SystemColors.Window,
        Font = new Font(FontFamily.GenericMonospace, 10f),
    };

    private readonly Label _message = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(8, 8, 0, 0) };
    private PropertiesStore? _store;

    public PropertiesPage()
    {
        var reload = new Button { Text = "読み直す（properties.get）", AutoSize = true };
        reload.Click += async (_, _) => await ReloadAsync();
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        top.Controls.AddRange([reload, _message]);
        Controls.Add(_text);
        Controls.Add(top);
        Show(null);
    }

    /// <summary>新しい写しを見る（つなぐ部品を作り直したとき）。前の写しの知らせは外す</summary>
    public void Attach(PropertiesStore store)
    {
        if (_store is not null) _store.Changed -= OnChanged;
        _store = store;
        store.Changed += OnChanged;
        Show(store.Snapshot());
    }

    private void OnChanged(PropertyChange change) => Show(_store?.Snapshot());

    private void Show(Properties? p)
    {
        var text = PropertiesText.Format(p);
        // 書き直しても、読んでいた所が先頭に戻らないようにする
        var at = _text.SelectionStart;
        _text.Text = text.Replace("\n", Environment.NewLine, StringComparison.Ordinal).Replace("\r\r", "\r", StringComparison.Ordinal);
        _text.SelectionStart = Math.Min(at, _text.TextLength);
    }

    private async Task ReloadAsync()
    {
        if (_store is null)
        {
            _message.Text = "つないでいません。";
            return;
        }
        try
        {
            await _store.RefreshAsync();
            _message.Text = $"読み直しました（{DateTime.Now:HH:mm:ss}）";
        }
        catch (PyokominRequestException e)
        {
            _message.Text = e.Code == "notOpen" ? "つないでいません。" : $"読み直せませんでした（{e.Code}）";
        }
    }
}

/// <summary>
/// 設定の窓の「届いたイベント」の欄（解説 docs/events-and-properties.md）。直近 200 通を新しい順に並べ、選ぶと届いた JSON をそのまま出す。
/// 窓の中だけ（記録のファイルには書かない・本文と名前が入るため）
/// </summary>
public sealed class EventsPage : UserControl
{
    private readonly RecentEvents _events = new();
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
    };

    private readonly TextBox _json = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false,
        BackColor = SystemColors.Window,
        Font = new Font(FontFamily.GenericMonospace, 9.5f),
    };

    private PropertiesStore? _store;
    private PyokominClient? _client;

    public EventsPage()
    {
        _list.Columns.Add("時刻", 90);
        _list.Columns.Add("種類", 150);
        _list.Columns.Add("配信", 120);
        _list.Columns.Add("test.label", 110);
        _list.Columns.Add("resent", 70);
        _list.Columns.Add("dropped", 90);
        _list.SelectedIndexChanged += (_, _) =>
        {
            _json.Text = _list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is RecentEvent e
                ? (e.Json ?? "（届いた文字を覚えていません）").Replace("\n", Environment.NewLine, StringComparison.Ordinal)
                : "";
        };
        var clear = new Button { Text = "消す", AutoSize = true };
        clear.Click += (_, _) =>
        {
            _events.Clear();
            _list.Items.Clear();
            _json.Text = "";
        };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        top.Controls.AddRange([clear, new Label
        {
            Text = $"直近 {RecentEvents.DefaultMax} 通（新しい順）。行を選ぶと、届いた JSON をそのまま出します。窓の中だけで、記録には書きません。",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(8, 8, 0, 0),
        }]);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 220 };
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_json);
        Controls.Add(split);
        Controls.Add(top);
    }

    /// <summary>新しい写しとつなぐ部品を見る（つなぐ部品を作り直したとき）。前の知らせは外す</summary>
    public void Attach(PropertiesStore store, PyokominClient client)
    {
        if (_store is not null) _store.EventReceived -= OnEvent;
        if (_client is not null) _client.RawMessage -= OnRaw;
        _store = store;
        _client = client;
        // 届いた文字は写しのイベントより先に来る（つなぐ部品が文字を記録に出してから読むため）
        client.RawMessage += OnRaw;
        store.EventReceived += OnEvent;
    }

    private void OnRaw(RawMessage raw)
    {
        if (!raw.Outgoing) _events.AddRaw(raw.Text);
    }

    private void OnEvent(PyokominEvent ev)
    {
        var e = _events.Add(ev, DateTimeOffset.Now);
        var row = new ListViewItem([e.At.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture), e.Type, e.Stream, e.TestLabel, e.Resent ? "はい" : "", e.Dropped?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""]) { Tag = e };
        _list.Items.Insert(0, row);
        while (_list.Items.Count > _events.Max) _list.Items.RemoveAt(_list.Items.Count - 1);
    }
}
