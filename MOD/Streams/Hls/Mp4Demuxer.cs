using System;
using System.IO;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Gets the AAC frames of fragmented MP4 files (.m4s), the other format of the HLS segments.
	/// These files are a tree of "boxes": size (4 bytes), name (4), content. The description of the audio is in a separate file.
	/// </summary>
	internal sealed class Mp4Demuxer
	{
		private const int kMaxOutputSize = 16 * 1024 * 1024;

		private readonly uint m_TrackId;
		private readonly uint m_DefaultSampleSize;
		private readonly int m_ObjectType;
		private readonly int m_SampleRateIndex;
		private readonly int m_ChannelConfiguration;

		/// <param name="d">The file with the description of the audio.</param>
		public Mp4Demuxer(byte[] d)
		{
			if (!TryFind(d, 0, d.Length, "moov", out int moov, out int moovEnd)) throw new InvalidDataException("invalid MP4 header");
			int position = moov;
			while (m_ObjectType == 0 && NextBox(d, ref position, moovEnd, out string name, out int start, out int end))
			{
				if (name != "trak" || !TryFind(d, start, end, "tkhd", out int tkhd, out int tkhdEnd)) continue;
				if (!TryFind(d, start, end, "mdia", out int s, out int e) || !TryFind(d, s, e, "minf", out s, out e) || !TryFind(d, s, e, "stbl", out s, out e) || !TryFind(d, s, e, "stsd", out s, out e)) continue;
				// 8 bytes before the formats, then 28 bytes before the boxes of the format.
				if (!TryFind(d, s + 8, e, "mp4a", out s, out e) || !TryFind(d, s + 28, e, "esds", out s, out e)) continue;
				m_TrackId = ReadUInt(d, tkhd + (ReadUInt(d, tkhd, tkhdEnd) >> 24 == 1 ? 20 : 12), tkhdEnd);
				ReadFormat(d, s + 4, e, out m_ObjectType, out m_SampleRateIndex, out m_ChannelConfiguration);
			}
			if (m_ObjectType == 0) throw new NotSupportedException("no AAC audio in the MP4 file");

			if (!TryFind(d, moov, moovEnd, "mvex", out position, out moovEnd)) return;
			while (NextBox(d, ref position, moovEnd, out string name, out int start, out int end))
			{
				if (name == "trex" && ReadUInt(d, start + 4, end) == m_TrackId) m_DefaultSampleSize = ReadUInt(d, start + 16, end);
			}
		}

		/// <summary>Writes the frames with the header that they have in a normal stream.</summary>
		public void Extract(byte[] d, Stream output)
		{
			int position = 0, moof = 0;
			while (NextBox(d, ref position, d.Length, out string name, out int start, out int end))
			{
				if (name == "moof")
				{
					int traf = start;
					while (NextBox(d, ref traf, end, out string child, out int trafStart, out int trafEnd))
					{
						if (child == "traf") ExtractFragment(d, moof, trafStart, trafEnd, output);
					}
				}
				moof = position;
			}
		}

		private void ExtractFragment(byte[] d, int moof, int start, int end, Stream output)
		{
			if (!TryFind(d, start, end, "tfhd", out int s, out int e)) return;
			uint flags = ReadUInt(d, s, e);
			if (ReadUInt(d, s + 4, e) != m_TrackId) return;
			s += 8;
			if ((flags & 1) != 0) throw new NotSupportedException("absolute positions in the MP4 file");
			if ((flags & 2) != 0) s += 4;
			if ((flags & 8) != 0) s += 4;
			uint defaultSize = (flags & 0x10) != 0 ? ReadUInt(d, s, e) : m_DefaultSampleSize;

			long data = moof;
			while (NextBox(d, ref start, end, out string name, out s, out e))
			{
				if (name != "trun") continue;
				flags = ReadUInt(d, s, e);
				uint count = ReadUInt(d, s + 4, e);
				s += 8;
				// Without it, the frames follow the ones of the previous trun.
				if ((flags & 1) != 0) { data = moof + (long)(int)ReadUInt(d, s, e); s += 4; }
				if ((flags & 4) != 0) s += 4;

				for (uint i = 0; i < count; i++)
				{
					if ((flags & 0x100) != 0) s += 4;
					uint size = defaultSize;
					if ((flags & 0x200) != 0) { size = ReadUInt(d, s, e); s += 4; }
					if ((flags & 0x400) != 0) s += 4;
					if ((flags & 0x800) != 0) s += 4;

					if (size == 0 || size > AdtsFrameReader.kMaxFrameLength - AdtsFrameReader.kHeaderSize || data < 0 || data + size > d.Length || output.Length > kMaxOutputSize) throw new InvalidDataException("invalid MP4 segment");
					AdtsFrameReader.WriteHeader(output, m_ObjectType, m_SampleRateIndex, m_ChannelConfiguration, (int)size);
					output.Write(d, (int)data, (int)size);
					data += size;
				}
			}
		}

		/// <summary>Finds the "AudioSpecificConfig" in the descriptors: tag, size, content.</summary>
		private static void ReadFormat(byte[] d, int start, int end, out int objectType, out int sampleRateIndex, out int channelConfiguration)
		{
			while (start < end)
			{
				int tag = d[start++];
				int size = 0;
				for (int i = 0; i < 4 && start < end; i++)
				{
					int b = d[start++];
					size = size << 7 | b & 127;
					if ((b & 128) == 0) break;
				}

				if (tag == 3)
				{
					// Contains the next one. Its optional parts are never used in an MP4.
					start += 3;
				}
				else if (tag == 4)
				{
					int codec = start < end ? d[start] : 0;
					if (codec != 0x40) throw new NotSupportedException($"MP4 codec {codec:x}, only AAC is supported");
					start += 13;
				}
				else if (tag == 5 && start + 4 <= end && size >= 2)
				{
					uint bits = ReadUInt(d, start, end);
					objectType = (int)(bits >> 27);
					sampleRateIndex = (int)(bits >> 23) & 15;
					channelConfiguration = (int)(bits >> 19) & 15;
					// HE-AAC: the type of its base is after the final sample rate. The decoder finds the rest in the frames.
					if (objectType is 5 or 29 && (bits >> 15 & 15) != 15) objectType = (int)(bits >> 10) & 31;
					if (objectType != 2 || sampleRateIndex > 11 || channelConfiguration > 7) throw new NotSupportedException($"AAC type {objectType} is not supported");
					return;
				}
				else
				{
					start += size;
				}
			}
			throw new InvalidDataException("invalid MP4 header");
		}

		private static bool TryFind(byte[] d, int position, int limit, string wanted, out int start, out int end)
		{
			while (NextBox(d, ref position, limit, out string name, out start, out end)) if (name == wanted) return true;
			start = end = 0;
			return false;
		}

		private static bool NextBox(byte[] d, ref int position, int limit, out string name, out int start, out int end)
		{
			name = null;
			start = end = 0;
			if (position < 0 || position + 8 > limit) return false;
			uint size = ReadUInt(d, position, limit);
			// 0: until the end of the file. 1: more than 4 GB.
			if (size == 0) size = (uint)(limit - position);
			if (size < 8 || size > limit - position) throw new InvalidDataException("invalid MP4 box");
			name = new string(new[] { (char)d[position + 4], (char)d[position + 5], (char)d[position + 6], (char)d[position + 7] });
			start = position + 8;
			end = position + (int)size;
			position = end;
			return true;
		}

		private static uint ReadUInt(byte[] d, int offset, int limit)
		{
			if (offset < 0 || offset + 4 > limit) throw new InvalidDataException("invalid MP4 box");
			return (uint)(d[offset] << 24 | d[offset + 1] << 16 | d[offset + 2] << 8 | d[offset + 3]);
		}
	}
}
