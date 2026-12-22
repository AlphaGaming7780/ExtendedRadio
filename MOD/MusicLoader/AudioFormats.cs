using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Colossal.IO.AssetDatabase;
using HarmonyLib;

namespace ExtendedRadio
{
	/// <summary>Applies the audio format settings to the asset factory of the game, without restarting it.</summary>
	internal static class AudioFormats
	{
		// Only the extensions mapped by this mod: one mapped by another mod must not be removed.
		private static readonly HashSet<string> s_MappedExtensions = new();

		/// <summary>Must be called on the main thread, before the custom radios are loaded.</summary>
		internal static void Apply()
		{
			Setting setting = ExtendedRadioMod.s_setting;
			SetEnabled(".mp3", setting.AudioFormatMP3);
			SetEnabled(".wav", setting.AudioFormatWAV);
			SetEnabled(".flac", setting.AudioFormatFLAC);
		}

		private static void SetEnabled(string extension, bool enabled)
		{
			if (enabled == s_MappedExtensions.Contains(extension)) return;

			IAssetFactory factory = DefaultAssetFactory.instance;
			if (enabled)
			{
				if (factory.GetAssetType(extension, out _)) return;
				factory.MapSupportedExtension<AudioAsset>(extension, false);
				s_MappedExtensions.Add(extension);
			}
			else
			{
				Unmap(factory, extension);
				s_MappedExtensions.Remove(extension);
				HideLoadedAssets(extension);
			}
			ExtendedRadioMod.log.Info($"Audio format {extension} {(enabled ? "enabled" : "disabled")}.");
		}

		/// <summary>
		/// UnmapSupportedExtension forgets all the extensions of the type, so .ogg too: the other ones are mapped again,
		/// in the same order because the game uses the first one as the default extension.
		/// </summary>
		private static void Unmap(IAssetFactory factory, string extension)
		{
			factory.GetAssetExtensions<AudioAsset>(out IReadOnlyList<string> extensions);
			string[] others = extensions.Where(e => e != extension).ToArray();

			factory.UnmapSupportedExtension(extension);
			foreach (string other in others) factory.UnmapSupportedExtension(other);
			factory.MapSupportedExtension<AudioAsset>(others, false);
		}

		/// <summary>
		/// The files already loaded stay in the asset database (deleting them there also deletes them from the disk).
		/// The radio finds its clips by tag, so without tags they aren't played. MusicLoader adds the tags back.
		/// </summary>
		private static void HideLoadedAssets(string extension)
		{
			AudioAsset[] assets = AssetDatabase.user.GetAssets<AudioAsset>()
				.Where(asset => string.Equals(Path.GetExtension(asset.path), extension, StringComparison.OrdinalIgnoreCase))
				.ToArray();
			foreach (AudioAsset asset in assets) asset.RemoveAllTags();
		}
	}
}
