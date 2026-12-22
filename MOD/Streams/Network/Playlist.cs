using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace ExtendedRadio.Streams
{
	/// <summary>A small text file which contains the URL of the real stream (.m3u or .pls). See <see cref="HlsPlaylist"/> for m3u8.</summary>
	internal static class Playlist
	{
		public const int kMaxSize = 512 * 1024;
		private const int kMaxDurationMs = 15000;
		private const int kMaxUrls = 5;

		public static bool IsPlaylist(string contentType, Uri url)
		{
			if (contentType is "audio/x-mpegurl" or "audio/mpegurl" or "application/x-mpegurl" or "application/mpegurl" or "application/vnd.apple.mpegurl" or "vnd.apple.mpegurl"
				or "audio/x-scpls" or "audio/scpls" or "application/pls+xml") return true;
			// Not every server knows these files.
			if (contentType is not ("" or "text/plain" or "application/octet-stream" or "binary/octet-stream")) return false;
			string path = url.AbsolutePath;
			return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".pls", StringComparison.OrdinalIgnoreCase);
		}

		public static string ReadText(HttpWebResponse response) => Encoding.UTF8.GetString(StreamRequest.ReadAll(response, kMaxSize, kMaxDurationMs)).TrimStart('\uFEFF');

		/// <returns>The first URLs of the file: they are usually different servers for the same station.</returns>
		public static List<Uri> GetUrls(string text, Uri baseUrl)
		{
			List<Uri> urls = new();
			bool isPls = text.TrimStart().StartsWith("[playlist]", StringComparison.OrdinalIgnoreCase);
			foreach (string rawLine in text.Split('\n'))
			{
				string line = rawLine.Trim();
				if (isPls)
				{
					// File1=https://...
					int index = line.IndexOf('=');
					if (index < 0 || !line.StartsWith("File", StringComparison.OrdinalIgnoreCase)) continue;
					line = line.Substring(index + 1).Trim();
				}
				if (line.Length == 0 || line[0] == '#') continue;
				if (!TryResolve(baseUrl, line, out Uri url) || urls.Contains(url)) continue;
				urls.Add(url);
				if (urls.Count == kMaxUrls) break;
			}
			return urls;
		}

		/// <summary>Playlists are often older than the https support of their server, so http URLs are tried with https. Nothing is ever sent without it.</summary>
		public static bool TryResolve(Uri baseUrl, string text, out Uri url)
		{
			if (!Uri.TryCreate(baseUrl, text, out url)) return false;
			if (url.Scheme == Uri.UriSchemeHttp) url = new UriBuilder(url) { Scheme = Uri.UriSchemeHttps, Port = url.IsDefaultPort ? 443 : url.Port }.Uri;
			return true;
		}
	}
}
