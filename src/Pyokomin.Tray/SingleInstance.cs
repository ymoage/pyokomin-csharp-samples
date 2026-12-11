namespace Pyokomin.Tray;

/// <summary>
/// 二重起動の防ぎ（解説 docs/tray.md）。名前付きの Mutex で一つ目を決め、
/// 二つ目は名前付きの合図（EventWaitHandle）を鳴らして終わる。一つ目は合図を聞いたら設定の窓を前に出す。
/// 窓を探して送る形にはしない
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _signal;
    private readonly RegisteredWaitHandle? _wait;
    private bool _disposed;

    private SingleInstance(Mutex mutex, EventWaitHandle signal, Action onActivate)
    {
        _mutex = mutex;
        _signal = signal;
        _wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Mutex の名前</summary>
    public static string MutexName(string appName) => $@"Local\{AppPaths.Root}.{appName}";

    /// <summary>合図の名前</summary>
    public static string SignalName(string appName) => $@"Local\{AppPaths.Root}.{appName}.Activate";

    /// <summary>
    /// 一つ目なら持ち物を返す（<paramref name="onActivate"/> は二つ目が起動するたびに、別の線で呼ばれる）。
    /// 二つ目なら一つ目に合図を送って null を返す（呼んだ側は終わる）
    /// </summary>
    public static SingleInstance? TryStart(string appName, Action onActivate)
    {
        ArgumentNullException.ThrowIfNull(onActivate);
        var mutex = new Mutex(initiallyOwned: true, MutexName(appName), out var createdNew);
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName(appName));
        if (!createdNew)
        {
            signal.Set();
            signal.Dispose();
            mutex.Dispose();
            return null;
        }
        return new SingleInstance(mutex, signal, onActivate);
    }

    /// <summary>合図を聞くのをやめ、Mutex を放す（作った線から呼ぶ）</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wait?.Unregister(null);
        _signal.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
