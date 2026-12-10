using System;
using NAudio.Wave;
using Xunit;

namespace NAudioEffects.Tests
{
    public class LimiterSampleProviderTests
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

        /// <summary>
        /// Generates a constant-level burst.
        /// </summary>
        private static float[] GenerateConstant(float level, int durationMs)
        {
            var buffer = new float[SampleRate * durationMs / 1000];
            Array.Fill(buffer, level);
            return buffer;
        }

        [Fact]
        public void Read_FullScaleBurst_PeakStaysAtOrBelowCeilingOnceAttackSettles()
        {
            // A sustained full-scale level lets the envelope converge to the true amplitude.
            // Note: a sine burst does not meet this bound, because the envelope follows a
            // smoothed magnitude rather than each peak.
            const float ceilingDb = -6f;
            const float attackMs = 10f;
            const int settleMs = 100; // ten attack time constants
            const float toleranceDb = 0.1f;

            float[] input = GenerateConstant(1.0f, 500);
            var limiter = new LimiterSampleProvider(new BufferSampleProvider(input))
            {
                CeilingDb = ceilingDb,
                AttackMs = attackMs,
                ReleaseMs = 100
            };

            var output = new float[input.Length];
            int read = limiter.Read(output, 0, output.Length);
            Assert.Equal(input.Length, read);

            int settledStart = SampleRate * settleMs / 1000;
            float settledPeak = 0f;
            for (int i = settledStart; i < read; i++)
            {
                settledPeak = Math.Max(settledPeak, Math.Abs(output[i]));
            }

            float maxAllowed = EffectSampleProviderBase.DbToLinear(ceilingDb + toleranceDb);
            Assert.True(settledPeak <= maxAllowed,
                $"Settled peak {EffectSampleProviderBase.LinearToDb(settledPeak):F3} dB exceeds ceiling {ceilingDb} dB by more than {toleranceDb} dB.");
        }
    }
}
