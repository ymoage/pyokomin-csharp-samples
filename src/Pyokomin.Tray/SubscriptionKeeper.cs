using Pyokomin.Client;

namespace Pyokomin.Tray;

/// <summary>
/// 購読を送る時を決める（効果音と読み上げで共通）。
/// <list type="bullet">
/// <item>最初に開いたときに送る（つなぎ直しでは、つなぐ部品が覚えた購読を resumeFrom 付きで送り直す）</item>
/// <item>設定（対応表など）を保存したとき、開いていればすぐ送る。開いていなければ印を立て、次に開いたときに送る
/// （そうしないと、つなぎ直しで前の購読が送り直され、足した種類が届かない）</item>
/// <item><b>印は送れてから下ろす</b>。送れなかったら（断られた・切れた）、次に開いたときにまた送る
/// （先に下ろすと、最初の1回が失敗したときに二度と送られず、何も届かないままになる）</item>
/// </list>
/// </summary>
/// <param name="options">いま要る購読（要らなければ null・そのときは送ったことにする）</param>
/// <param name="send">購読を送る。送れたら true（断られた・切れたなら false。記録は送る側で書く）</param>
public sealed class SubscriptionKeeper(Func<SubscribeOptions?> options, Func<SubscribeOptions, Task<bool>> send)
{
    private bool _sentOnce;
    private bool _pending;

    /// <summary>送れたことがあるか（試験と様子のため）</summary>
    public bool SentOnce => _sentOnce;

    /// <summary>つなぐ部品の様子が変わった</summary>
    public Task OnStatus(ClientState state)
    {
        if (state != ClientState.Open) return Task.CompletedTask;
        if (_sentOnce && !_pending) return Task.CompletedTask;
        return SendAsync();
    }

    /// <summary>設定を保存した</summary>
    public Task OnRulesChanged(ClientState state)
    {
        if (state == ClientState.Open) return SendAsync();
        _pending = true;
        return Task.CompletedTask;
    }

    /// <summary>つなぐ部品を作り直した（初めの様子に戻す）</summary>
    public void Reset()
    {
        _sentOnce = false;
        _pending = false;
    }

    private async Task SendAsync()
    {
        var o = options();
        if (o is not null && !await send(o))
        {
            // 送れなかった: 印を残し、次に開いたときにまた送る
            _pending = true;
            return;
        }
        _sentOnce = true;
        _pending = false;
    }
}
