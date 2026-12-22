using System;
using System.Threading;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Fixed size ring buffer of decoded samples. One writer (network/decoder thread) and one reader (audio thread), no lock.
	/// The reader never blocks and never allocates: it outputs silence when there isn't enough data.
	/// </summary>
	internal sealed class StreamBuffer
	{
		private readonly float[] m_Data;
		private readonly int m_PrebufferCount;
		private long m_WriteCount;
		private long m_ReadCount;
		private bool m_Buffering = true; // Only used by the reader.
		private int m_Underruns;

		public StreamBuffer(int capacity, int prebufferCount)
		{
			m_Data = new float[capacity];
			m_PrebufferCount = Math.Min(prebufferCount, capacity);
		}

		public int Capacity => m_Data.Length;
		public int Available => (int)(Volatile.Read(ref m_WriteCount) - Volatile.Read(ref m_ReadCount));
		public int Free => m_Data.Length - Available;
		/// <summary>How many times the buffer ran dry while playing.</summary>
		public int Underruns => Volatile.Read(ref m_Underruns);

		/// <summary>Writes as much as possible and returns the number of samples written.</summary>
		public int Write(float[] source, int offset, int count)
		{
			count = Math.Min(count, Free);
			if (count <= 0) return 0;

			int position = (int)(m_WriteCount % m_Data.Length);
			int first = Math.Min(count, m_Data.Length - position);
			Array.Copy(source, offset, m_Data, position, first);
			Array.Copy(source, offset + first, m_Data, 0, count - first);
			Volatile.Write(ref m_WriteCount, m_WriteCount + count);
			return count;
		}

		/// <summary>Fills the whole destination, with silence if the data is missing.</summary>
		public void Read(float[] destination)
		{
			int available = Available;

			if (m_Buffering)
			{
				if (available < m_PrebufferCount)
				{
					Array.Clear(destination, 0, destination.Length);
					return;
				}
				m_Buffering = false;
			}

			int count = Math.Min(available, destination.Length);
			int position = (int)(m_ReadCount % m_Data.Length);
			int first = Math.Min(count, m_Data.Length - position);
			Array.Copy(m_Data, position, destination, 0, first);
			Array.Copy(m_Data, 0, destination, first, count - first);
			Volatile.Write(ref m_ReadCount, m_ReadCount + count);

			if (count < destination.Length)
			{
				Array.Clear(destination, count, destination.Length - count);
				m_Buffering = true;
				Interlocked.Increment(ref m_Underruns);
			}
		}
	}
}
