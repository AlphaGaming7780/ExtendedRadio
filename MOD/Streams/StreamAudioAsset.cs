using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Colossal.IO.AssetDatabase;
using HarmonyLib;
using UnityEngine;
using Hash128 = Colossal.Hash128;
using static Game.Audio.Radio.Radio;

namespace ExtendedRadio.Streams
{
	/// <summary>
	/// Makes a stream look like a normal audio file for the radio of the game.
	/// It isn't in the asset database. Its AudioClip has no data of its own: Unity asks for the samples when it needs them, and they come from the buffer of the stream.
	/// </summary>
	internal sealed class StreamAudioAsset : AudioAsset
	{
		// At the end of the clip the game plays the next one, which is this one again: the stream goes on.
		private const int kClipSeconds = 3600;
		/// <summary>How long the connection is kept when the stream isn't played anymore (pause, alert, other station).</summary>
		private const int kIdleMs = 5000;

		private readonly Uri m_Url;
		private readonly string m_StationName;
		private readonly string m_ClipName;
		private readonly Dictionary<Metatag, string> m_StreamMetatags = new();
		private readonly object m_ReadLock = new();
		private volatile StreamSession m_Session;
		private AudioClip m_Clip;
		private StreamInfo m_DisplayedInfo;
		private int m_LastPlayed;
		private bool m_IsDestroyed;

		public StreamAudioAsset(string stationName, Uri url, string programName, string networkName)
		{
			m_Url = url;
			m_StationName = stationName;
			// Must be unique: assets are compared by id, and the clip is recognized by its name.
            id = new Identifier(Guid.NewGuid());
            m_ClipName = $"{nameof(StreamAudioAsset)}_{id}";

			m_StreamMetatags[Metatag.Title] = stationName;
			m_StreamMetatags[Metatag.Artist] = networkName;
			m_StreamMetatags[Metatag.Type] = "Music";
			m_StreamMetatags[Metatag.RadioStation] = networkName;
			m_StreamMetatags[Metatag.RadioChannel] = stationName;
			this.Metatags() = m_StreamMetatags;
			AddTags(CustomRadios.FormatTags(SegmentType.Playlist, programName, stationName, networkName));
		}

		public Uri Url => m_Url;
		/// <summary>Null when the station isn't played.</summary>
		public StreamSession Session => m_Session;
		public override string name => m_StationName;
		public override string uniqueName => m_ClipName;
		public override LoadState state => m_Clip != null ? LoadState.Object : LoadState.NotLoaded;

		/// <summary>
		/// The game calls this in advance, while the current clip is playing: don't connect here.
		/// The same clip is always returned, so there is only one reader for the buffer.
		/// </summary>
		public Task<AudioClip> LoadClip()
		{
			// The history of the game (previous song) can still have this asset. It drops the clips that can't be loaded.
			if (m_IsDestroyed) return Task.FromException<AudioClip>(new ObjectDisposedException(m_StationName));
			if (m_Clip == null)
			{
				m_Clip = AudioClip.Create(m_ClipName, StreamSession.kOutputRate * kClipSeconds, StreamSession.kOutputChannels, StreamSession.kOutputRate, true, OnReadSamples);
			}
			return Task.FromResult(m_Clip);
		}

		/// <summary>Nothing to do: the game also calls this when the next clip, which is the same one, starts. See <see cref="Destroy"/>.</summary>
		public override void Unload(bool force = false) { }

		public void Destroy()
		{
			m_IsDestroyed = true;
			CloseSession();
			if (m_Clip != null) UnityEngine.Object.Destroy(m_Clip);
			m_Clip = null;
		}

		private void CloseSession()
		{
			m_Session?.Dispose();
			m_Session = null;
		}

		/// <summary>Can be called outside of the main thread: only copy samples here.</summary>
		private void OnReadSamples(float[] data)
		{
			StreamSession session = m_Session;
			if (session != null && Monitor.TryEnter(m_ReadLock))
			{
				try { session.Buffer.Read(data); }
				finally { Monitor.Exit(m_ReadLock); }
			}
			else
			{
				Array.Clear(data, 0, data.Length);
			}
		}

		/// <summary>Called every frame on the main thread.</summary>
		public void Update(Game.Audio.Radio.Radio radio)
		{
			bool isPlaying = m_Clip != null && radio.isEnabled && !radio.paused && radio.currentlyPlayingClipName == m_ClipName;

			if (isPlaying)
			{
				m_LastPlayed = Environment.TickCount;
				if (m_Session == null || m_Session.IsFinished)
				{
					CloseSession();
					ExtendedRadioMod.log.Info($"Connecting to the stream \"{m_StationName}\" ({m_Url.Host}).");
					m_Session = new StreamSession(m_Url, message => ExtendedRadioMod.log.Info(message));
				}
			}
			else if (m_Session != null && Environment.TickCount - m_LastPlayed > kIdleMs)
			{
				ExtendedRadioMod.log.Info($"Closing the stream \"{m_StationName}\".");
				CloseSession();
			}

			StreamInfo info = m_Session?.Info;
			if (isPlaying && info != null && !ReferenceEquals(info, m_DisplayedInfo))
			{
				m_DisplayedInfo = info;
				// The game shows these two lines in the radio panel.
				m_StreamMetatags[Metatag.Title] = info.Title ?? info.StationName ?? m_StationName;
				m_StreamMetatags[Metatag.Artist] = info.Artist ?? $"{m_StationName} · {info.FormatDescription()}";
				if (info.Album != null) m_StreamMetatags[Metatag.Album] = info.Album;
				else m_StreamMetatags.Remove(Metatag.Album);
				if (ReferenceEquals(radio.currentClip.m_Asset, this)) radio.ClipChanged?.Invoke(radio, this);
			}
		}
	}
}
