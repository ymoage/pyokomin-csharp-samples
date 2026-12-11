using Pyokomin.Client;

namespace Pyokomin.Tray;

/// <summary>
/// 常駐の土台（解説 docs/tray.md）。タスクトレイのアイコン・設定の窓・つなぐ部品の持ち回り・記録をまとめる。
/// アプリは <see cref="Run"/> を呼び、<see cref="ClientCreated"/> でイベントの聞き手を付ける
/// </summary>
/// <typeparam name="TApp">アプリごとの設定（settings.json の app の欄）</typeparam>
public sealed class TrayApp<TApp> : ApplicationContext where TApp : new()
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _connectItem;
    private readonly ToolStripSeparator _appItemsEnd = new();
    private readonly StartupRegistration _startup;
    private string? _statusNote;
    private readonly SettingsStore<TApp> _store;
    private readonly KeyVault _vault;
    private readonly SynchronizationContext _ui;
    private PyokominClient? _client;
    private ClientState _lastState = ClientState.Idle;
    private bool _exiting;
    private readonly PropertiesPage _propertiesPage = new();
    private readonly EventsPage _eventsPage = new();

    private TrayApp(AppPaths paths, string displayName, Icon? icon)
    {
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("画面の線で作ってください");
        Paths = paths;
        DisplayName = displayName;
        Log = new AppLog(paths.LogFolder);
        _store = new SettingsStore<TApp>(paths.SettingsFile, Log);
        _vault = new KeyVault(paths.KeyFile, Log);
        Settings = _store.Load();

        SettingsWindow = new SettingsForm($"{displayName} の設定");
        SettingsWindow.SaveRequested += OnSaveRequested;

        _connectItem = new ToolStripMenuItem("つなぐ", null, async (_, _) => await ToggleAsync());
        var menu = new ContextMenuStrip();
        menu.Items.Add("設定", null, (_, _) => ShowSettings());
        menu.Items.Add(_connectItem);
        // アプリが足す項目（AddMenuItem）は、ここ（つなぐ／切る と区切り線の間）に入る
        menu.Items.Add(_appItemsEnd);
        menu.Items.Add("終わる", null, async (_, _) => await ExitAsync());
        _icon = new NotifyIcon
        {
            Icon = icon ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowSettings();
        _startup = new StartupRegistration(new WindowsStartupRegistry(), paths.AppName, Environment.ProcessPath ?? Application.ExecutablePath);
        ShowState(new ClientStatus(ClientState.Idle));
    }

    /// <summary>置き場所</summary>
    public AppPaths Paths { get; }

    /// <summary>画面に出す名前</summary>
    public string DisplayName { get; }

    /// <summary>記録</summary>
    public AppLog Log { get; }

    /// <summary>いまの設定</summary>
    public TraySettings<TApp> Settings { get; private set; }

    /// <summary>設定の窓（アプリごとの欄は <see cref="SettingsForm.AddPage"/> で足す）</summary>
    public SettingsForm SettingsWindow { get; }

    /// <summary>いまのつなぐ部品（つないでいなければ null）</summary>
    public PyokominClient? Client => _client;

    /// <summary>
    /// プロパティの写し（つなぐ部品と一緒に作り、<see cref="ClientCreated"/> より前に用意する・つないでいなければ null）。
    /// アプリは自分で写しを作らず、これを読む。イベントもつなぐ部品ではなく、写しの EventReceived を聞く（解説 docs/events-and-properties.md）
    /// </summary>
    public PropertiesStore? Properties { get; private set; }

    /// <summary>
    /// いまの様子に添える一言（「止めています」など・無ければ null）。トレイの説明と設定の窓の「いまの様子」の両方に出る
    /// </summary>
    public string? StatusNote
    {
        get => _statusNote;
        set
        {
            _statusNote = value;
            ShowState(_client is null ? new ClientStatus(ClientState.Idle) : new ClientStatus(_lastState));
        }
    }

    /// <summary>
    /// トレイのメニューに項目を足す（解説 docs/tray.md）。「つなぐ／切る」と区切り線の間に、足した順で並ぶ。
    /// 返した項目の Text・Checked・Enabled は、アプリが替えてよい。押されたときの <paramref name="onClick"/> が投げても、記録して続ける
    /// </summary>
    public ToolStripMenuItem AddMenuItem(string text, Action onClick)
    {
        ArgumentNullException.ThrowIfNull(onClick);
        var item = new ToolStripMenuItem(text, null, (_, _) =>
        {
            try
            {
                onClick();
            }
            catch (Exception e)
            {
                Log.Error("メニューの項目が失敗した", e);
            }
        });
        var menu = _icon.ContextMenuStrip!;
        menu.Items.Insert(menu.Items.IndexOf(_appItemsEnd), item);
        return item;
    }

    /// <summary>つなぐ部品を作った（つなぐ前）。ここでイベントの聞き手を付ける。聞き手は画面の線で呼ばれる</summary>
    public event Action<PyokominClient>? ClientCreated;

    /// <summary>
    /// 常駐を始める。二つ目の起動なら一つ目の設定の窓を前に出させて、すぐ終わる。
    /// <paramref name="setup"/> で聞き手と、アプリごとの欄を付ける
    /// </summary>
    /// <returns>終了コード（0）</returns>
    public static int Run(string appName, string displayName, Action<TrayApp<TApp>> setup, Icon? icon = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        TrayApp<TApp>? app = null;
        using var single = SingleInstance.TryStart(appName, () => app?.PostShowSettings());
        if (single is null) return 0;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        app = new TrayApp<TApp>(new AppPaths(appName), displayName, icon);
        app.Log.Info("起動した");
        setup(app);
        // 共通の欄（Pyokomin の様子・届いたイベント）は、アプリの欄のあとに並べる
        app.SettingsWindow.AddPage("Pyokomin の様子", app._propertiesPage);
        app.SettingsWindow.AddPage("届いたイベント", app._eventsPage);
        app.Start();
        Application.Run(app);
        app.Log.Info("終わった");
        return 0;
    }

    /// <summary>
    /// アプリごとの設定を変えて保存する。書けなければ false（記録に1行・いまの設定は変えたまま使う）
    /// </summary>
    public bool SaveApp(TApp appSettings)
    {
        Settings = Settings with { App = appSettings };
        return _store.TrySave(Settings);
    }

    /// <summary>設定の窓を出す</summary>
    public void ShowSettings()
    {
        SettingsWindow.Fill(Settings.Connection, _vault.HasKey);
        ShowState(_client is null ? new ClientStatus(ClientState.Idle) : new ClientStatus(_lastState));
        SettingsWindow.Bring();
    }

    private void PostShowSettings() => _ui.Post(_ => ShowSettings(), null);

    /// <summary>起動したとき: 鍵かつなぐ先が無ければ設定の窓を開く。あれば（起動したらつなぐなら）つなぐ</summary>
    private void Start()
    {
        // 起動したときにも登録を合わせる（exe を動かしたら道を書き直す・切ってあって値が残っていれば消す・同じなら書かない）
        ApplyStartup();
        if (!_vault.HasKey || !Settings.Connection.TryGetUri(out _))
        {
            Log.Info("鍵かつなぐ先がまだ無いので、設定の窓を開いた");
            ShowSettings();
            return;
        }
        if (Settings.Connection.ConnectOnStart) StartClient();
    }

    // 窓のボタンから呼ぶ（async void なので、ここで投げると誰も拾わずアプリごと落ちる。全部ここで受ける）
    private async void OnSaveRequested(ConnectionSettings connection, string? pastedKey)
    {
        try
        {
            if (!Save(connection, pastedKey)) return;
            await StopClientAsync();
            StartClient();
        }
        catch (Exception e)
        {
            Log.Error("保存してつなぎ直すのが失敗した", e);
            SettingsWindow.SetMessage("保存してつなぎ直せませんでした。");
        }
    }

    /// <summary>窓の中身を保存する。保存できなかったら窓にわけを出して false（つなぎ直さない）</summary>
    private bool Save(ConnectionSettings connection, string? pastedKey)
    {
        if (!connection.TryGetUri(out _))
        {
            SettingsWindow.SetMessage("つなぐ先の形が違います。Pyokomin の設定の「連携」に出ている ws:// で始まる文字をそのまま貼ってください。");
            return false;
        }
        if (pastedKey is not null)
        {
            switch (_vault.Save(pastedKey))
            {
                case KeySaveResult.BadForm:
                    SettingsWindow.SetMessage("鍵の形が違います。Pyokomin の設定の「連携」で作った鍵をそのまま貼ってください。");
                    return false;
                case KeySaveResult.Failed:
                    SettingsWindow.SetMessage("鍵を保存できませんでした。");
                    return false;
                default:
                    Log.Info("鍵を保存した");
                    break;
            }
        }
        if (!_vault.HasKey)
        {
            SettingsWindow.SetMessage("鍵を貼ってください。");
            return false;
        }
        var next = Settings with { Connection = connection };
        if (!_store.TrySave(next))
        {
            SettingsWindow.SetMessage("保存できませんでした。");
            return false;
        }
        Settings = next;
        Log.Info("設定を保存した");
        SettingsWindow.SetKeyState(true);
        SettingsWindow.SetMessage("保存しました。つなぎ直します。");
        // 登録が書けなくても、つなぐのは続ける（窓の文は登録の失敗の文に替わる）
        ApplyStartup();
        return true;
    }

    // メニューから呼ぶ（async void の先なので、ここで全部受ける）
    private async Task ToggleAsync()
    {
        try
        {
            if (_client is null) StartClient();
            else await StopClientAsync();
        }
        catch (Exception e)
        {
            Log.Error("つなぐ・切るが失敗した", e);
        }
    }

    private void StartClient()
    {
        if (_client is not null || _exiting) return;
        var token = _vault.Load();
        if (token is null || !Settings.Connection.TryGetUri(out var uri))
        {
            Log.Warn("鍵が読めないか、つなぐ先の形が違うので、つながなかった");
            ShowState(new ClientStatus(ClientState.Stopped, Reason: "鍵が読めません。設定の窓で鍵を貼り直してください"));
            ShowSettings();
            return;
        }
        var client = new PyokominClient(new PyokominClientOptions { Url = uri, Token = token, CallbackContext = _ui });
        client.StatusChanged += OnStatus;
        client.HandlerFailed += e => Log.Error("聞き手が失敗した", e);
        _client = client;
        // 写しは、アプリの聞き手より先につなぐ部品を聞く（写しに当ててからアプリへ流す）
        Properties = new PropertiesStore(client);
        _propertiesPage.Attach(Properties);
        _eventsPage.Attach(Properties, client);
        try
        {
            ClientCreated?.Invoke(client);
        }
        catch (Exception e)
        {
            // アプリの用意が失敗しても土台は止めない（記録して、つなぐのは続ける）
            Log.Error("つなぐ部品の用意が失敗した", e);
        }
        client.Connect();
    }

    private async Task StopClientAsync()
    {
        var client = _client;
        if (client is null) return;
        _client = null;
        await client.DisposeAsync();
        client.StatusChanged -= OnStatus;
        ShowState(new ClientStatus(ClientState.Closed));
    }

    private void OnStatus(ClientStatus status)
    {
        if (status.State != _lastState)
        {
            // 様子と閉じたときの番号だけ（理由の文は書かない）
            Log.Info(status.Code is null ? $"様子: {status.State}" : $"様子: {status.State}（{status.Code}）");
        }
        ShowState(status);
    }

    private void ShowState(ClientStatus status)
    {
        _lastState = status.State;
        var text = StatusText(status);
        if (_statusNote is { Length: > 0 } note) text = $"{text}・{note}";
        _icon.Text = Fit($"{DisplayName}: {text}");
        _connectItem.Text = _client is null ? "つなぐ" : "切る";
        SettingsWindow.SetStatus(text);
    }

    /// <summary>登録を書けなかったときの窓の文</summary>
    internal const string StartupFailedText = "Windows の起動と一緒に起動する登録を書けませんでした。";

    /// <summary>Windows の起動と一緒に起動する登録を、設定に合わせる。失敗したら記録に1行（道は書かない）と窓の文を出して false</summary>
    private bool ApplyStartup()
    {
        var result = _startup.Apply(Settings.Connection.StartWithWindows);
        switch (result)
        {
            case StartupResult.Written:
                Log.Info("Windows の起動と一緒に起動する登録を書いた");
                return true;
            case StartupResult.Removed:
                Log.Info("Windows の起動と一緒に起動する登録を消した");
                return true;
            case StartupResult.Failed:
                Log.Warn($"Windows の起動と一緒に起動する登録を合わせられなかった（{_startup.LastFailure}）");
                SettingsWindow.SetMessage(StartupFailedText);
                return false;
            default:
                return true;
        }
    }

    /// <summary>様子を人の言葉に</summary>
    internal static string StatusText(ClientStatus s) => s.State switch
    {
        ClientState.Idle => "つないでいません",
        ClientState.Connecting => "つないでいます…",
        ClientState.Open => "つながっています",
        ClientState.Waiting => s.RetryIn is { } wait
            ? $"切れました。{Math.Ceiling(wait.TotalSeconds)} 秒後につなぎ直します"
            : "切れました。つなぎ直します",
        ClientState.Stopped => s.Reason ?? "止まりました",
        ClientState.Closed => "切りました",
        _ => s.State.ToString(),
    };

    /// <summary>トレイのアイコンの説明は 127 文字まで</summary>
    internal static string Fit(string text) => text.Length <= 127 ? text : text[..126] + "…";

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            await StopClientAsync();
        }
        catch (Exception e)
        {
            Log.Error("終わるときに切れなかった", e);
        }
        finally
        {
            // 切るのが失敗しても、必ず終わる
            _icon.Visible = false;
            _icon.Dispose();
            SettingsWindow.Dispose();
            ExitThread();
        }
    }
}
