// 仮のサーバーを動かす。
//
//   dotnet run --project tools/FakeServer -- [番号] [先に進める回数] [--test-mode]
//
//   番号の既定は 18080。先に進める回数を渡すと、筋書きをその回数だけ一度に進めてから始める
//   （配信中・固定・アンケートの所から見られる）。--test-mode を付けると、筋書きの途中でテストの配信が開く。
//
// 試しの鍵は本物の鍵ではない。起動すると、貼る用の鍵の文字列を表示する。
using Pyokomin.FakeServer;

var numbers = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
var options = new FakeServerOptions
{
    Port = numbers.Length > 0 ? int.Parse(numbers[0], System.Globalization.CultureInfo.InvariantCulture) : 18080,
    SkipTicks = numbers.Length > 1 ? int.Parse(numbers[1], System.Globalization.CultureInfo.InvariantCulture) : 0,
    TestModeInScenario = args.Contains("--test-mode"),
};

await using var server = new FakeServer(options);
await server.StartAsync();
Console.WriteLine($"仮のサーバー: {server.Url}");
Console.WriteLine($"試しの鍵（コメントの本文まで）        : {FakeServer.FakeToken("text")}");
Console.WriteLine($"試しの鍵（コメントの本文まで・呼び名も）: {FakeServer.FakeToken("text", nickname: true)}");
Console.WriteLine($"試しの鍵（数と状態だけ）              : {FakeServer.FakeToken("counts")}");
Console.WriteLine("止めるときは Ctrl+C");

var stop = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.TrySetResult();
};
await stop.Task;
