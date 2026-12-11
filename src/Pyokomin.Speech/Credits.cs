namespace Pyokomin.Speech;

/// <summary>
/// 使っている声のクレジット（§4-2）。読む設定のレーンの声を「頭:話者の名前」で1行ずつ（同じ物は1つ）。
/// 頭は VOICEVOX なら engine_manifest の brand_name。クレジットを出さない先（棒読みちゃん・Windows の声）は入れない
/// </summary>
public static class Credits
{
    /// <param name="lanes">レーンごとの設定（読む物だけ使う）</param>
    /// <param name="engineOf">読み上げ先</param>
    public static async Task<string> BuildAsync(IEnumerable<LaneVoice> lanes, Func<EngineKind, ISpeechEngine> engineOf, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lanes);
        ArgumentNullException.ThrowIfNull(engineOf);
        var lines = new List<string>();
        foreach (var group in lanes.Where(l => l.Read).Select(l => l.Voice).Distinct().GroupBy(v => v.Engine))
        {
            var engine = engineOf(group.Key);
            var prefix = await engine.GetCreditPrefixAsync(ct).ConfigureAwait(false);
            if (prefix is null) continue;
            var voices = await engine.GetVoicesAsync(ct).ConfigureAwait(false);
            foreach (var voice in group)
            {
                var name = voices.FirstOrDefault(v => v.Ref.SpeakerUuid == voice.SpeakerUuid)?.SpeakerName;
                if (string.IsNullOrEmpty(name)) continue;
                var line = $"{prefix}:{name}";
                if (!lines.Contains(line)) lines.Add(line);
            }
        }
        return string.Join(Environment.NewLine, lines);
    }
}
