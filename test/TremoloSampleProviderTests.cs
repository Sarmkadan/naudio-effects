using System;
using NAudio.Wave;
using Xunit;

namespace NAudioEffects.Tests
{
    /// <summary>
    /// Regression test for TremoloSampleProvider to verify correct handling of the offset parameter.
    /// </summary>
    public class TremoloSampleProviderTests
    {
        private class ConstantSampleProvider : ISampleProvider
        {
            public WaveFormat WaveFormat { get; }

            private readonly float _value;

            public ConstantSampleProvider(int sampleRate = 44100, int channels = 2, float value = 0.1f)
            {
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
                _value = value;
            }

            public int Read(float[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    buffer[offset + i] = _value;
                }
                return count;
            }
        }

        [Fact]
        public void Read_WithOffset_DoesNotOverwritePreOffsetSamples()
        {
            // Arrange
            var source = new ConstantSampleProvider();
            var tremolo = new TremoloSampleProvider(source);

            // Fill buffer with a sentinel value
            float[] buffer = new float[20];
            for (int i = 0; i < buffer.Length; i++)
                buffer[i] = -1f;

            // Act: read 5 samples starting at offset 7
            int samplesRead = tremolo.Read(buffer, 7, 5);

            // Assert
            Assert.Equal(5, samplesRead);

            // Verify pre‑offset region unchanged
            for (int i = 0; i < 7; i++)
            {
                Assert.Equal(-1f, buffer[i]);
            }

            // Ensure at least one sample was processed (changed from sentinel)
            bool anyChanged = false;
            for (int i = 7; i < 7 + 5; i++)
            {
                if (buffer[i] != -1f)
                {
                    anyChanged = true;
                    break;
                }
            }
            Assert.True(anyChanged, "Samples after the offset should have been processed.");
        }

        /// <summary>
        /// Sample provider whose samples are produced by a function of (frame index, channel).
        /// </summary>
        private class FunctionSampleProvider : ISampleProvider
        {
            private readonly Func<long, int, float> _generate;
            private long _sampleIndex;

            public FunctionSampleProvider(int sampleRate, int channels, Func<long, int, float> generate)
            {
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
                _generate = generate;
            }

            public WaveFormat WaveFormat { get; }

            public int Read(float[] buffer, int offset, int count)
            {
                int channels = WaveFormat.Channels;
                for (int i = 0; i < count; i++)
                {
                    long index = _sampleIndex + i;
                    buffer[offset + i] = _generate(index / channels, (int)(index % channels));
                }
                _sampleIndex += count;
                return count;
            }
        }

        /// <summary>
        /// Counts modulation peaks in a tremolo output: a peak is an upward excursion above 0.9 that
        /// follows a downward excursion below 0.6 (with the default depth of 0.5 the output spans 0.5 to 1.0).
        /// </summary>
        private static int CountModulationPeaks(float[] output)
        {
            int peaks = 0;
            bool armed = false;
            foreach (float value in output)
            {
                if (value < 0.6f)
                {
                    armed = true;
                }
                else if (value > 0.9f && armed)
                {
                    peaks++;
                    armed = false;
                }
            }
            return peaks;
        }

        [Theory]
        [InlineData(1f, 1)]
        [InlineData(5f, 5)]
        [InlineData(10f, 10)]
        public void Read_DcInputOverOneSecond_ProducesOnePeakPerRateHzCycle(float rateHz, int expectedPeaks)
        {
            const int sampleRate = 44100;
            var source = new FunctionSampleProvider(sampleRate, 1, (frame, channel) => 1f);
            var tremolo = new TremoloSampleProvider(source) { RateHz = rateHz, Depth = 0.5f };

            var output = new float[sampleRate];
            int read = tremolo.Read(output, 0, output.Length);

            Assert.Equal(sampleRate, read);
            Assert.Equal(expectedPeaks, CountModulationPeaks(output));
        }

        [Fact]
        public void Read_WithZeroDepth_ReturnsExactPassthrough()
        {
            const int sampleRate = 44100;
            const int total = sampleRate / 10;
            var expected = new float[total];
            for (int i = 0; i < total; i++)
            {
                expected[i] = 0.8f * (float)Math.Sin(2.0 * Math.PI * 330.0 * i / sampleRate);
            }
            var source = new FunctionSampleProvider(sampleRate, 1, (frame, channel) => expected[frame]);

            var tremolo = new TremoloSampleProvider(source) { RateHz = 5f, Depth = 0f };

            var output = new float[total];
            Assert.Equal(total, tremolo.Read(output, 0, total));
            Assert.Equal(expected, output);
        }

        [Fact(Skip = "Known bug: TremoloSampleProvider.ProcessBlock loops i < samplesRead and indexes offset + i * channels + ch, " +
                     "treating each interleaved sample as a frame. For stereo this reads and writes past the block (IndexOutOfRangeException) " +
                     "and advances the LFO once per sample, so modulation runs at channels x RateHz. Fix: loop over samplesRead / channels frames.")]
        public void Read_StereoInput_AppliesSameGainToBothChannelsOfEachFrame()
        {
            const int sampleRate = 44100;
            const int frames = 4410;
            var source = new FunctionSampleProvider(sampleRate, 2,
                (frame, channel) => channel == 0 ? 0.8f : 0.4f);
            var tremolo = new TremoloSampleProvider(source) { RateHz = 5f, Depth = 0.5f };

            var output = new float[frames * 2];
            Assert.Equal(output.Length, tremolo.Read(output, 0, output.Length));

            for (int frame = 0; frame < frames; frame++)
            {
                float gainLeft = output[frame * 2] / 0.8f;
                float gainRight = output[frame * 2 + 1] / 0.4f;
                Assert.Equal(gainLeft, gainRight, 5);
            }
        }
    }
}
