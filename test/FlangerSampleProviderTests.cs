using System;
using NAudio.Wave;
using Xunit;

namespace NAudioEffects.Tests
{
    /// <summary>
    /// Regression test to ensure that providers correctly honour the offset parameter
    /// when reading samples.
    /// </summary>
    public class FlangerSampleProviderTests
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

        private class ArraySampleProvider : ISampleProvider
        {
            public WaveFormat WaveFormat { get; }

            private readonly float[] _samples;
            private int _position;

            public ArraySampleProvider(float[] samples, int sampleRate = 44100, int channels = 1)
            {
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
                _samples = samples;
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int n = Math.Min(count, _samples.Length - _position);
                Array.Copy(_samples, _position, buffer, offset, n);
                _position += n;
                return n;
            }
        }

        private class NoiseSampleProvider : ISampleProvider
        {
            public WaveFormat WaveFormat { get; }

            private readonly Random _random;

            public NoiseSampleProvider(int seed, int sampleRate = 44100, int channels = 2)
            {
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
                _random = new Random(seed);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    buffer[offset + i] = (float)(_random.NextDouble() * 2.0 - 1.0);
                }
                return count;
            }
        }

        [Fact]
        public void Read_WithOffset_DoesNotOverwritePreOffsetSamples()
        {
            // Arrange
            var source = new ConstantSampleProvider();
            var flanger = new FlangerSampleProvider(source);

            // Fill buffer with a sentinel value
            float[] buffer = new float[20];
            for (int i = 0; i < buffer.Length; i++)
                buffer[i] = -1f;

            // Act: read 5 samples starting at offset 7
            int samplesRead = flanger.Read(buffer, 7, 5);

            // Assert
            Assert.Equal(5, samplesRead);

            // The region before the offset must remain untouched
            for (int i = 0; i < 7; i++)
            {
                Assert.Equal(-1f, buffer[i]);
            }

            // At least one of the written samples must differ from the sentinel value,
            // confirming that processing occurred.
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

        [Fact]
        public void Read_WithStereoSource_ProcessesWithinBlockWithoutThrowing()
        {
            // Arrange: stereo block of 1000 frames placed at offset 50 of a larger buffer
            const int frames = 1000;
            const int offset = 50;
            var source = new NoiseSampleProvider(seed: 1, channels: 2);
            var flanger = new FlangerSampleProvider(source);

            float[] buffer = new float[offset + frames * 2 + 50];
            Array.Fill(buffer, -2f);

            // Act
            int samplesRead = flanger.Read(buffer, offset, frames * 2);

            // Assert
            Assert.Equal(frames * 2, samplesRead);
            for (int i = 0; i < offset; i++)
            {
                Assert.Equal(-2f, buffer[i]);
            }
            for (int i = offset + samplesRead; i < buffer.Length; i++)
            {
                Assert.Equal(-2f, buffer[i]);
            }
        }

        [Fact]
        public void Read_WithStereoSourceAndSilentRight_KeepsRightChannelSilent()
        {
            // Arrange: left channel carries signal, right channel is silent.
            // A shared delay line would leak left-channel energy into the right output.
            float[] interleaved = new float[2 * 4410];
            for (int frame = 0; frame < 4410; frame++)
            {
                interleaved[frame * 2] = 0.5f;
            }
            var source = new ArraySampleProvider(interleaved, channels: 2);
            var flanger = new FlangerSampleProvider(source)
            {
                DelayMs = 1f,
                DepthMs = 0.5f,
                Feedback = 0.7f,
                Mix = 1f
            };

            float[] buffer = new float[interleaved.Length];

            // Act
            flanger.Read(buffer, 0, buffer.Length);

            // Assert
            for (int frame = 0; frame < 4410; frame++)
            {
                Assert.Equal(0f, buffer[frame * 2 + 1]);
            }
        }

        [Fact]
        public void Read_WithMixZero_ReturnsInputUnchanged()
        {
            // Arrange
            float[] input = new float[2 * 2000];
            var random = new Random(7);
            for (int i = 0; i < input.Length; i++)
            {
                input[i] = (float)(random.NextDouble() * 2.0 - 1.0);
            }

            var flanger = new FlangerSampleProvider(new ArraySampleProvider(input, channels: 2))
            {
                Mix = 0f,
                Feedback = 0.8f
            };

            float[] buffer = new float[input.Length];

            // Act
            int samplesRead = flanger.Read(buffer, 0, buffer.Length);

            // Assert
            Assert.Equal(input.Length, samplesRead);
            for (int i = 0; i < input.Length; i++)
            {
                Assert.Equal(input[i], buffer[i], 6);
            }
        }

        [Fact]
        public void Read_WithFeedbackAndImpulse_ProducesDecayingEchoTrain()
        {
            // Arrange: mono, wet only, fixed 10 ms delay (441 samples at 44.1 kHz), feedback 0.5
            const int delaySamples = 441;
            const int length = delaySamples * 5 + 1;
            float[] input = new float[length];
            input[0] = 1f;

            var flanger = new FlangerSampleProvider(new ArraySampleProvider(input, channels: 1))
            {
                DelayMs = 10f,
                DepthMs = 0f,
                Feedback = 0.5f,
                Mix = 1f
            };

            float[] buffer = new float[length];

            // Act
            flanger.Read(buffer, 0, length);

            // Assert: echoes at k * 441 with amplitude 0.5^(k-1), silence in between
            for (int k = 1; k <= 5; k++)
            {
                float expected = (float)Math.Pow(0.5, k - 1);
                Assert.True(Math.Abs(buffer[k * delaySamples] - expected) < 1e-3f,
                    $"Echo {k} expected {expected} but was {buffer[k * delaySamples]}.");
            }

            Assert.True(Math.Abs(buffer[100]) < 1e-6f, "Samples between echoes should be silent.");
            Assert.True(Math.Abs(buffer[delaySamples + 100]) < 1e-6f, "Samples between echoes should be silent.");
        }

        [Fact]
        public void Read_WithTenSecondsOfNoise_StaysFinite()
        {
            // Arrange: 10 s of stereo noise at 44.1 kHz with feedback above the clamp limit
            const int sampleRate = 44100;
            const int channels = 2;
            const int totalSamples = 10 * sampleRate * channels;
            const int blockSize = 4096;

            var flanger = new FlangerSampleProvider(new NoiseSampleProvider(seed: 99, sampleRate, channels))
            {
                Feedback = 1.0f,
                Mix = 1f,
                DelayMs = 5f,
                DepthMs = 4f
            };

            float[] buffer = new float[blockSize];
            long processed = 0;
            bool allFinite = true;

            // Act
            while (processed < totalSamples)
            {
                int read = flanger.Read(buffer, 0, blockSize);
                Assert.True(read > 0);
                for (int i = 0; i < read; i++)
                {
                    allFinite &= float.IsFinite(buffer[i]);
                }
                processed += read;
            }

            // Assert
            Assert.True(allFinite, "The flanger produced NaN or infinity during 10 s of noise.");
        }
    }
}
