namespace ExtendedRadio.Streams
{
	/// <summary>Converts mono/stereo samples at any rate to stereo at a fixed rate (linear interpolation).</summary>
	internal sealed class StreamResampler
	{
		private readonly int m_InputRate;
		private readonly int m_OutputRate;
		private readonly int m_InputChannels;
		private readonly double m_Step;
		private double m_Position = 1; // 0 = the previous frame, 1 = the first frame of the input.
		private float m_PreviousLeft;
		private float m_PreviousRight;

		public StreamResampler(int inputRate, int inputChannels, int outputRate)
		{
			m_InputRate = inputRate;
			m_InputChannels = inputChannels;
			m_OutputRate = outputRate;
			m_Step = (double)inputRate / outputRate;
		}

		/// <summary>The size of the output needed for this number of input samples.</summary>
		public int GetMaxOutputCount(int inputCount) => (int)((long)(inputCount / m_InputChannels + 2) * m_OutputRate / m_InputRate + 2) * 2;

		public int Process(float[] input, int inputCount, float[] output)
		{
			int frames = inputCount / m_InputChannels;
			if (frames == 0) return 0;

			int written = 0;
			while (m_Position <= frames)
			{
				int index = (int)m_Position;
				float fraction = (float)(m_Position - index);
				Get(input, index - 1, out float left, out float right);
				if (fraction > 0)
				{
					Get(input, index, out float nextLeft, out float nextRight);
					left += (nextLeft - left) * fraction;
					right += (nextRight - right) * fraction;
				}
				output[written++] = left;
				output[written++] = right;
				m_Position += m_Step;
			}

			Get(input, frames - 1, out m_PreviousLeft, out m_PreviousRight);
			m_Position -= frames;
			return written;
		}

		private void Get(float[] input, int frame, out float left, out float right)
		{
			if (frame < 0) { left = m_PreviousLeft; right = m_PreviousRight; return; }
			left = input[frame * m_InputChannels];
			right = m_InputChannels > 1 ? input[frame * m_InputChannels + 1] : left;
		}
	}
}
