namespace ExtendedRadio.Streams
{
	/// <summary>Reads the size of an image without decoding it: a small file can contain a huge image.</summary>
	internal static class ImageHeader
	{
		/// <returns>False if it isn't a PNG or a JPEG, the only formats that Unity can decode.</returns>
		public static bool TryGetSize(byte[] data, out int width, out int height) => TryGetPngSize(data, out width, out height) || TryGetJpegSize(data, out width, out height);

		private static bool TryGetPngSize(byte[] d, out int width, out int height)
		{
			width = height = 0;
			byte[] signature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };
			if (d.Length < 24) return false;
			for (int i = 0; i < signature.Length; i++) if (d[i] != signature[i]) return false;
			// The first chunk is always IHDR: length (4), name (4), width (4), height (4).
			if (d[12] != 'I' || d[13] != 'H' || d[14] != 'D' || d[15] != 'R') return false;
			width = d[16] << 24 | d[17] << 16 | d[18] << 8 | d[19];
			height = d[20] << 24 | d[21] << 16 | d[22] << 8 | d[23];
			return width > 0 && height > 0;
		}

		private static bool TryGetJpegSize(byte[] d, out int width, out int height)
		{
			width = height = 0;
			if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return false;
			int i = 2;
			while (i + 9 <= d.Length)
			{
				if (d[i] != 0xFF) return false;
				byte marker = d[i + 1];
				// Padding.
				if (marker == 0xFF) { i++; continue; }
				// SOF0 to SOF15, except DHT, JPG and DAC which are in the same range.
				if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
				{
					height = d[i + 5] << 8 | d[i + 6];
					width = d[i + 7] << 8 | d[i + 8];
					return width > 0 && height > 0;
				}
				int length = d[i + 2] << 8 | d[i + 3];
				if (length < 2) return false;
				i += 2 + length;
			}
			return false;
		}
	}
}
