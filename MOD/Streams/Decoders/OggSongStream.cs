using System;
using System.IO;
using System.Text;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Cuts an endless Ogg stream into songs: <see cref="Read"/> stops at the end of the current one, <see cref="NextSong"/> moves to the next one.
	/// Only one page (64 KB at most) is kept in memory.
	/// It also refuses the headers made to use a lot of memory, because NVorbis allocates what they ask for without any limit.
	/// </summary>
	internal sealed class OggSongStream : Stream
	{
		private const int kPageHeaderSize = 27;
		private const int kFirstPageFlag = 2;
		private const int kLastPageFlag = 4;
		/// <summary>Not Ogg Vorbis if there is no song in that many bytes.</summary>
		private const int kMaxSkippedBytes = 256 * 1024;
		/// <summary>A packet is kept in memory until it is complete.</summary>
		private const int kMaxPagesPerPacket = 16;
		private const int kHeaderPackets = 3;
		/// <summary>In values, for all the codebooks of a song. The standard encoder uses less than 100 000.</summary>
		private const long kMaxCodebookSize = 1 << 21;

		private static readonly uint[] s_ChecksumTable = CreateChecksumTable();

		private readonly Stream m_Source;
		private readonly byte[] m_Page = new byte[kPageHeaderSize + 255 + 255 * 255];
		private int m_PageLength;
		private int m_Position;
		private bool m_IsNextSongLoaded;
		private bool m_IsSongEnded = true;
		private int m_Serial;

		private int m_UnfinishedPages;
		private int m_FinishedPackets;
		private ulong m_BitWindow;
		private long m_CodebookSize;

		public OggSongStream(Stream source)
		{
			m_Source = source;
		}

		/// <returns>False at the end of the stream.</returns>
		public bool NextSong()
		{
			int skipped = 0;
			while (m_IsNextSongLoaded || ReadPage())
			{
				m_IsNextSongLoaded = false;
				if ((m_Page[5] & kFirstPageFlag) != 0)
				{
					if (StartsWith("\x01vorbis"))
					{
						m_Serial = BitConverter.ToInt32(m_Page, 14);
						m_IsSongEnded = false;
						m_UnfinishedPages = 0;
						m_FinishedPackets = 0;
						m_BitWindow = 0;
						m_CodebookSize = 0;
						StartPage();
						return true;
					}
					if (StartsWith("OpusHead")) throw new NotSupportedException("Ogg Opus, only Ogg Vorbis is supported");
					if (StartsWith("\x7f" + "FLAC")) throw new NotSupportedException("Ogg FLAC, only Ogg Vorbis is supported");
				}
				skipped += m_PageLength;
				if (skipped > kMaxSkippedBytes) throw new InvalidDataException("no Ogg Vorbis data found");
			}
			return false;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (count <= 0) return 0;

			while (m_Position >= m_PageLength)
			{
				if (m_IsSongEnded) return 0;
				if (!ReadPage())
				{
					m_IsSongEnded = true;
					return 0;
				}
				if ((m_Page[5] & kFirstPageFlag) != 0)
				{
					// The song was cut before its last page.
					m_IsNextSongLoaded = true;
					m_IsSongEnded = true;
					m_Position = m_PageLength;
					return 0;
				}
				if (BitConverter.ToInt32(m_Page, 14) == m_Serial) StartPage();
				else m_Position = m_PageLength;
			}

			count = Math.Min(count, m_PageLength - m_Position);
			Buffer.BlockCopy(m_Page, m_Position, buffer, offset, count);
			m_Position += count;
			return count;
		}

		private void StartPage()
		{
			m_Position = 0;
			if ((m_Page[5] & kLastPageFlag) != 0) m_IsSongEnded = true;

			int segmentCount = m_Page[26];
			int data = kPageHeaderSize + segmentCount;
			bool isPacketFinished = false;
			for (int i = 0; i < segmentCount; i++)
			{
				int length = m_Page[kPageHeaderSize + i];
				if (m_FinishedPackets < kHeaderPackets) CheckCodebooks(data, length);
				data += length;
				if (length == 255) continue;
				m_FinishedPackets = Math.Min(m_FinishedPackets + 1, kHeaderPackets);
				isPacketFinished = true;
			}

			m_UnfinishedPages = isPacketFinished ? 0 : m_UnfinishedPages + 1;
			if (m_UnfinishedPages > kMaxPagesPerPacket) throw new InvalidDataException("Ogg packet too big");
		}

		/// <summary>
		/// A codebook starts, at any bit, with "BCV" (24 bits), its number of dimensions (16 bits) and its number of entries (24 bits).
		/// The lowest bit of a byte comes first.
		/// </summary>
		private void CheckCodebooks(int start, int count)
		{
			for (int i = start; i < start + count; i++)
			{
				for (int bit = 0; bit < 8; bit++)
				{
					m_BitWindow = (m_BitWindow >> 1) | ((ulong)((m_Page[i] >> bit) & 1) << 63);
					if ((m_BitWindow & 0xFFFFFF) != 0x564342) continue;

					long dimensions = (long)((m_BitWindow >> 24) & 0xFFFF);
					long entries = (long)((m_BitWindow >> 40) & 0xFFFFFF);
					m_CodebookSize += Math.Max(1, dimensions) * entries;
					if (m_CodebookSize > kMaxCodebookSize) throw new InvalidDataException("Vorbis codebooks too big");
				}
			}
		}

		private bool StartsWith(string text)
		{
			byte[] bytes = Encoding.GetEncoding(28591).GetBytes(text);
			int data = kPageHeaderSize + m_Page[26];
			if (m_PageLength - data < bytes.Length) return false;
			for (int i = 0; i < bytes.Length; i++)
			{
				if (m_Page[data + i] != bytes[i]) return false;
			}
			return true;
		}

		/// <summary>Reads the next valid page. The damaged ones are skipped, because NVorbis may stop on them.</summary>
		private bool ReadPage()
		{
			int skipped = 0;
			while (ReadAnyPage())
			{
				if (IsChecksumValid()) return true;
				skipped += m_PageLength;
				if (skipped > kMaxSkippedBytes) throw new InvalidDataException("too many damaged Ogg pages");
			}
			return false;
		}

		private bool IsChecksumValid()
		{
			uint checksum = 0;
			for (int i = 0; i < m_PageLength; i++)
			{
				// The checksum itself counts as zeros.
				byte value = i is >= 22 and < 26 ? (byte)0 : m_Page[i];
				checksum = (checksum << 8) ^ s_ChecksumTable[(checksum >> 24) ^ value];
			}
			return checksum == BitConverter.ToUInt32(m_Page, 22);
		}

		private static uint[] CreateChecksumTable()
		{
			uint[] table = new uint[256];
			for (uint i = 0; i < 256; i++)
			{
				uint value = i << 24;
				for (int bit = 0; bit < 8; bit++) value = (value << 1) ^ ((value >> 31) * 0x04C11DB7);
				table[i] = value;
			}
			return table;
		}

		private bool ReadAnyPage()
		{
			m_PageLength = 0;
			m_Position = 0;
			if (!Fill(kPageHeaderSize)) return false;

			int skipped = 0;
			while (m_Page[0] != 'O' || m_Page[1] != 'g' || m_Page[2] != 'g' || m_Page[3] != 'S' || m_Page[4] != 0)
			{
				if (++skipped > kMaxSkippedBytes) throw new InvalidDataException("no Ogg data found");
				Buffer.BlockCopy(m_Page, 1, m_Page, 0, --m_PageLength);
				if (!Fill(kPageHeaderSize)) return false;
			}

			int length = kPageHeaderSize + m_Page[26];
			if (!Fill(length)) return false;
			for (int i = kPageHeaderSize; i < kPageHeaderSize + m_Page[26]; i++) length += m_Page[i];
			return Fill(length);
		}

		/// <summary>Reads until the page has this length.</summary>
		private bool Fill(int length)
		{
			while (m_PageLength < length)
			{
				int read = m_Source.Read(m_Page, m_PageLength, length - m_PageLength);
				if (read <= 0)
				{
					m_PageLength = 0;
					return false;
				}
				m_PageLength += read;
			}
			return true;
		}

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}
}
