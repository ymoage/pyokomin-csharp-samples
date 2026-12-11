namespace Pyokomin.Speech;

/// <summary>
/// 読み上げの待ち行列（解説 docs/speech.md）。1つずつ順に読む。
/// 待っている発言の数が上限を超えたら、古い発言から捨てて追いつく（読んでいる1つは数えず、切らない）。
/// 数えるのは発言（MessageId）で、同じ発言を複数のレーンの声で読む分は1つに数え、捨てるときはまとめて捨てる（design §4-3）。
/// ただし <see cref="SpeechItem.Keep"/> の物（スパチャ・ステッカー・メンバーなど）は捨てない。捨てられる物が無ければ、上限を超えたまま待つ。
/// わけ: 読み上げが遅れると、いまの画面とずれていく。
/// 消えた発言は、まだ読んでいなければ外す
/// </summary>
/// <param name="speak">1つ読む（読み終わるまで待つ。棒読みちゃんは渡したら終わる）</param>
/// <param name="max">上限（変えるときは <see cref="Max"/>）</param>
public sealed class SpeechQueue(Func<SpeechItem, CancellationToken, Task> speak, int max) : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly LinkedList<SpeechItem> _items = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _cts = new();
    private Task? _worker;
    private CancellationTokenSource? _current;

    // いちばん新しく捨てた発言（その発言の続くレーンの分が後から届いても並べない）
    private string? _lastDropped;

    /// <summary>上限</summary>
    public int Max { get; set; } = Math.Max(1, max);

    /// <summary>捨てた発言の数（始めてから）</summary>
    public int Dropped { get; private set; }

    /// <summary>待っている発言の数（同じ発言の2つ目からのレーンの分は数えない）</summary>
    public int Count
    {
        get { lock (_gate) return MessageCount(); }
    }

    private int MessageCount() => _items.Select(i => i.MessageId).Distinct(StringComparer.Ordinal).Count();

    /// <summary>読み上げ先が失敗した（読むのは続ける）</summary>
    public event Action<Exception>? Failed;

    /// <summary>捨てた数が変わった</summary>
    public event Action<int>? DroppedChanged;

    /// <summary>止めているか（止めている間に届いた物は並べない・保存しない）</summary>
    public bool IsPaused { get; private set; }

    /// <summary>
    /// 止める（解説 docs/tray.md）。読んでいる1つを切り、待ちを空にする。止めている間に届いた物は並べない
    /// （再開したときに昔の分をまとめて読まないように）
    /// </summary>
    public void Pause()
    {
        IsPaused = true;
        Clear();
        Skip();
    }

    /// <summary>再開する（止めていた間の物は読まない）</summary>
    public void Resume() => IsPaused = false;

    /// <summary>いま読んでいる1つを切って、次へ進む</summary>
    public void Skip()
    {
        lock (_gate) _current?.Cancel();
    }

    /// <summary>待ちを空にする（読んでいる1つは切らない・捨てた数には数えない）。外した数を返す</summary>
    public int Clear()
    {
        lock (_gate)
        {
            var n = _items.Count;
            _items.Clear();
            return n;
        }
    }

    /// <summary>読み始める（何度呼んでも1つ）</summary>
    public void Start() => _worker ??= Task.Run(() => RunAsync(_cts.Token));

    /// <summary>足す。待っている発言の数が上限を超えたら、捨ててよい発言を古い方から（その発言のレーンの分をまとめて）捨てる</summary>
    public void Enqueue(SpeechItem item)
    {
        int dropped;
        lock (_gate)
        {
            // 止めている間は並べない
            if (IsPaused) return;
            // 捨てた発言の、続くレーンの分は並べない（同じ発言を2回数えない）
            if (item.MessageId == _lastDropped) return;
            _items.AddLast(item);
            var before = Dropped;
            while (MessageCount() > Max)
            {
                var oldest = _items.FirstOrDefault(i => !i.Keep);
                if (oldest is null) break;
                _lastDropped = oldest.MessageId;
                for (var node = _items.First; node is not null;)
                {
                    var next = node.Next;
                    if (node.Value.MessageId == oldest.MessageId) _items.Remove(node);
                    node = next;
                }
                Dropped++;
            }
            dropped = Dropped - before;
        }
        if (dropped > 0) DroppedChanged?.Invoke(Dropped);
        _signal.Release();
    }

    /// <summary>
    /// 待ちの先頭に足す（［試しに読む］・利用者が選んだ物なので捨てない物として扱う）。止めている間は並べず false
    /// </summary>
    public bool EnqueueFirst(SpeechItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            if (IsPaused) return false;
            _items.AddFirst(item with { Keep = true });
        }
        _signal.Release();
        return true;
    }

    /// <summary>消えた発言を、まだ読んでいなければ外す</summary>
    public int Remove(IEnumerable<string> messageIds)
    {
        var ids = messageIds.ToHashSet();
        var removed = 0;
        lock (_gate)
        {
            for (var node = _items.First; node is not null;)
            {
                var next = node.Next;
                if (ids.Contains(node.Value.MessageId))
                {
                    _items.Remove(node);
                    removed++;
                }
                node = next;
            }
        }
        return removed;
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await _signal.WaitAsync(token).ConfigureAwait(false);
            SpeechItem? item;
            CancellationTokenSource current;
            lock (_gate)
            {
                item = _items.First?.Value;
                if (item is not null) _items.RemoveFirst();
                // 1つごとの止め札（Skip で切る）。全体の止め札にもつなぐ
                current = _current = CancellationTokenSource.CreateLinkedTokenSource(token);
            }
            try
            {
                // 外された物の合図は空振りする
                if (item is null) continue;
                await speak(item, current.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException) when (current.IsCancellationRequested)
            {
                // 飛ばした・止めた: 次へ
            }
            catch (Exception e)
            {
                Failed?.Invoke(e);
            }
            finally
            {
                lock (_gate) _current = null;
                current.Dispose();
            }
        }
    }

    /// <summary>読むのをやめて片付ける（いま読んでいる物も止める）</summary>
    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_worker is not null)
        {
            try
            {
                await _worker.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
        _cts.Dispose();
        _signal.Dispose();
    }
}
