using System;
using System.IO;
using NVorbis;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Ogg Vorbis web radios send every song as a complete Vorbis stream, one after the other, each one with its own tags.
	/// So there is one NVorbis reader per song.
	/// </summary>
	internal sealed class VorbisStreamDecoder : IStreamDecoder
	{
		private readonly OggSongStream m_Stream;
		private readonly Action<string, string, string> m_OnTags;
		private VorbisReader m_Reader;

		/// <param name="onTags">Called for every song: title, artist, album.</param>
		public VorbisStreamDecoder(Stream stream, Action<string, string, string> onTags)
		{
			m_Stream = new OggSongStream(stream);
			m_OnTags = onTags;
		}

		public int SampleRate { get; private set; }
		public int Channels { get; private set; }
		public int Bitrate { get; private set; }

		public int Read(float[] samples)
		{
			while (true)
			{
				if (m_Reader == null && !OpenNextSong()) return 0;

				int count = m_Reader.ReadSamples(samples, 0, samples.Length - samples.Length % Channels);
				if (count > 0) return count;
				Dispose();
			}
		}

		private bool OpenNextSong()
		{
			if (!m_Stream.NextSong()) return false;

			m_Reader = new VorbisReader(m_Stream, false);
			if (m_Reader.Channels > 2) throw new NotSupportedException($"{m_Reader.Channels} channels, only mono and stereo are supported");
			SampleRate = m_Reader.SampleRate;
			Channels = m_Reader.Channels;
			Bitrate = Math.Max(0, m_Reader.NominalBitrate / 1000);
			m_OnTags(m_Reader.Tags.Title, m_Reader.Tags.Artist, m_Reader.Tags.Album);
			return true;
		}

		public void Dispose()
		{
			m_Reader?.Dispose();
			m_Reader = null;
		}
	}
}
