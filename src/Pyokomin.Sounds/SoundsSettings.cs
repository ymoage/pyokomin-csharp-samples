using System.Text.Json;
using System.Text.Json.Serialization;
using Pyokomin.Triggers;

namespace Pyokomin.Sounds;

/// <summary>対応表の1行</summary>
public sealed record SoundRule
{
    /// <summary>きっかけの種類（保存は名前の文字・"Superchat" など）</summary>
    public TriggerKind Event { get; init; } = TriggerKind.Superchat;

    /// <summary>レーンの名前（<see cref="TriggerKind.Lane"/> のときだけ）</summary>
    public string? LaneName { get; init; }

    /// <summary>しきい（<see cref="TriggerKind.Viewers"/>・<see cref="TriggerKind.Likes"/>・<see cref="TriggerKind.Comments"/> のときだけ）</summary>
    public long Threshold { get; init; }

    /// <summary>音のファイル（wav・mp3）</summary>
    public string File { get; init; } = "";

    /// <summary>音量（0〜100）</summary>
    public int Volume { get; init; } = 80;

    /// <summary>同じ行が続けて鳴らないように空ける間（秒）</summary>
    public double GapSeconds { get; init; } = 1;

    /// <summary>しきいのきっかけか</summary>
    [JsonIgnore]
    public bool IsThreshold => TriggerKinds.IsThreshold(Event);

    /// <summary>きっかけの部品へ渡す形（行の音は使う側〔この行そのもの〕が持つ）</summary>
    public TriggerRule<SoundRule> ToTriggerRule() => new(new Trigger(Event, LaneName, Threshold), this, GapSeconds);
}

/// <summary>効果音のアプリの設定（settings.json の app の欄）</summary>
public sealed record SoundsSettings
{
    /// <summary>対応表（上の行が勝つ）。読めない行（知らない出来事の名前など）は飛ばす（<see cref="SkippedRows"/>）</summary>
    [JsonConverter(typeof(SoundRulesConverter))]
    public IReadOnlyList<SoundRule> Rules { get; init; } = [];

    /// <summary>テストの配信（Pyokomin のテストモード）のイベントでも鳴らすか</summary>
    public bool PlayOnTestStream { get; init; } = true;

    /// <summary>テストの配信が開いている間は、テストの配信だけで鳴らすか（本物の配信と混ざって見比べられないため・解説 docs/triggers.md）</summary>
    public bool TestStreamOnlyWhileOpen { get; init; } = true;

    /// <summary>読むときに飛ばした行の番号（1 から・記録に出すため。書くときは出さない）</summary>
    [JsonIgnore]
    public IReadOnlyList<int> SkippedRows => Rules is SoundRuleList list ? list.Skipped : [];
}

/// <summary>読んだ対応表と、飛ばした行の番号</summary>
public sealed class SoundRuleList(IEnumerable<SoundRule> rules, IReadOnlyList<int> skipped) : List<SoundRule>(rules)
{
    /// <summary>飛ばした行の番号（1 から）</summary>
    public IReadOnlyList<int> Skipped { get; } = skipped;
}

/// <summary>
/// 対応表を1行ずつ読む。読めない行だけ飛ばす（1行のせいで設定の全部が既定に戻り、つなぐ先まで消えないように）
/// </summary>
public sealed class SoundRulesConverter : JsonConverter<IReadOnlyList<SoundRule>>
{
    public override IReadOnlyList<SoundRule> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return [];
        using var doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return new SoundRuleList([], [1]);
        var rules = new List<SoundRule>();
        var skipped = new List<int>();
        var row = 0;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            row++;
            try
            {
                if (item.Deserialize<SoundRule>(options) is { } rule) rules.Add(rule with { File = (string?)rule.File ?? "" }); // "file": null も空として読む
                else skipped.Add(row);
            }
            catch (JsonException)
            {
                skipped.Add(row);
            }
        }
        return new SoundRuleList(rules, skipped);
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<SoundRule> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var rule in value) JsonSerializer.Serialize(writer, rule, options);
        writer.WriteEndArray();
    }
}
