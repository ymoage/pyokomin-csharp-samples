namespace Pyokomin.Client;

/// <summary>
/// 回数の上限を守る係（仕様書 §11）。送った時刻を覚え、窓の長さの間に max 回を超えないよう、頼みを待たせる。
/// 上限を超えて rateLimited で断られるより先に、こちらで待つ。
/// </summary>
internal sealed class RateLimiter(int max, TimeSpan window, TimeProvider time)
{
    // 境目ちょうどで送らないための余裕。Pyokomin は受けた時刻で数え、こちらは送った時刻で数えるので、
    // ちょうどだと届く間のずれで上限に数えられることがある
    private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(1);

    private readonly Queue<DateTimeOffset> _times = new();
    private readonly SemaphoreSlim _turn = new(1, 1); // 待つ頼みを1つずつ順に通す

    /// <summary>送ってよくなるまで待つ。戻ったら1回分を使った扱い</summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                var now = time.GetUtcNow();
                while (_times.Count > 0 && now - _times.Peek() >= window) _times.Dequeue();
                if (_times.Count < max)
                {
                    _times.Enqueue(now);
                    return;
                }
                var wait = window - (now - _times.Peek()) + Margin;
                await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _turn.Release();
        }
    }
}
