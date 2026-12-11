using Windows.Media.SpeechSynthesis;

namespace Pyokomin.Speech;

/// <summary>
/// Windows の声（Windows.Media.SpeechSynthesis）。SSML の口は使わない（本文に書かれた命令を読ませないため）
/// </summary>
public sealed class WindowsVoiceEngine : ISpeechEngine
{
    /// <inheritdoc/>
    public EngineKind Kind => EngineKind.Windows;

    /// <inheritdoc/>
    public Task<IReadOnlyList<VoiceChoice>> GetVoicesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<VoiceChoice>>(
        [
            .. SpeechSynthesizer.AllVoices.Select(v => new VoiceChoice(new VoiceRef { Engine = Kind, Id = v.Id }, v.DisplayName, null)),
        ]);

    /// <inheritdoc/>
    public async Task<SpeakResult> SpeakAsync(string text, VoiceRef voice, double speed, int volume, CancellationToken ct)
    {
        var all = SpeechSynthesizer.AllVoices;
        var chosen = all.FirstOrDefault(v => v.Id == voice.Id);
        using var synth = new SpeechSynthesizer { Voice = chosen ?? SpeechSynthesizer.DefaultVoice };
        synth.Options.SpeakingRate = Math.Clamp(speed, 0.5, 2);
        synth.Options.AudioVolume = Math.Clamp(volume, 0, 100) / 100.0;
        using var stream = await synth.SynthesizeTextToStreamAsync(text).AsTask(ct).ConfigureAwait(false);
        var bytes = new byte[stream.Size];
        using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size).AsTask(ct).ConfigureAwait(false);
        reader.ReadBytes(bytes);
        return new SpeakResult(bytes, chosen is null);
    }

    /// <inheritdoc/>
    public Task<string?> GetCreditPrefixAsync(CancellationToken ct) => Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public Task<string?> GetPolicyAsync(VoiceRef voice, CancellationToken ct) => Task.FromResult<string?>(null);
}
