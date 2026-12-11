using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pyokomin.Speech;

/// <summary>声の一覧の1つ（窓に出す名前と、クレジットに使う話者の名前）</summary>
public sealed record VoiceChoice(VoiceRef Ref, string Label, string? SpeakerName);

/// <summary>1つ読んだ結果。Wav が null なら、読み上げ先が自分で鳴らした（棒読みちゃん）</summary>
public sealed record SpeakResult(byte[]? Wav, bool VoiceMissing);

/// <summary>読み上げ先（§4-1）。声の一覧は毎回聞く（アプリの中に声の名前や番号を書かない・§4-2）</summary>
public interface ISpeechEngine
{
    EngineKind Kind { get; }

    /// <summary>声の一覧（毎回エンジンに聞く）</summary>
    Task<IReadOnlyList<VoiceChoice>> GetVoicesAsync(CancellationToken ct);

    /// <summary>
    /// 文を読む。本文は文字として渡す。選んだ声が無ければ一覧の最初の声で読み、<see cref="SpeakResult.VoiceMissing"/> を立てる
    /// </summary>
    Task<SpeakResult> SpeakAsync(string text, VoiceRef voice, double speed, int volume, CancellationToken ct);

    /// <summary>クレジットの頭（VOICEVOX なら engine_manifest の brand_name）。クレジットを出さない先は null</summary>
    Task<string?> GetCreditPrefixAsync(CancellationToken ct);

    /// <summary>その声の利用規約の文（エンジンからその場で読む）。読めない先は null</summary>
    Task<string?> GetPolicyAsync(VoiceRef voice, CancellationToken ct);
}

/// <summary>
/// VOICEVOX と同じ口のエンジン（AivisSpeech なども）: speakers → audio_query → synthesis で wav をもらう
/// </summary>
public sealed class VoicevoxEngine(HttpClient http, Uri baseUri) : ISpeechEngine
{
    /// <inheritdoc/>
    public EngineKind Kind => EngineKind.Voicevox;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<VoiceChoice>> GetVoicesAsync(CancellationToken ct)
    {
        var speakers = await http.GetFromJsonAsync<JsonArray>(new Uri(baseUri, "speakers"), ct).ConfigureAwait(false) ?? [];
        var list = new List<VoiceChoice>();
        foreach (var s in speakers.OfType<JsonObject>())
        {
            var name = (string?)s["name"] ?? "";
            var uuid = (string?)s["speaker_uuid"];
            foreach (var style in (s["styles"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var styleName = (string?)style["name"] ?? "";
                list.Add(new VoiceChoice(
                    new VoiceRef { Engine = Kind, SpeakerUuid = uuid, StyleName = styleName },
                    $"{name}（{styleName}）",
                    name));
            }
        }
        return list;
    }

    /// <inheritdoc/>
    public async Task<SpeakResult> SpeakAsync(string text, VoiceRef voice, double speed, int volume, CancellationToken ct)
    {
        var (id, missing) = await ResolveAsync(voice, ct).ConfigureAwait(false);
        var speaker = id.ToString(CultureInfo.InvariantCulture);
        // text は URL の中に入るので逃がす（Uri.EscapeDataString）
        var queryUri = new Uri(baseUri, $"audio_query?text={Uri.EscapeDataString(text)}&speaker={speaker}");
        using var queryResponse = await http.PostAsync(queryUri, null, ct).ConfigureAwait(false);
        queryResponse.EnsureSuccessStatusCode();
        var query = await queryResponse.Content.ReadFromJsonAsync<JsonObject>(ct).ConfigureAwait(false) ?? [];
        query["speedScale"] = Math.Clamp(speed, 0.5, 2);
        query["volumeScale"] = Math.Clamp(volume, 0, 100) / 100.0;
        using var wav = await http.PostAsJsonAsync(new Uri(baseUri, $"synthesis?speaker={speaker}"), query, ct).ConfigureAwait(false);
        wav.EnsureSuccessStatusCode();
        return new SpeakResult(await wav.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), missing);
    }

    /// <inheritdoc/>
    public async Task<string?> GetCreditPrefixAsync(CancellationToken ct)
    {
        var manifest = await http.GetFromJsonAsync<JsonObject>(new Uri(baseUri, "engine_manifest"), ct).ConfigureAwait(false);
        // name は「VOICEVOX Engine」なので、表記には brand_name（「VOICEVOX」）を使う。無いエンジンだけ name
        return (string?)manifest?["brand_name"] ?? (string?)manifest?["name"];
    }

    /// <inheritdoc/>
    public async Task<string?> GetPolicyAsync(VoiceRef voice, CancellationToken ct)
    {
        if (voice.SpeakerUuid is null) return null;
        var info = await http.GetFromJsonAsync<JsonObject>(
            new Uri(baseUri, $"speaker_info?speaker_uuid={Uri.EscapeDataString(voice.SpeakerUuid)}"), ct).ConfigureAwait(false);
        return (string?)info?["policy"];
    }

    /// <summary>話者の UUID とスタイルの名前から、いまの番号を引く。無ければ一覧の最初</summary>
    private async Task<(int Id, bool Missing)> ResolveAsync(VoiceRef voice, CancellationToken ct)
    {
        var speakers = await http.GetFromJsonAsync<JsonArray>(new Uri(baseUri, "speakers"), ct).ConfigureAwait(false) ?? [];
        int? first = null;
        foreach (var s in speakers.OfType<JsonObject>())
        {
            foreach (var style in (s["styles"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var id = (int?)style["id"];
                if (id is null) continue;
                first ??= id;
                if ((string?)s["speaker_uuid"] == voice.SpeakerUuid && (string?)style["name"] == voice.StyleName) return (id.Value, false);
            }
        }
        return (first ?? throw new InvalidOperationException("エンジンに声がありません"), true);
    }
}

/// <summary>COEIROINK（v2 の口）。公開の口の説明どおりに作った。実物では確かめていない</summary>
public sealed class CoeiroinkEngine(HttpClient http, Uri baseUri) : ISpeechEngine
{
    /// <inheritdoc/>
    public EngineKind Kind => EngineKind.Coeiroink;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<VoiceChoice>> GetVoicesAsync(CancellationToken ct)
    {
        var speakers = await http.GetFromJsonAsync<JsonArray>(new Uri(baseUri, "v1/speakers"), ct).ConfigureAwait(false) ?? [];
        var list = new List<VoiceChoice>();
        foreach (var s in speakers.OfType<JsonObject>())
        {
            var name = (string?)s["speakerName"] ?? "";
            var uuid = (string?)s["speakerUuid"];
            foreach (var style in (s["styles"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var styleName = (string?)style["styleName"] ?? "";
                list.Add(new VoiceChoice(new VoiceRef { Engine = Kind, SpeakerUuid = uuid, StyleName = styleName }, $"{name}（{styleName}）", name));
            }
        }
        return list;
    }

    /// <inheritdoc/>
    public async Task<SpeakResult> SpeakAsync(string text, VoiceRef voice, double speed, int volume, CancellationToken ct)
    {
        var speakers = await http.GetFromJsonAsync<JsonArray>(new Uri(baseUri, "v1/speakers"), ct).ConfigureAwait(false) ?? [];
        (string Uuid, int StyleId)? first = null;
        (string Uuid, int StyleId)? chosen = null;
        foreach (var s in speakers.OfType<JsonObject>())
        {
            var uuid = (string?)s["speakerUuid"];
            foreach (var style in (s["styles"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (uuid is null || (int?)style["styleId"] is not { } id) continue;
                first ??= (uuid, id);
                if (uuid == voice.SpeakerUuid && (string?)style["styleName"] == voice.StyleName) chosen ??= (uuid, id);
            }
        }
        var use = chosen ?? first ?? throw new InvalidOperationException("エンジンに声がありません");
        // 本文は JSON の値として組む（文字として渡す）
        var body = new JsonObject
        {
            ["speakerUuid"] = use.Uuid,
            ["styleId"] = use.StyleId,
            ["text"] = text,
            ["speedScale"] = Math.Clamp(speed, 0.5, 2),
            ["volumeScale"] = Math.Clamp(volume, 0, 100) / 100.0,
            ["pitchScale"] = 0.0,
            ["intonationScale"] = 1.0,
            ["prePhonemeLength"] = 0.1,
            ["postPhonemeLength"] = 0.5,
            ["outputSamplingRate"] = 24000,
        };
        using var wav = await http.PostAsJsonAsync(new Uri(baseUri, "v1/synthesis"), body, ct).ConfigureAwait(false);
        wav.EnsureSuccessStatusCode();
        return new SpeakResult(await wav.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), chosen is null);
    }

    /// <inheritdoc/>
    public Task<string?> GetCreditPrefixAsync(CancellationToken ct) => Task.FromResult<string?>("COEIROINK");

    /// <inheritdoc/>
    public Task<string?> GetPolicyAsync(VoiceRef voice, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>
/// 棒読みちゃん（HTTP 連携の口）。渡したら終わる（鳴らすのも並べるのも棒読みちゃん）。実物では確かめていない
/// </summary>
public sealed class BouyomiEngine(HttpClient http, Uri baseUri) : ISpeechEngine
{
    /// <summary>声の番号の上限（0 は棒読みちゃんの画面の設定・1〜8 は棒読みちゃんの声）</summary>
    public const int MaxVoice = 8;

    /// <inheritdoc/>
    public EngineKind Kind => EngineKind.Bouyomi;

    /// <summary>声の名前は書かず、番号だけ出す（棒読みちゃんに一覧を聞く口が無いため）</summary>
    /// <inheritdoc/>
    public Task<IReadOnlyList<VoiceChoice>> GetVoicesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<VoiceChoice>>(
        [
            .. Enumerable.Range(0, MaxVoice + 1).Select(i => new VoiceChoice(
                new VoiceRef { Engine = Kind, Id = i.ToString(CultureInfo.InvariantCulture) },
                i == 0 ? "声 0（棒読みちゃんの画面の設定）" : $"声 {i}",
                null)),
        ]);

    /// <inheritdoc/>
    public async Task<SpeakResult> SpeakAsync(string text, VoiceRef voice, double speed, int volume, CancellationToken ct)
    {
        var missing = !int.TryParse(voice.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v > MaxVoice;
        if (missing) v = 0;
        // 速さは速さ×100 で 50〜200（100 がふつう・このアプリの速さ 0.5〜2 に合わせる）・音量は 0〜100。text は URL の中に入るので逃がす
        var s = (int)Math.Round(Math.Clamp(speed, 0.5, 2) * 100);
        var uri = new Uri(baseUri, $"Talk?text={Uri.EscapeDataString(text)}&voice={v}&speed={s}&volume={Math.Clamp(volume, 0, 100)}");
        using var response = await http.GetAsync(uri, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return new SpeakResult(null, missing);
    }

    /// <inheritdoc/>
    public Task<string?> GetCreditPrefixAsync(CancellationToken ct) => Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public Task<string?> GetPolicyAsync(VoiceRef voice, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>読み上げ先で失敗した（どの先か・元の例外）</summary>
public sealed class SpeechEngineException(EngineKind kind, Exception inner) : Exception($"{kind} で読めませんでした", inner)
{
    /// <inheritdoc/>
    /// <summary>失敗した読み上げ先</summary>
    public EngineKind Kind { get; } = kind;
}

/// <summary>読み上げ先の失敗を、記録に書ける形（先の種類と HTTP の番号だけ）にする</summary>
public static class EngineErrors
{
    /// <summary>記録に書く1行（文・名前・声の名前は入れない）</summary>
    public static string Describe(EngineKind kind, Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } code } => $"{kind} が断った（HTTP {(int)code}）",
        HttpRequestException => $"{kind} につながらない",
        TaskCanceledException => $"{kind} が返事をしない",
        JsonException => $"{kind} の返事の形が違う",
        _ => $"{kind} で読めなかった（{e.GetType().Name}）",
    };
}
