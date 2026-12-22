using System;
using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game.Audio.Radio;
using Game.UI.InGame;
using HarmonyLib;
using static Colossal.IO.AssetDatabase.AudioAsset;
using static Game.Audio.Radio.Radio;

namespace ExtendedRadio
{
	/// <summary>
	/// Typed access to the private members of <see cref="Radio"/>. The fields are returned by reference, so they can be read and assigned.
	/// If the game renames a member, only the lines using it fail, not the whole class.
	/// </summary>
	internal static class RadioPrivate
	{
		private static readonly Lazy<AccessTools.FieldRef<Radio, Dictionary<string, RadioNetwork>>> s_Networks = Field<Dictionary<string, RadioNetwork>>(nameof(m_Networks));
		private static readonly Lazy<AccessTools.FieldRef<Radio, Dictionary<string, RuntimeRadioChannel>>> s_RadioChannels = Field<Dictionary<string, RuntimeRadioChannel>>(nameof(m_RadioChannels));
		private static readonly Lazy<AccessTools.FieldRef<Radio, RuntimeRadioChannel[]>> s_CachedRadioChannelDescriptors = Field<RuntimeRadioChannel[]>(nameof(m_CachedRadioChannelDescriptors));
		private static readonly Lazy<AccessTools.FieldRef<Radio, int>> s_ReplayIndex = Field<int>(nameof(m_ReplayIndex));

		private static readonly Lazy<Action<Radio>> s_FinishCurrentClip = PrivateAccess.Method<Action<Radio>>(typeof(Radio), nameof(FinishCurrentClip));
		private static readonly Lazy<Func<Radio, bool>> s_SetupOrSkipSegment = PrivateAccess.Method<Func<Radio, bool>>(typeof(Radio), nameof(SetupOrSkipSegment));
		private static readonly Lazy<Action<Radio, bool>> s_ClearQueue = PrivateAccess.Method<Action<Radio, bool>>(typeof(Radio), nameof(ClearQueue));
		private static readonly Lazy<Func<string, int, string>> s_MakeUniqueRandomName = PrivateAccess.Method<Func<string, int, string>>(typeof(Radio), nameof(MakeUniqueRandomName));

		internal static ref Dictionary<string, RadioNetwork> m_Networks => ref s_Networks.Value(ExtendedRadio.radio);
		internal static ref Dictionary<string, RuntimeRadioChannel> m_RadioChannels => ref s_RadioChannels.Value(ExtendedRadio.radio);
		/// <summary>Set it to null after a change of the networks or the channels: the game builds it again.</summary>
		internal static ref RuntimeRadioChannel[] m_CachedRadioChannelDescriptors => ref s_CachedRadioChannelDescriptors.Value(ExtendedRadio.radio);
		internal static ref int m_ReplayIndex => ref s_ReplayIndex.Value(ExtendedRadio.radio);

		internal static void FinishCurrentClip() => s_FinishCurrentClip.Value(ExtendedRadio.radio);
		internal static bool SetupOrSkipSegment() => s_SetupOrSkipSegment.Value(ExtendedRadio.radio);
		internal static void ClearQueue(bool clearEmergencies = false) => s_ClearQueue.Value(ExtendedRadio.radio, clearEmergencies);
		internal static string MakeUniqueRandomName(string name, int length) => s_MakeUniqueRandomName.Value(name, length);

		private static Lazy<AccessTools.FieldRef<Radio, T>> Field<T>(string name) => PrivateAccess.Field<Radio, T>(name);
	}

	/// <summary>Typed access to the private members of the other classes of the game.</summary>
	internal static class PrivateExtensions
	{
		private static readonly Lazy<AccessTools.FieldRef<AudioAsset, Dictionary<Metatag, string>>> s_Metatags = PrivateAccess.Field<AudioAsset, Dictionary<Metatag, string>>("m_Metatags");
		private static readonly Lazy<Action<AssetData>> s_ClearTags = PrivateAccess.Method<Action<AssetData>>(typeof(AssetData), "ClearTags");
		private static readonly Lazy<AccessTools.FieldRef<SettingAsset, HashSet<SettingAsset.Fragment>>> s_SettingFragments = PrivateAccess.Field<SettingAsset, HashSet<SettingAsset.Fragment>>("m_SettingFragments");
		private static readonly Lazy<Action<RadioUISystem, bool>> s_SetPaused = PrivateAccess.Method<Action<RadioUISystem, bool>>(typeof(RadioUISystem), "SetPaused");
		private static readonly Lazy<Action<RadioUISystem, bool>> s_SetMuted = PrivateAccess.Method<Action<RadioUISystem, bool>>(typeof(RadioUISystem), "SetMuted");
		private static readonly Lazy<Action<RadioUISystem, float>> s_SetVolume = PrivateAccess.Method<Action<RadioUISystem, float>>(typeof(RadioUISystem), "SetVolume");

		private static readonly Lazy<AccessTools.FieldRef<RadioUISystem, Dictionary<string, string>>> s_LastSelectedStations = PrivateAccess.Field<RadioUISystem, Dictionary<string, string>>("m_LastSelectedStations");

		internal static ref Dictionary<Metatag, string> Metatags(this AudioAsset asset) => ref s_Metatags.Value(asset);
		internal static void RemoveAllTags(this AssetData asset) => s_ClearTags.Value(asset);
		internal static ref HashSet<SettingAsset.Fragment> SettingFragments(this SettingAsset asset) => ref s_SettingFragments.Value(asset);
		internal static void SetRadioPaused(this RadioUISystem system, bool paused) => s_SetPaused.Value(system, paused);
		internal static void SetRadioMuted(this RadioUISystem system, bool muted) => s_SetMuted.Value(system, muted);
		internal static void SetRadioVolume(this RadioUISystem system, float volume) => s_SetVolume.Value(system, volume);
		/// <summary>Network name -> name of the last station selected in it.</summary>
		internal static ref Dictionary<string, string> LastSelectedStations(this RadioUISystem system) => ref s_LastSelectedStations.Value(system);
	}

	internal static class PrivateAccess
	{
		internal static Lazy<AccessTools.FieldRef<TClass, TField>> Field<TClass, TField>(string name) where TClass : class =>
			new(() => AccessTools.FieldRefAccess<TClass, TField>(name));

		/// <summary>For an instance method, the first parameter of the delegate is the instance.</summary>
		internal static Lazy<TDelegate> Method<TDelegate>(Type type, string name) where TDelegate : Delegate =>
			new(() => (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), AccessTools.DeclaredMethod(type, name) ?? throw new MissingMethodException(type.FullName, name)));
	}
}
