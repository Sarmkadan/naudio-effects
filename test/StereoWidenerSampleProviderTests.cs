using System;
using Xunit;
using NAudio.Wave;
using NAudioEffects;

namespace NAudioEffects.Tests
{
    public class StereoWidenerSampleProviderTests
    {
        private const int SampleRate = 44100;

        // Values are exact in binary floating point, so sums and halves are exact.
        private static readonly float[] StereoInput = { 0.5f, -0.25f, 0.125f, 0.75f, -0.5f, 0.25f };

        private static float[] Process(float[] input, float width)
        {
            var source = new ArraySampleProvider(input, 2);
            var widener = new StereoWidenerSampleProvider(source) { Width = width };
            var buffer = new float[input.Length];
            int read = widener.Read(buffer, 0, buffer.Length);
            Assert.Equal(input.Length, read);
            return buffer;
        }

        [Fact]
        public void Constructor_WithMonoSource_ThrowsArgumentException()
        {
            var monoSource = new ArraySampleProvider(new float[4], 1);
            Assert.Throws<ArgumentException>(() => new StereoWidenerSampleProvider(monoSource));
        }

        [Fact]
        public void Read_WithWidthOne_ReturnsInputUnchanged()
        {
            float[] output = Process(StereoInput, 1.0f);

            Assert.Equal(StereoInput, output);
        }

        [Fact]
        public void Read_WithWidthZero_SetsBothChannelsToMono()
        {
            float[] output = Process(StereoInput, 0.0f);

            for (int i = 0; i < StereoInput.Length; i += 2)
            {
                float expected = (StereoInput[i] + StereoInput[i + 1]) / 2f;
                Assert.Equal(expected, output[i]);
                Assert.Equal(expected, output[i + 1]);
            }
        }

        [Fact]
        public void Width_WhenAboveMaximum_ClampsToTwo()
        {
            var widener = new StereoWidenerSampleProvider(new ArraySampleProvider(new float[4], 2));

            widener.Width = 5f;

            Assert.Equal(2f, widener.Width);
        }

        [Fact]
        public void Width_WhenBelowMinimum_ClampsToZero()
        {
            var widener = new StereoWidenerSampleProvider(new ArraySampleProvider(new float[4], 2));

            widener.Width = -1f;

            Assert.Equal(0f, widener.Width);
        }

        [Theory]
        [InlineData(0.0f)]
        [InlineData(0.5f)]
        [InlineData(1.0f)]
        [InlineData(2.0f)]
        public void Read_AtAnyWidth_PreservesMidSignal(float width)
        {
            float[] output = Process(StereoInput, width);

            for (int i = 0; i < StereoInput.Length; i += 2)
            {
                float inputMid = (StereoInput[i] + StereoInput[i + 1]) / 2f;
                float outputMid = (output[i] + output[i + 1]) / 2f;
                Assert.Equal(inputMid, outputMid, 6);
            }
        }

        [Fact]
        public void Read_WithOddSampleCount_DoesNotThrowOrWritePastCount()
        {
            // Offset 1, count 5: the trailing sample at index 5 is half a frame and must not be touched,
            // and index 6 (past offset + count) must keep its sentinel value.
            const float sentinel = 0.9f;
            var buffer = new float[8];
            Array.Fill(buffer, sentinel);
            var source = new ArraySampleProvider(new float[] { 0.5f, -0.25f, 0.125f, 0.75f, -0.5f }, 2);
            var widener = new StereoWidenerSampleProvider(source) { Width = 0f };

            int read = widener.Read(buffer, 1, 5);

            Assert.Equal(5, read);
            Assert.Equal(sentinel, buffer[0]);
            Assert.Equal(sentinel, buffer[6]);
            Assert.Equal(sentinel, buffer[7]);
        }

        /// <summary>
        /// Source that returns a fixed array of samples, then end of stream.
        /// </summary>
        private sealed class ArraySampleProvider : ISampleProvider
        {
            private readonly float[] _data;
            private int _position;

            public ArraySampleProvider(float[] data, int channels)
            {
                _data = data;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, channels);
            }

            public WaveFormat WaveFormat { get; }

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
