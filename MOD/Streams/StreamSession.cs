using System;
using System.IO;
using System.Net;
using System.Threading;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// One listening session: a background thread that downloads and decodes the stream into a fixed size buffer,
	/// and reconnects when the connection is lost. A stopped session can't be restarted, create a new one.
	/// This class doesn't use Unity.
	/// </summary>
	internal sealed class StreamSession : IDisposable
	{
		public const int kOutputRate = 44100;
		public const int kOutputChannels = 2;
		private const int kBufferSeconds = 10;
		private const int kPrebufferSeconds = 2;
		private const int kMaxRetryDelayMs = 30000;
		private const int kStableConnectionMs = 30000;
		/// <summary>Nobody reads the buffer anymore: close the connection.</summary>
		private const int kAbandonedMs = 15000;
		/// <summary>The size of a stereo HE-AAC frame, the biggest one.</summary>
		private const int kDecodedSize = 2048 * 2;

		private readonly Uri m_Url;
		private readonly Action<string> m_Log;
		private readonly StreamBuffer m_Buffer = new(kOutputRate * kOutputChannels * kBufferSeconds, kOutputRate * kOutputChannels * kPrebufferSeconds);
		private readonly ManualResetEventSlim m_StopEvent = new(false);
		private readonly object m_RequestLock = new();
		private HttpWebRequest m_Request;
		private volatile StreamInfo m_Info;
		private volatile bool m_IsFinished;
		private volatile StreamError m_Error;

		public StreamSession(Uri url, Action<string> log)
		{
			m_Url = url;
			m_Log = log;
			new Thread(Run) { IsBackground = true, Name = "ExtendedRadio stream" }.Start();
		}

		public StreamBuffer Buffer => m_Buffer;
		/// <summary>Null until the first connection.</summary>
		public StreamInfo Info => m_Info;
		/// <summary>True when the audio format is known, so when the stream can really be played.</summary>
		public bool IsConnected => m_Error == StreamError.None && m_Info != null && m_Info.SampleRate > 0;
		/// <summary>The last error, until the next connection.</summary>
		public StreamError Error => m_Error;
		public bool IsFinished => m_IsFinished;

		public void Dispose()
		{
			m_StopEvent.Set();
			// Unblocks the pending read. Not on the calling thread: it is the main thread of the game.
			ThreadPool.QueueUserWorkItem(_ => { lock (m_RequestLock) AbortRequest(); });
		}

		private void AbortRequest()
		{
			try { m_Request?.Abort(); }
			catch (Exception) { /* Already closed. */ }
			m_Request = null;
		}

		private void Run()
		{
			int retryDelay = 1000;
			try
			{
				while (!m_StopEvent.IsSet)
				{
					int start = Environment.TickCount;
					try
					{
						Play();
						if (!m_StopEvent.IsSet) m_Log($"Stream ended by the server: {m_Url.Host}");
					}
					catch (Exception e) when (e is NotSupportedException or StreamException)
					{
						// Retrying won't change anything.
						m_Error = e is StreamException streamException ? streamException.Error : StreamError.Format;
						m_Log($"Stream not supported ({m_Url.Host}): {e.Message}");
						m_StopEvent.Wait();
						return;
					}
					catch (Exception e)
					{
						m_Error = StreamError.Connection;
						if (!m_StopEvent.IsSet) m_Log($"Stream error ({m_Url.Host}): {e.Message}");
					}
					finally
					{
						lock (m_RequestLock) AbortRequest();
					}

					if (Environment.TickCount - start > kStableConnectionMs) retryDelay = 1000;
					m_StopEvent.Wait(retryDelay);
					retryDelay = Math.Min(retryDelay * 2, kMaxRetryDelayMs);
				}
			}
			finally
			{
				m_IsFinished = true;
			}
		}

		private void Play()
		{
			using StreamSource source = StreamSource.Open(m_Url, OnRequest, OnTitle, m_StopEvent);
			m_Info = new StreamInfo(source.StationName, source.Genre, source.CodecName, source.Bitrate);
			using IStreamDecoder decoder = source.Codec switch
			{
				StreamCodec.Vorbis => new VorbisStreamDecoder(source.Stream, (title, artist, album) => m_Info = m_Info.WithSong(title, artist, album)),
				StreamCodec.Aac => new AacStreamDecoder(source.Stream),
				_ => new Mp3StreamDecoder(source.Stream),
			};

			float[] decoded = new float[kDecodedSize];
			float[] output = null;
			StreamResampler resampler = null;
			int sampleRate = 0, channels = 0;

			while (!m_StopEvent.IsSet)
			{
				int count = decoder.Read(decoded);
				if (count == 0) return;

				if (resampler == null || sampleRate != decoder.SampleRate || channels != decoder.Channels)
				{
					sampleRate = decoder.SampleRate;
					channels = decoder.Channels;
					resampler = new StreamResampler(sampleRate, channels, kOutputRate);
					output = new float[resampler.GetMaxOutputCount(decoded.Length)];
					m_Error = StreamError.None;
					m_Info = m_Info.WithFormat(m_Info.Bitrate > 0 ? m_Info.Bitrate : decoder.Bitrate, sampleRate, channels);
					m_Log($"Stream connected ({m_Url.Host}): {m_Info.FormatDescription()}");
				}

				if (!WriteAll(output, resampler.Process(decoded, count, output))) return;
			}
		}

		/// <summary>Waits when the buffer is full, which also slows down the download.</summary>
		private bool WriteAll(float[] samples, int count)
		{
			int offset = 0;
			int lastWrite = Environment.TickCount;
			while (true)
			{
				int written = m_Buffer.Write(samples, offset, count - offset);
				offset += written;
				if (offset >= count) return true;
				if (written > 0) lastWrite = Environment.TickCount;
				else if (Environment.TickCount - lastWrite > kAbandonedMs)
				{
					m_Log($"Stream not listened to anymore, closing the connection: {m_Url.Host}");
					m_StopEvent.Set();
				}
				if (m_StopEvent.Wait(50)) return false;
			}
		}

		/// <summary>The first title only comes with the audio data, so when the info is already there.</summary>
		private void OnTitle(string title) => m_Info = m_Info.WithSong(title);

		private void OnRequest(HttpWebRequest request)
		{
			request.Headers["Icy-MetaData"] = "1";
			lock (m_RequestLock)
			{
				if (m_StopEvent.IsSet) throw new OperationCanceledException();
				m_Request = request;
			}
		}
	}
}
