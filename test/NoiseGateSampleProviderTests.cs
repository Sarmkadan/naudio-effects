using System;
using NAudio.Wave;
using Xunit;

namespace NAudioEffects.Tests
{
    public class NoiseGateSampleProviderTests
    {
        private const int SampleRate = 44100;

        /// <summary>
        /// Sample provider that reads from a pre-generated buffer.
        /// </summary>
        private class BufferSampleProvider : ISampleProvider
        {
            private readonly float[] _buffer;
            private int _position;

            public BufferSampleProvider(float[] buffer, int sampleRate = SampleRate, int channels = 1)
            {
                _buffer = buffer;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            }

            public WaveFormat WaveFormat { get; }

            public int Read(float[] buffer, int offset, int count)
            {
                int toCopy = Math.Min(count, _buffer.Length - _position);
                if (toCopy > 0)
                {
                    Array.Copy(_buffer, _position, buffer, offset, toCopy);
                    _position += toCopy;
                }
                return toCopy;
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(64)]
        [InlineData(4096)]
        public void Read_QuietSectionAfterLoudBurst_HoldLastsHoldMsForAnyBlockSize(int blockSize)
        {
            const float holdMs = 50f;
            const int burstSamples = 882; // 20 ms of loud signal
            const int quietSamples = 4410; // 100 ms of quiet signal, longer than the hold
            const float quietLevel = 0.001f; // -60 dBFS, below the -30 dB threshold

            var input = new float[burstSamples + quietSamples];
            Array.Fill(input, 0.5f, 0, burstSamples);
            Array.Fill(input, quietLevel, burstSamples, quietSamples);

            var gate = new NoiseGateSampleProvider(new BufferSampleProvider(input))
            {
                ThresholdDb = -30f,
                AttackMs = 0f,
                ReleaseMs = 0f,
                HoldMs = holdMs
            };

            var output = new float[input.Length];
            int position = 0;
            while (position < output.Length)
            {
                int read = gate.Read(output, position, Math.Min(blockSize, output.Length - position));
                if (read == 0)
                {
                    break;
                }
                position += read;
            }
            Assert.Equal(input.Length, position);

            // With unity gain the quiet signal passes unchanged; once the gate closes the output is zero.
            int heldSamples = 0;
            for (int i = burstSamples; i < output.Length; i++)
            {
                if (output[i] > quietLevel / 2f)
                {
                    heldSamples++;
                }
            }

            int expectedHoldSamples = (int)Math.Round(holdMs * SampleRate / 1000.0);
            Assert.InRange(heldSamples, expectedHoldSamples - 1, expectedHoldSamples + 1);
        }
    }
}
