using System.Globalization;
using System.Text;

namespace ExtendedRadio.Streams
{
	/// <summary>What is known about a stream. Immutable, so it can be shared between threads.</summary>
	internal sealed class StreamInfo
	{
		private const int kMaxTextLength = 200;

		public readonly string StationName;
		public readonly string Genre;
		public readonly string Codec;
		/// <summary>Bitrate in kb/s: the one announced by the server, else the one of the first frame. 0 if unknown.</summary>
		public readonly int Bitrate;
		public readonly int SampleRate;
		public readonly int Channels;
		/// <summary>The current title, null if the server doesn't send it.</summary>
		public readonly string Title;
		/// <summary>Null if unknown.</summary>
		public readonly string Artist;
		/// <summary>Null if unknown. Only Ogg Vorbis streams can send it.</summary>
		public readonly string Album;

		public StreamInfo(string stationName, string genre, string codec, int bitrate, int sampleRate = 0, int channels = 0, string title = null, string artist = null, string album = null)
		{
			StationName = stationName;
			Genre = genre;
			Codec = codec;
			Bitrate = bitrate;
			SampleRate = sampleRate;
			Channels = channels;
			Title = title;
			Artist = artist;
			Album = album;
		}

		public StreamInfo WithFormat(int bitrate, int sampleRate, int channels) => new(StationName, Genre, Codec, bitrate, sampleRate, channels, Title, Artist, Album);

		public StreamInfo WithSong(string title, string artist = null, string album = null)
		{
			title = CleanText(title);
			artist = CleanText(artist);
			if (artist == null) SplitTitle(title, out artist, out title);
			return new(StationName, Genre, Codec, Bitrate, SampleRate, Channels, title, artist, CleanText(album));
		}

		/// <summary>Most servers only send one text: "Artist - Title".</summary>
		internal static void SplitTitle(string text, out string artist, out string title)
		{
			const string separator = " - ";
			artist = null;
			title = text;
			int index = text?.IndexOf(separator, System.StringComparison.Ordinal) ?? -1;
			if (index < 0) return;

			string left = CleanText(text.Substring(0, index));
			string right = CleanText(text.Substring(index + separator.Length));
			if (left == null || right == null) return;
			artist = left;
			title = right;
		}

		/// <summary>Example: "MP3 · 128 kb/s · 44.1 kHz · Stereo"</summary>
		public string FormatDescription()
		{
			StringBuilder builder = new(Codec);
			if (Bitrate > 0) builder.Append(" · ").Append(Bitrate).Append(" kb/s");
			if (SampleRate > 0) builder.Append(" · ").Append((SampleRate / 1000f).ToString("0.#", CultureInfo.InvariantCulture)).Append(" kHz");
			if (Channels > 0) builder.Append(" · ").Append(Channels == 1 ? "Mono" : "Stereo");
			return builder.ToString();
		}

		/// <summary>The text comes from the server: remove the control characters and limit the length.</summary>
		public static string CleanText(string text)
		{
			if (string.IsNullOrWhiteSpace(text)) return null;
			StringBuilder builder = new();
			foreach (char c in text)
			{
				if (builder.Length >= kMaxTextLength) break;
				if (!char.IsControl(c)) builder.Append(c);
			}
			string result = builder.ToString().Trim();
			return result.Length == 0 ? null : result;
		}
	}
}
