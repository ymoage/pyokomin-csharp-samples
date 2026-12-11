using System.ComponentModel;
using System.Globalization;
using Pyokomin.Triggers;

namespace Pyokomin.Sounds;

/// <summary>
/// 設定の窓の「効果音」の欄（解説 docs/sounds.md）。対応表を1行ずつ:
/// 出来事・条件（レーンの名前・しきい）・音のファイル・音量・間・［鳴らしてみる］。足す・消す・上下
/// </summary>
public sealed class SoundsPage : UserControl
{
    private const int ColEvent = 0;
    private const int ColCondition = 1;
    private const int ColFile = 2;
    private const int ColPick = 3;
    private const int ColVolume = 4;
    private const int ColGap = 5;
    private const int ColPlay = 6;
    private const int ColState = 7;

    /// <summary>出来事の画面の言葉（並びは選ぶ一覧の順）</summary>
    internal static readonly IReadOnlyList<(TriggerKind Event, string Text)> EventNames =
    [
        (TriggerKind.Superchat, "スパチャ"),
        (TriggerKind.Sticker, "ステッカー"),
        (TriggerKind.Membership, "メンバー加入"),
        (TriggerKind.Gift, "メンバーシップのギフト"),
        (TriggerKind.FirstComment, "初コメ"),
        (TriggerKind.ChannelFirst, "チャンネル初"),
        (TriggerKind.ChannelReturning, "おひさしぶり"),
        (TriggerKind.MainLane, "発言が届いた（「すべて」のレーン・どの発言でも）"),
        (TriggerKind.Lane, "このレーンに入った（条件でレーンを選ぶ）"),
        (TriggerKind.Effect, "ギフトなどの演出"),
        (TriggerKind.ShareArrived, "ファイル共有が届いた"),
        (TriggerKind.StreamStarted, "配信が始まった"),
        (TriggerKind.StreamEnded, "配信が終わった"),
        (TriggerKind.Viewers, "同時視聴者数が超えた（条件に数）"),
        (TriggerKind.Likes, "高評価が超えた（条件に数）"),
        (TriggerKind.Comments, "コメント数が超えた（条件に数）"),
        (TriggerKind.TestEvent, "Pyokomin からのテスト"),
    ];

    private readonly DataGridView _grid;
    private readonly CheckBox _playOnTest = new() { Text = "テストの配信でも鳴らす", AutoSize = true };
    private readonly CheckBox _testOnly = new() { Text = "テストの配信が開いている間は、テストの配信だけで鳴らす", AutoSize = true };
    private readonly Label _message = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(560, 0) };
    private readonly Label _dirty = new() { AutoSize = true, ForeColor = Color.Firebrick, Text = DirtyText, Visible = false };
    // 保存した値（または入れた値）の形。今の値の形と比べて「保存していない変更」を出す
    private string _baseline = "";
    private bool _isDirty;
    private bool _filling;
    private Func<string, bool> _laneExists = _ => false;
    private IReadOnlyList<string> _laneNames = [];
    private bool _connected;
    private readonly Label _laneHint = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Text = NotConnectedHint,
        Padding = new Padding(4),
    };

    /// <summary>つないでいないとき（レーンの一覧がまだ無いとき）に出す言葉</summary>
    internal const string NotConnectedHint = "「このレーンに入った」のレーンは、つなぐと一覧から選べます。";

    /// <summary>欄を変えて、まだ保存していないときに出す言葉（読み上げと同じ文・解説 docs/sounds.md）</summary>
    internal const string DirtyText = Pyokomin.Tray.SaveTexts.Dirty;

    /// <summary>保存できたときの言葉</summary>
    internal static string SavedText(DateTimeOffset at) => $"保存しました（{at:HH:mm:ss}）。次に鳴らす出来事から新しい設定で鳴らします";

    public SoundsPage()
    {
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = SystemColors.Window, // 行の無い所を灰色にしない
            ScrollBars = ScrollBars.Vertical, // 横に流さない（列は窓の幅に合わせて詰める）
            BorderStyle = BorderStyle.FixedSingle,
        };
        var events = new DataGridViewComboBoxColumn
        {
            HeaderText = "出来事",
            DataSource = EventNames.Select(e => new EventItem(e.Event, e.Text)).ToList(),
            ValueMember = nameof(EventItem.Event),
            DisplayMember = nameof(EventItem.Text),
            ValueType = typeof(TriggerKind),
            FillWeight = 180,
            MinimumWidth = 170,
        };
        _grid.Columns.Add(events);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "条件", FillWeight = 90, MinimumWidth = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "音のファイル", ReadOnly = true, FillWeight = 140, MinimumWidth = 110 });
        _grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "", Text = "選ぶ", UseColumnTextForButtonValue = true, FillWeight = 40, MinimumWidth = 56 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "音量", FillWeight = 40, MinimumWidth = 56 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "間（秒）", FillWeight = 45, MinimumWidth = 96 });
        _grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "", Text = "鳴らしてみる", UseColumnTextForButtonValue = true, FillWeight = 70, MinimumWidth = 104 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "", ReadOnly = true, FillWeight = 120 });
        _grid.CellContentClick += OnCellClick;
        _grid.CellEndEdit += (_, _) => RefreshStates();
        // 出来事を「このレーンに入った」に替えたら、条件の欄をレーンを選ぶ欄にする（ほかは文字の欄）
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.CurrentCell?.ColumnIndex is ColEvent or ColCondition) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            if (e.ColumnIndex == ColEvent) FitConditionCell(_grid.Rows[e.RowIndex]);
            if (e.ColumnIndex is ColEvent or ColCondition) RefreshStates();
            if (e.ColumnIndex != ColState) UpdateDirty();
        };
        // 足す・消す・上下も変更（上下は消して入れ直すので、入れ直したあとに同じ並びへ戻れば印は消える）
        _grid.RowsAdded += (_, _) => UpdateDirty();
        _grid.RowsRemoved += (_, _) => UpdateDirty();
        _playOnTest.CheckedChanged += (_, _) => UpdateDirty();
        _testOnly.CheckedChanged += (_, _) => UpdateDirty();
        _grid.DataError += (_, e) => e.ThrowException = false;

        var add = new Button { Text = "足す", AutoSize = true };
        add.Click += (_, _) => AddRow(new SoundRule());
        var remove = new Button { Text = "消す", AutoSize = true };
        remove.Click += (_, _) => RemoveSelected();
        var up = new Button { Text = "上へ", AutoSize = true };
        up.Click += (_, _) => MoveSelected(-1);
        var down = new Button { Text = "下へ", AutoSize = true };
        down.Click += (_, _) => MoveSelected(1);
        var save = new Button { Text = "効果音を保存", AutoSize = true };
        save.Click += (_, _) => OnSave();

        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        tools.Controls.AddRange([add, remove, up, down, _playOnTest, _testOnly]);
        // テストの配信の2つの選びは、ボタンの次の行にまとめる
        tools.SetFlowBreak(down, true);
        // 保存の帯: いつも見える下に置く（読み上げの窓と同じ形・解説 docs/sounds.md）
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(8, 6, 8, 6) };
        _dirty.Margin = new Padding(8, 8, 0, 0);
        _message.Margin = new Padding(8, 8, 0, 0);
        bottom.Controls.AddRange([save, _dirty, _message]);
        var hint = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Text = "1つの出来事に合う行が複数あるときは、いちばん上の行だけ鳴ります。",
            Padding = new Padding(4),
        };

        Controls.Add(_grid);
        Controls.Add(_laneHint);
        Controls.Add(hint);
        Controls.Add(tools);
        Controls.Add(bottom);
        _baseline = Snapshot();
    }

    /// <summary>「効果音を保存」。保存できたら true</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<SoundsSettings, bool>? SaveRequested { get; set; }

    /// <summary>「鳴らしてみる」</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<SoundRule>? PlayRequested { get; set; }

    /// <summary>保存した時刻を出す時計（試験で差し替える）</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>保存していない変更があるか</summary>
    internal bool IsDirty => _isDirty;

    /// <summary>「保存していない変更があります」の部品（試験で見る）</summary>
    internal Label DirtyLabel => _dirty;

    /// <summary>欄に設定を入れる</summary>
    public void Fill(SoundsSettings settings)
    {
        _filling = true;
        _grid.Rows.Clear();
        foreach (var r in settings.Rules) AddRow(r);
        _playOnTest.Checked = settings.PlayOnTestStream;
        _testOnly.Checked = settings.TestStreamOnlyWhileOpen;
        _message.Text = "";
        _filling = false;
        _baseline = Snapshot();
        UpdateDirty();
    }

    /// <summary>欄の今の値の形（保存した値と比べる用）。読めない行があれば、読めない印（保存した値とは必ず違う）</summary>
    private string Snapshot() => ReadAll(out var error) is { } s
        ? System.Text.Json.JsonSerializer.Serialize(s)
        : "読めない行: " + error;

    private void UpdateDirty()
    {
        if (_filling) return;
        _isDirty = Snapshot() != _baseline;
        _dirty.Visible = _isDirty;
    }

    /// <summary>表と欄の全部を設定にする。読めない行があれば null と「N 行目: わけ」</summary>
    private SoundsSettings? ReadAll(out string? error)
    {
        error = null;
        var rules = new List<SoundRule>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            var r = TryReadRow(row, out var rowError);
            if (r is null)
            {
                error = $"{row.Index + 1} 行目: {rowError}";
                return null;
            }
            rules.Add(r);
        }
        return new SoundsSettings { Rules = rules, PlayOnTestStream = _playOnTest.Checked, TestStreamOnlyWhileOpen = _testOnly.Checked };
    }

    /// <summary>いまの配信にそのレーンがあるかの引き方を替えて、行の印を出し直す</summary>
    public void SetLaneLookup(Func<string, bool> laneExists)
    {
        _laneExists = laneExists;
        RefreshStates();
    }

    /// <summary>行の印（ファイルが無い・いまの配信にレーンが無い）を出し直す</summary>
    public void RefreshStates()
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            var r = TryReadRow(row, out _);
            // つないでいないときは、レーンの一覧がまだ無いだけなので「いまの配信にはありません」を出さない
            row.Cells[ColState].Value = r is null ? "" : StateOf(r, _connected ? _laneExists : _ => true);
        }
    }

    /// <summary>行の印の文（試験のため外に出す）</summary>
    internal static string StateOf(SoundRule r, Func<string, bool> laneExists)
    {
        if (r.File.Length == 0) return "音のファイルを選んでください";
        if (!File.Exists(r.File)) return "ファイルがありません";
        if (r.Event == TriggerKind.Lane && r.LaneName is { Length: > 0 } name && !laneExists(name)) return "いまの配信にはありません";
        return "";
    }

    /// <summary>条件の欄の文を読む（レーンは名前・しきいは 0 以上の整数）。読めなければ null と、わけ</summary>
    internal static SoundRule? ParseRule(TriggerKind ev, string condition, string file, string volume, string gap, out string? error)
    {
        error = null;
        var rule = new SoundRule { Event = ev, File = file };
        if (ev == TriggerKind.Lane)
        {
            if (condition.Trim().Length == 0)
            {
                error = "レーンの行は、条件でレーンを選んでください";
                return null;
            }
            rule = rule with { LaneName = condition.Trim() };
        }
        else if (rule.IsThreshold)
        {
            if (!long.TryParse(condition.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                error = "数の行は、条件に 0 以上の整数を入れてください";
                return null;
            }
            rule = rule with { Threshold = n };
        }
        if (!int.TryParse(volume.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v > 100)
        {
            error = "音量は 0〜100 の整数で入れてください";
            return null;
        }
        if (!double.TryParse(gap.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var g) || g > 3600)
        {
            error = "間は 0〜3600 秒で入れてください";
            return null;
        }
        return rule with { Volume = v, GapSeconds = g };
    }

    private void AddRow(SoundRule r)
    {
        var condition = r.Event == TriggerKind.Lane ? r.LaneName ?? "" : r.IsThreshold ? r.Threshold.ToString(CultureInfo.InvariantCulture) : "";
        var i = _grid.Rows.Add(r.Event, condition, Path.GetFileName(r.File), "", r.Volume.ToString(CultureInfo.InvariantCulture),
            r.GapSeconds.ToString(CultureInfo.InvariantCulture), "", "");
        _grid.Rows[i].Cells[ColFile].Tag = r.File;
        FitConditionCell(_grid.Rows[i]);
        RefreshStates();
    }

    /// <summary>
    /// 条件の欄を、出来事に合う形にする: 「このレーンに入った」ならレーンを選ぶ欄（いま開いている配信のレーンの名前）、ほかは文字の欄。
    /// レーンは手で打たない（解説 docs/sounds.md）
    /// </summary>
    private void FitConditionCell(DataGridViewRow row)
    {
        var isLane = row.Cells[ColEvent].Value is TriggerKind.Lane;
        var current = row.Cells[ColCondition].Value as string;
        if (isLane)
        {
            if (row.Cells[ColCondition] is DataGridViewComboBoxCell combo)
            {
                if (_grid.IsCurrentCellInEditMode && _grid.CurrentCell == combo) return; // 選んでいる最中は触らない
                combo.Items.Clear();
                combo.Items.AddRange([.. Pyokomin.Tray.LaneChoices.With(_laneNames, current)]);
                combo.Value = string.IsNullOrEmpty(current) ? null : current;
                return;
            }
            var cell = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
            // 出来事を替えたばかりで数などが入っていたら、レーンの名前ではないので選び直してもらう
            var keep = current is { Length: > 0 } && !long.TryParse(current, out _) ? current : null;
            cell.Items.AddRange([.. Pyokomin.Tray.LaneChoices.With(_laneNames, keep)]);
            row.Cells[ColCondition] = cell;
            cell.Value = keep;
        }
        else if (row.Cells[ColCondition] is DataGridViewComboBoxCell)
        {
            row.Cells[ColCondition] = new DataGridViewTextBoxCell { Value = "" };
        }
    }

    /// <summary>
    /// 選べるレーンの名前を替える（写しの LaneNames・つないでいないときは connected が false）。選んでいる値は消さない
    /// </summary>
    public void SetLaneNames(IReadOnlyList<string> names, bool connected)
    {
        _laneNames = names;
        _connected = connected;
        _laneHint.Visible = !connected;
        foreach (DataGridViewRow row in _grid.Rows) FitConditionCell(row);
        RefreshStates();
    }

    private SoundRule? TryReadRow(DataGridViewRow row, out string? error)
    {
        var ev = row.Cells[ColEvent].Value is TriggerKind e ? e : TriggerKind.Superchat;
        return ParseRule(ev,
            row.Cells[ColCondition].Value as string ?? "",
            row.Cells[ColFile].Tag as string ?? "",
            row.Cells[ColVolume].Value as string ?? "",
            row.Cells[ColGap].Value as string ?? "",
            out error);
    }

    private void OnCellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        var row = _grid.Rows[e.RowIndex];
        if (e.ColumnIndex == ColPick)
        {
            using var dialog = new OpenFileDialog { Filter = "音のファイル (*.wav;*.mp3)|*.wav;*.mp3", Title = "音のファイルを選ぶ" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            row.Cells[ColFile].Tag = dialog.FileName;
            row.Cells[ColFile].Value = Path.GetFileName(dialog.FileName);
            RefreshStates();
        }
        else if (e.ColumnIndex == ColPlay)
        {
            var r = TryReadRow(row, out var error);
            if (r is null)
            {
                _message.Text = error;
                return;
            }
            PlayRequested?.Invoke(r);
        }
    }

    private void RemoveSelected()
    {
        if (_grid.CurrentRow is { } row) _grid.Rows.Remove(row);
    }

    private void MoveSelected(int delta)
    {
        if (_grid.CurrentRow is not { } row) return;
        var from = row.Index;
        var to = from + delta;
        if (to < 0 || to >= _grid.Rows.Count) return;
        _grid.Rows.RemoveAt(from);
        _grid.Rows.Insert(to, row);
        _grid.CurrentCell = row.Cells[ColEvent];
    }

    internal void OnSave()
    {
        // 書きかけの欄を値にしてから読む（読み上げの OnSave と同じ）
        _grid.EndEdit();
        var settings = ReadAll(out var error);
        if (settings is null)
        {
            // 保存しない。「保存していない変更があります」は残す
            _message.Text = error;
            UpdateDirty();
            return;
        }
        if (SaveRequested?.Invoke(settings) == true)
        {
            _message.Text = SavedText(Time.GetLocalNow());
            _baseline = Snapshot();
        }
        else
        {
            _message.Text = "保存できませんでした。";
        }
        UpdateDirty();
    }

    private sealed record EventItem(TriggerKind Event, string Text);
}
