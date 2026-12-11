namespace Pyokomin.Tray;

/// <summary>
/// 設定の窓の枠（解説 docs/tray.md）。共通の「つなぐ」欄と、アプリごとの欄（<see cref="AddPage"/>）。
/// 保存した鍵は出さない（「鍵は保存済み」と、貼り直す欄だけ）。閉じても捨てずに隠す（トレイからまた開く）
/// </summary>
public sealed class SettingsForm : Form
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TextBox _url = new() { Dock = DockStyle.Fill, PlaceholderText = "ws://127.0.0.1:<番号>/api/v1/events" };
    private readonly Label _keyState = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly TextBox _key = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly CheckBox _connectOnStart = new() { Text = "起動したらつなぐ", AutoSize = true };
    private readonly CheckBox _startWithWindows = new() { Text = "Windows の起動と一緒に起動する", AutoSize = true };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(440, 0) };
    private readonly Label _message = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText };

    public SettingsForm(string title)
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        // アプリの欄（読み上げのレーンの表など）が入る大きさ
        ClientSize = new Size(820, 700);
        MinimumSize = new Size(560, 420);
        ShowInTaskbar = true;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12), AutoSize = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(grid, "つなぐ先", _url);
        AddRow(grid, "連携の鍵", _keyState);
        AddRow(grid, "", _key);
        AddRow(grid, "", new Label
        {
            Text = "Pyokomin の設定の「連携」で作った鍵を貼ります。貼り直すときだけ入れてください（保存した鍵はここに出しません）。",
            AutoSize = true,
            MaximumSize = new Size(620, 0),
            ForeColor = SystemColors.GrayText,
        });
        AddRow(grid, "", _connectOnStart);
        AddRow(grid, "", _startWithWindows);
        AddRow(grid, "いまの様子", _status);
        AddRow(grid, "", _message);

        var connectPage = new TabPage("つなぐ");
        connectPage.Controls.Add(grid);
        _tabs.TabPages.Add(connectPage);

        var save = new Button { Text = "保存してつなぐ", AutoSize = true };
        save.Click += (_, _) => OnSave();
        var close = new Button { Text = "閉じる", AutoSize = true };
        close.Click += (_, _) => Hide();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        buttons.Controls.Add(close);
        buttons.Controls.Add(save);
        AcceptButton = save;
        CancelButton = close;
        // 「保存してつなぐ」は「つなぐ」の欄の物。ほかの欄（効果音・読み上げ）では隠す（どのボタンが何を保存するか迷わないように）
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            var onConnect = _tabs.SelectedIndex == 0;
            save.Visible = onConnect;
            AcceptButton = onConnect ? save : null;
        };

        Controls.Add(_tabs);
        Controls.Add(buttons);
    }

    /// <summary>「保存してつなぐ」を押した。新しい鍵は貼ったときだけ（貼っていなければ null）</summary>
    public event Action<ConnectionSettings, string?>? SaveRequested;

    /// <summary>アプリごとの欄を足す</summary>
    public void AddPage(string title, Control content)
    {
        content.Dock = DockStyle.Fill;
        var page = new TabPage(title);
        page.Controls.Add(content);
        _tabs.TabPages.Add(page);
    }

    /// <summary>欄に今の設定を入れる。鍵の欄は空にする（保存済みかだけ出す）</summary>
    public void Fill(ConnectionSettings settings, bool hasKey)
    {
        _url.Text = settings.Url;
        _connectOnStart.Checked = settings.ConnectOnStart;
        _startWithWindows.Checked = settings.StartWithWindows;
        _key.Text = "";
        SetKeyState(hasKey);
        _message.Text = "";
    }

    /// <summary>鍵が保存されているかを出す</summary>
    public void SetKeyState(bool hasKey) =>
        _keyState.Text = hasKey ? "鍵は保存済みです" : "鍵はまだありません";

    /// <summary>いまの様子を出す</summary>
    public void SetStatus(string text) => _status.Text = text;

    /// <summary>保存の結果やまちがいを出す</summary>
    public void SetMessage(string text) => _message.Text = text;

    /// <summary>窓を出して前に持ってくる</summary>
    public void Bring()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 利用者が閉じたときは隠すだけ（アプリを終えるときは捨てる）
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    private void OnSave()
    {
        var settings = new ConnectionSettings { Url = _url.Text.Trim(), ConnectOnStart = _connectOnStart.Checked, StartWithWindows = _startWithWindows.Checked };
        var pasted = _key.Text.Trim();
        SaveRequested?.Invoke(settings, pasted.Length == 0 ? null : pasted);
        _key.Text = "";
    }

    private static void AddRow(TableLayoutPanel grid, string label, Control control)
    {
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) });
        control.Margin = new Padding(0, 4, 0, 4);
        grid.Controls.Add(control);
    }
}
