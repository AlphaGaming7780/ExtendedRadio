using System.IO;

namespace ExtendedRadio.Streams
{
	/// <summary>Reads AAC frames. In a stream, each one has a small header which describes the format (ADTS).</summary>
	internal sealed class AdtsFrameReader : FrameReader
	{
		public const int kHeaderSize = 7;
		public const int kMaxFrameLength = (1 << 13) - 1;
		private const int kSampleRateCount = 12;

		public AdtsFrameReader(Stream stream) : base(stream, kHeaderSize) { }

		public byte[] Buffer => m_Buffer;
		public int DataOffset => m_Start + GetHeaderSize(m_Start);
		public int DataLength => FrameLength - GetHeaderSize(m_Start);
		/// <summary>The type of AAC, as in an MP4 file: 2 for AAC-LC, which is also the base of HE-AAC.</summary>
		public int ObjectType => (m_Buffer[m_Start + 2] >> 6) + 1;
		public int SampleRateIndex => (m_Buffer[m_Start + 2] >> 2) & 15;
		public int ChannelConfiguration => (m_Buffer[m_Start + 2] & 1) << 2 | m_Buffer[m_Start + 3] >> 6;

		// The checksum is optional.
		private int GetHeaderSize(int offset) => (m_Buffer[offset + 1] & 1) == 0 ? kHeaderSize + 2 : kHeaderSize;

		protected override int GetFrameLength(int offset)
		{
			byte[] b = m_Buffer;
			// 12 bits set, then the MPEG version (any), and the layer (always 0).
			if (b[offset] != 0xFF || (b[offset + 1] & 0xF6) != 0xF0) return 0;
			if (((b[offset + 2] >> 2) & 15) >= kSampleRateCount) return 0;
			// Several blocks of audio in a frame: nobody does it.
			if ((b[offset + 6] & 3) != 0) return 0;
			int length = (b[offset + 3] & 3) << 11 | b[offset + 4] << 3 | b[offset + 5] >> 5;
			return length > GetHeaderSize(offset) ? length : 0;
		}

		/// <summary>Same type, sample rate and channels.</summary>
		protected override uint GetFormat(int offset) => (uint)((m_Buffer[offset + 2] & 0xFD) << 8 | m_Buffer[offset + 3] & 0xC0);

		protected override void OnFrame() { }

		/// <summary>Writes the header of a frame that doesn't have one.</summary>
		public static void WriteHeader(Stream output, int objectType, int sampleRateIndex, int channelConfiguration, int dataLength)
		{
			int length = dataLength + kHeaderSize;
			output.WriteByte(0xFF);
			output.WriteByte(0xF1);
			output.WriteByte((byte)((objectType - 1) << 6 | sampleRateIndex << 2 | channelConfiguration >> 2));
			output.WriteByte((byte)((channelConfiguration & 3) << 6 | length >> 11));
			output.WriteByte((byte)(length >> 3));
			output.WriteByte((byte)((length & 7) << 5 | 0x1F));
			output.WriteByte(0xFC);
		}
	}
}
