using System;
using System.IO;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Finds the frames of an endless MP3 or AAC stream, one by one.
	/// There is only one fixed size buffer: the frame is only valid until the next call to <see cref="Next"/>.
	/// </summary>
	internal abstract class FrameReader
	{
		/// <summary>Not audio data if there is no frame in that many bytes.</summary>
		private const int kMaxSkippedBytes = 256 * 1024;

		private readonly Stream m_Stream;
		private readonly int m_HeaderSize;
		private bool m_Synced;
		private uint m_Format;
		private int m_End;

		/// <summary>Bigger than the biggest frame (8 KB for AAC) and the next header.</summary>
		protected readonly byte[] m_Buffer = new byte[16384];
		/// <summary>Where the frame starts in the buffer.</summary>
		protected int m_Start;

		protected FrameReader(Stream stream, int headerSize)
		{
			m_Stream = stream;
			m_HeaderSize = headerSize;
		}

		/// <summary>The size of the frame, header included.</summary>
		public int FrameLength { get; private set; }

		/// <returns>The size of the frame that starts there, 0 if the header is invalid.</returns>
		protected abstract int GetFrameLength(int offset);
		/// <returns>The part of the header that is the same for all the frames of a stream. The header has been checked.</returns>
		protected abstract uint GetFormat(int offset);
		/// <summary>A new frame is ready.</summary>
		protected abstract void OnFrame();

		/// <summary>Moves to the next frame.</summary>
		/// <returns>False at the end of the stream.</returns>
		public bool Next()
		{
			m_Start += FrameLength;
			FrameLength = 0;
			int skipped = 0;

			while (true)
			{
				if (!Ensure(m_HeaderSize)) return false;
				int length = GetFrameLength(m_Start);

				if (length > 0)
				{
					// Random data can look like a header: when not synchronized, or if the format changes, the next frame has to match too.
					uint format = GetFormat(m_Start);
					bool isExpected = m_Synced && format == m_Format;
					if (!Ensure(isExpected ? length : length + m_HeaderSize)) return false;
					if (isExpected || (GetFrameLength(m_Start + length) > 0 && GetFormat(m_Start + length) == format))
					{
						m_Synced = true;
						m_Format = format;
						FrameLength = length;
						OnFrame();
						return true;
					}
				}

				m_Synced = false;
				m_Start++;
				if (++skipped > kMaxSkippedBytes) throw new InvalidDataException("no audio frame found");
			}
		}

		private bool Ensure(int count)
		{
			if (m_End - m_Start >= count) return true;

			Buffer.BlockCopy(m_Buffer, m_Start, m_Buffer, 0, m_End - m_Start);
			m_End -= m_Start;
			m_Start = 0;
			while (m_End < count)
			{
				int read = m_Stream.Read(m_Buffer, m_End, m_Buffer.Length - m_End);
				if (read <= 0) return false;
				m_End += read;
			}
			return true;
		}
	}
}
