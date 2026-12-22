using System;
using System.Net;
using System.Net.Sockets;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Checks the URLs before any connection: only https, and only servers on the internet.
	/// A URL can come from anyone, and it must not be able to reach a router or another device of the player.
	/// </summary>
	internal static class StreamUrl
	{
		public const int kMaxLength = 500;

		/// <param name="text">What the player typed. "https://" can be omitted.</param>
		public static StreamError TryParse(string text, out Uri url)
		{
			url = null;
			text = text?.Trim();
			if (string.IsNullOrEmpty(text) || text.Length > kMaxLength) return StreamError.Url;
			if (text.IndexOf("://", StringComparison.Ordinal) < 0) text = "https://" + text;
			if (!Uri.TryCreate(text, UriKind.Absolute, out Uri result)) return StreamError.Url;

			StreamError error = Check(result);
			if (error == StreamError.None) url = result;
			return error;
		}

		/// <summary>Checks everything that doesn't need the network.</summary>
		public static StreamError Check(Uri url)
		{
			if (url == null || !url.IsAbsoluteUri) return StreamError.Url;
			if (url.Scheme != Uri.UriSchemeHttps) return StreamError.Https;
			// A password would be saved in clear text in the settings.
			if (string.IsNullOrEmpty(url.Host) || !string.IsNullOrEmpty(url.UserInfo)) return StreamError.Url;
			if (url.IsLoopback) return StreamError.LocalAddress;
			if (IPAddress.TryParse(url.DnsSafeHost, out IPAddress address) && !IsPublic(address)) return StreamError.LocalAddress;
			return StreamError.None;
		}

		public static bool IsPublic(IPAddress address)
		{
			byte[] b = address.GetAddressBytes();
			if (address.AddressFamily == AddressFamily.InterNetwork) return IsPublicV4(b, 0);
			if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;

			// IPv4 addresses written as IPv6: ::/96, ::ffff:0:0/96 (mapped), 64:ff9b::/96 (NAT64) and 2002::/16 (6to4).
			// :: and ::1 are in the first range, and 0.0.0.0/8 isn't public.
			bool isZero = true;
			for (int i = 0; i < 10; i++) isZero &= b[i] == 0;
			if (isZero && ((b[10] == 0 && b[11] == 0) || (b[10] == 0xFF && b[11] == 0xFF))) return IsPublicV4(b, 12);
			if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B) return IsPublicV4(b, 12);
			if (b[0] == 0x20 && b[1] == 0x02) return IsPublicV4(b, 2);

			// Only 2000::/3 is used on the internet: this refuses fc00::/7 (local), fe80::/10 (link) and ff00::/8 (multicast).
			return (b[0] & 0xE0) == 0x20;
		}

		private static bool IsPublicV4(byte[] b, int i)
		{
			byte b0 = b[i], b1 = b[i + 1];
			// 198.18.0.0/15 is accepted: some VPN and proxy apps use it for every website.
			return b0 != 0 && b0 != 10 && b0 != 127 && b0 < 224
				&& !(b0 == 100 && b1 >= 64 && b1 < 128)
				&& !(b0 == 169 && b1 == 254)
				&& !(b0 == 172 && b1 >= 16 && b1 < 32)
				&& !(b0 == 192 && b1 == 168)
				&& !(b0 == 192 && b1 == 0 && b[i + 2] == 0);
		}

		/// <summary>Must be called before each connection. Blocks during the DNS request.</summary>
		public static void Protect(HttpWebRequest request)
		{
			Uri url = request.RequestUri;
			StreamError error = Check(url);
			if (error != StreamError.None) throw new StreamException(error, error == StreamError.Https ? "only https URLs are allowed" : "this URL is not allowed");

			// With a proxy, it is the proxy which finds the address, and the connection goes to the proxy.
			if (request.Proxy != null && !request.Proxy.IsBypassed(url)) return;

			foreach (IPAddress address in Dns.GetHostAddresses(url.DnsSafeHost))
			{
				if (!IsPublic(address)) throw new StreamException(StreamError.LocalAddress, "the server is on the local network");
			}
			// The DNS could give another address for the real connection: check that one too.
			request.ServicePoint.BindIPEndPointDelegate = s_CheckEndPoint;
		}

		private static readonly BindIPEndPoint s_CheckEndPoint = (servicePoint, remote, retryCount) =>
			IsPublic(remote.Address) ? null : throw new StreamException(StreamError.LocalAddress, "the server is on the local network");
	}
}
