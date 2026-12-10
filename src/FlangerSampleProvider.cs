#nullable enable

using System;
using NAudio.Wave;

namespace NAudioEffects
{
    /// <summary>
    /// Flanger effect using LFO-modulated short delay (0.1-10ms) with feedback.
    /// Creates a sweeping, whooshing sound by mixing the input with a delayed,
    /// phase-modulated copy of itself. The delay time is modulated by a low-frequency
    /// oscillator (LFO) to produce the characteristic flanging effect.
    /// </summary>
    public class FlangerSampleProvider : EffectSampleProviderBase
    {
        // One circular delay line per channel; all lines share the write index because
        // every channel advances by one frame at a time.
        private float[][] _delayLines = Array.Empty<float[]>();
        private int _delayCapacity;
        private int _writeIndex;
        private readonly float _sampleRate;
        private float _lfoPhase;

        // Default parameters
        private const float DefaultRateHz = 0.1f;      // Slow modulation for flanging
        private const float DefaultDepthMs = 2.0f;       // 2ms depth typical for flanging
        private const float DefaultFeedback = 0.5f;       // 50% feedback typical
        private const float DefaultDelayMs = 1.0f;       // Base delay of 1ms
        private const float DefaultMix = 0.5f;           // Equal mix of dry and wet

        // Feedback magnitude limit; keeps the recirculating signal decaying.
        private const float MaxFeedback = 0.99f;
        private const float TwoPi = (float)(2.0 * Math.PI);

        /// <summary>
        /// Gets or sets the LFO rate in Hz (0.01-2).
        /// </summary>
        public float RateHz { get; set; } = DefaultRateHz;

        /// <summary>
        /// Gets or sets the modulation depth in milliseconds (0-10).
        /// </summary>
        public float DepthMs { get; set; } = DefaultDepthMs;

        /// <summary>
        /// Gets or sets the amount of delayed signal fed back into the delay line.
        /// Values are clamped to -0.99..0.99 during processing; 0 disables feedback.
        /// </summary>
        public float Feedback { get; set; } = DefaultFeedback;

        /// <summary>
        /// Gets or sets the base delay time in milliseconds (0.1-10).
        /// </summary>
        public float DelayMs { get; set; } = DefaultDelayMs;

        /// <summary>
        /// Gets or sets the mix level (0 = dry only, 1 = wet only).
        /// </summary>
        public float Mix { get; set; } = DefaultMix;

        /// <summary>
        /// Returns a string representation of the flanger parameters.
        /// </summary>
        public override string ToString() => $"FlangerSampleProvider {{ RateHz = {RateHz}, DepthMs = {DepthMs}, Feedback = {Feedback}, DelayMs = {DelayMs}, Mix = {Mix} }}";

        /// <summary>
        /// Initializes a new instance of the <see cref="FlangerSampleProvider"/> class.
        /// </summary>
        /// <param name="source">The source sample provider.</param>
        public FlangerSampleProvider(ISampleProvider source)
        : base(source)
        {
            _sampleRate = source.WaveFormat.SampleRate;
            EnsureDelayCapacity();
        }

        /// <summary>
        /// Processes a block of samples.
        /// </summary>
        /// <param name="buffer">The audio buffer.</param>
        /// <param name="offset">The offset in the buffer.</param>
        /// <param name="samplesRead">The number of samples to process.</param>
        protected override void ProcessBlock(float[] buffer, int offset, int samplesRead)
        {
            int channels = WaveFormat.Channels;
            int frames = samplesRead / channels;

            // Grow delay lines if the current delay parameters need more space
            EnsureDelayCapacity();

            float wetMix = Math.Clamp(Mix, 0.0f, 1.0f);
            float feedback = Math.Clamp(Feedback, -MaxFeedback, MaxFeedback);
            float lfoIncrement = (float)(2.0 * Math.PI * RateHz / _sampleRate);

            for (int frame = 0; frame < frames; frame++)
            {
                int frameStart = offset + frame * channels;
                for (int ch = 0; ch < channels; ch++)
                {
                    ProcessSample(buffer, frameStart + ch, ch, wetMix, feedback);
                }

                _writeIndex = (_writeIndex + 1) % _delayCapacity;

                // Advance the LFO once per frame so the sweep is smooth
                _lfoPhase += lfoIncrement;
                if (_lfoPhase >= TwoPi)
                {
                    _lfoPhase -= TwoPi;
                }
            }
        }

        /// <summary>
        /// Processes one sample of one channel: reads the modulated delayed value,
        /// writes input plus feedback into that channel's delay line, and mixes the output.
        /// </summary>
        private void ProcessSample(float[] buffer, int index, int channelIndex, float wetMix, float feedback)
        {
            // Slight phase shift per channel for a stereo spread
            float lfo = (float)Math.Sin(_lfoPhase + (channelIndex * 0.5f));

            // Delay in samples; LFO ranges from -1 to 1 and scales the depth around the base delay.
            // Clamped to at least one sample and at most the room left in the line.
            double delaySamples = (DelayMs + (DepthMs * lfo)) * 0.001 * _sampleRate;
            delaySamples = Math.Clamp(delaySamples, 1.0, _delayCapacity - 2);

            float[] line = _delayLines[channelIndex];
            float delayed = ReadFractional(line, _writeIndex, delaySamples);
            float input = buffer[index];

            line[_writeIndex] = input + (delayed * feedback);
            buffer[index] = MixWetDry(input, delayed, wetMix);
        }

        /// <summary>
        /// Reads a delay line at a fractional delay using linear interpolation.
        /// </summary>
        /// <param name="line">The circular delay line.</param>
        /// <param name="writeIndex">The index that will be written next; the delay is measured back from it.</param>
        /// <param name="delaySamples">The delay in samples. Must be at least 1 and less than the line length.</param>
        /// <returns>The interpolated sample.</returns>
        private static float ReadFractional(float[] line, int writeIndex, double delaySamples)
        {
            // Adding the length keeps the position non-negative before wrapping
            double readPos = writeIndex + line.Length - delaySamples;
            double readFloor = Math.Floor(readPos);
            int index0 = (int)readFloor % line.Length;
            int index1 = (index0 + 1) % line.Length;
            float fraction = (float)(readPos - readFloor);

            float sample0 = line[index0];
            float sample1 = line[index1];
            return sample0 + (fraction * (sample1 - sample0));
        }

        /// <summary>
        /// Allocates one delay line per channel large enough for the current delay settings.
        /// Existing lines are replaced only when more capacity is needed.
        /// </summary>
        private void EnsureDelayCapacity()
        {
            // Largest possible delay is the base delay plus the full depth
            double maxDelaySamples = (DelayMs + Math.Abs(DepthMs)) * 0.001 * _sampleRate;

            // Two extra slots for the interpolation pair and the slot being written
            int required = Math.Max(0, (int)Math.Ceiling(maxDelaySamples)) + 3;
            if (required <= _delayCapacity)
            {
                return;
            }

            int channels = WaveFormat.Channels;
            _delayLines = new float[channels][];
            for (int ch = 0; ch < channels; ch++)
            {
                _delayLines[ch] = new float[required];
            }

            _delayCapacity = required;
            _writeIndex = 0;
        }
    }
}
