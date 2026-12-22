namespace ExtendedRadio.Streams
{
	/// <summary>Decodes an endless stream. One per connection, only used by the thread of the session.</summary>
	internal interface IStreamDecoder : System.IDisposable
	{
		/// <summary>The format of the last samples read. It can change at any call to <see cref="Read"/>.</summary>
		int SampleRate { get; }
		int Channels { get; }
		/// <summary>In kb/s, 0 if unknown.</summary>
		int Bitrate { get; }

		/// <returns>The number of samples (all channels), 0 at the end of the stream.</returns>
		int Read(float[] samples);
	}
}
