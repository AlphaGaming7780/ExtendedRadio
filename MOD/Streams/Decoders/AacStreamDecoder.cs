using System;
using System.IO;
using SharpJaad.AAC;

namespace ExtendedRadio.Streams
{
	/// <summary>Decodes AAC-LC and HE-AAC (v1 and v2, often called AAC+).</summary>
	internal sealed class AacStreamDecoder : IStreamDecoder
	{
		private readonly AdtsFrameReader m_Reader;
		private readonly SampleBuffer m_Samples = new();
		private Decoder m_Decoder;
		private int m_Format = -1;

		public AacStreamDecoder(Stream stream)
		{
			m_Reader = new AdtsFrameReader(stream);
			m_Samples.SetBigEndian(false);
		}

		public int SampleRate => m_Samples.SampleRate;
		public int Channels => m_Samples.Channels;
		/// <summary>The bitrate isn't in the frames, and each one has a different size.</summary>
		public int Bitrate => 0;

		public int Read(float[] samples)
		{
			while (m_Reader.Next())
			{
				int format = m_Reader.ObjectType << 16 | m_Reader.SampleRateIndex << 8 | m_Reader.ChannelConfiguration;
				if (format != m_Format)
				{
					m_Decoder = CreateDecoder();
					m_Format = format;
				}

				try
				{
					m_Decoder.DecodeFrame(m_Reader.Buffer, m_Reader.DataOffset, m_Reader.DataLength, m_Samples);
				}
				catch (AACException)
				{
					// Corrupted frame: skip it. The decoder keeps the state of the previous frame, so start again with a new one.
					m_Format = -1;
					continue;
				}

				byte[] data = m_Samples.Data;
				int count = data.Length / 2;
				// Damaged data can also be decoded as something else than mono or stereo.
				if (count == 0 || count > samples.Length || m_Samples.Channels is not (1 or 2)) continue;
				for (int i = 0; i < count; i++) samples[i] = (short)(data[i * 2] | data[i * 2 + 1] << 8) / 32768f;
				return count;
			}
			return 0;
		}

		private Decoder CreateDecoder()
		{
			int channels = m_Reader.ChannelConfiguration;
			if (channels is not (1 or 2)) throw new NotSupportedException($"AAC channel configuration {channels}, only mono and stereo are supported");
			DecoderConfig config = new();
			config.SetProfile((Profile)m_Reader.ObjectType);
			config.SetSampleFrequency((SampleFrequency)m_Reader.SampleRateIndex);
			config.SetChannelConfiguration((ChannelConfiguration)channels);
			try { return new Decoder(config); }
			catch (AACException e) { throw new NotSupportedException(e.Message); }
		}

		public void Dispose() { }
	}
}
