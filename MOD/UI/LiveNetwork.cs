using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.IO.AssetDatabase;
using Colossal.UI.Binding;
using ExtendedRadio.Streams;
using Game.UI;
using Game.UI.InGame;
using static Game.Audio.Radio.Radio;

namespace ExtendedRadio.UI
{
	/// <summary>
	/// The "Live" network: adds the web radios of the player to the radio of the game, and lets the UI add, edit, remove and test them.
	/// The mod doesn't come with any station.
	/// </summary>
	internal partial class LiveNetwork : UISystemBase
	{
		/// <summary>Also used by the UI. Not a displayed name, so another radio can't use it by accident.</summary>
		internal const string kNetworkName = "ExtendedRadio.Live";
		private const string kDisplayName = "Live";
		/// <summary>The game can't select a network without a station, so an empty list has this one. The UI hides it.</summary>
		private const string kPlaceholderName = "ExtendedRadio.Live.Empty";
		private const string kBindingGroup = "extended_radio_live";
		private const int kMaxNameLength = 60;
		private const int kTestTimeoutMs = 20000;

		/// <summary>A station that is in the radio of the game.</summary>
		private sealed class LiveStation
		{
			public WebStation Station;
			public StreamAudioAsset Asset;
			public RuntimeRadioChannel Channel;
		}

		private static readonly List<LiveStation> s_Stations = new();
		private static bool s_StationsChanged;

		private RawValueBinding m_StationsBinding;
		private RawValueBinding m_StreamBinding;
		private RawValueBinding m_TestBinding;

		// What the UI currently shows.
		private StreamAudioAsset m_CurrentAsset;
		private StreamInfo m_CurrentInfo;
		private StreamError m_CurrentError;
		private string m_CurrentState;
		private bool m_IsPlaceholderSelected;

		private StreamSession m_TestSession;
		private int m_TestStart;
		private string m_TestState = "none";
		private StreamError m_TestError;
		private StreamInfo m_TestInfo;

		private static List<WebStation> SavedStations => ExtendedRadioMod.s_setting.WebStations ??= new();

		protected override void OnCreate()
		{
			base.OnCreate();
			AddBinding(m_StationsBinding = new RawValueBinding(kBindingGroup, "stations", WriteStations));
			AddBinding(m_StreamBinding = new RawValueBinding(kBindingGroup, "stream", WriteStream));
			AddBinding(m_TestBinding = new RawValueBinding(kBindingGroup, "test", WriteTest));
			// These two return the problem to show, or an empty text.
			AddBinding(new CallBinding<string, string, string, string, string>(kBindingGroup, "add", AddStation));
			AddBinding(new CallBinding<string, string, string, string, string, string>(kBindingGroup, "edit", EditStation));
			AddBinding(new TriggerBinding<string>(kBindingGroup, "remove", RemoveStation));
			AddBinding(new TriggerBinding<string>(kBindingGroup, "test", StartTest));
			AddBinding(new TriggerBinding(kBindingGroup, "cancelTest", CancelTest));
		}

		protected override void OnUpdate()
		{
			base.OnUpdate();
			if (s_StationsChanged)
			{
				s_StationsChanged = false;
				m_StationsBinding.Update();
			}
			UpdateTest();
			if (StationIcons.Update()) UpdateIcons();
			if (ExtendedRadio.radio == null) return;
			foreach (LiveStation station in s_Stations) station.Asset.Update(ExtendedRadio.radio);
			UpdateStream();
		}

		protected override void OnDestroy()
		{
			CancelTest();
			UnloadStations();
			base.OnDestroy();
		}

		#region Radio of the game

		/// <summary>Called each time the game (re)loads its radios.</summary>
		internal static void LoadStations()
		{
			UnloadStations();
			StationIcons.Reset();
			if (!ExtendedRadioMod.s_setting.WebRadioEnabled) return;

			Dictionary<string, RadioNetwork> networks = RadioPrivate.m_Networks;
			networks[kNetworkName] = new RadioNetwork
			{
				name = kNetworkName,
				nameId = "ExtendedRadio.WebRadio[Network]",
				descriptionId = "ExtendedRadio.WebRadio[NetworkDescription]",
				icon = Icons.LiveNetworkIcon,
				uiPriority = networks.Count,
				allowAds = false
			};

			foreach (WebStation station in SavedStations)
			{
				// The file can be edited by hand.
				string name = CleanName(station?.Name);
				if (name == null || StreamUrl.TryParse(station.Url, out Uri url) != StreamError.None)
				{
					ExtendedRadioMod.log.Warn($"Web radio \"{name}\" not added: invalid name or URL.");
					continue;
				}
				// Another mod can have added a station with the same name since the last time.
				station.Name = GetFreeName(name);
				s_Stations.Add(CreateStation(station, url));
			}
			UpdateChannels();

			// CustomRadios can't restore a web radio: it wasn't added yet.
			Setting setting = ExtendedRadioMod.s_setting;
			if (setting.SaveLastRadio && setting.LastRadio != null && RadioPrivate.m_RadioChannels.TryGetValue(setting.LastRadio, out RuntimeRadioChannel channel) && channel.network == kNetworkName)
			{
				ExtendedRadio.radio.currentChannel = channel;
			}
		}

		internal static void UnloadStations()
		{
			foreach (LiveStation station in s_Stations) station.Asset.Destroy();
			s_Stations.Clear();
			s_StationsChanged = true;
		}

		/// <summary>The clips of a web radio aren't in the asset database, so the game must not search them there.</summary>
		internal static bool IsStreamSegment(RuntimeSegment segment) => segment.clips != null && segment.clips.Count > 0 && segment.clips[0] is StreamAudioAsset;

		/// <summary>Puts the current stations in the radio of the game, or the placeholder if there is none.</summary>
		private static void UpdateChannels()
		{
			Dictionary<string, RuntimeRadioChannel> channels = RadioPrivate.m_RadioChannels;
			foreach (string name in channels.Where(pair => pair.Value.network == kNetworkName).Select(pair => pair.Key).ToArray()) channels.Remove(name);

			// The stations of a same source follow each other. Otherwise it is the order in which the player added them.
			LiveStation[] sorted = s_Stations
				.OrderBy(station => SavedStations.IndexOf(station.Station))
				.GroupBy(station => station.Station.Description ?? station.Asset.Url.Host, StringComparer.OrdinalIgnoreCase)
				.SelectMany(source => source)
				.ToArray();
			s_Stations.Clear();
			s_Stations.AddRange(sorted);

			for (int i = 0; i < s_Stations.Count; i++)
			{
				RuntimeRadioChannel channel = s_Stations[i].Channel;
				channel.uiPriority = i;
				channels.Add(channel.name, channel);
			}
			if (s_Stations.Count == 0) channels.Add(kPlaceholderName, CreateChannel(kPlaceholderName, Icons.DefaultRadioIcon, new Segment[0]));

			RadioPrivate.m_CachedRadioChannelDescriptors = null;
			s_StationsChanged = true;
		}

		private static LiveStation CreateStation(WebStation station, Uri url)
		{
			StreamAudioAsset asset = new(station.Name, url, kDisplayName, kDisplayName);
			Segment segment = new()
			{
				type = SegmentType.Playlist,
				clipsCap = 1,
				clips = new AudioAsset[] { asset },
				tags = CustomRadios.FormatTags(SegmentType.Playlist, kDisplayName, station.Name, kDisplayName)
			};
			return new LiveStation { Station = station, Asset = asset, Channel = CreateChannel(station.Name, GetIcon(station), new[] { segment }) };
		}

		private static string GetIcon(WebStation station) => StationIcons.Get(station.Icon) ?? Icons.DefaultRadioIcon;

		/// <summary>An icon has been downloaded, or can't be.</summary>
		private static void UpdateIcons()
		{
			foreach (LiveStation station in s_Stations) station.Channel.icon = GetIcon(station.Station);
			s_StationsChanged = true;
			// The UI of the game reads the stations again.
			ExtendedRadio.radio?.Reloaded?.Invoke(ExtendedRadio.radio);
		}

		private static RuntimeRadioChannel CreateChannel(string name, string icon, Segment[] segments)
		{
			return new RadioChannel
			{
				network = kNetworkName,
				name = name,
				description = name,
				icon = icon,
				programs = new[]
				{
					new Program
					{
						name = kDisplayName,
						description = name,
						icon = icon,
						startTime = "00:00",
						endTime = "00:00",
						loopProgram = true,
						segments = segments
					}
				}
			}.CreateRuntime(kDisplayName);
		}

		#endregion

		#region Changes made by the player

		private static string CleanName(string name)
		{
			name = StreamInfo.CleanText(name);
			return name != null && name.Length > kMaxNameLength ? name.Substring(0, kMaxNameLength).Trim() : name;
		}

		/// <returns>Null if it is only the domain, so it follows the URL if that one changes.</returns>
		private static string CleanDescription(string description, Uri url)
		{
			description = CleanName(description);
			return description == url.Host ? null : description;
		}

		private static bool IsNameUsed(string name, LiveStation ignored = null) =>
			name == kPlaceholderName
			|| s_Stations.Any(station => station != ignored && string.Equals(station.Station.Name, name, StringComparison.OrdinalIgnoreCase))
			|| RadioPrivate.m_RadioChannels.Values.Any(channel => channel.network != kNetworkName && channel.name == name);

		private static string GetFreeName(string name)
		{
			string result = name;
			for (int i = 2; IsNameUsed(result); i++) result = $"{name} ({i})";
			return result;
		}

		private static string Validate(ref string name, string urlText, ref string icon, LiveStation edited, out Uri url)
		{
			url = null;
			name = CleanName(name);
			if (ExtendedRadio.radio == null) return "Unknown";
			if (name == null) return "NameEmpty";
			if (IsNameUsed(name, edited)) return "NameUsed";
			StreamError error = StreamUrl.TryParse(urlText, out url);
			if (error != StreamError.None) return error.ToString();
			if (string.IsNullOrWhiteSpace(icon)) icon = null;
			else if (StreamUrl.TryParse(icon, out Uri iconUrl) == StreamError.None) icon = iconUrl.AbsoluteUri;
			else return "IconUrl";
			string absoluteUrl = url.AbsoluteUri;
			return s_Stations.Any(station => station != edited && station.Asset.Url.AbsoluteUri == absoluteUrl) ? "UrlUsed" : "";
		}

		private string AddStation(string name, string urlText, string icon, string description)
		{
			string error = Validate(ref name, urlText, ref icon, null, out Uri url);
			if (error != "") return error;

			WebStation station = new() { Name = name, Url = url.AbsoluteUri, Icon = icon, Description = CleanDescription(description, url) };
			LiveStation live = CreateStation(station, url);
			SavedStations.Add(station);
			s_Stations.Add(live);
			UpdateChannels();
			Select(live.Channel);
			OnPlayerChange();
			return "";
		}

		private string EditStation(string oldName, string name, string urlText, string icon, string description)
		{
			int index = s_Stations.FindIndex(station => station.Station.Name == oldName);
			if (index < 0) return "Unknown";
			LiveStation old = s_Stations[index];
			string error = Validate(ref name, urlText, ref icon, old, out Uri url);
			if (error != "") return error;

			description = CleanDescription(description, url);
			bool isDescriptionChanged = description != old.Station.Description;
			old.Station.Description = description;
			string oldIcon = old.Station.Icon;
			old.Station.Icon = icon;
			if (icon != oldIcon) DeleteUnusedIcon(oldIcon);
			if (name == oldName && url.AbsoluteUri == old.Asset.Url.AbsoluteUri)
			{
				// The stream didn't change: don't interrupt it.
				if (icon == oldIcon && !isDescriptionChanged) return "";
				if (icon != oldIcon) UpdateIcons();
				if (isDescriptionChanged) UpdateChannels();
				OnPlayerChange();
				return "";
			}

			bool isSelected = ExtendedRadio.radio.currentChannel == old.Channel;
			old.Station.Name = name;
			old.Station.Url = url.AbsoluteUri;
			LiveStation edited = CreateStation(old.Station, url);
			s_Stations[index] = edited;
			UpdateChannels();
			ForgetStation(oldName);
			if (isSelected) Select(edited.Channel);
			else if (ExtendedRadioMod.s_setting.LastRadio == oldName) ExtendedRadioMod.s_setting.LastRadio = name;
			old.Asset.Destroy();
			OnPlayerChange();
			return "";
		}

		private void RemoveStation(string name)
		{
			int index = s_Stations.FindIndex(station => station.Station.Name == name);
			if (index < 0) return;
			LiveStation removed = s_Stations[index];

			bool isSelected = ExtendedRadio.radio.currentChannel == removed.Channel;
			s_Stations.RemoveAt(index);
			SavedStations.Remove(removed.Station);
			UpdateChannels();
			ForgetStation(name);
			if (isSelected) Select(s_Stations.Count > 0 ? s_Stations[Math.Min(index, s_Stations.Count - 1)].Channel : RadioPrivate.m_RadioChannels[kPlaceholderName]);
			removed.Asset.Destroy();
			DeleteUnusedIcon(removed.Station.Icon);
			OnPlayerChange();
		}

		private static void DeleteUnusedIcon(string icon)
		{
			if (!SavedStations.Any(station => station?.Icon == icon)) StationIcons.Delete(icon);
		}

		private static void Select(RuntimeRadioChannel channel)
		{
			ExtendedRadio.radio.currentChannel = channel;
			if (ExtendedRadioMod.s_setting.SaveLastRadio) ExtendedRadioMod.s_setting.LastRadio = channel.name;
			ExtendedRadio.RadioStationChanged(channel.name);
		}

		/// <summary>The game remembers the last station of each network, and it can't select the network if that station is gone.</summary>
		private void ForgetStation(string name)
		{
			RadioUISystem system = World.GetExistingSystemManaged<RadioUISystem>();
			if (system == null) return;
			Dictionary<string, string> lastStations = system.LastSelectedStations();
			if (lastStations.TryGetValue(kNetworkName, out string last) && last == name) lastStations.Remove(kNetworkName);
		}

		private static void OnPlayerChange()
		{
			// The UI of the game reads the stations again.
			ExtendedRadio.radio.Reloaded?.Invoke(ExtendedRadio.radio);
			SaveSettings();
		}

		private static async void SaveSettings()
		{
			// Not ApplyAndSave: it searches the settings by class name, and "Setting" is also the name used by many other mods.
			try { await AssetDatabase.global.SaveAllSettings(); }
			catch (Exception e) { ExtendedRadioMod.log.Error(e, "Failed to save the web radios."); }
		}

		#endregion

		#region Test of a URL

		private void StartTest(string urlText)
		{
			CancelTest();
			m_TestError = StreamUrl.TryParse(urlText, out Uri url);
			if (m_TestError == StreamError.None)
			{
				m_TestState = "testing";
				m_TestStart = Environment.TickCount;
				m_TestSession = new StreamSession(url, message => ExtendedRadioMod.log.Info($"Test: {message}"));
			}
			else
			{
				m_TestState = "error";
			}
			m_TestBinding.Update();
		}

		private void UpdateTest()
		{
			if (m_TestSession == null) return;
			StreamError error = m_TestSession.Error;
			if (m_TestSession.IsConnected)
			{
				m_TestState = "ok";
				m_TestInfo = m_TestSession.Info;
			}
			else if (error != StreamError.None || Environment.TickCount - m_TestStart > kTestTimeoutMs)
			{
				m_TestState = "error";
				m_TestError = error == StreamError.None ? StreamError.Connection : error;
			}
			else
			{
				return;
			}
			m_TestSession.Dispose();
			m_TestSession = null;
			m_TestBinding.Update();
		}

		private void CancelTest()
		{
			m_TestSession?.Dispose();
			m_TestSession = null;
			m_TestState = "none";
			m_TestError = StreamError.None;
			m_TestInfo = null;
			m_TestBinding.Update();
		}

		#endregion

		#region UI

		private void UpdateStream()
		{
			RuntimeRadioChannel channel = ExtendedRadio.radio.currentChannel;

			bool isPlaceholder = channel != null && channel.name == kPlaceholderName;
			// Nothing is played, but the game would still show the last song.
			if (isPlaceholder && !m_IsPlaceholderSelected) ExtendedRadio.radio.ClipChanged?.Invoke(ExtendedRadio.radio, null);
			m_IsPlaceholderSelected = isPlaceholder;

			StreamAudioAsset asset = null;
			foreach (LiveStation station in s_Stations)
			{
				if (station.Channel == channel) asset = station.Asset;
			}
			StreamSession session = asset?.Session;
			StreamInfo info = session?.Info;
			StreamError error = session?.Error ?? StreamError.None;
			string state = session == null ? "none" : error != StreamError.None ? "error" : session.IsConnected ? "ok" : "connecting";
			if (asset == m_CurrentAsset && ReferenceEquals(info, m_CurrentInfo) && error == m_CurrentError && state == m_CurrentState) return;

			m_CurrentAsset = asset;
			m_CurrentInfo = info;
			m_CurrentError = error;
			m_CurrentState = state;
			m_StreamBinding.Update();
		}

		private static void WriteStations(IJsonWriter writer)
		{
			writer.ArrayBegin(s_Stations.Count);
			foreach (LiveStation station in s_Stations)
			{
				writer.TypeBegin("ExtendedRadio.WebStation");
				WriteText(writer, "name", station.Station.Name);
				WriteText(writer, "url", station.Asset.Url.AbsoluteUri);
				WriteText(writer, "description", station.Station.Description);
				WriteText(writer, "icon", station.Channel.icon);
				WriteText(writer, "iconUrl", station.Station.Icon);
				WriteText(writer, "iconError", StationIcons.GetError(station.Station.Icon));
				writer.TypeEnd();
			}
			writer.ArrayEnd();
		}

		private void WriteStream(IJsonWriter writer) => WriteState(writer, m_CurrentState ?? "none", m_CurrentError, m_CurrentInfo);

		private void WriteTest(IJsonWriter writer) => WriteState(writer, m_TestState, m_TestError, m_TestInfo);

		private static void WriteState(IJsonWriter writer, string state, StreamError error, StreamInfo info)
		{
			writer.TypeBegin("ExtendedRadio.StreamState");
			WriteText(writer, "state", state);
			WriteText(writer, "error", error.ToString());
			WriteText(writer, "stationName", info?.StationName);
			WriteText(writer, "genre", info?.Genre);
			WriteText(writer, "title", info?.Title);
			WriteText(writer, "artist", info?.Artist);
			WriteText(writer, "album", info?.Album);
			WriteText(writer, "format", info?.FormatDescription());
			writer.TypeEnd();
		}

		private static void WriteText(IJsonWriter writer, string name, string value)
		{
			writer.PropertyName(name);
			writer.Write(value ?? "");
		}

		#endregion
	}
}
