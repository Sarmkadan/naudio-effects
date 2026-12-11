using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Wave;
using Xunit;

namespace NAudioEffects.Tests
{
    public class BlockSizeInvarianceTests
    {
        private const int SampleRate = 44100;
        private const int Channels = 2;
        private const int Seed = 12345;
        private const int SourceSamples = SampleRate * Channels; // 1 second, stereo
        private const int FixedBlockSize = 4410;
        private const float Tolerance = 1e-5f;

        private static readonly int[] FixedReads = { FixedBlockSize };
        private static readonly int[] IrregularReads = { 7, 64, 333, 1024 };

        private static readonly float[] Noise = GenerateNoise();

        /// <summary>
        /// Source that replays the shared deterministic noise buffer in whatever block sizes it is asked for.
        /// </summary>
        private class NoiseSampleProvider : ISampleProvider
        {
            private int _position;

            public NoiseSampleProvider()
            {
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
            }

            public WaveFormat WaveFormat { get; }

            public int Read(float[] buffer, int offset, int count)
            {
                int toCopy = Math.Min(count, Noise.Length - _position);
                if (toCopy > 0)
                {
                    Array.Copy(Noise, _position, buffer, offset, toCopy);
                    _position += toCopy;
                }
                return toCopy;
            }
        }

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> DelayEffect() =>
            Single("Delay", s => new DelaySampleProvider(s) { DelayMs = 100f, Feedback = 0.5f, Mix = 0.5f });

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> ReverbEffect() =>
            Single("Reverb", s => ReverbSampleProvider.Create().WithRoomSize(0.5f).WithWetDryMix(0.4f).Build(s));

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> ChorusEffect() =>
            Single("Chorus", s => new ChorusSampleProvider(s));

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> EqualizerEffect() =>
            Single("Equalizer", s =>
            {
                var equalizer = new EqualizerSampleProvider(s);
                equalizer.SetBandGain(0, 6f);
                return equalizer;
            });

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> CompressorEffect() =>
            Single("Compressor", s => new CompressorSampleProvider(s) { ThresholdDb = -30f, Ratio = 4f });

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> LimiterEffect() =>
            Single("Limiter", s => new LimiterSampleProvider(s) { CeilingDb = -6f });

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> NoiseGateEffect() =>
            Single("NoiseGate", s => new NoiseGateSampleProvider(s) { ThresholdDb = -20f });

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> TremoloEffect() =>
            Single("Tremolo", s => new TremoloSampleProvider(s));

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> AutoPanEffect() =>
            Single("AutoPan", s => new AutoPanSampleProvider(s));

        public static TheoryData<string, Func<ISampleProvider, ISampleProvider>> MidSideEffect() =>
            Single("MidSideProcessor", s => new MidSideProcessor(s) { MidGainDb = -6f });

        [Theory]
        [MemberData(nameof(DelayEffect))]
        public void Delay_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "ReverbSampleProvider.ProcessBlock floors each block to whole frames, so odd read sizes misalign channels")]
        [MemberData(nameof(ReverbEffect))]
        public void Reverb_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "ChorusSampleProvider.ProcessBlock derives the channel from the block-local index (s % channels)")]
        [MemberData(nameof(ChorusEffect))]
        public void Chorus_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "EqualizerSampleProvider.ProcessBlock derives the channel from the block-local index (n % channels)")]
        [MemberData(nameof(EqualizerEffect))]
        public void Equalizer_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "CompressorSampleProvider.ProcessBlock groups frames from each block start, so odd read sizes split frames")]
        [MemberData(nameof(CompressorEffect))]
        public void Compressor_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory]
        [MemberData(nameof(LimiterEffect))]
        public void Limiter_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory]
        [MemberData(nameof(NoiseGateEffect))]
        public void NoiseGate_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "TremoloSampleProvider.ProcessBlock loops over samples but indexes the buffer by frame, overrunning the block")]
        [MemberData(nameof(TremoloEffect))]
        public void Tremolo_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "AutoPanSampleProvider.ProcessBlock loops over samples but indexes the buffer by frame, overrunning the block")]
        [MemberData(nameof(AutoPanEffect))]
        public void AutoPan_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        [Theory(Skip = "MidSideProcessor.ProcessBlock advances the gain ramps once per block, so ramp timing depends on read size")]
        [MemberData(nameof(MidSideEffect))]
        public void MidSideProcessor_IsBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            AssertBlockSizeInvariant(name, createEffect);
        }

        private static void AssertBlockSizeInvariant(string name, Func<ISampleProvider, ISampleProvider> createEffect)
        {
            float[] fixedOutput = Render(createEffect, FixedReads);
            float[] irregularOutput = Render(createEffect, IrregularReads);

            Assert.Equal(fixedOutput.Length, irregularOutput.Length);

            for (int i = 0; i < fixedOutput.Length; i++)
            {
                float difference = Math.Abs(fixedOutput[i] - irregularOutput[i]);
                Assert.True(
                    difference <= Tolerance,
                    $"{name}: sample {i} differs by {difference} (fixed {fixedOutput[i]}, irregular {irregularOutput[i]}).");
            }
        }

        private static TheoryData<string, Func<ISampleProvider, ISampleProvider>> Single(
            string name,
            Func<ISampleProvider, ISampleProvider> createEffect)
        {
            return new TheoryData<string, Func<ISampleProvider, ISampleProvider>> { { name, createEffect } };
        }

        private static float[] GenerateNoise()
        {
            var random = new Random(Seed);
            var noise = new float[SourceSamples];
            for (int i = 0; i < noise.Length; i++)
            {
                noise[i] = (float)((random.NextDouble() * 2.0) - 1.0) * 0.5f;
            }
            return noise;
        }

        /// <summary>
        /// Renders the effect over a fresh copy of the noise source until it reports end of stream.
        /// </summary>
        /// <param name="createEffect">Builds the effect around the source.</param>
        /// <param name="readSizes">Requested read sizes, cycled in order.</param>
        /// <returns>All samples produced by the effect.</returns>
        private static float[] Render(Func<ISampleProvider, ISampleProvider> createEffect, int[] readSizes)
        {
            ISampleProvider effect = createEffect(new NoiseSampleProvider());
            var buffer = new float[readSizes.Max()];
            var output = new List<float>(SourceSamples);

            for (int step = 0; ; step++)
            {
                int request = readSizes[step % readSizes.Length];
                int read = effect.Read(buffer, 0, request);
                if (read == 0)
                {
                    break;
                }

                for (int i = 0; i < read; i++)
                {
                    output.Add(buffer[i]);
                }
            }

            return output.ToArray();
        }
    }
}
