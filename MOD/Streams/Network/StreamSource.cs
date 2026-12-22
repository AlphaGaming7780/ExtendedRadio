using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;

namespace ExtendedRadio.Streams
{
	internal enum StreamCodec
	{
		Mp3,
		Aac,
		Vorbis,
	}

	/// <summary>An open connection to a station: finds what the server sends, and gives only the audio data.</summary>
	internal sealed class StreamSource : IDisposable
	{
		private const int kMaxMetadataInterval = 1 << 20;
		/// <summary>A playlist can contain the URL of another one.</summary>
		private const int kMaxPlaylists = 3;

		public Stream Stream { get; private set; }
		public StreamCodec Codec { get; private set; }
		public string StationName { get; private set; }
		public string Genre { get; private set; }
		/// <summary>In kb/s, 0 if unknown.</summary>
		public int Bitrate { get; private set; }

		private StreamSource() { }

		public string CodecName => Codec switch { StreamCodec.Vorbis => "OGG", StreamCodec.Aac => "AAC", _ => "MP3" };

		/// <param name="onRequest">Called before each connection, see <see cref="StreamRequest.Connect"/>.</param>
		/// <param name="onTitle">Called when the server sends the title of a song.</param>
		public static StreamSource Open(Uri url, Action<HttpWebRequest> onRequest, Action<string> onTitle, ManualResetEventSlim stopEvent) => Open(url, onRequest, onTitle, stopEvent, 0);

		private static StreamSource Open(Uri url, Action<HttpWebRequest> onRequest, Action<string> onTitle, ManualResetEventSlim stopEvent, int depth)
		{
			HttpWebResponse response = StreamRequest.Connect(url, onRequest);
			try
			{
				string contentType = (response.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
				if (Playlist.IsPlaylist(contentType, response.ResponseUri))
				{
					Uri baseUrl = response.ResponseUri;
					string text = Playlist.ReadText(response);
					response.Close();
					if (HlsPlaylist.IsHls(text)) return OpenHls(text, baseUrl, onRequest, stopEvent);
					if (depth >= kMaxPlaylists) throw new NotSupportedException("too many playlists");
					return OpenFirst(Playlist.GetUrls(text, baseUrl), onRequest, onTitle, stopEvent, depth + 1);
				}

				StreamSource source = new();
				source.Codec = contentType switch
				{
					"audio/mpeg" or "audio/mp3" => StreamCodec.Mp3,
					"audio/aac" or "audio/aacp" or "audio/x-aac" or "audio/x-hx-aac-adts" => StreamCodec.Aac,
					"application/ogg" or "audio/ogg" or "audio/vorbis" => StreamCodec.Vorbis,
					_ => throw new NotSupportedException($"content type \"{StreamInfo.CleanText(contentType)}\", only MP3, AAC, Ogg Vorbis and their playlists are supported"),
				};

				int.TryParse(response.Headers["icy-metaint"], out int metadataInterval);
				if (metadataInterval < 0 || metadataInterval > kMaxMetadataInterval) throw new InvalidDataException("invalid icy-metaint");
				// Some servers send several values: "128,128"
				int.TryParse((response.Headers["icy-br"] ?? "").Split(',')[0], out int bitrate);
				source.Bitrate = Math.Max(0, bitrate);
				source.StationName = StreamInfo.CleanText(response.Headers["icy-name"]);
				source.Genre = StreamInfo.CleanText(response.Headers["icy-genre"]);
				source.Stream = new IcyStream(response.GetResponseStream(), metadataInterval, onTitle);
				return source;
			}
			catch
			{
				response.Close();
				throw;
			}
		}

		private static StreamSource OpenHls(string text, Uri url, Action<HttpWebRequest> onRequest, ManualResetEventSlim stopEvent)
		{
			HlsStream stream = new(text, url, onRequest, stopEvent);
			return new StreamSource { Stream = stream, Codec = stream.Codec, Bitrate = stream.Bitrate };
		}

		private static StreamSource OpenFirst(List<Uri> urls, Action<HttpWebRequest> onRequest, Action<string> onTitle, ManualResetEventSlim stopEvent, int depth)
		{
			for (int i = 0; i < urls.Count; i++)
			{
				try { return Open(urls[i], onRequest, onTitle, stopEvent, depth); }
				catch (Exception e) when (e is not OperationCanceledException && i < urls.Count - 1) { /* Try the next server. */ }
			}
			throw new NotSupportedException("empty playlist");
		}

		public void Dispose() => Stream.Dispose();
	}
}
