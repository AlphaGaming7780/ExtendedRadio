using System;
using System.IO;
using System.Net;
using System.Threading;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// An HLS station (m3u8) is a list of small audio files of a few seconds, and new ones are added all the time.
	/// This downloads them one after the other, and gives their audio data as if it was a normal stream.
	/// </summary>
	internal sealed class HlsStream : Stream
	{
		private const int kMaxSegmentSize = 8 * 1024 * 1024;
		private const int kMaxSegmentDurationMs = 30000;
		private const int kMaxVariants = 3;
		/// <summary>Advised by the HLS specification: starting closer to the end could miss data.</summary>
		private const int kStartSegments = 3;
		private const int kMaxErrors = 3;
		/// <summary>The station is stopped, or this connection isn't valid anymore.</summary>
		private const int kMaxWaitMs = 60000;

		private readonly Action<HttpWebRequest> m_OnRequest;
		private readonly ManualResetEventSlim m_StopEvent;
		private readonly MemoryStream m_Audio = new();
		private Uri m_Url;
		private HlsPlaylist m_Playlist;
		private long m_NextSequence;
		private StreamCodec? m_Codec;
		private Uri m_MapUrl;
		private Mp4Demuxer m_Mp4;
		private int m_Errors;

		/// <summary>Downloads the first segment.</summary>
		public HlsStream(string text, Uri url, Action<HttpWebRequest> onRequest, ManualResetEventSlim stopEvent)
		{
			m_OnRequest = onRequest;
			m_StopEvent = stopEvent;
			m_Url = url;
			m_Playlist = HlsPlaylist.Parse(text, url);
			for (int i = 0; m_Playlist.Variant != null; i++)
			{
				if (i == kMaxVariants) throw new NotSupportedException("too many playlists");
				m_Url = m_Playlist.Variant;
				LoadPlaylist();
			}
			m_NextSequence = m_Playlist.Sequence + (m_Playlist.IsEnded ? 0 : Math.Max(0, m_Playlist.Segments.Count - kStartSegments));
			if (!NextSegment()) throw new WebException("the HLS playlist is empty");
		}

		public StreamCodec Codec => m_Codec.Value;
		/// <summary>In kb/s, measured on the first segment. 0 if unknown.</summary>
		public int Bitrate { get; private set; }

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (count <= 0) return 0;
			while (true)
			{
				int read = m_Audio.Read(buffer, offset, count);
				if (read > 0) return read;
				if (!NextSegment()) return 0;
			}
		}

		/// <returns>False at the end of the stream, or if it is stopped.</returns>
		private bool NextSegment()
		{
			int lastSegment = Environment.TickCount;
			while (!m_StopEvent.IsSet)
			{
				long index = m_NextSequence - m_Playlist.Sequence;
				// Too late for this segment, or the server started to count again.
				if (index < 0 || index > m_Playlist.Segments.Count) index = Math.Max(0, m_Playlist.Segments.Count - kStartSegments);
				m_NextSequence = m_Playlist.Sequence + index;

				if (index < m_Playlist.Segments.Count)
				{
					m_NextSequence++;
					if (TryDo(() => LoadSegment(m_Playlist.Segments[(int)index])) && m_Audio.Length > 0) return true;
					continue;
				}

				if (m_Playlist.IsEnded) return false;
				if (Environment.TickCount - lastSegment > kMaxWaitMs) throw new WebException("no new HLS segment");
				// Half of a segment: advised by the specification when there is nothing new.
				if (m_StopEvent.Wait((int)(m_Playlist.TargetDuration * 500))) return false;
				TryDo(LoadPlaylist);
			}
			return false;
		}

		/// <summary>A missing segment is only a small gap, but a reconnection would play the last ones again.</summary>
		private bool TryDo(Action action)
		{
			try
			{
				action();
				m_Errors = 0;
				return true;
			}
			catch (Exception e) when (e is WebException or IOException && !m_StopEvent.IsSet && ++m_Errors < kMaxErrors)
			{
				return false;
			}
		}

		private void LoadPlaylist()
		{
			using HttpWebResponse response = StreamRequest.Connect(m_Url, m_OnRequest);
			m_Playlist = HlsPlaylist.Parse(Playlist.ReadText(response), response.ResponseUri);
		}

		private void LoadSegment(HlsPlaylist.Segment segment)
		{
			m_Audio.SetLength(0);
			if (segment.Map != null && segment.Map != m_MapUrl)
			{
				m_Mp4 = new Mp4Demuxer(StreamRequest.Download(segment.Map, kMaxSegmentSize, kMaxSegmentDurationMs, m_OnRequest));
				m_MapUrl = segment.Map;
			}

			byte[] data = StreamRequest.Download(segment.Url, kMaxSegmentSize, kMaxSegmentDurationMs, m_OnRequest);
			StreamCodec codec;
			if (segment.Map != null)
			{
				m_Mp4.Extract(data, m_Audio);
				codec = StreamCodec.Aac;
			}
			else if (TsDemuxer.IsTs(data))
			{
				codec = TsDemuxer.Extract(data, m_Audio);
			}
			else
			{
				int start = SkipId3(data);
				codec = GetCodec(data, start);
				m_Audio.Write(data, start, data.Length - start);
			}
			m_Audio.Position = 0;

			// The decoder can't change: connect again.
			if (m_Codec != null && m_Codec != codec) throw new InvalidOperationException("the codec of the HLS stream changed");
			if (m_Codec == null && segment.Duration > 0) Bitrate = (int)Math.Round(m_Audio.Length * 8 / segment.Duration / 1000);
			m_Codec = codec;
		}

		/// <summary>Raw segments start with a tag, which contains the time.</summary>
		private static int SkipId3(byte[] d)
		{
			int start = 0;
			while (start + 10 <= d.Length && d[start] == 'I' && d[start + 1] == 'D' && d[start + 2] == '3')
			{
				start += 10 + ((d[start + 6] & 127) << 21 | (d[start + 7] & 127) << 14 | (d[start + 8] & 127) << 7 | d[start + 9] & 127);
			}
			return Math.Min(start, d.Length);
		}

		private static StreamCodec GetCodec(byte[] d, int start)
		{
			if (start + 2 > d.Length) throw new InvalidDataException("empty HLS segment");
			// Both start with the same bits, but the layer is never 0 in an MP3.
			if (d[start] == 0xFF && (d[start + 1] & 0xF6) == 0xF0) return StreamCodec.Aac;
			if (d[start] == 0xFF && (d[start + 1] & 0xE0) == 0xE0) return StreamCodec.Mp3;
			throw new NotSupportedException("unknown HLS segment format");
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) m_Audio.Dispose();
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
