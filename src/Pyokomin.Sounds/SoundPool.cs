namespace Pyokomin.Sounds;

/// <summary>
/// 同時に鳴らす数の上限（4 つまで・超えたら捨てる・解説 docs/sounds.md）。鳴らす所は差し替えられる（試験では数えるだけ）
/// </summary>
/// <param name="start">
/// 鳴らし始める。鳴り終わったら（失敗しても）渡した Action を1回呼ぶこと。始められなければ false
/// </param>
public sealed class SoundPool(Func<string, int, Action, bool> start, int max = SoundPool.DefaultMax)
{
    /// <summary>同時に鳴らす数の既定</summary>
    public const int DefaultMax = 4;

    private readonly Lock _gate = new();
    private int _playing;

    /// <summary>いま鳴っている数</summary>
    public int Playing
    {
        get { lock (_gate) return _playing; }
    }

    /// <summary>鳴らす。上限なら捨てて false</summary>
    public bool TryPlay(string file, int volume)
    {
        lock (_gate)
        {
            if (_playing >= max) return false;
            _playing++;
        }
        var done = 0;
        void Finish()
        {
            // 2回呼ばれても1つだけ減らす
            if (Interlocked.Exchange(ref done, 1) == 1) return;
            lock (_gate) _playing--;
        }
        bool started;
        try
        {
            started = start(file, Math.Clamp(volume, 0, 100), Finish);
        }
        catch
        {
            Finish();
            throw;
        }
        if (!started) Finish();
        return started;
    }
}
