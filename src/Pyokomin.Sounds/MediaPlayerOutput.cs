using Windows.Media.Core;
using Windows.Media.Playback;

namespace Pyokomin.Sounds;

/// <summary>Windows の MediaPlayer で鳴らす（wav・mp3。追加の部品なし）。<see cref="SoundPool"/> に渡す</summary>
public static class MediaPlayerOutput
{
    /// <summary>1つ鳴らす。ファイルが無ければ始めない。鳴り終わり・失敗で後片付けして <paramref name="done"/> を呼ぶ</summary>
    public static bool Start(string file, int volume, Action done)
    {
        if (!File.Exists(file)) return false;
        var player = new MediaPlayer { Volume = volume / 100.0, AutoPlay = false };
        void Finish()
        {
            player.Dispose();
            done();
        }
        player.MediaEnded += (_, _) => Finish();
        player.MediaFailed += (_, _) => Finish();
        player.Source = MediaSource.CreateFromUri(new Uri(Path.GetFullPath(file)));
        player.Play();
        return true;
    }
}
