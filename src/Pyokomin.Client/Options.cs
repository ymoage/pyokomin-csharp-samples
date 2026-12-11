namespace Pyokomin.Client;

/// <summary>
/// 購読の中身（仕様書 §6）。省いた（null の）欄は絞らない。
/// <c>resumeFrom</c> は持たない: つなぎ直したときに部品が最後の eventId を入れる（仕様書 §8）。
/// </summary>
public sealed record SubscribeOptions
{
    /// <summary>§5-2 の種類（省くと chat.message と chat.deleted）</summary>
    public IReadOnlyList<string>? Types { get; init; }

    /// <summary>live・replay（省くと live だけ）</summary>
    public IReadOnlyList<string>? Origins { get; init; }

    /// <summary>chat.message の kind（省くと全部）</summary>
    public IReadOnlyList<string>? Kinds { get; init; }

    /// <summary><see cref="MarkNames"/> のどれかが付いた発言（省くと全部）</summary>
    public IReadOnlyList<string>? Marks { get; init; }

    /// <summary>レーンの ID のどれかに合った発言（省くと全部）</summary>
    public IReadOnlyList<string>? Lanes { get; init; }

    /// <summary>true なら軽い形で受け取る（省くと鍵の範囲どおり）</summary>
    public bool? Light { get; init; }
}

/// <summary>つなぐ部品の設定</summary>
public sealed record PyokominClientOptions
{
    /// <summary>つなぐ先（<c>ws://127.0.0.1:&lt;番号&gt;/api/v1/events</c>）</summary>
    public required Uri Url { get; init; }

    /// <summary>連携の鍵（<c>pyk1.&lt;鍵のID&gt;.&lt;秘密&gt;</c>）</summary>
    public required string Token { get; init; }

    /// <summary>つなぎ直しの最初の間（仕様書 §8 の例どおり 1 秒から倍ずつ）</summary>
    public TimeSpan RetryFirst { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>つなぎ直しの間の上限</summary>
    public TimeSpan RetryMax { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>properties.get と subscribe を合わせた回数の上限（仕様書 §11: 10 秒に 10 回）</summary>
    public int MaxRequests { get; init; } = 10;

    /// <summary>history の回数の上限（仕様書 §11: 10 秒に 5 回）</summary>
    public int MaxHistory { get; init; } = 5;

    /// <summary>回数を数える窓の長さ</summary>
    public TimeSpan RateWindow { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 聞き手を呼ぶ所。既定は部品を作ったときの <see cref="SynchronizationContext"/>（Windows Forms の画面の線で作れば、
    /// 聞き手は画面の線で呼ばれる）。無ければ受け取りの線でそのまま呼ぶ
    /// </summary>
    public SynchronizationContext? CallbackContext { get; init; }
}

/// <summary>頼みが断られた・送れなかった（Code は仕様書 §4-3 の error の値か、notOpen・closed）</summary>
public sealed class PyokominRequestException(string code) : Exception($"頼みが通りませんでした: {code}")
{
    /// <summary>unsupported・rateLimited・unknownStream・badCursor・failed（仕様書 §4-3）／notOpen（つながっていない）／closed（返事の前に切れた）</summary>
    public string Code { get; } = code;
}

/// <summary>つなぐ部品の様子</summary>
public enum ClientState
{
    /// <summary>まだつないでいない</summary>
    Idle,
    /// <summary>つないでいる途中（名乗りの前）</summary>
    Connecting,
    /// <summary>名乗りが通った。頼みを送れる</summary>
    Open,
    /// <summary>切れて、つなぎ直しを待っている</summary>
    Waiting,
    /// <summary>止めた（鍵が使えない・鍵の形が違う）。同じ鍵ではつなぎ直さない</summary>
    Stopped,
    /// <summary>利用者が切った</summary>
    Closed,
}

/// <summary>様子の知らせ。Code は切れたときの閉じる番号（つなげなかったときは 0）・Reason は利用者に見せる文</summary>
public sealed record ClientStatus(ClientState State, int? Code = null, string? Reason = null, TimeSpan? RetryIn = null, string? Scope = null);

/// <summary>やり取りの記録（画面の「やり取りの記録」用）。名乗りの印は伏せてある</summary>
public sealed record RawMessage(bool Outgoing, string Text);
