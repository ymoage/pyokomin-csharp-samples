using Pyokomin.Client;
using Pyokomin.Triggers;

namespace Pyokomin.Sounds;

/// <summary>
/// 効果音のきっかけ（解説 docs/sounds.md）。決める所は、きっかけの部品（<see cref="TriggerEngine{T}"/>）にまかせ、
/// ここは対応表の行（<see cref="SoundRule"/>）を部品の行に作り変えるだけ。行にぶら下げる物は、その行そのもの（音のファイルと音量）
/// </summary>
public sealed class SoundTriggers
{
    private readonly TriggerEngine<SoundRule> _engine;

    /// <summary>写しを聞く部品を作る（上の行が勝つ）</summary>
    public SoundTriggers(PropertiesStore store, TimeProvider? time = null)
    {
        _engine = new TriggerEngine<SoundRule>(store, time) { Order = TriggerOrder.RuleOrder };
        // 止めている間のきっかけは鳴らさない・並べない（再開したときに昔の分をまとめて鳴らさない・§4-4 の1）
        _engine.Fired += m =>
        {
            if (!Paused) Fired?.Invoke(m.Rule.Payload);
        };
    }

    /// <summary>止めているか（トレイの「音を止める」・保存しない）</summary>
    public bool Paused { get; set; }

    /// <summary>鳴らす行が決まった（写しの EventReceived と同じ線で呼ばれる）</summary>
    public event Action<SoundRule>? Fired;

    /// <summary>設定を当てる（対応表・テストの配信でも鳴らすか）。間の覚えは捨てる</summary>
    public void Apply(SoundsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _engine.Rules = [.. settings.Rules.Select(r => r.ToTriggerRule())];
        _engine.IncludeTestStream = settings.PlayOnTestStream;
        _engine.TestStreamOnlyWhileOpen = settings.TestStreamOnlyWhileOpen;
    }

    /// <summary>その配信に、この名前のレーンがあるか（窓の「いまの配信にはありません」）</summary>
    public bool HasLane(string? videoId, string laneName) => _engine.HasLane(videoId, laneName);

    /// <summary>対応表に要る種類だけを購読する形（本文が要らないので軽い形・「数と状態だけ」の鍵でも動く）</summary>
    public static SubscribeOptions? SubscriptionFor(SoundsSettings settings) =>
        TriggerEngine<SoundRule>.SubscriptionFor(settings.Rules.Select(r => new Trigger(r.Event, r.LaneName, r.Threshold)), light: true);
}
