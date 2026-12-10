using System;
using Xunit;
using NAudioEffects;

namespace NAudioEffects.Tests
{
    /// <summary>
    /// Tests for the <see cref="SilenceDetector"/> class.
    /// </summary>
    public class SilenceDetectorTests
    {
        private const int SampleRate = 44100;
        private const int Channels = 2;
        private const float ThresholdDb = -50f;
        private const double MinDurationSeconds = 0.5;

        private SilenceDetector CreateDetector()
        {
            return new SilenceDetector(SampleRate, Channels, ThresholdDb, MinDurationSeconds);
        }

        private float[] CreateBuffer(int seconds, float amplitude)
        {
            int frames = SampleRate * seconds;
            int samples = frames * Channels;
            var buffer = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                buffer[i] = amplitude;
            }
            return buffer;
        }

        /// <summary>
        /// Verifies that pure silence (zero amplitude) is detected as a single silent region.
        /// </summary>
        [Fact]
        public void PureSilence_IsDetected()
        {
            var detector = CreateDetector();
            var buffer = CreateBuffer(1, 0f); // 1 second of silence
            detector.Process(buffer, 0, buffer.Length);
            detector.Complete();

            Assert.Single(detector.Regions);
            var region = detector.Regions[0];
            Assert.Equal(TimeSpan.FromSeconds(1), region.Duration);
            Assert.Equal(TimeSpan.Zero, region.Start);
            Assert.Equal(TimeSpan.FromSeconds(1), region.End);
        }

        /// <summary>
        /// Verifies that a signal above the silence threshold is not detected as silence.
        /// </summary>
        [Fact]
        public void SignalAboveThreshold_IsNotDetected()
        {
            var detector = CreateDetector();
            // 0.1 amplitude ≈ -20 dB, above -50 dB threshold
            var buffer = CreateBuffer(1, 0.1f);
            detector.Process(buffer, 0, buffer.Length);
            detector.Complete();

            Assert.Empty(detector.Regions);
        }

        /// <summary>
        /// Verifies that the behavior at the silence threshold: exactly at threshold is not silence, just below is silence.
        /// </summary>
        [Fact]
        public void ThresholdBoundary_Behavior()
        {
            var detector = CreateDetector();

            // Amplitude exactly at threshold (-50 dB)
            float amplitudeAtThreshold = (float)Math.Pow(10.0, ThresholdDb / 20.0);
            var bufferAtThreshold = CreateBuffer(1, amplitudeAtThreshold);
            detector.Process(bufferAtThreshold, 0, bufferAtThreshold.Length);
            detector.Complete();
            Assert.Empty(detector.Regions);

            // Amplitude just below threshold (slightly quieter)
            float amplitudeBelowThreshold = amplitudeAtThreshold * 0.9f;
            var bufferBelowThreshold = CreateBuffer(1, amplitudeBelowThreshold);
            detector = CreateDetector(); // reset
            detector.Process(bufferBelowThreshold, 0, bufferBelowThreshold.Length);
            detector.Complete();
            Assert.Single(detector.Regions);
        }

        /// <summary>
        /// Verifies that silence shorter than the minimum duration is ignored.
        /// </summary>
        [Fact]
        public void ShortSilenceBelowMinimumDuration_IsIgnored()
        {
            var detector = CreateDetector();
            // 0.3 seconds of silence, below the 0.5s minimum
            int frames = (int)(SampleRate * 0.3);
            int samples = frames * Channels;
            var buffer = new float[samples]; // all zeros
            detector.Process(buffer, 0, buffer.Length);
            detector.Complete();

            Assert.Empty(detector.Regions);
        }

        /// <summary>
        /// Verifies that invalid constructor arguments are rejected, including zero channels.
        /// </summary>
        [Theory]
        [InlineData(0, Channels, ThresholdDb, MinDurationSeconds)]
        [InlineData(SampleRate, 0, ThresholdDb, MinDurationSeconds)]
        [InlineData(SampleRate, Channels, float.NaN, MinDurationSeconds)]
        [InlineData(SampleRate, Channels, ThresholdDb, -1.0)]
        public void Constructor_WithInvalidArguments_Throws(int sampleRate, int channels, float thresholdDb, double minDurationSeconds)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SilenceDetector(sampleRate, channels, thresholdDb, minDurationSeconds));
        }

        /// <summary>
        /// Verifies that a trailing partial frame is not read past the requested count.
        /// </summary>
        [Fact]
        public void Process_WithCountNotMultipleOfChannels_DoesNotReadPastCount()
        {
            var detector = CreateDetector();
            // Only the first 3 samples are in range: one full stereo frame plus half of the next.
            // Samples at index 3 and beyond are loud and must not be read.
            var buffer = new float[] { 0f, 0f, 0f, 1f, 1f };
            detector.Process(buffer, 0, 3);

            Assert.Equal(TimeSpan.FromSeconds(1.0 / SampleRate), detector.TotalDuration);
        }

        /// <summary>
        /// Verifies that a partial frame is completed by the next call and judged on both of its samples.
        /// </summary>
        [Fact]
        public void Process_PartialFrameSplitAcrossCalls_IsCompletedByNextCall()
        {
            var detector = CreateDetector();
            int silentFrames = SampleRate - 1; // 1 second minus one frame
            var silence = new float[silentFrames * Channels + 1]; // ends with the left sample of a frame
            detector.Process(silence, 0, silence.Length);

            // The right sample of that frame is loud, so the frame is not silent and the region ends before it.
            detector.Process(new float[] { 0.1f }, 0, 1);
            detector.Complete();

            Assert.Single(detector.Regions);
            Assert.Equal(TimeSpan.Zero, detector.Regions[0].Start);
            Assert.Equal(TimeSpan.FromSeconds(silentFrames / (double)SampleRate), detector.Regions[0].End);
        }

        /// <summary>
        /// Verifies that calling Complete more than once reports the trailing silence region only once.
        /// </summary>
        [Fact]
        public void Complete_CalledTwice_ReportsRegionOnce()
        {
            var detector = CreateDetector();
            var buffer = CreateBuffer(1, 0f);
            detector.Process(buffer, 0, buffer.Length);
            detector.Complete();
            detector.Complete();

            Assert.Single(detector.Regions);
        }

        /// <summary>
        /// Verifies that a silence region running to the end of the stream is reported by Complete.
        /// </summary>
        [Fact]
        public void SilenceEndingAtStreamEnd_IsReportedByComplete()
        {
            var detector = CreateDetector();
            var buffer = CreateBuffer(2, 0.1f); // 2 seconds of loud audio
            Array.Clear(buffer, SampleRate * Channels, SampleRate * Channels); // silence in the second second
            detector.Process(buffer, 0, buffer.Length);
            detector.Complete();

            Assert.Single(detector.Regions);
            Assert.Equal(TimeSpan.FromSeconds(1), detector.Regions[0].Start);
            Assert.Equal(TimeSpan.FromSeconds(2), detector.Regions[0].End);
        }
    }
}