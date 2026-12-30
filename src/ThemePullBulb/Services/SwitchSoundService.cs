using System.IO;
using System.Media;
using System.Text;

namespace ThemePullBulb.Services;

public sealed class SwitchSoundService : IDisposable
{
    private const int SampleRate = 44100;
    private const short BitsPerSample = 16;
    private const short Channels = 1;
    private const double DurationSeconds = 0.045;

    private readonly byte[] _cachedWavBytes;
    private readonly object _playLock = new();
    private MemoryStream? _playerStream;
    private SoundPlayer? _player;
    private bool _disposed;

    public SwitchSoundService()
    {
        _cachedWavBytes = BuildClickWavBytes();
    }

    public byte[] BuildClickWavBytes()
    {
        int sampleCount = (int)(SampleRate * DurationSeconds);
        int dataSize = sampleCount * Channels * (BitsPerSample / 8);

        using var stream = new MemoryStream(44 + dataSize);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        // RIFF header
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));

        // fmt chunk
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write(Channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * Channels * (BitsPerSample / 8));
        writer.Write((short)(Channels * (BitsPerSample / 8)));
        writer.Write(BitsPerSample);

        // data chunk
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);

        for (int i = 0; i < sampleCount; i++)
        {
            double t = (double)i / SampleRate;
            double sample = 0.0;

            // Primary mechanical click pulse at t = 0
            if (t >= 0.0)
            {
                double env1 = Math.Exp(-t / 0.0026) * Math.Min(1.0, t / 0.00025);
                double body1 = Math.Sin(2.0 * Math.PI * 1750.0 * t) * 0.65
                             + Math.Sin(2.0 * Math.PI * 3350.0 * t) * 0.35;
                sample += env1 * body1 * 0.70;
            }

            // Secondary rebound click pulse at t = 17ms
            const double secondPulseStart = 0.017;
            if (t >= secondPulseStart)
            {
                double dt2 = t - secondPulseStart;
                double env2 = Math.Exp(-dt2 / 0.0024) * Math.Min(1.0, dt2 / 0.00025);
                double body2 = Math.Sin(2.0 * Math.PI * 2250.0 * dt2) * 0.60
                             + Math.Sin(2.0 * Math.PI * 4100.0 * dt2) * 0.40;
                sample += env2 * body2 * 0.42;
            }

            // Smooth tail fade-out over the last 3ms
            double remaining = DurationSeconds - t;
            if (remaining < 0.003)
            {
                sample *= Math.Max(0.0, remaining / 0.003);
            }

            double clamped = Math.Clamp(sample, -1.0, 1.0);
            short pcm = (short)Math.Round(clamped * short.MaxValue);
            writer.Write(pcm);
        }

        writer.Flush();
        return stream.ToArray();
    }

    public void PlayClick()
    {
        try
        {
            lock (_playLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (_player is null)
                {
                    var stream = new MemoryStream(_cachedWavBytes, writable: false);
                    var player = new SoundPlayer(stream);
                    try
                    {
                        player.Load();
                        _playerStream = stream;
                        _player = player;
                    }
                    catch
                    {
                        player.Dispose();
                        stream.Dispose();
                        throw;
                    }
                }

                _player.Play();
            }
        }
        catch
        {
            // Never crash on audio device issues.
        }
    }

    public void Dispose()
    {
        lock (_playLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _player?.Dispose();
            _player = null;
            _playerStream?.Dispose();
            _playerStream = null;
        }
    }
}
