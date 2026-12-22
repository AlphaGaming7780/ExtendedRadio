using System;
using System.IO;
using NLayer;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Reads MP3 frames one by one from an endless stream.
	/// Used instead of NLayer's MpegFile, which is made for files: it needs Stream.Position and allocates every frame.
	/// Here there is only one frame object, see <see cref="FrameReader"/>.
	/// </summary>
	internal sealed class Mp3FrameReader : FrameReader, IMpegFrame
	{
		private const int kHeaderSize = 4;

		private static readonly int[] s_BitratesV1Layer2 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 };
		private static readonly int[] s_BitratesV1Layer3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
		private static readonly int[] s_BitratesV2 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
		private static readonly int[] s_SampleRates = { 44100, 48000, 32000 };

		private uint m_Header;

		private int m_ReadOffset;
		private ulong m_BitBucket;
		private int m_BitCount;

		public Mp3FrameReader(Stream stream) : base(stream, kHeaderSize) { }

		private uint ReadHeader(int offset) => (uint)((m_Buffer[offset] << 24) | (m_Buffer[offset + 1] << 16) | (m_Buffer[offset + 2] << 8) | m_Buffer[offset + 3]);

		/// <summary>Same version, layer and sample rate.</summary>
		protected override uint GetFormat(int offset) => ReadHeader(offset) & 0xFFFE0C00;

		protected override int GetFrameLength(int offset) => GetFrameLength(ReadHeader(offset));

		/// <returns>0 if the header is invalid.</returns>
		private static int GetFrameLength(uint header)
		{
			if ((header & 0xFFE00000) != 0xFFE00000) return 0;
			uint version = (header >> 19) & 3; // 0 = 2.5, 2 = 2, 3 = 1
			uint layer = (header >> 17) & 3; // 1 = III, 2 = II
			uint bitrateIndex = (header >> 12) & 15; // 0 = free format, not supported
			uint sampleRateIndex = (header >> 10) & 3;
			if (version == 1 || layer == 0 || layer == 3 || bitrateIndex == 0 || bitrateIndex == 15 || sampleRateIndex == 3) return 0;

			return GetSampleCount(header) / 8 * GetBitrate(header) / GetSampleRate(header) + (int)((header >> 9) & 1);
		}

		private static int GetSampleCount(uint header) => ((header >> 17) & 3) == 1 && ((header >> 19) & 3) != 3 ? 576 : 1152;

		private static int GetBitrate(uint header)
		{
			int[] table = ((header >> 19) & 3) != 3 ? s_BitratesV2 : ((header >> 17) & 3) == 2 ? s_BitratesV1Layer2 : s_BitratesV1Layer3;
			return table[(header >> 12) & 15] * 1000;
		}

		private static int GetSampleRate(uint header)
		{
			int rate = s_SampleRates[(header >> 10) & 3];
			return ((header >> 19) & 3) switch { 3 => rate, 2 => rate / 2, _ => rate / 4 };
		}

		protected override void OnFrame()
		{
			uint header = m_Header = ReadHeader(m_Start);
			SampleRate = GetSampleRate(header);
			BitRate = GetBitrate(header);
			SampleCount = GetSampleCount(header);
			Reset();
		}

		public int Channels => ChannelMode == MpegChannelMode.Mono ? 1 : 2;

		public int SampleRate { get; private set; }
		public int BitRate { get; private set; }
		public int SampleCount { get; private set; }
		public int SampleRateIndex => (int)((m_Header >> 10) & 3);
		public int BitRateIndex => (int)((m_Header >> 12) & 15);
		public MpegVersion Version => ((m_Header >> 19) & 3) switch { 3 => MpegVersion.Version1, 2 => MpegVersion.Version2, _ => MpegVersion.Version25 };
		public MpegLayer Layer => ((m_Header >> 17) & 3) == 1 ? MpegLayer.LayerIII : MpegLayer.LayerII;
		public MpegChannelMode ChannelMode => (MpegChannelMode)((m_Header >> 6) & 3);
		public int ChannelModeExtension => (int)((m_Header >> 4) & 3);
		public bool IsCopyrighted => (m_Header & 8) != 0;
		public bool HasCrc => (m_Header & 0x10000) == 0;
		public bool IsCorrupted => false;

		public void Reset()
		{
			m_ReadOffset = kHeaderSize + (HasCrc ? 2 : 0);
			m_BitBucket = 0;
			m_BitCount = 0;
		}

		public int ReadBits(int bitCount)
		{
			if (bitCount < 1 || bitCount > 32) throw new ArgumentOutOfRangeException(nameof(bitCount));
			while (m_BitCount < bitCount)
			{
				if (m_ReadOffset >= FrameLength) throw new EndOfStreamException();
				m_BitBucket = (m_BitBucket << 8) | m_Buffer[m_Start + m_ReadOffset++];
				m_BitCount += 8;
			}
			m_BitCount -= bitCount;
			return (int)((m_BitBucket >> m_BitCount) & ((1UL << bitCount) - 1));
		}
	}
}
