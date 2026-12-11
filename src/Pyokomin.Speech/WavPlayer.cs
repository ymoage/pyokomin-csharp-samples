using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Pyokomin.Speech;

/// <summary>wav のバイトを MediaPlayer で鳴らし、鳴り終わるまで待つ（待ち行列が1つずつ読むため）</summary>
public static class WavPlayer
{
    /// <summary>鳴らして、鳴り終わる（か失敗する・止められる）まで待つ</summary>
    public static async Task PlayAsync(byte[] wav, CancellationToken ct)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(wav);
            await writer.StoreAsync().AsTask(ct).ConfigureAwait(false);
            await writer.FlushAsync().AsTask(ct).ConfigureAwait(false);
            writer.DetachStream();
        }
        stream.Seek(0);
        using var player = new MediaPlayer { AutoPlay = false };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.MediaEnded += (_, _) => done.TrySetResult();
        player.MediaFailed += (_, e) => done.TrySetException(new InvalidOperationException($"鳴らせませんでした（{e.Error}）"));
        player.Source = MediaSource.CreateFromStream(stream, "audio/wav");
        player.Play();
        using var registration = ct.Register(() => done.TrySetCanceled(ct));
        try
        {
            await done.Task.ConfigureAwait(false);
        }
        finally
        {
            player.Pause();
        }
    }
}
