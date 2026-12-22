using System;
using System.IO;
using System.Text;
using System.Threading;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Removes the Icecast/Shoutcast metadata blocks from the audio data.
	/// The server inserts one every "icy-metaint" bytes: 1 length byte (x16) followed by "StreamTitle='...';".
	/// </summary>
	internal sealed class IcyStream : Stream
	{
		private static readonly Encoding s_Utf8 = new UTF8Encoding(false, true);
		private static readonly Encoding s_Latin1 = Encoding.GetEncoding(28591);

		private readonly Stream m_Source;
		private readonly int m_MetadataInterval;
		private readonly Action<string> m_OnTitle;
		private readonly byte[] m_Metadata = new byte[255 * 16];
		private int m_UntilMetadata;
		private long m_BytesReceived;

		/// <param name="metadataInterval">0 if the server doesn't send metadata.</param>
		public IcyStream(Stream source, int metadataInterval, Action<string> onTitle)
		{
			m_Source = source;
			m_MetadataInterval = metadataInterval;
			m_UntilMetadata = metadataInterval;
			m_OnTitle = onTitle;
		}

		public long BytesReceived => Interlocked.Read(ref m_BytesReceived);

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (count <= 0) return 0;

			if (m_MetadataInterval > 0)
			{
				if (m_UntilMetadata == 0)
				{
					if (!ReadMetadata()) return 0;
					m_UntilMetadata = m_MetadataInterval;
				}
				count = Math.Min(count, m_UntilMetadata);
			}

			int read = m_Source.Read(buffer, offset, count);
			if (m_MetadataInterval > 0) m_UntilMetadata -= read;
			Interlocked.Add(ref m_BytesReceived, read);
			return read;
		}

		private bool ReadMetadata()
		{
			int length = m_Source.ReadByte();
			if (length < 0) return false;
			length *= 16;

			int total = 0;
			while (total < length)
			{
				int read = m_Source.Read(m_Metadata, total, length - total);
				if (read <= 0) return false;
				total += read;
			}
			Interlocked.Add(ref m_BytesReceived, length + 1);

			// An empty block means that the title didn't change.
			if (length > 0 && TryParseTitle(Decode(m_Metadata, length), out string title)) m_OnTitle?.Invoke(title);
			return true;
		}

		private static string Decode(byte[] data, int length)
		{
			while (length > 0 && data[length - 1] == 0) length--;
			try { return s_Utf8.GetString(data, 0, length); }
			catch (DecoderFallbackException) { return s_Latin1.GetString(data, 0, length); }
		}

		/// <returns>True if there is a title, which can be empty (null) between two songs.</returns>
		internal static bool TryParseTitle(string metadata, out string title)
		{
			const string start = "StreamTitle='";
			title = null;
			int from = metadata.IndexOf(start, StringComparison.OrdinalIgnoreCase);
			if (from < 0) return false;
			from += start.Length;
			// The title can contain quotes: only "';" ends it.
			int to = metadata.IndexOf("';", from, StringComparison.Ordinal);
			if (to < 0) to = metadata.EndsWith("'") && metadata.Length > from ? metadata.Length - 1 : metadata.Length;
			title = StreamInfo.CleanText(metadata.Substring(from, to - from));
			return true;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) m_Source.Dispose();
			base.Dispose(disposing);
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
