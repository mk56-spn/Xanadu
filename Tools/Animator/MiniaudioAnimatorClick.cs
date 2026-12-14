using System.IO;
using Xanadu.Audio;
using Xanadu.Model.Animator;

namespace Xanadu.Tools.Animator;

/// <summary>
/// The metronome click: a short, decaying sine tick synthesized in memory (no temp files)
/// and played through <see cref="AudioEngine"/>.
/// </summary>
public sealed class MiniaudioAnimatorClick : IAnimatorClick, IDisposable
{
    private const int MixRate = 44100;
    private const float Seconds = 0.04f;

    private AudioEngine? _engine;
    private AudioSample? _accent;
    private AudioSample? _beat;
    private bool _failed;

    public void Click(bool accent)
    {
        if (!Ready())
            return;

        AudioSample? sample = accent ? _accent : _beat;
        if (sample is not null)
            _engine!.MasterBus.Play(sample);
    }

    private bool Ready()
    {
        if (_engine is not null)
            return true;
        if (_failed)
            return false;

        try
        {
            _engine = AudioEngine.Create(new AudioEngineOptions
            {
                Backend = AudioBackend.Auto,
                ShareMode = AudioShareMode.LowLatency,
                TargetPeriodMs = 4,
            });
            _accent = _engine.LoadSample(BuildTickWav(1760f, 0.5f));
            _beat = _engine.LoadSample(BuildTickWav(1100f, 0.25f));
            return _accent is not null && _beat is not null;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine($"Metronome click is off: {exception.Message}");
            _failed = true;
            return false;
        }
    }

    private static byte[] BuildTickWav(float frequency, float gain)
    {
        int samples = (int)(MixRate * Seconds);
        using var ms = new MemoryStream(44 + samples * 2);
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + samples * 2);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(MixRate);
            writer.Write(MixRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)MixRate;
                float envelope = MathF.Exp(-t * 120f);
                writer.Write((short)(MathF.Sin(MathF.Tau * frequency * t) * envelope * short.MaxValue * 0.8f * gain));
            }
        }

        return ms.ToArray();
    }

    public void Dispose()
    {
        _accent?.Dispose();
        _beat?.Dispose();
        _engine?.Dispose();
        _accent = null;
        _beat = null;
        _engine = null;
    }
}
