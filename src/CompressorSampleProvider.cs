#nullable enable

using NAudio.Wave;
using NAudio.Dsp;

namespace NAudioEffects
{
    /// <summary>
    /// A sample provider that applies compression to the input audio.
    /// </summary>
    public class CompressorSampleProvider : EffectSampleProviderBase
    {
        private readonly EnvelopeFollower _envelopeFollower;
        private readonly int _sampleRate;
        private readonly int _channels;

        /// <summary>
        /// Initializes a new instance of the <see cref="CompressorSampleProvider"/> class.
        /// </summary>
        /// <param name="source">The source sample provider.</param>
        public CompressorSampleProvider(ISampleProvider source)
            : base(source)
        {
            _sampleRate = source.WaveFormat.SampleRate;
            _channels = source.WaveFormat.Channels;
            _envelopeFollower = new EnvelopeFollower(AttackMs, ReleaseMs, _sampleRate);
        }

        /// <summary>
        /// Gets or sets the threshold in decibels.
        /// </summary>
        /// <value>The threshold in decibels.</value>
        public float ThresholdDb { get; set; } = -20;

        /// <summary>
        /// Gets or sets the compression ratio.
        /// </summary>
        /// <value>The compression ratio.</value>
        public float Ratio { get; set; } = 4;

        /// <summary>
        /// Gets or sets the attack time in milliseconds.
        /// </summary>
        /// <value>The attack time in milliseconds.</value>
        public float AttackMs { get; set; } = 10;

        /// <summary>
        /// Gets or sets the release time in milliseconds.
        /// </summary>
        /// <value>The release time in milliseconds.</value>
        public float ReleaseMs { get; set; } = 100;

        /// <summary>
        /// Gets or sets the knee in decibels.
        /// </summary>
        /// <value>The knee in decibels.</value>
        public float KneeDb { get; set; } = 6;

        /// <summary>
        /// Gets or sets the makeup gain in decibels.
        /// </summary>
        /// <value>The makeup gain in decibels.</value>
        public float MakeupGainDb { get; set; } = 0;

        /// <summary>
        /// Gets the current gain reduction in decibels.
        /// </summary>
        /// <value>The current gain reduction in decibels.</value>
        public float CurrentGainReductionDb { get; private set; }

        public override string ToString() => $"CompressorSampleProvider {{ ThresholdDb = {ThresholdDb}, Ratio = {Ratio}, AttackMs = {AttackMs}, ReleaseMs = {ReleaseMs}, KneeDb = {KneeDb}, MakeupGainDb = {MakeupGainDb} }}";

        /// <summary>
        /// Processes the audio block.
        /// </summary>
        /// <param name="buffer">The audio buffer.</param>
        /// <param name="offset">The offset in the buffer.</param>
        /// <param name="count">The number of samples to process.</param>
        protected override void ProcessBlock(float[] buffer, int offset, int count)
        {
            // Re-apply envelope timing every block so that changes to AttackMs/ReleaseMs
            // made after construction actually take effect.
            _envelopeFollower.SetParameters(AttackMs, ReleaseMs, _sampleRate);

            float threshold = ThresholdDb;
            float knee = Math.Max(KneeDb, 0f);
            float ratio = Math.Max(Ratio, 1f);
            float makeupGainLinear = DbConversion.DbToLinear(MakeupGainDb);

            float gainReductionDb = 0f;

            // Gain is computed per frame and linked across channels: the envelope follows the
            // loudest channel of each frame, so all channels receive the same gain.
            for (int frameStart = 0; frameStart < count; frameStart += _channels)
            {
                int frameEnd = Math.Min(frameStart + _channels, count);

                float peak = 0f;
                for (int i = frameStart; i < frameEnd; i++)
                {
                    peak = Math.Max(peak, Math.Abs(buffer[offset + i]));
                }

                float envelope = _envelopeFollower.ProcessSample(peak);
                float envelopeDb = DbConversion.LinearToDb(envelope);

                gainReductionDb = ComputeGainReductionDb(envelopeDb, threshold, knee, ratio);
                float gain = DbConversion.DbToLinear(gainReductionDb) * makeupGainLinear;

                for (int i = frameStart; i < frameEnd; i++)
                {
                    buffer[offset + i] *= gain;
                }
            }

            CurrentGainReductionDb = gainReductionDb;
        }

        /// <summary>
        /// Computes the static compression curve gain reduction for one envelope level.
        /// </summary>
        /// <param name="envelopeDb">The envelope level in decibels (dBFS).</param>
        /// <param name="threshold">The threshold in decibels (dBFS).</param>
        /// <param name="knee">The soft-knee width in decibels; zero or less gives a hard knee.</param>
        /// <param name="ratio">The compression ratio, at least 1.</param>
        /// <returns>The gain change in decibels; zero or negative.</returns>
        private static float ComputeGainReductionDb(float envelopeDb, float threshold, float knee, float ratio)
        {
            float overshoot = envelopeDb - threshold;
            if (knee <= 0f)
            {
                return overshoot > 0f ? (1f / ratio - 1f) * overshoot : 0f;
            }

            if (2f * overshoot < -knee)
            {
                return 0f;
            }

            if (2f * Math.Abs(overshoot) <= knee)
            {
                float x = overshoot + (knee / 2f);
                return (1f / ratio - 1f) * (x * x) / (2f * knee);
            }

            return (1f / ratio - 1f) * overshoot;
        }
    }
}
