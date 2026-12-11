using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Pyokomin.Client;

namespace Pyokomin.Tray;

/// <summary>「届いたイベント」の1行（時刻・種類・配信・test.label・resent・dropped）と、届いた JSON</summary>
public sealed record RecentEvent(DateTimeOffset At, PyokominEvent Event, string? Json)
{
    public string Type => Event.Type;

    public string Stream => Event.Stream?.VideoId ?? "";

    public string TestLabel => Event.Test?.Label ?? "";

    public bool Resent => Event.Resent == true;

    public int? Dropped => Event.Dropped;
}

/// <summary>
/// 直近の届いたイベント（解説 docs/events-and-properties.md）。新しい順に <see cref="Max"/> 通まで持つ。
/// 届いた JSON（やり取りの記録の文字）を eventId で結び、そのまま見せる（仕様書の形の勉強・テストモードの窓との見比べ）。
/// 窓の中だけで使い、記録のファイルには書かない（本文と名前が入るため）
/// </summary>
public sealed class RecentEvents(int max = RecentEvents.DefaultMax)
{
    public const int DefaultMax = 200;

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private readonly LinkedList<RecentEvent> _items = new();
    private readonly Dictionary<string, string> _raw = [];
    private readonly Queue<string> _rawOrder = new();

    public int Max { get; } = max;

    /// <summary>新しい順</summary>
    public IEnumerable<RecentEvent> Items => _items;

    /// <summary>届いた文字（つなぐ部品の RawMessage の受け取りの側）を覚える。eventId のある物だけ</summary>
    public void AddRaw(string text)
    {
        string? id;
        try
        {
            id = JsonNode.Parse(text)?["eventId"]?.GetValue<string>();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return;
        }
        if (id is null || _raw.ContainsKey(id)) return;
        _raw[id] = text;
        _rawOrder.Enqueue(id);
        while (_rawOrder.Count > Max * 2) _raw.Remove(_rawOrder.Dequeue());
    }

    /// <summary>イベントを足す（新しい物が先頭・多すぎたら古い方から捨てる）。足した行を返す</summary>
    public RecentEvent Add(PyokominEvent ev, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var json = _raw.TryGetValue(ev.EventId, out var raw) ? Pretty(raw) : null;
        var item = new RecentEvent(at, ev, json);
        _items.AddFirst(item);
        while (_items.Count > Max) _items.RemoveLast();
        return item;
    }

    /// <summary>全部捨てる</summary>
    public void Clear()
    {
        _items.Clear();
        _raw.Clear();
        _rawOrder.Clear();
    }

    /// <summary>届いた JSON を字下げして読みやすくする（欄の並びと値はそのまま）</summary>
    internal static string Pretty(string raw)
    {
        try
        {
            return JsonNode.Parse(raw)?.ToJsonString(Indented) ?? raw;
        }
        catch (JsonException)
        {
            return raw;
        }
    }
}
