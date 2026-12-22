using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Colossal.UI;
using UnityEngine;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// The icons that the player chose for the web radios. Each one is downloaded once, reduced, and saved in the data folder of the mod,
	/// so the UI never connects to a server. Only for the main thread.
	/// </summary>
	internal static class StationIcons
	{
		private const string kHost = "extendedradio-stations";
		private const int kSize = 128;
		private const int kMaxFileSize = 4 * 1024 * 1024;
		private const int kMaxImageSize = 2048;
		private const int kMaxDurationMs = 30000;

		private sealed class Download
		{
			public Uri Url;
			public byte[] Data;
			public string Error;
			/// <summary>Written last by the download thread.</summary>
			public volatile bool IsDone;
			public bool IsHandled;
		}

		/// <summary>The downloads of this session by URL. The failed ones stay here, so they aren't tried again until the radio is reloaded.</summary>
		private static readonly Dictionary<string, Download> s_Downloads = new();
		private static bool s_IsHostAdded;

		private static string Folder => Path.Combine(ExtendedRadioMod.PathToData, "StationIcons");

		/// <returns>The address of the icon for the UI, or null if there is none yet. Starts the download if needed.</returns>
		public static string Get(string url)
		{
			if (string.IsNullOrEmpty(url) || StreamUrl.TryParse(url, out Uri uri) != StreamError.None) return null;
			string fileName = GetFileName(url);
			if (File.Exists(Path.Combine(Folder, fileName)))
			{
				if (!s_IsHostAdded) UIManager.defaultUISystem.AddHostLocation(kHost, Folder, false);
				s_IsHostAdded = true;
				return $"coui://{kHost}/{fileName}";
			}
			if (!s_Downloads.ContainsKey(url))
			{
				Download download = s_Downloads[url] = new Download { Url = uri };
				new Thread(() => Run(download)) { IsBackground = true, Name = "ExtendedRadio icon" }.Start();
			}
			return null;
		}

		/// <returns>Why the icon can't be used, or an empty text.</returns>
		public static string GetError(string url) => url != null && s_Downloads.TryGetValue(url, out Download download) && download.IsHandled ? download.Error ?? "" : "";

		/// <summary>Saves the icons that have been downloaded.</summary>
		/// <returns>True if the state of an icon changed.</returns>
		public static bool Update()
		{
			bool changed = false;
			foreach (KeyValuePair<string, Download> pair in s_Downloads)
			{
				Download download = pair.Value;
				if (!download.IsDone || download.IsHandled) continue;
				download.IsHandled = changed = true;
				if (download.Error != null) continue;
				try
				{
					byte[] png = Reduce(download.Data);
					if (png == null)
					{
						download.Error = "IconFormat";
						continue;
					}
					Directory.CreateDirectory(Folder);
					File.WriteAllBytes(Path.Combine(Folder, GetFileName(pair.Key)), png);
				}
				catch (Exception e)
				{
					download.Error = "IconFormat";
					ExtendedRadioMod.log.Warn(e, $"Icon not saved ({download.Url.Host})");
				}
				finally
				{
					download.Data = null;
				}
			}
			return changed;
		}

		/// <summary>Deletes the icon. Only if no other station uses it.</summary>
		public static void Delete(string url)
		{
			if (string.IsNullOrEmpty(url)) return;
			s_Downloads.Remove(url);
			try { File.Delete(Path.Combine(Folder, GetFileName(url))); }
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The folder doesn't exist, or the file is used. */ }
		}

		/// <summary>The failed downloads will be tried again.</summary>
		public static void Reset() => s_Downloads.Clear();

		public static void RemoveHost()
		{
			if (s_IsHostAdded) UIManager.defaultUISystem.RemoveHostLocation(kHost, Folder);
			s_IsHostAdded = false;
		}

		private static void Run(Download download)
		{
			try
			{
				byte[] data = DownloadImage(download.Url);
				if (!IsSupported(data) && ImageProxy.TryGetOriginal(download.Url, out Uri original)) data = DownloadImage(original);
				if (IsSupported(data)) download.Data = data;
				else download.Error = "IconFormat";
			}
			catch (Exception e)
			{
				download.Error = e is NotSupportedException ? "IconFormat" : IsRefused(e) ? "IconRefused" : "IconConnection";
				ExtendedRadioMod.log.Info($"Icon not downloaded ({download.Url.Host}): {e.Message}");
			}
			download.IsDone = true;
		}

		/// <summary>Some websites only give their images to web browsers.</summary>
		private static bool IsRefused(Exception e)
		{
			using HttpWebResponse response = (e as WebException)?.Response as HttpWebResponse;
			return response?.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized;
		}

		/// <summary>Some servers choose the format from the "Accept" header.</summary>
		private static byte[] DownloadImage(Uri url) => StreamRequest.Download(url, kMaxFileSize, kMaxDurationMs, request => request.Accept = "image/png, image/jpeg");

		private static bool IsSupported(byte[] data) => ImageHeader.TryGetSize(data, out int width, out int height) && width <= kMaxImageSize && height <= kMaxImageSize;

		/// <summary>The name comes from a hash, so nothing in the URL can choose where the file is written.</summary>
		private static string GetFileName(string url)
		{
			using SHA256 sha = SHA256.Create();
			return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(url)), 0, 16).Replace("-", "").ToLowerInvariant() + ".png";
		}

		/// <summary>Draws the image in the center of a small square. The saved file is always written by Unity, never the one of the server.</summary>
		private static byte[] Reduce(byte[] data)
		{
			// With mipmaps, else a big image would be ugly once reduced.
			Texture2D source = new(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
			Texture2D result = null;
			RenderTexture target = null;
			RenderTexture previous = RenderTexture.active;
			try
			{
				if (!source.LoadImage(data)) return null;
				float largest = Mathf.Max(source.width, source.height);
				Vector2 scale = new(largest / source.width, largest / source.height);

				target = RenderTexture.GetTemporary(kSize, kSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
				Graphics.Blit(source, target, scale, (Vector2.one - scale) / 2f);

				RenderTexture.active = target;
				result = new Texture2D(kSize, kSize, TextureFormat.RGBA32, false);
				result.ReadPixels(new Rect(0, 0, kSize, kSize), 0, 0);

				// Outside of the image, the blit repeats its border.
				int width = Mathf.Max(1, Mathf.RoundToInt(kSize / scale.x)), height = Mathf.Max(1, Mathf.RoundToInt(kSize / scale.y));
				int left = (kSize - width) / 2, bottom = (kSize - height) / 2;
				Color32[] pixels = result.GetPixels32();
				for (int i = 0; i < pixels.Length; i++)
				{
					int x = i % kSize, y = i / kSize;
					if (x < left || x >= left + width || y < bottom || y >= bottom + height) pixels[i] = default;
				}
				result.SetPixels32(pixels);
				return result.EncodeToPNG();
			}
			finally
			{
				RenderTexture.active = previous;
				if (target != null) RenderTexture.ReleaseTemporary(target);
				UnityEngine.Object.Destroy(source);
				if (result != null) UnityEngine.Object.Destroy(result);
			}
		}
	}
}
