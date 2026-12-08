using System.Buffers.Binary;
using Microsoft.AspNetCore.Http;

namespace RikiPath.WebApi.Infrastructure;

/// <summary>Reduces steady microphone noise in the PCM format used by speaking practice.</summary>
internal static class SpeakingAudioNoiseReducer
{
    private const int SampleRate = 16_000;
    private const int HeaderLength = 44;
    private const int MaxWavBytes = HeaderLength + 30 * SampleRate * sizeof(short);
    private const int FrameSamples = 160;

    public static async Task<byte[]?> CleanWavAsync(IFormFile audioFile, CancellationToken cancellationToken)
    {
        if (audioFile.Length is <= HeaderLength or > MaxWavBytes || (audioFile.Length - HeaderLength) % 2 != 0)
            return null;

        await using var input = audioFile.OpenReadStream();
        var header = new byte[HeaderLength];
        await input.ReadExactlyAsync(header, cancellationToken);
        if (!IsSupportedWav(header, audioFile.Length))
            return null;

        var wav = new byte[(int)audioFile.Length];
        header.CopyTo(wav, 0);
        await input.ReadExactlyAsync(wav.AsMemory(HeaderLength), cancellationToken);
        ReduceNoise(wav, cancellationToken);
        return wav;
    }

    private static bool IsSupportedWav(ReadOnlySpan<byte> header, long length)
        => header[..4].SequenceEqual("RIFF"u8)
           && header.Slice(8, 4).SequenceEqual("WAVE"u8)
           && header.Slice(12, 4).SequenceEqual("fmt "u8)
           && header.Slice(36, 4).SequenceEqual("data"u8)
           && BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(4, 4)) == length - 8
           && BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(16, 4)) == 16
           && BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(20, 2)) == 1
           && BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(22, 2)) == 1
           && BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(24, 4)) == SampleRate
           && BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(34, 2)) == 16
           && BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(40, 4)) == length - HeaderLength;

    private static void ReduceNoise(byte[] wav, CancellationToken cancellationToken)
    {
        var sampleCount = (wav.Length - HeaderLength) / sizeof(short);
        var samples = new float[sampleCount];
        var previousInput = 0f;
        var previousOutput = 0f;
        var highPassAlpha = (float)(SampleRate / (SampleRate + 2 * Math.PI * 75));
        for (var i = 0; i < sampleCount; i++)
        {
            if (i % 16_384 == 0) cancellationToken.ThrowIfCancellationRequested();
            var input = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(HeaderLength + i * 2, 2)) / 32768f;
            var output = highPassAlpha * (previousOutput + input - previousInput);
            samples[i] = output;
            previousInput = input;
            previousOutput = output;
        }

        var frameCount = (sampleCount + FrameSamples - 1) / FrameSamples;
        var levels = new float[frameCount];
        for (var frame = 0; frame < frameCount; frame++)
        {
            var start = frame * FrameSamples;
            var end = Math.Min(start + FrameSamples, sampleCount);
            double sum = 0;
            for (var i = start; i < end; i++)
                sum += samples[i] * samples[i];
            levels[frame] = (float)Math.Sqrt(sum / (end - start));
        }

        var sorted = (float[])levels.Clone();
        Array.Sort(sorted);
        var quiet = sorted[(int)((frameCount - 1) * 0.2)];
        var loud = sorted[(int)((frameCount - 1) * 0.9)];
        if (loud >= 0.003f && loud >= quiet * 2.5f)
        {
            var threshold = Math.Clamp(quiet * 2, 0.0015f, 0.02f);
            var active = new bool[frameCount];
            for (var frame = 0; frame < frameCount; frame++)
            {
                if (levels[frame] < threshold) continue;
                var start = Math.Max(0, frame - 8);
                var end = Math.Min(frameCount - 1, frame + 8);
                for (var neighbor = start; neighbor <= end; neighbor++)
                    active[neighbor] = true;
            }

            var gain = 1f;
            for (var i = 0; i < sampleCount; i++)
            {
                var target = active[i / FrameSamples] ? 1f : 0.2f;
                gain += (target - gain) * (target > gain ? 0.0125f : 0.0015f);
                samples[i] *= gain;
            }
        }

        for (var i = 0; i < sampleCount; i++)
        {
            var sample = (short)Math.Clamp((int)Math.Round(samples[i] * 32768), short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(HeaderLength + i * 2, 2), sample);
        }
    }

}

/// <summary>Lets transcription, audio feedback, and storage reopen the same cleaned recording independently.</summary>
internal sealed class BufferedSpeakingAudioFile(byte[] bytes) : IFormFile
{
    public string ContentType { get; set; } = "audio/wav";
    public string ContentDisposition { get; set; } = string.Empty;
    public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
    public long Length => bytes.Length;
    public string Name => "audioFile";
    public string FileName => "speaking-clean.wav";
    public Stream OpenReadStream() => new MemoryStream(bytes, writable: false);
    public void CopyTo(Stream target) => target.Write(bytes);
    public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
        => target.WriteAsync(bytes.AsMemory(), cancellationToken).AsTask();
}
