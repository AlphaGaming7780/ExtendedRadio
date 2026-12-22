using System;
using System.IO;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Gets the audio of an MPEG-TS file (.ts), the most common format of the HLS segments.
	/// It is made of packets of 188 bytes, each one with the number (PID) of its track. Two tables give the number of the audio track.
	/// </summary>
	internal static class TsDemuxer
	{
		private const int kPacketSize = 188;
		private const byte kSync = 0x47;

		public static bool IsTs(byte[] data) => data.Length >= kPacketSize && data[0] == kSync && (data.Length < kPacketSize * 2 || data[kPacketSize] == kSync);

		public static StreamCodec Extract(byte[] data, Stream output)
		{
			int tablePid = -1, audioPid = -1;
			bool isStarted = false;
			StreamCodec codec = StreamCodec.Aac;

			for (int packet = 0; packet + kPacketSize <= data.Length; packet += kPacketSize)
			{
				if (data[packet] != kSync) throw new InvalidDataException("invalid MPEG-TS segment");
				bool isStart = (data[packet + 1] & 0x40) != 0;
				int pid = (data[packet + 1] & 0x1F) << 8 | data[packet + 2];
				int flags = data[packet + 3];
				if ((flags & 0xC0) != 0 && pid == audioPid) throw new NotSupportedException("this HLS stream is encrypted");
				if ((flags & 0x10) == 0) continue;
				int start = packet + 4, end = packet + kPacketSize;
				if ((flags & 0x20) != 0) start += 1 + data[start];
				if (start >= end) continue;

				if (pid == audioPid)
				{
					if (isStart)
					{
						// The header of a group of frames: 00 00 01, id, size (2), flags (2), size of the rest of the header.
						if (start + 9 > end || data[start] != 0 || data[start + 1] != 0 || data[start + 2] != 1) continue;
						start += 9 + data[start + 8];
						isStarted = true;
					}
					if (isStarted && start < end) output.Write(data, start, end - start);
				}
				else if (isStart && pid == 0 && tablePid < 0)
				{
					tablePid = ReadProgramTable(data, start, end);
				}
				else if (isStart && pid == tablePid && audioPid < 0)
				{
					audioPid = ReadTrackTable(data, start, end, out codec);
				}
			}
			if (audioPid < 0) throw new NotSupportedException("no AAC or MP3 audio in the HLS segment");
			return codec;
		}

		/// <summary>Moves to the content of a table. They are always small enough for one packet in an audio stream.</summary>
		private static bool OpenTable(byte[] d, byte id, ref int start, ref int end)
		{
			start += 1 + d[start];
			if (start + 8 > end || d[start] != id) return false;
			int length = (d[start + 1] & 15) << 8 | d[start + 2];
			// Without the checksum.
			end = Math.Min(end, start + 3 + length - 4);
			start += 8;
			return true;
		}

		/// <returns>The PID of the table of the first program, -1 if there is none.</returns>
		private static int ReadProgramTable(byte[] d, int start, int end)
		{
			if (!OpenTable(d, 0, ref start, ref end)) return -1;
			for (; start + 4 <= end; start += 4)
			{
				bool isProgram = d[start] != 0 || d[start + 1] != 0;
				if (isProgram) return (d[start + 2] & 0x1F) << 8 | d[start + 3];
			}
			return -1;
		}

		/// <returns>The PID of the first track that can be decoded, -1 if there is none.</returns>
		private static int ReadTrackTable(byte[] d, int start, int end, out StreamCodec codec)
		{
			codec = StreamCodec.Aac;
			if (!OpenTable(d, 2, ref start, ref end) || start + 4 > end) return -1;
			start += 4 + ((d[start + 2] & 15) << 8 | d[start + 3]);
			while (start + 5 <= end)
			{
				int type = d[start];
				int pid = (d[start + 1] & 0x1F) << 8 | d[start + 2];
				if (type is 3 or 4) codec = StreamCodec.Mp3;
				if (type is 3 or 4 or 0x0F) return pid;
				start += 5 + ((d[start + 3] & 15) << 8 | d[start + 4]);
			}
			return -1;
		}
	}
}
