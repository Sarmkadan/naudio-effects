using NAudio.Dsp;
using NAudio.Wave;

namespace NAudioEffects
{
    /// <summary>
    /// A sample provider that applies a brickwall limiter to the input audio.
    /// </summary>
    public class LimiterSampleProvider : EffectSampleProviderBase
    {
        private readonly EnvelopeFollower _envelopeFollower;
        private readonly int _sampleRate;
        private readonly int _channels;

        /// <summary>
        /// Initializes a new instance of the LimiterSampleProvider class.
        /// </summary>
        /// <param name="source">The source sample provider.</param>
        public LimiterSampleProvider(ISampleProvider source)
            : base(source)
        {
            _sampleRate = source.WaveFormat.SampleRate;
            _channels = source.WaveFormat.Channels;
            _envelopeFollower = new EnvelopeFollower(AttackMs, ReleaseMs, _sampleRate);
        }

        /// <summary>
        /// Gets or sets the ceiling in decibels.
        /// </summary>
        /// <value>The ceiling in decibels.</value>
        public float CeilingDb { get; set; } = -1.0f;

        /// <summary>
        /// Gets or sets the release time in milliseconds.
        /// </summary>
        /// <value>The release time in milliseconds.</value>
        public float ReleaseMs { get; set; } = 100;

        /// <summary>
        /// Gets or sets the attack time in milliseconds.
        /// </summary>
        /// <value>The attack time in milliseconds.</value>
        public float AttackMs { get; set; } = 10;

        /// <summary>
        /// Gets the current gain reduction in decibels.
        /// </summary>
        /// <value>The current gain reduction in decibels.</value>
        public float CurrentGainReductionDb { get; private set; }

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

                gainReductionDb = Math.Max(0, envelopeDb - CeilingDb);
                float gain = DbConversion.DbToLinear(-gainReductionDb);

                for (int i = frameStart; i < frameEnd; i++)
                {
                    buffer[offset + i] *= gain;
                }
            }

            CurrentGainReductionDb = gainReductionDb;
        }

        /// <summary>
        /// Returns a concise, informative representation of this limiter.
        /// </summary>
        /// <returns>A string describing the limiter configuration.</returns>
        public override string ToString()
            => $"LimiterSampleProvider {{ CeilingDb = {CeilingDb}, ReleaseMs = {ReleaseMs}, AttackMs = {AttackMs} }}";
    }
}
