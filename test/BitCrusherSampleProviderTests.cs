using System;
using NAudio.Wave;
using NAudioEffects;
using Xunit;

namespace NAudioEffects.Tests
{
    public class BitCrusherSampleProviderTests
    {
        private class ConstantSampleProvider : ISampleProvider
        {
            private readonly float _value;
            private readonly WaveFormat _waveFormat;

            public ConstantSampleProvider(float value, int channels = 1, int sampleRate = 44100)
            {
                _value = value;
                _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            }

            public WaveFormat WaveFormat => _waveFormat;

            public int Read(float[] buffer, int offset, int count)
            {
                for (int n = 0; n < count; n++)
                {
                    buffer[offset + n] = _value;
                }
                return count;
            }
        }

        [Fact]
        public void Constructor_ThrowsArgumentNullException_WhenSourceIsNull()
        {
            Assert.Throws<ArgumentNullException>(() => new BitCrusherSampleProvider(null!));
        }

        [Fact]
        public void BitDepth_SetValueLessThanOne_ThrowsArgumentOutOfRangeException()
        {
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => provider.BitDepth = 0);
        }

        [Fact]
        public void BitDepth_SetValueGreaterThanThirtyTwo_ThrowsArgumentOutOfRangeException()
        {
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => provider.BitDepth = 33);
        }

        [Fact]
        public void HoldFactor_SetValueLessThanOne_ThrowsArgumentOutOfRangeException()
        {
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => provider.HoldFactor = 0);
        }

        [Fact]
        public void Read_ThrowsArgumentNullException_WhenBufferIsNull()
        {
            // Arrange
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => provider.Read(null!, 0, 10));
        }

        [Fact]
        public void Read_ThrowsArgumentOutOfRangeException_WhenOffsetIsNegative()
        {
            // Arrange
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            var buffer = new float[20];

            // Act & Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => provider.Read(buffer, -1, 10));
        }

        [Fact]
        public void Read_ThrowsArgumentOutOfRangeException_WhenSamplesReadIsNegative()
        {
            // Arrange
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            var buffer = new float[20];

            // Act & Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => provider.Read(buffer, 0, -5));
        }

        [Fact]
        public void Read_ThrowsArgumentException_WhenOffsetAndSamplesReadExceedBufferLength()
        {
            // Arrange
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            var buffer = new float[10];

            // Act & Assert
            Assert.Throws<ArgumentException>(() => provider.Read(buffer, 5, 10));
        }

        [Fact]
        public void Read_DoesNotThrow_WhenArgumentsAreValid()
        {
            // Arrange
            var provider = new BitCrusherSampleProvider(new ConstantSampleProvider(0.5f));
            var buffer = new float[20];

            // Act
            var read = provider.Read(buffer, 0, buffer.Length);

            // Assert
            Assert.Equal(buffer.Length, read);
            // We can also check that the buffer has been processed (values changed)
            // But for brevity, we just ensure no exception is thrown.
        }

        [Fact]
        public void Read_WithHoldFactorFour_RepeatsEachCrushedValueForFourSamplesPerChannel()
        {
            // Arrange: stereo ramps over 16 frames, so every hold group has a distinct value
            const int channels = 2;
            const int frames = 16;
            var data = new float[frames * channels];
            for (int f = 0; f < frames; f++)
            {
                data[f * channels] = f / 16f;
                data[(f * channels) + 1] = -f / 16f;
            }
            var provider = new BitCrusherSampleProvider(new ArraySampleProvider(data, channels))
            {
                BitDepth = 8,
                HoldFactor = 4,
                Mix = 1f
            };
            var buffer = new float[data.Length];

            // Act
            provider.Read(buffer, 0, buffer.Length);

            // Assert: each channel holds its crushed value for runs of four frames
            for (int ch = 0; ch < channels; ch++)
            {
                for (int group = 0; group < frames / 4; group++)
                {
                    float held = buffer[(group * 4 * channels) + ch];
                    for (int i = 1; i < 4; i++)
                    {
                        int frame = (group * 4) + i;
                        Assert.Equal(held, buffer[(frame * channels) + ch]);
                    }
                }
            }

            // The first crushed value is the input at frame 0 quantized to 8 bits (127 levels per side)
            Assert.Equal(0f, buffer[0]);
            // Frame 4 is the first sample of the second group: 0.25 * 127 = 31.75, rounded to 32
            Assert.Equal(32f / 127f, buffer[4 * channels], 5);
        }

        [Fact]
        public void Read_WithDifferentStereoRamps_ProcessesChannelsIndependently()
        {
            // Arrange
            const int channels = 2;
            const int frames = 32;
            var left = new float[frames];
            var right = new float[frames];
            var interleaved = new float[frames * channels];
            for (int f = 0; f < frames; f++)
            {
                left[f] = f / 32f;
                right[f] = 1f - (f / 32f);
                interleaved[f * channels] = left[f];
                interleaved[(f * channels) + 1] = right[f];
            }

            var stereo = new BitCrusherSampleProvider(new ArraySampleProvider(interleaved, channels))
            {
                BitDepth = 4,
                HoldFactor = 3,
                Mix = 1f
            };
            var stereoOutput = new float[interleaved.Length];
            stereo.Read(stereoOutput, 0, stereoOutput.Length);

            // Act: process each channel alone with identical settings
            var leftOutput = ProcessMono(left);
            var rightOutput = ProcessMono(right);

            // Assert: each channel of the stereo output matches its mono reference
            for (int f = 0; f < frames; f++)
            {
                Assert.Equal(leftOutput[f], stereoOutput[f * channels]);
                Assert.Equal(rightOutput[f], stereoOutput[(f * channels) + 1]);
            }
        }

        [Fact]
        public void Read_WithMixZero_LeavesInputUntouched()
        {
            // Arrange
            const int channels = 2;
            var input = new float[64];
            for (int n = 0; n < input.Length; n++)
            {
                input[n] = (float)Math.Sin(n * 0.37) * 0.9f;
            }
            var provider = new BitCrusherSampleProvider(new ArraySampleProvider((float[])input.Clone(), channels))
            {
                BitDepth = 2,
                HoldFactor = 4,
                Mix = 0f
            };
            var buffer = new float[input.Length];

            // Act
            provider.Read(buffer, 0, buffer.Length);

            // Assert
            Assert.Equal(input, buffer);
        }

        private static float[] ProcessMono(float[] input)
        {
            var provider = new BitCrusherSampleProvider(new ArraySampleProvider((float[])input.Clone(), 1))
            {
                BitDepth = 4,
                HoldFactor = 3,
                Mix = 1f
            };
            var output = new float[input.Length];
            provider.Read(output, 0, output.Length);
            return output;
        }

        private class ArraySampleProvider : ISampleProvider
        {
            private readonly float[] _data;
            private readonly WaveFormat _waveFormat;
            private int _position;

            public ArraySampleProvider(float[] data, int channels)
            {
                _data = data;
                _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, channels);
            }

            public WaveFormat WaveFormat => _waveFormat;

            public int Read(float[] buffer, int offset, int count)
            {
                int n = Math.Min(count, _data.Length - _position);
                Array.Copy(_data, _position, buffer, offset, n);
                _position += n;
                return n;
            }
        }
    }
}