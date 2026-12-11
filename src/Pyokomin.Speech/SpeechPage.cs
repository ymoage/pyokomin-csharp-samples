using System.ComponentModel;
using System.Globalization;

namespace Pyokomin.Speech;

/// <summary>
/// 設定の窓の「読み上げ」の欄（解説 docs/speech.md）。読み上げ先の番地・レーンごとの声・文の型・本文の読み方
/// </summary>
public sealed class SpeechPage : UserControl
{
    private const int ColLane = 0;
    private const int ColRead = 1;
    private const int ColEngine = 2;
    private const int ColVoice = 3;
    private const int ColSpeed = 4;
    private const int ColVolume = 5;
    private const int ColState = 6;

    /// <summary>速さの列の見出し（範囲を見せる）</summary>
    internal const string SpeedHeader = "速さ（0.5〜2）";

    /// <summary>音量の列の見出し（範囲を見せる）</summary>
    internal const string VolumeHeader = "音量（0〜100）";

    /// <summary>見出しを名前と範囲の2行にする（範囲の括弧は半角にして、ほかの列を狭めずに収める）</summary>
    internal static string TwoLines(string header) =>
        header.Replace("（", "\n(", StringComparison.Ordinal).Replace("）", ")", StringComparison.Ordinal);

    /// <summary>欄を変えて、まだ保存していないときに出す言葉</summary>
    internal const string DirtyText = Pyokomin.Tray.SaveTexts.Dirty;

    /// <summary>止めている間に［試しに読む］を押したときの言葉</summary>
    internal const string PausedTryText = "読み上げを止めています。再開すると試せます";

    /// <summary>つないでいないとき（レーンの一覧がまだ無いとき）に出す言葉</summary>
    internal const string NotConnectedHint = "つなぐと、レーンの一覧から選べます。";

    /// <summary>呼び名を選んでいるのに、つないだ鍵が呼び名を含めないときの文（§4-4 の3）</summary>
    internal const string NicknameMissingText = "この鍵では呼び名が届きません。Pyokomin の設定の『連携』で、鍵の『呼び名を含める』を入れてください";

    /// <summary>名前の読み方の選び肢（並びは <see cref="SpeechNameMode"/> の順）</summary>
    internal static readonly IReadOnlyList<(SpeechNameMode Mode, string Text)> NameModeNames =
    [
        (SpeechNameMode.Handle, "@ハンドル"),
        (SpeechNameMode.NicknameOrHandle, "呼び名があれば呼び名（無ければ @ハンドル）"),
        (SpeechNameMode.None, "名前を読まない"),
    ];

    /// <summary>呼び名が届かないわけを出すか（呼び名を選んでいて、つないだ鍵が呼び名を含めないとき・つないでいなければ出さない）</summary>
    internal static bool ShowNicknameHint(SpeechNameMode mode, bool? nicknameIncluded) =>
        mode == SpeechNameMode.NicknameOrHandle && nicknameIncluded == false;

    // 選べるレーンの名前（いま開いている配信の物・LaneCatalog から）
    private IReadOnlyList<string> _laneNames = [];
    private bool _connected;

    /// <summary>メインのレーン（仕様書の main: true・Pyokomin の画面の「すべて」のタブ）の行に出す名前（§3b の6・画面では「メイン」と呼ばない）</summary>
    internal const string MainLabel = "すべて";

    /// <summary>読み上げ先の画面の言葉</summary>
    internal static readonly IReadOnlyList<(EngineKind Kind, string Text)> EngineNames =
    [
        (EngineKind.Voicevox, "VOICEVOX など"),
        (EngineKind.Windows, "Windows の声"),
        (EngineKind.Coeiroink, "COEIROINK"),
        (EngineKind.Bouyomi, "棒読みちゃん"),
    ];

    private readonly ComboBox _voicevox = new() { Width = 220 };
    private readonly TextBox _coeiroink = new() { Width = 220 };
    private readonly TextBox _bouyomi = new() { Width = 220 };
    private readonly DataGridView _grid;
    private readonly TextBox _normal = new() { Dock = DockStyle.Fill };
    private readonly TextBox _superchat = new() { Dock = DockStyle.Fill };
    private readonly TextBox _sticker = new() { Dock = DockStyle.Fill };
    private readonly TextBox _join = new() { Dock = DockStyle.Fill };
    private readonly TextBox _milestone = new() { Dock = DockStyle.Fill };
    private readonly TextBox _gift = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _nameMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400 };
    private readonly Label _nicknameHint = new() { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(700, 0), Text = NicknameMissingText, Visible = false };
    // 型の欄は、選んでいる読み方の組を見せる（名前を読むときの組と、名前を読まないときの組）
    private SpeechTemplates _namedTemplates = new();
    private SpeechTemplates _noNameTemplates = SpeechTemplates.NoNameDefaults;
    private SpeechNameMode _shownMode = SpeechNameMode.Handle;
    private bool? _nicknameIncluded;
    private readonly CheckBox _readEmoji = new() { Text = "絵文字を名前で読む", AutoSize = true };
    private readonly CheckBox _readLinks = new() { Text = "リンクを「リンク」と読む", AutoSize = true };
    private readonly CheckBox _playOnTest = new() { Text = "テストの配信でも読む", AutoSize = true };
    private readonly CheckBox _testOnly = new() { Text = "テストの配信が開いている間は、テストの配信だけで読む", AutoSize = true };
    private readonly CheckBox _readTestEvent = new() { Text = "Pyokomin の［テストを送る］を読む（「すべて」の行の声）", AutoSize = true };
    private readonly CheckBox _kindNormal = new() { Text = "普通の発言", AutoSize = true };
    private readonly CheckBox _kindSuperchat = new() { Text = "スパチャ", AutoSize = true };
    private readonly CheckBox _kindSticker = new() { Text = "ステッカー", AutoSize = true };
    private readonly CheckBox _kindJoin = new() { Text = "メンバー加入", AutoSize = true };
    private readonly CheckBox _kindMilestone = new() { Text = "メンバー継続", AutoSize = true };
    private readonly CheckBox _kindGift = new() { Text = "ギフト", AutoSize = true };
    private readonly TextBox _mutedWords = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 300, Height = 70, AcceptsReturn = true };
    private readonly TextBox _mutedHandles = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 300, Height = 70, AcceptsReturn = true };
    private readonly NumericUpDown _repeatSeconds = new() { Minimum = 0, Maximum = 3600, Width = 70 };
    private readonly NumericUpDown _maxLength = new() { Minimum = 0, Maximum = 1000, Width = 70 };
    private readonly NumericUpDown _queueMax = new() { Minimum = 1, Maximum = 500, Width = 70 };
    // いまの様子は高さを変えない（数が変わるたびに背が伸び縮みすると、下の欄が上下に動くため・5 行ぶん）
    private readonly Label _status = new() { AutoSize = false, AutoEllipsis = true, Text = "まだ読んでいません" };
    private readonly Label _laneHint = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = NotConnectedHint };
    private readonly Label _message = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(560, 0) };
    // 表のすぐ上にいつも出す注意（帯の文 _message とは別の部品・状態で出し分けない）
    private readonly Label _mainNote = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = MainReadNote, Margin = new Padding(0, 0, 0, 4) };
    private readonly Label _dirty = new() { AutoSize = true, ForeColor = Color.Firebrick, Text = DirtyText, Visible = false };

    // 欄の中身（スクロールする所）。保存の帯はスクロールしない下に置く
    private readonly NoAutoScrollPanel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };

    // 保存した値（Fill した値）の形。欄の今の値と比べて「保存していない変更があります」を出す
    private string _baseline = "";
    private bool _filling;
    private bool _isDirty;

    // 読み上げ先ごとの声の一覧（窓を開いたとき・［読み直す］で毎回聞く）
    private readonly Dictionary<EngineKind, IReadOnlyList<VoiceChoice>> _voices = [];
    private Func<LaneVoice, bool> _laneExists = _ => true;

    public SpeechPage()
    {
        _status.Height = (_status.Font.Height + 2) * 5;
        _nameMode.Items.AddRange([.. NameModeNames.Select(n => (object)n.Text)]);
        _nameMode.SelectedIndex = 0;
        _nameMode.SelectedIndexChanged += (_, _) => OnNameModeChanged();
        _grid = new DataGridView
        {
            AllowUserToAddRows = false,
            BackgroundColor = SystemColors.Window,
            ScrollBars = ScrollBars.Vertical, // 横に流さない（列は窓の幅に合わせて詰める）
            BorderStyle = BorderStyle.FixedSingle,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "レーン", FillWeight = 100, MinimumWidth = 120 });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "読む", FillWeight = 40, MinimumWidth = 52 });
        _grid.Columns.Add(new DataGridViewComboBoxColumn
        {
            HeaderText = "読み上げ先",
            DataSource = EngineNames.Select(e => new Item<EngineKind>(e.Kind, e.Text)).ToList(),
            ValueMember = nameof(Item<EngineKind>.Value),
            DisplayMember = nameof(Item<EngineKind>.Text),
            ValueType = typeof(EngineKind),
            FillWeight = 110,
            MinimumWidth = 150,
        });
        _grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "声", FillWeight = 170, MinimumWidth = 150 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = TwoLines(SpeedHeader), FillWeight = 40, MinimumWidth = 76, SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = TwoLines(VolumeHeader), FillWeight = 40, MinimumWidth = 82, SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "", ReadOnly = true, FillWeight = 110 });
        // 見出しは2行まで（速さと音量は、名前と範囲を2行に分けて、列を広げずに範囲まで見せる）
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _grid.ColumnHeadersHeight = _grid.ColumnHeadersHeight * 2 - 4;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _grid.DataError += (_, e) => e.ThrowException = false;
        _grid.RowsAdded += (_, _) => FitGridHeight();
        _grid.RowsRemoved += (_, _) => FitGridHeight();
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.CurrentCell?.ColumnIndex is ColEngine or ColRead or ColLane) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == ColEngine) FillVoiceCell(_grid.Rows[e.RowIndex], null);
            if (e.RowIndex >= 0 && e.ColumnIndex == ColLane) RefreshStates();
            UpdateDirty();
        };
        _grid.RowsAdded += (_, _) => UpdateDirty();
        _grid.RowsRemoved += (_, _) => UpdateDirty();
        // 速さと音量は、欄を離れたときに範囲を見る（保存まで待たない）
        _grid.CellValidated += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex is ColSpeed or ColVolume) CheckLevelCell(_grid.Rows[e.RowIndex].Cells[e.ColumnIndex]);
        };

        foreach (var c in EngineAddresses.VoicevoxCandidates) _voicevox.Items.Add(c);

        var addresses = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 };
        var reload = new Button { Text = "声の一覧を読み直す", AutoSize = true };
        reload.Click += async (_, _) => await ReloadVoicesAsync();
        AddRow(addresses, "VOICEVOX など", _voicevox, reload);
        AddRow(addresses, "COEIROINK", _coeiroink, null);
        AddRow(addresses, "棒読みちゃん", _bouyomi, null);

        var laneTools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        var addLane = new Button { Text = "レーンを足す", AutoSize = true };
        addLane.Click += (_, _) => AddUnusedLane();
        var removeLane = new Button { Text = "レーンを消す", AutoSize = true };
        removeLane.Click += (_, _) => RemoveLane();
        var policy = new Button { Text = "選んだ行の声の規約を見る", AutoSize = true };
        policy.Click += async (_, _) => await ShowPolicyAsync();
        var credits = new Button { Text = "クレジットをコピー", AutoSize = true };
        credits.Click += async (_, _) => await CopyCreditsAsync();
        var tryRead = new Button { Text = "試しに読む", AutoSize = true };
        tryRead.Click += (_, _) => OnTry();
        laneTools.Controls.AddRange([addLane, removeLane, tryRead, policy, credits]);

        // 最後の行が枠の線にかからないよう、下に余白を取る
        var templates = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 0, 0, 12) };
        templates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        templates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(templates, "通常", _normal, null);
        AddRow(templates, "スパチャ", _superchat, null);
        AddRow(templates, "ステッカー", _sticker, null);
        AddRow(templates, "メンバー加入", _join, null);
        AddRow(templates, "メンバー継続", _milestone, null);
        AddRow(templates, "ギフト", _gift, null);

        // 1行目は読み方の切り替え、2行目は数（ひとまとまりで折り返す）
        var switches = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        switches.Controls.AddRange([_readEmoji, _readLinks, _playOnTest, _testOnly, _readTestEvent]);
        // テストの配信の2つの選びは次の行に、［テストを送る］はその次の行に
        switches.SetFlowBreak(_readLinks, true);
        switches.SetFlowBreak(_testOnly, true);
        var options = new TableLayoutPanel { AutoSize = true, ColumnCount = 1 };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        options.Controls.Add(switches);
        options.Controls.Add(Group(Inline("長い文は"), _maxLength, Inline("字で切る")));
        options.Controls.Add(Group(Inline("読む前に待つのは"), _queueMax, Inline("件まで（超えたら古い発言から捨てて追いつく）")));
        options.Controls.Add(new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Text = "スパチャ・ステッカー・メンバーは捨てません。読んでいる途中の発言も切りません。",
            Padding = new Padding(4, 0, 4, 4),
        });

        // 読む物の絞り（§4-4 の2）
        var kinds = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        kinds.Controls.AddRange([_kindNormal, _kindSuperchat, _kindSticker, _kindJoin, _kindMilestone, _kindGift]);
        var muted = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
        muted.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        muted.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddRow(muted, "読まない言葉（1行に1つ）", _mutedWords, null);
        AddRow(muted, "読まない人（@ハンドル・1行に1人）", _mutedHandles, null);
        // 最後の行が枠の線にかからないよう、下に余白を取る
        var filters = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(0, 0, 0, 16) };
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filters.Controls.Add(Note("読む種類（外した種類は読みません）"));
        filters.Controls.Add(kinds);
        filters.Controls.Add(muted);
        filters.Controls.Add(Group(Inline("同じ人の同じ文は"), _repeatSeconds, Inline("秒の間、2回目から読まない（普通の発言だけ・0 で見ない）")));

        // 保存の帯: スクロールしても見える下に置く（欄の一番下だと、変えたあとに押し忘れる・どの時点で効いたか分からない）
        var save = new Button { Text = "読み上げを保存", AutoSize = true };
        save.Click += (_, _) => OnSave();
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(8, 6, 8, 6) };
        _dirty.Margin = new Padding(8, 8, 0, 0);
        _message.Margin = new Padding(8, 8, 0, 0);
        bottom.Controls.AddRange([save, _dirty, _message]);

        // 上から1列に並べる（いまの様子は、捨てた数などに気づけるよう一番上）
        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(8),
        };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var c in new Control[]
        {
            Section("いまの様子", _status),
            Section("読み上げ先", addresses),
            Section("レーンごとの声", Note(LaneNote), _laneHint, _mainNote, _grid, laneTools),
            Section("文の型", Group(Inline("名前の読み方"), _nameMode), _nicknameHint,
                Note("{名前}・{本文}・{金額}・{月数}・{ギフトの数} を差し込めます。「名前を読まない」のときは、名前の無い型の組を見せて書き換えます。"), templates),
            Section("読み方", options),
            Section("読む物の絞り", Note("読まない言葉と読まない人は、スパチャやメンバーにもかかります。大文字小文字・全角半角は区別しません。"), filters),
        })
        {
            column.Controls.Add(c);
        }
        _scroll.Controls.Add(column);
        // 並べる順: 下の帯を先に決めてから、残りを欄にする（あとに足した物から並べる）
        Controls.Add(_scroll);
        Controls.Add(bottom);
        FitGridHeight();
        WatchChanges(column);
        _baseline = Snapshot();
    }

    /// <summary>レーンの表の上の説明</summary>
    internal const string LaneNote = "発言が複数のレーンに合ったら、合ったレーンの数だけ、それぞれの声で読みます（順はいまの配信のレーンの並び）。";

    /// <summary>レーンの表のすぐ上の注意（「すべて」の行の「読む」）</summary>
    internal const string MainReadNote = "「すべて」のレーンは全部の発言を受け取ります。ほかのレーンの声だけで読みたいときは、「すべて」の行の「読む」を外してください（外さないと、合った発言を2回読みます）。";

    /// <summary>表のすぐ上の注意の部品（試験で置き場所を見る）</summary>
    internal Label MainNoteLabel => _mainNote;

    /// <summary>欄の中身のスクロールする所（試験で位置を見る）</summary>
    internal ScrollableControl ScrollArea => _scroll;

    /// <summary>保存していない変更があるか</summary>
    internal bool IsDirty => _isDirty;

    /// <summary>保存した時刻を出す時計（試験で差し替える）</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>［試しに読む］。選んだ行のまだ保存していない値と読む文を渡し、帯に出す言葉を返す</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<LaneVoice, string, string>? TryRequested { get; set; }

    /// <summary>［試しに読む］で読む文</summary>
    internal static string TryText(LaneVoice lane) => lane.Main ? "「すべて」のレーンの声の試しです。" : $"{lane.LaneName}の声の試しです。";

    /// <summary>保存できたときの言葉</summary>
    internal static string SavedText(DateTimeOffset at) => $"保存しました（{at:HH:mm:ss}）。次に読む発言から新しい設定で読みます";

    /// <summary>欄を変えたら、保存していない変更があるかを見直す（表の外の欄）</summary>
    private void WatchChanges(Control root)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case DataGridView:
                    continue; // 表は CellValueChanged・RowsAdded・RowsRemoved で見る
                case TextBox t:
                    t.TextChanged += (_, _) => UpdateDirty();
                    break;
                case CheckBox b:
                    b.CheckedChanged += (_, _) => UpdateDirty();
                    break;
                case NumericUpDown n:
                    n.ValueChanged += (_, _) => UpdateDirty();
                    break;
                case ComboBox box:
                    box.TextChanged += (_, _) => UpdateDirty();
                    box.SelectedIndexChanged += (_, _) => UpdateDirty();
                    break;
            }
            WatchChanges(c);
        }
    }

    /// <summary>欄の今の値の形（保存した値と比べる用）。読めない欄があれば、読めない印（保存した値とは必ず違う）</summary>
    private string Snapshot() => ReadAll(out var error) is { } s
        ? System.Text.Json.JsonSerializer.Serialize(s)
        : "読めない欄: " + error;

    private void UpdateDirty()
    {
        if (_filling) return;
        _isDirty = Snapshot() != _baseline;
        _dirty.Visible = _isDirty;
    }

    /// <summary>速さと音量の欄を1つ見て、外れていれば欄に印を付けて帯で知らせる</summary>
    internal void CheckLevelCell(DataGridViewCell cell)
    {
        var text = cell.Value as string ?? "";
        var error = cell.ColumnIndex == ColSpeed ? SpeedError(text) : VolumeError(text);
        cell.ErrorText = error ?? "";
        if (error is not null) _message.Text = $"{cell.RowIndex + 1} 行目: {error}";
    }

    /// <summary>「読み上げを保存」。保存できたら true</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<SpeechSettings, bool>? SaveRequested { get; set; }

    /// <summary>声の一覧を聞く（読み上げ先ごと・番地は窓の今の値）</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<EngineKind, EngineAddresses, Task<IReadOnlyList<VoiceChoice>>>? VoicesRequested { get; set; }

    /// <summary>声の規約を読む</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<VoiceRef, EngineAddresses, Task<string?>>? PolicyRequested { get; set; }

    /// <summary>クレジットの文を作る（読む設定の行から）。読み上げ先につながらず作れなければ null</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<SpeechSettings, Task<string?>>? CreditsRequested { get; set; }

    /// <summary>欄に設定を入れる</summary>
    public void Fill(SpeechSettings s)
    {
        _filling = true;
        _voicevox.Text = s.Addresses.Voicevox;
        _coeiroink.Text = s.Addresses.Coeiroink;
        _bouyomi.Text = s.Addresses.Bouyomi;
        _grid.Rows.Clear();
        foreach (var lane in s.Lanes) AddLaneRow(lane);
        _namedTemplates = s.Templates;
        _noNameTemplates = s.NoNameTemplates;
        _shownMode = s.NameMode;
        _nameMode.SelectedIndex = Math.Max(0, NameModeNames.ToList().FindIndex(n => n.Mode == s.NameMode));
        ShowTemplates(CurrentTemplates());
        RefreshNicknameHint();
        _readEmoji.Checked = s.ReadEmoji;
        _readLinks.Checked = s.ReadLinks;
        _playOnTest.Checked = s.PlayOnTestStream;
        _testOnly.Checked = s.TestStreamOnlyWhileOpen;
        _readTestEvent.Checked = s.ReadTestEvent;
        _kindNormal.Checked = s.Kinds.Normal;
        _kindSuperchat.Checked = s.Kinds.Superchat;
        _kindSticker.Checked = s.Kinds.Sticker;
        _kindJoin.Checked = s.Kinds.Join;
        _kindMilestone.Checked = s.Kinds.Milestone;
        _kindGift.Checked = s.Kinds.Gift;
        _mutedWords.Text = string.Join(Environment.NewLine, s.MutedWords);
        _mutedHandles.Text = string.Join(Environment.NewLine, s.MutedHandles);
        _repeatSeconds.Value = Math.Clamp(s.RepeatSeconds, 0, 3600);
        _maxLength.Value = Math.Clamp(s.MaxLength, 0, 1000);
        _queueMax.Value = Math.Clamp(s.QueueMax, 1, 500);
        _message.Text = "";
        _filling = false;
        _baseline = Snapshot();
        UpdateDirty();
    }

    /// <summary>つないだ鍵が呼び名を含めるか（auth.ok の nickname・つないでいなければ null）</summary>
    public void SetNicknameIncluded(bool? included)
    {
        _nicknameIncluded = included;
        RefreshNicknameHint();
    }

    private void RefreshNicknameHint() => _nicknameHint.Visible = ShowNicknameHint(_shownMode, _nicknameIncluded);

    /// <summary>名前の読み方を替えた: 見せている組を覚えてから、新しい読み方の組を見せる</summary>
    private void OnNameModeChanged()
    {
        if (_nameMode.SelectedIndex < 0) return;
        var next = NameModeNames[_nameMode.SelectedIndex].Mode;
        if (next == _shownMode) return;
        if (_shownMode == SpeechNameMode.None) _noNameTemplates = ReadTemplates();
        else _namedTemplates = ReadTemplates();
        _shownMode = next;
        ShowTemplates(CurrentTemplates());
        RefreshNicknameHint();
    }

    private SpeechTemplates CurrentTemplates() => _shownMode == SpeechNameMode.None ? _noNameTemplates : _namedTemplates;

    private void ShowTemplates(SpeechTemplates t)
    {
        _normal.Text = t.Normal;
        _superchat.Text = t.Superchat;
        _sticker.Text = t.Sticker;
        _join.Text = t.Join;
        _milestone.Text = t.Milestone;
        _gift.Text = t.Gift;
    }

    private SpeechTemplates ReadTemplates() => new()
    {
        Normal = _normal.Text,
        Superchat = _superchat.Text,
        Sticker = _sticker.Text,
        Join = _join.Text,
        Milestone = _milestone.Text,
        Gift = _gift.Text,
    };

    /// <summary>いまの配信にそのレーンがあるかの引き方を替えて、行の印を出し直す</summary>
    public void SetLaneLookup(Func<LaneVoice, bool> laneExists)
    {
        _laneExists = laneExists;
        RefreshStates();
    }

    /// <summary>いまの様子（捨てた数・鍵の範囲・声が見つからない など）。同じ文なら入れ直さない</summary>
    public void SetStatus(string text)
    {
        if (_status.Text == text) return;
        _status.Text = text;
    }


    /// <summary>窓に出す前に、声の一覧を聞き直す</summary>
    public Task ReloadVoicesAsync() => ReloadVoicesCoreAsync();

    /// <summary>行の印（いまの配信にはありません）を出し直す</summary>
    public void RefreshStates()
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            var lane = ReadRow(row, out _);
            row.Cells[ColState].Value = lane is null || !_connected || _laneExists(lane) ? "" : "いまの配信にはありません"; // つないでいないときは出さない
        }
    }

    /// <summary>速さと音量の欄を読む。読めなければ null と、わけ</summary>
    internal static (double Speed, int Volume)? ParseLevels(string speed, string volume, out string? error)
    {
        error = SpeedError(speed) ?? VolumeError(volume);
        if (error is not null) return null;
        return (double.Parse(speed.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture),
            int.Parse(volume.Trim(), NumberStyles.None, CultureInfo.InvariantCulture));
    }

    /// <summary>速さの欄が読めなければ、わけ（読めれば null）</summary>
    internal static string? SpeedError(string speed) =>
        double.TryParse(speed.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) && s >= 0.5 && s <= 2
            ? null
            : "速さは 0.5〜2 で入れてください";

    /// <summary>音量の欄が読めなければ、わけ（読めれば null）</summary>
    internal static string? VolumeError(string volume) =>
        int.TryParse(volume.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= 100
            ? null
            : "音量は 0〜100 の整数で入れてください";

    private async Task ReloadVoicesCoreAsync()
    {
        if (VoicesRequested is null) return;
        var addresses = ReadAddresses();
        var failed = new List<string>();
        foreach (var (kind, text) in EngineNames)
        {
            try
            {
                _voices[kind] = await VoicesRequested(kind, addresses);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or UriFormatException)
            {
                _voices[kind] = [];
                failed.Add(text);
            }
        }
        // 声の一覧を読み直して、覚えた声が無い行に一覧の最初の声が入っても、利用者の変更ではないので印は出さない
        var wasDirty = IsDirty;
        _filling = true;
        foreach (DataGridViewRow row in _grid.Rows) FillVoiceCell(row, row.Cells[ColVoice].Tag as VoiceRef);
        _filling = false;
        if (!wasDirty) _baseline = Snapshot();
        UpdateDirty();
        _message.Text = failed.Count == 0 ? "声の一覧を読みました。" : $"声の一覧を読めなかった先: {string.Join("・", failed)}（起動していないかもしれません）";
    }

    private void AddLaneRow(LaneVoice lane)
    {
        var i = _grid.Rows.Add(lane.Main ? MainLabel : lane.LaneName ?? "", lane.Read, lane.Voice.Engine, "",
            lane.Speed.ToString(CultureInfo.InvariantCulture), lane.Volume.ToString(CultureInfo.InvariantCulture), "");
        var row = _grid.Rows[i];
        row.Tag = lane.Main;
        if (lane.Main) row.Cells[ColLane].ReadOnly = true;
        else row.Cells[ColLane] = LaneCell(lane.LaneName);
        FillVoiceCell(row, lane.Voice);
        RefreshStates();
    }

    /// <summary>
    /// 選べるレーンの名前を替える（つないでいないときは connected が false）。
    /// 各行の選び肢を作り直すが、選んでいる値は消さない（一覧に無ければ、その名前も選べるまま残す）
    /// </summary>
    public void SetLaneNames(IReadOnlyList<string> names, bool connected)
    {
        _laneNames = names;
        _connected = connected;
        _laneHint.Text = connected ? "" : NotConnectedHint;
        _laneHint.Visible = !connected;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is true || row.Cells[ColLane] is not DataGridViewComboBoxCell cell) continue;
            // いま選んでいる最中の欄は触らない（選び終わったあとの一覧の変化で作り直す）
            if (_grid.IsCurrentCellInEditMode && _grid.CurrentCell == cell) continue;
            var current = cell.Value as string;
            cell.Items.Clear();
            cell.Items.AddRange([.. Pyokomin.Tray.LaneChoices.With(names, current)]);
            cell.Value = current;
        }
        RefreshStates();
    }

    /// <summary>レーンを選ぶ欄（選び肢は一覧の名前に、いまの値を足した物）</summary>
    private DataGridViewComboBoxCell LaneCell(string? current)
    {
        var cell = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
        cell.Items.AddRange([.. Pyokomin.Tray.LaneChoices.With(_laneNames, current)]);
        if (!string.IsNullOrEmpty(current)) cell.Value = current;
        return cell;
    }

    /// <summary>まだ表に無いレーンを選んだ行を足す（無ければ、わけを出して足さない）</summary>
    private void AddUnusedLane()
    {
        var used = _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Tag is not true).Select(r => r.Cells[ColLane].Value as string).ToHashSet();
        var next = _laneNames.FirstOrDefault(n => !used.Contains(n));
        if (next is null)
        {
            _message.Text = _laneNames.Count == 0 ? NotConnectedHint : "いまの配信のレーンは、もう全部表にあります。";
            return;
        }
        AddLaneRow(new LaneVoice { LaneName = next, Read = true });
        _message.Text = "";
    }

    /// <summary>行の声の選び肢を、読み上げ先の一覧で作り直す。覚えた声が一覧に無ければ「見つかりません」の印を付けて残す</summary>
    private void FillVoiceCell(DataGridViewRow row, VoiceRef? keep)
    {
        var kind = row.Cells[ColEngine].Value is EngineKind k ? k : EngineKind.Windows;
        var cell = (DataGridViewComboBoxCell)row.Cells[ColVoice];
        var choices = _voices.TryGetValue(kind, out var list) ? list : [];
        var items = choices.Select(c => new Item<VoiceRef>(c.Ref, c.Label)).ToList();
        var chosen = keep is not null && keep.Engine == kind ? keep : null;
        if (chosen is not null && !items.Any(it => it.Value == chosen))
        {
            items.Insert(0, new Item<VoiceRef>(chosen, _voices.ContainsKey(kind) ? "（選んでいた声が見つかりません）" : "（覚えた声・一覧はまだ読んでいません）"));
        }
        if (chosen is null && items.Count > 0) chosen = items[0].Value;
        cell.DataSource = null;
        cell.Items.Clear();
        cell.ValueMember = nameof(Item<VoiceRef>.Key);
        cell.DisplayMember = nameof(Item<VoiceRef>.Text);
        cell.DataSource = items;
        row.Cells[ColVoice].Tag = chosen;
        cell.Value = chosen is null ? null : Item<VoiceRef>.KeyOf(chosen);
    }

    private VoiceRef? VoiceOf(DataGridViewRow row)
    {
        var cell = (DataGridViewComboBoxCell)row.Cells[ColVoice];
        if (cell.DataSource is List<Item<VoiceRef>> items && cell.Value is string key)
        {
            return items.FirstOrDefault(it => it.Key == key)?.Value;
        }
        return row.Cells[ColVoice].Tag as VoiceRef;
    }

    private LaneVoice? ReadRow(DataGridViewRow row, out string? error)
    {
        error = null;
        var main = row.Tag is true;
        var name = (row.Cells[ColLane].Value as string ?? "").Trim();
        if (!main && name.Length == 0)
        {
            error = "レーンの名前を入れてください";
            return null;
        }
        var levels = ParseLevels(row.Cells[ColSpeed].Value as string ?? "", row.Cells[ColVolume].Value as string ?? "", out error);
        if (levels is null) return null;
        var kind = row.Cells[ColEngine].Value is EngineKind k ? k : EngineKind.Windows;
        var voice = VoiceOf(row) ?? new VoiceRef { Engine = kind };
        return new LaneVoice
        {
            Main = main,
            LaneName = main ? null : name,
            Read = row.Cells[ColRead].Value is true,
            Voice = voice with { Engine = kind },
            Speed = levels.Value.Speed,
            Volume = levels.Value.Volume,
        };
    }

    private EngineAddresses ReadAddresses() => new()
    {
        Voicevox = _voicevox.Text.Trim(),
        Coeiroink = _coeiroink.Text.Trim(),
        Bouyomi = _bouyomi.Text.Trim(),
    };

    private SpeechSettings? ReadAll(out string? error)
    {
        error = null;
        var lanes = new List<LaneVoice>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            var lane = ReadRow(row, out var rowError);
            if (lane is null)
            {
                error = $"{row.Index + 1} 行目: {rowError}";
                return null;
            }
            lanes.Add(lane);
        }
        return new SpeechSettings
        {
            Lanes = lanes,
            Addresses = ReadAddresses(),
            Templates = _shownMode == SpeechNameMode.None ? _namedTemplates : ReadTemplates(),
            NoNameTemplates = _shownMode == SpeechNameMode.None ? ReadTemplates() : _noNameTemplates,
            NameMode = _shownMode,
            ReadEmoji = _readEmoji.Checked,
            ReadLinks = _readLinks.Checked,
            PlayOnTestStream = _playOnTest.Checked,
            TestStreamOnlyWhileOpen = _testOnly.Checked,
            ReadTestEvent = _readTestEvent.Checked,
            MaxLength = (int)_maxLength.Value,
            QueueMax = (int)_queueMax.Value,
            Kinds = new SpeechKinds
            {
                Normal = _kindNormal.Checked,
                Superchat = _kindSuperchat.Checked,
                Sticker = _kindSticker.Checked,
                Join = _kindJoin.Checked,
                Milestone = _kindMilestone.Checked,
                Gift = _kindGift.Checked,
            },
            MutedWords = Lines(_mutedWords.Text),
            MutedHandles = Lines(_mutedHandles.Text),
            RepeatSeconds = (int)_repeatSeconds.Value,
        };
    }

    internal void OnSave()
    {
        // 書きかけの欄を値にしてから読む（OnTry と同じ）
        _grid.EndEdit();
        var s = ReadAll(out var error);
        if (s is null)
        {
            _message.Text = error;
            return;
        }
        if (SaveRequested?.Invoke(s) == true)
        {
            _message.Text = SavedText(Time.GetLocalNow());
            _baseline = Snapshot();
        }
        else
        {
            _message.Text = "保存できませんでした。";
        }
        RefreshStates();
        UpdateDirty();
    }

    /// <summary>［試しに読む］: 選んだ行の、まだ保存していない値で読む</summary>
    private void OnTry()
    {
        if (_grid.CurrentRow is not { } row)
        {
            _message.Text = "試す行を選んでください。";
            return;
        }
        // 書きかけの欄も値にしてから読む
        _grid.EndEdit();
        var lane = ReadRow(row, out var error);
        if (lane is null)
        {
            _message.Text = $"{row.Index + 1} 行目: {error}";
            return;
        }
        _message.Text = TryRequested?.Invoke(lane, TryText(lane)) ?? "";
    }

    private void RemoveLane()
    {
        if (_grid.CurrentRow is not { } row) return;
        if (row.Tag is true)
        {
            _message.Text = "「すべて」の行は消せません（読まないときは「読む」を外してください）。";
            return;
        }
        _grid.Rows.Remove(row);
    }

    private async Task ShowPolicyAsync()
    {
        if (_grid.CurrentRow is not { } row || PolicyRequested is null) return;
        var voice = VoiceOf(row);
        if (voice is null)
        {
            _message.Text = "声を選んでください。";
            return;
        }
        try
        {
            var policy = await PolicyRequested(voice, ReadAddresses());
            if (policy is null)
            {
                _message.Text = "この読み上げ先からは規約を読めません。読み上げ先の説明を見てください。";
                return;
            }
            using var form = new Form { Text = "声の利用規約", Size = new Size(560, 480), StartPosition = FormStartPosition.CenterParent };
            form.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = policy });
            form.ShowDialog(this);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or UriFormatException)
        {
            _message.Text = "規約を読めませんでした（読み上げ先が起動していないかもしれません）。";
        }
    }

    private async Task CopyCreditsAsync()
    {
        var s = ReadAll(out var error);
        if (s is null)
        {
            _message.Text = error;
            return;
        }
        if (CreditsRequested is null) return;
        var text = await CreditsRequested(s);
        _message.Text = CreditMessage(text, out var copy);
        if (copy is null) return;
        try
        {
            Clipboard.SetText(copy);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // ほかのアプリがクリップボードをつかんでいると投げる（async void の中なので、ここで受ける）
            _message.Text = "コピーできませんでした。少し待ってから、もう一度押してください。";
        }
    }

    /// <summary>クレジットの結果の文。コピーする文があれば <paramref name="copy"/> に入れる</summary>
    internal static string CreditMessage(string? credits, out string? copy)
    {
        copy = null;
        if (credits is null) return "読み上げ先につながらないので、クレジットを作れませんでした。読み上げ先が起動しているか見てください。";
        if (credits.Length == 0) return "クレジットが要る声は使っていません。";
        copy = credits;
        return "クレジットをコピーしました: " + credits.Replace(Environment.NewLine, "／", StringComparison.Ordinal);
    }

    /// <summary>見出しの付いた枠。中身は上から並べる</summary>
    private static GroupBox Section(string title, params Control[] children)
    {
        var inner = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(4) };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var c in children)
        {
            c.Dock = DockStyle.Top;
            inner.Controls.Add(c);
        }
        var box = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 4, 8, 8),
            Margin = new Padding(0, 0, 0, 8),
        };
        box.Controls.Add(inner);
        return box;
    }

    /// <summary>枠の中の説明の文（薄い字）</summary>
    private static Label Note(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(0, 0, 0, 4),
    };

    /// <summary>折り返さずにひとまとまりで並べる</summary>
    private static FlowLayoutPanel Group(params Control[] items)
    {
        var g = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 16, 0) };
        g.Controls.AddRange(items);
        return g;
    }

    /// <summary>入力の欄の間に置く短い言葉（欄と同じ高さにそろえる）</summary>
    /// <summary>1行に1つの欄を並びにする（空の行と前後の空白は外す）</summary>
    internal static IReadOnlyList<string> Lines(string text) =>
        [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static Label Inline(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(8, 7, 0, 0) };

    /// <summary>レーンの表の高さを行の数に合わせる（空きの灰色を出さない・少なくとも2行分）</summary>
    private void FitGridHeight()
    {
        var rows = Math.Max(2, _grid.Rows.Count);
        _grid.Height = _grid.ColumnHeadersHeight + rows * _grid.RowTemplate.Height + 2;
    }

    private static void AddRow(TableLayoutPanel grid, string label, Control control, Control? extra)
    {
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) });
        grid.Controls.Add(control);
        if (grid.ColumnCount > 2) grid.Controls.Add(extra ?? new Label { AutoSize = true });
    }

    /// <summary>選び肢の1つ。ComboBox の値には Key（文字）を使う（record をそのまま値にすると比べがずれるため）</summary>
    private sealed record Item<T>(T Value, string Text)
    {
        /// <summary>選び肢の値（文字）</summary>
        public string Key => KeyOf(Value);

        /// <summary>値から選び肢の文字を作る</summary>
        public static string KeyOf(T value) => System.Text.Json.JsonSerializer.Serialize(value);
    }
}

/// <summary>
/// 欄の中で、選んでいる部品へ勝手にスクロールしない枠。
/// AutoScroll の枠は、子が並べ直されるたび（いまの様子の文が変わるたび）に、選んでいる部品（ActiveControl）が見える所へ戻そうとする。
/// 利用者が下の欄を見ている間に、上へ引き戻されないよう、今の位置を返す（欄の並び直しのたびに、選んでいる欄の所へ巻き戻されるのを防ぐ）
/// </summary>
internal sealed class NoAutoScrollPanel : Panel
{
    protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;
}
