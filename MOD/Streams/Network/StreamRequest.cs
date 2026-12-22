using System;
using System.IO;
using System.Net;

namespace ExtendedRadio.Streams
{
	/// <summary>The only way for the mod to connect to a server chosen by the player: every URL, redirects included, is checked by <see cref="StreamUrl"/>.</summary>
	internal static class StreamRequest
	{
		private const int kTimeoutMs = 10000;
		private const int kMaxRedirects = 5;

		/// <param name="onRequest">Called before each connection, to add headers or to be able to abort it.</param>
		public static HttpWebResponse Connect(Uri url, Action<HttpWebRequest> onRequest = null)
		{
			// The redirects are followed manually to check every URL.
			for (int i = 0; i <= kMaxRedirects; i++)
			{
				HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
				request.AllowAutoRedirect = false;
				request.KeepAlive = false;
				request.Timeout = kTimeoutMs;
				request.ReadWriteTimeout = kTimeoutMs;
				request.UserAgent = "Mozilla/5.0 (compatible; WebRadioPlayer)";
				onRequest?.Invoke(request);
				StreamUrl.Protect(request);

				HttpWebResponse response = (HttpWebResponse)request.GetResponse();
				int status = (int)response.StatusCode;
				if (status == 200) return response;

				string location = response.Headers["Location"];
				response.Close();
				if (status < 300 || status > 399 || string.IsNullOrEmpty(location)) throw new WebException($"HTTP {status}");
				url = new Uri(url, location);
			}
			throw new WebException("too many redirects");
		}

		/// <summary>Downloads a small file. Blocks, so not for the main thread.</summary>
		public static byte[] Download(Uri url, int maxSize, int maxDurationMs, Action<HttpWebRequest> onRequest = null)
		{
			using HttpWebResponse response = Connect(url, onRequest);
			return ReadAll(response, maxSize, maxDurationMs);
		}

		public static byte[] ReadAll(HttpWebResponse response, int maxSize, int maxDurationMs)
		{
			int start = Environment.TickCount;
			using Stream stream = response.GetResponseStream();
			using MemoryStream result = new();
			byte[] buffer = new byte[16384];
			int read;
			while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
			{
				if (result.Length + read > maxSize) throw new NotSupportedException("the file is too big");
				if (Environment.TickCount - start > maxDurationMs) throw new WebException("the server is too slow");
				result.Write(buffer, 0, read);
			}
			return result.ToArray();
		}
	}
}
