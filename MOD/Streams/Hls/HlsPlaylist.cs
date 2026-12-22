using System;
using System.Collections.Generic;
using System.Globalization;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// An m3u8 file. Either a list of qualities, each one with its own m3u8 (<see cref="Variant"/>),
	/// or the list of the last audio files of the station, which changes all the time (<see cref="Segments"/>).
	/// </summary>
	internal sealed class HlsPlaylist
	{
		private const int kMaxSegments = 20000;
		/// <summary>In b/s. Enough for AAC and MP3, more would be a video.</summary>
		private const int kMaxBandwidth = 400000;

		public readonly struct Segment
		{
			public readonly Uri Url;
			/// <summary>In seconds.</summary>
			public readonly double Duration;
			/// <summary>MP4 only: the file with the description of the audio. Null for the other formats.</summary>
			public readonly Uri Map;

			public Segment(Uri url, double duration, Uri map)
			{
				Url = url;
				Duration = duration;
				Map = map;
			}
		}

		/// <summary>The m3u8 of the best quality, null if this file contains the segments.</summary>
		public Uri Variant { get; private set; }
		public List<Segment> Segments { get; } = new();
		/// <summary>The number of the first segment.</summary>
		public long Sequence { get; private set; }
		/// <summary>In seconds.</summary>
		public double TargetDuration { get; private set; } = 6;
		/// <summary>Not live: there won't be other segments.</summary>
		public bool IsEnded { get; private set; }

		/// <summary>The same extension and content type are used for simple playlists.</summary>
		public static bool IsHls(string text) => text.Contains("#EXT-X-");

		public static HlsPlaylist Parse(string text, Uri baseUrl)
		{
			HlsPlaylist playlist = new();
			Dictionary<string, Uri> audioGroups = new();
			string variantAttributes = null, bestGroup = null;
			long bestScore = long.MinValue;
			double duration = 0;
			Uri map = null;

			foreach (string rawLine in text.Split('\n'))
			{
				string line = rawLine.Trim();
				if (line.Length == 0) continue;

				if (line[0] != '#')
				{
					if (!Playlist.TryResolve(baseUrl, line, out Uri url)) continue;
					if (variantAttributes != null)
					{
						long score = GetScore(variantAttributes);
						if (score > bestScore)
						{
							bestScore = score;
							bestGroup = GetAttribute(variantAttributes, "AUDIO");
							playlist.Variant = url;
						}
						variantAttributes = null;
					}
					else if (playlist.Segments.Count < kMaxSegments)
					{
						playlist.Segments.Add(new Segment(url, duration, map));
					}
				}
				else if (TryGetValue(line, "#EXTINF:", out string value))
				{
					duration = ParseSeconds(value.Split(',')[0]);
				}
				else if (TryGetValue(line, "#EXT-X-STREAM-INF:", out value))
				{
					variantAttributes = value;
				}
				else if (TryGetValue(line, "#EXT-X-MEDIA:", out value))
				{
					string group = GetAttribute(value, "GROUP-ID"), uri = GetAttribute(value, "URI");
					if (GetAttribute(value, "TYPE") != "AUDIO" || group == null || uri == null || !Playlist.TryResolve(baseUrl, uri, out Uri url)) continue;
					if (!audioGroups.ContainsKey(group) || GetAttribute(value, "DEFAULT") == "YES") audioGroups[group] = url;
				}
				else if (TryGetValue(line, "#EXT-X-MEDIA-SEQUENCE:", out value))
				{
					long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long sequence);
					playlist.Sequence = sequence;
				}
				else if (TryGetValue(line, "#EXT-X-TARGETDURATION:", out value))
				{
					playlist.TargetDuration = Math.Max(1, ParseSeconds(value));
				}
				else if (TryGetValue(line, "#EXT-X-MAP:", out value))
				{
					string uri = GetAttribute(value, "URI");
					if (GetAttribute(value, "BYTERANGE") != null) throw new NotSupportedException("HLS byte ranges are not supported");
					map = uri != null && Playlist.TryResolve(baseUrl, uri, out Uri url) ? url : null;
				}
				else if (TryGetValue(line, "#EXT-X-KEY:", out value))
				{
					if (GetAttribute(value, "METHOD") != "NONE") throw new NotSupportedException("this HLS stream is encrypted");
				}
				else if (line.StartsWith("#EXT-X-BYTERANGE", StringComparison.Ordinal))
				{
					throw new NotSupportedException("HLS byte ranges are not supported");
				}
				else if (line == "#EXT-X-ENDLIST")
				{
					playlist.IsEnded = true;
				}
			}

			// The audio is in another file than the video.
			if (bestGroup != null && audioGroups.TryGetValue(bestGroup, out Uri audio)) playlist.Variant = audio;
			return playlist;
		}

		/// <summary>The best audio quality first, then the smallest of the others.</summary>
		private static long GetScore(string attributes)
		{
			long.TryParse(GetAttribute(attributes, "BANDWIDTH"), NumberStyles.None, CultureInfo.InvariantCulture, out long bandwidth);
			long score = bandwidth <= kMaxBandwidth ? bandwidth : -Math.Min(bandwidth, int.MaxValue);
			string codecs = GetAttribute(attributes, "CODECS");
			if (codecs == null) return score;

			bool hasAudio = false, isAudioOnly = true;
			foreach (string codec in codecs.Split(','))
			{
				// AAC-LC, HE-AAC, HE-AAC v2 and MP3. Not xHE-AAC (mp4a.40.42).
				if (codec.Trim() is "mp4a.40.2" or "mp4a.40.5" or "mp4a.40.29" or "mp4a.40.34" or "mp4a.69" or "mp4a.6B" or "mp4a.6b") hasAudio = true;
				else isAudioOnly = false;
			}
			if (!hasAudio) return score - (1L << 40);
			return isAudioOnly ? score : score - (1L << 36);
		}

		private static bool TryGetValue(string line, string tag, out string value)
		{
			bool isTag = line.StartsWith(tag, StringComparison.Ordinal);
			value = isTag ? line.Substring(tag.Length) : null;
			return isTag;
		}

		private static double ParseSeconds(string text)
		{
			double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out double seconds);
			return Math.Min(seconds, 60);
		}

		/// <param name="attributes">NAME=value,NAME="value, with commas"</param>
		internal static string GetAttribute(string attributes, string name)
		{
			int i = 0;
			while (i < attributes.Length)
			{
				int equal = attributes.IndexOf('=', i);
				if (equal < 0) return null;
				string key = attributes.Substring(i, equal - i).Trim();
				int start = equal + 1, end;
				bool isQuoted = start < attributes.Length && attributes[start] == '"';
				if (isQuoted) end = attributes.IndexOf('"', ++start);
				else end = attributes.IndexOf(',', start);
				if (end < 0) end = attributes.Length;
				if (key == name) return attributes.Substring(start, end - start).Trim();

				int comma = attributes.IndexOf(',', end);
				if (comma < 0) return null;
				i = comma + 1;
			}
			return null;
		}
	}
}
