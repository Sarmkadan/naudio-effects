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

        [Fact]
        public void Read_LoudSignalAboveThreshold_PassesAtUnityGainOnceSettled()
        {
            const int total = SampleRate / 2;
            var input = new float[total];
            Array.Fill(input, 0.5f); // about -6 dBFS, well above the -30 dB threshold

            var gate = new NoiseGateSampleProvider(new BufferSampleProvider(input))
            {
                ThresholdDb = -30f
            };

            float[] output = ReadAll(gate, total, blockSize: 512);

            for (int i = total - 1000; i < total; i++)
            {
                Assert.Equal(input[i], output[i], 5);
            }
        }

        [Fact]
        public void Read_QuietSignalBelowThreshold_GainAfterHoldPlusRelease_IsAboutOneOverE()
        {
            // The release is exponential with ReleaseMs as its time constant, so exactly
            // HoldMs + ReleaseMs after the gate starts closing the gain is still about 1/e, not zero.
            const float holdMs = 50f;
            const float releaseMs = 50f;
            const float quietLevel = 0.001f; // -60 dBFS, below the -30 dB threshold
            const int total = SampleRate;
            int holdSamples = (int)Math.Round(holdMs * SampleRate / 1000.0);
            int releaseSamples = (int)Math.Round(releaseMs * SampleRate / 1000.0);

            var input = new float[total];
            Array.Fill(input, quietLevel);

            float[] output = ReadAll(CreateGate(input, holdMs, releaseMs), total, blockSize: 512);

            float gain = output[holdSamples + releaseSamples] / quietLevel;
            Assert.InRange(gain, Math.Exp(-1) - 0.02, Math.Exp(-1) + 0.02);
        }

        [Fact]
        public void Read_QuietSignalBelowThreshold_DecaysNearZeroAfterHoldAndSeveralReleaseTimeConstants()
        {
            const float holdMs = 50f;
            const float releaseMs = 50f;
            const float quietLevel = 0.001f; // -60 dBFS, below the -30 dB threshold
            const int total = SampleRate;
            int holdSamples = (int)Math.Round(holdMs * SampleRate / 1000.0);
            int releaseSamples = (int)Math.Round(releaseMs * SampleRate / 1000.0);

            var input = new float[total];
            Array.Fill(input, quietLevel);

            float[] output = ReadAll(CreateGate(input, holdMs, releaseMs), total, blockSize: 512);

            // Ten release time constants: the gain is about e^-10 (roughly 4.5e-5).
            float gain = output[holdSamples + 10 * releaseSamples] / quietLevel;
            Assert.True(gain < 1e-3f, $"Expected near-zero gain, got {gain}.");
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(-1f)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void AttackMs_InvalidValue_ThrowsAndKeepsPreviousValue(float value)
        {
            var gate = new NoiseGateSampleProvider(new BufferSampleProvider(new float[16]));
            float previous = gate.AttackMs;

            Assert.ThrowsAny<ArgumentException>(() => gate.AttackMs = value);
            Assert.Equal(previous, gate.AttackMs);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(-1f)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void ReleaseMs_InvalidValue_ThrowsAndKeepsPreviousValue(float value)
        {
            var gate = new NoiseGateSampleProvider(new BufferSampleProvider(new float[16]));
            float previous = gate.ReleaseMs;

            Assert.ThrowsAny<ArgumentException>(() => gate.ReleaseMs = value);
            Assert.Equal(previous, gate.ReleaseMs);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(-1f)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void HoldMs_InvalidValue_ThrowsAndKeepsPreviousValue(float value)
        {
            var gate = new NoiseGateSampleProvider(new BufferSampleProvider(new float[16]));
            float previous = gate.HoldMs;

            Assert.ThrowsAny<ArgumentException>(() => gate.HoldMs = value);
            Assert.Equal(previous, gate.HoldMs);
        }

        [Fact]
        public void ThresholdDb_NaN_ThrowsAndKeepsPreviousValue()
        {
            var gate = new NoiseGateSampleProvider(new BufferSampleProvider(new float[16]));
            float previous = gate.ThresholdDb;

            Assert.ThrowsAny<ArgumentException>(() => gate.ThresholdDb = float.NaN);
            Assert.Equal(previous, gate.ThresholdDb);
        }

        [Fact]
        public void Constructor_SourceWithZeroSampleRate_Throws()
        {
            var source = new BufferSampleProvider(new float[16], sampleRate: 0);

            Assert.ThrowsAny<ArgumentException>(() => new NoiseGateSampleProvider(source));
        }

        [Fact]
        public void Read_WithBypass_PassesSourceThroughUnchanged()
        {
            const int total = SampleRate;
            var input = new float[total];
            for (int i = 0; i < total; i++)
            {
                // 440 Hz sine at -60 dBFS: below the threshold, so an active gate would attenuate it
                input[i] = 0.001f * (float)Math.Sin(2.0 * Math.PI * 440.0 * i / SampleRate);
            }

            var bypassed = CreateGate(input, holdMs: 50f, releaseMs: 50f);
            bypassed.Bypass = true;
            float[] output = ReadAll(bypassed, total, blockSize: 512);
            Assert.Equal(input, output);

            // Sanity check: the same input without bypass is attenuated, so the bypass assertion is meaningful.
            float[] processed = ReadAll(CreateGate(input, holdMs: 50f, releaseMs: 50f), total, blockSize: 512);
            float tailPeak = 0f;
            for (int i = total - 1000; i < total; i++)
            {
                tailPeak = Math.Max(tailPeak, Math.Abs(processed[i]));
            }
            Assert.True(tailPeak < 1e-6f, $"Expected the gate to close without bypass, tail peak was {tailPeak}.");
        }

        private static NoiseGateSampleProvider CreateGate(float[] input, float holdMs, float releaseMs)
        {
            return new NoiseGateSampleProvider(new BufferSampleProvider(input))
            {
                ThresholdDb = -30f,
                AttackMs = 0f,
                ReleaseMs = releaseMs,
                HoldMs = holdMs
            };
        }

        private static float[] ReadAll(ISampleProvider provider, int total, int blockSize)
        {
            var output = new float[total];
            int position = 0;
            while (position < total)
            {
                int read = provider.Read(output, position, Math.Min(blockSize, total - position));
                if (read == 0)
                {
                    break;
                }
                position += read;
            }
            Assert.Equal(total, position);
            return output;
        }
    }
}
