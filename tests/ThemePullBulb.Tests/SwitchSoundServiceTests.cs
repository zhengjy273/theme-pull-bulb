using System.Text;
using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public class SwitchSoundServiceTests
{
    [Fact]
    public void BuildClickWavBytes_ProducesValid16Bit44100HzMonoPcmWithNonZeroSamples()
    {
        var service = new SwitchSoundService();
        byte[] wav = service.BuildClickWavBytes();

        Assert.NotNull(wav);
        Assert.True(wav.Length > 1000, $"Expected WAV length > 1000 bytes, got {wav.Length}.");

        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));

        int fmtSize = BitConverter.ToInt32(wav, 16);
        short audioFormat = BitConverter.ToInt16(wav, 20);
        short numChannels = BitConverter.ToInt16(wav, 22);
        int sampleRate = BitConverter.ToInt32(wav, 24);
        short bitsPerSample = BitConverter.ToInt16(wav, 34);

        Assert.Equal(16, fmtSize);
        Assert.Equal(1, audioFormat);
        Assert.Equal(1, numChannels);
        Assert.Equal(44100, sampleRate);
        Assert.Equal(16, bitsPerSample);

        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        int dataSize = BitConverter.ToInt32(wav, 40);
        Assert.True(dataSize > 0);
        Assert.Equal(44 + dataSize, wav.Length);

        bool hasNonZeroSample = false;
        for (int offset = 44; offset + 1 < wav.Length; offset += 2)
        {
            short sample = BitConverter.ToInt16(wav, offset);
            if (sample != 0)
            {
                hasNonZeroSample = true;
                break;
            }
        }

        Assert.True(hasNonZeroSample, "Expected synthesized click waveform to contain non-zero PCM samples.");
    }

    [Fact]
    public void PlayClick_DoesNotThrow()
    {
        var service = new SwitchSoundService();
        var exception = Record.Exception(() => service.PlayClick());
        Assert.Null(exception);
    }
}
