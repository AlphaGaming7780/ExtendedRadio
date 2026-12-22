using System;

namespace ExtendedRadio.Streams
{
	/// <summary>Why a stream can't be added or played. The UI has a text for each value.</summary>
	internal enum StreamError
	{
		None,
		/// <summary>The text isn't a valid URL.</summary>
		Url,
		/// <summary>Not an https URL, or a redirection to one that isn't.</summary>
		Https,
		/// <summary>The server is on this computer or on the local network.</summary>
		LocalAddress,
		/// <summary>The server doesn't send MP3, AAC or Ogg Vorbis.</summary>
		Format,
		/// <summary>The server can't be reached, or it answers with an error.</summary>
		Connection,
	}

	/// <summary>An error that a new try can't fix.</summary>
	internal sealed class StreamException : Exception
	{
		public readonly StreamError Error;

		public StreamException(StreamError error, string message) : base(message) => Error = error;
	}
}
