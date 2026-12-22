using System;
using System.Text;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Some websites resize their images with imgproxy, which can send AVIF or WebP even if it isn't asked for.
	/// The URL of the original image is written in the one of the resized image.
	/// </summary>
	internal static class ImageProxy
	{
		/// <summary>https://proxy/signature/options/.../plain/URL@png, or the URL in base64 in place of "plain/URL".</summary>
		/// <returns>False if this isn't the URL of an image proxy, or if the original URL isn't allowed.</returns>
		public static bool TryGetOriginal(Uri url, out Uri original)
		{
			original = null;
			string path = url.AbsolutePath;
			int plain = path.IndexOf("/plain/", StringComparison.Ordinal);
			if (plain >= 0)
			{
				string text = path.Substring(plain + 7);
				int format = text.LastIndexOf('@');
				return IsAllowed(Uri.UnescapeDataString(format >= 0 ? text.Substring(0, format) : text), out original);
			}

			// The base64 text can be cut in several parts, so try from each "/".
			for (int i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1))
			{
				string text = path.Substring(i + 1).Replace("/", "");
				int format = text.IndexOf('.');
				if (format >= 0) text = text.Substring(0, format);
				if (TryDecode(text, out string decoded) && IsAllowed(decoded, out original)) return true;
			}
			return false;
		}

		private static bool IsAllowed(string text, out Uri url)
		{
			url = null;
			return text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && StreamUrl.TryParse(text, out url) == StreamError.None;
		}

		private static bool TryDecode(string text, out string decoded)
		{
			decoded = null;
			text = text.TrimEnd('=').Replace('-', '+').Replace('_', '/');
			try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='))); }
			catch (FormatException) { return false; }
			return true;
		}
	}
}
