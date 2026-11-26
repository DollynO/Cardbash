using System;
using System.Buffers.Binary;
using CardBase.Scripts.Abilities;
using Godot;

namespace CardBase.Scripts;

internal static class ComboAudio
{
    internal static AudioStreamWav Create(ComboCue cue)
    {
        var (start, end, noise, duration) = cue switch
        {
            ComboCue.Shatter => (1650f, 320f, 0.85f, 0.17f),
            ComboCue.Detonation => (270f, 70f, 0.5f, 0.27f),
            ComboCue.DarkEdge => (420f, 140f, 0.25f, 0.19f),
            ComboCue.Freeze => (710f, 1450f, 0.15f, 0.23f),
            ComboCue.ShockBurst => (1160f, 260f, 0.6f, 0.21f),
            ComboCue.ToxicWound => (420f, 690f, 0.35f, 0.19f),
            _ => throw new ArgumentOutOfRangeException(nameof(cue))
        };

        const int sampleRate = 22050;
        var frames = (int)(sampleRate * duration);
        var data = new byte[frames * sizeof(short)];
        var random = new Random((int)cue);
        var phase = 0f;
        for (var i = 0; i < frames; i++)
        {
            var progress = (float)i / frames;
            phase += Mathf.Tau * Mathf.Lerp(start, end, progress) / sampleRate;
            var envelope = Mathf.Min(1f, i / 32f) * Mathf.Pow(1f - progress, 3f);
            var grain = (random.NextSingle() * 2f - 1f) * (1f - progress);
            var sample = Mathf.Lerp(Mathf.Sin(phase), grain, noise) * envelope;
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * sizeof(short)), (short)(sample * short.MaxValue));
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = sampleRate,
            Data = data
        };
    }
}
