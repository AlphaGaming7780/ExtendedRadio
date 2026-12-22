using System;
using System.IO;
using NLayer;

namespace ExtendedRadio.Streams
{
	internal sealed class Mp3StreamDecoder : IStreamDecoder
	{
		private readonly Mp3FrameReader m_Reader;
		private readonly MpegFrameDecoder m_Decoder = new();

		public Mp3StreamDecoder(Stream stream)
		{
			m_Reader = new Mp3FrameReader(stream);
		}

		public int SampleRate => m_Reader.SampleRate;
		public int Channels => m_Reader.Channels;
		public int Bitrate => m_Reader.BitRate / 1000;

		public int Read(float[] samples)
		{
			while (m_Reader.Next())
			{
				try
				{
					int count = m_Decoder.DecodeFrame(m_Reader, samples, 0);
					if (count > 0) return count;
				}
				catch (Exception e) when (e is InvalidDataException || e is EndOfStreamException || e is IndexOutOfRangeException)
				{
					// Corrupted frame: skip it.
					m_Decoder.Reset();
				}
			}
			return 0;
		}

		public void Dispose() { }
	}
}
