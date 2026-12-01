using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Colossal.Json;
using Colossal.Logging;
using Colossal.PSI.Environment;
using Colossal.UI;
using ExtendedRadio.Systems;
using ExtendedRadio.UI;
using Game;
using Game.Modding;
using Game.SceneFlow;
using HarmonyLib;

namespace ExtendedRadio
{
	public class ExtendedRadioMod : IMod
	{
		public static ILog log = LogManager.GetLogger($"{nameof(ExtendedRadio)}").SetShowsErrorsInUI(false);

		internal static Setting s_setting;
		internal static string modPath;
		static internal string resources; // = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "resources");
		// public static readonly string CustomRadiosPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "CustomRadios");
		public static string PathToParent; //= Directory.GetParent(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)).FullName;
		internal static string PathToSettings;
		public static string PathToData;
		public static string ModsFolderCustomRadio;
		public static string ModsFolderRadioAddons;
		public static string PathToPDXMods;

		private const string kSettingsName = nameof(ExtendedRadio);
		private const string kLegacySettingsName = "settings";

		private Harmony harmony;

		public void OnLoad(UpdateSystem updateSystem)
		{
			log.Info(nameof(OnLoad));

            if (!GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset)) {log.Error("Failed to get the ExecutableAsset."); return;}

			log.Info($"Current mod asset at {asset.path}");
			FileInfo fileInfo = new(asset.path);
			modPath = fileInfo.Directory.FullName;
			resources = Path.Combine(modPath, "resources");
			PathToParent = fileInfo.Directory.Parent.FullName;
			PathToSettings = Path.Combine(EnvPath.kUserDataPath, "ModsSettings", "ExtendedRadio");
			PathToData = Path.Combine(EnvPath.kUserDataPath, "ModsData", "ExtendedRadio");
			ModsFolderCustomRadio = Path.Combine(PathToData,"CustomRadios");
			ModsFolderRadioAddons = Path.Combine(PathToData,"RadioAddons");
			PathToPDXMods = Path.Combine(EnvPath.kUserDataPath, ".cache", "Mods", "mods_subscribed");

            MigrateSettingsFile();

            s_setting = new Setting(this);
            s_setting.RegisterKeyBindings();
            s_setting.RegisterInOptionsUI();
            AssetDatabase.global.LoadSettings(kSettingsName, s_setting, new Setting(this));

            Localization.LoadLocalization();

            if (Directory.Exists(ModsFolderCustomRadio)) CustomRadios.RegisterCustomRadioDirectory(ModsFolderCustomRadio);
            if (Directory.Exists(ModsFolderRadioAddons)) RadioAddons.RegisterRadioAddonsDirectory(ModsFolderRadioAddons);

            Icons.AddNewIconsFolder(modPath);
            Icons.LoadIconsFolder();

            updateSystem.UpdateAt<MainSystem>(SystemUpdatePhase.LateUpdate);
			updateSystem.UpdateAt<MixNetwork>(SystemUpdatePhase.UIUpdate);

			if (s_setting.AudioFormatMP3)	DefaultAssetFactory.instance.MapSupportedExtension<AudioAsset>(".mp3", false);
            if (s_setting.AudioFormatWAV)	DefaultAssetFactory.instance.MapSupportedExtension<AudioAsset>(".wav", false);
            if (s_setting.AudioFormatFLAC)	DefaultAssetFactory.instance.MapSupportedExtension<AudioAsset>(".flac", false);

            harmony = new($"{nameof(ExtendedRadio)}.{nameof(ExtendedRadioMod)}");
			harmony.PatchAll(typeof(ExtendedRadioMod).Assembly);
			var patchedMethods = harmony.GetPatchedMethods().ToArray();
			log.Info($"Plugin ExtendedRadio made patches! Patched methods: " + patchedMethods.Length);
			foreach (var patchedMethod in patchedMethods) log.Info($"Patched method: {patchedMethod.Module.Name}:{patchedMethod.Name}");
        }

		public void OnDispose()
		{
			log.Info(nameof(OnDispose));
			harmony.UnpatchAll($"{nameof(ExtendedRadio)}.{nameof(ExtendedRadioMod)}");
			Icons.UnLoadIconsFolder();
            DirectoryInfo directoryInfo = new(Path.Combine(EnvPath.kUserDataPath, "ModSettings"));
            if (Directory.Exists(Path.Combine(directoryInfo.FullName, "ExtendedRadio"))) Directory.Delete(Path.Combine(EnvPath.kUserDataPath, "ModSettings", "ExtendedRadio"), true);
			if(directoryInfo.Exists && directoryInfo.GetDirectories().Count() == 0 && directoryInfo.GetFiles().Count() == 0) directoryInfo.Delete();
        }

		/// <summary>
		/// Migrates the old settings file (&lt;UserData&gt;/ExtendedRadio.coc, section "settings") to the location given by the
		/// <see cref="FileLocationAttribute"/> of <see cref="Setting"/>, with the section renamed to <see cref="kSettingsName"/>.
		/// The database indexes the .coc files at startup, before OnLoad, so the old file is detached from it
		/// (otherwise the game would keep it in the "settings" asset and write it back on save) and the new one is added.
		/// Must be called before LoadSettings.
		/// </summary>
		private static void MigrateSettingsFile()
		{
			string oldFile = Path.GetFullPath(Path.Combine(EnvPath.kUserDataPath, nameof(ExtendedRadio) + SettingAsset.kExtension));
			if (!File.Exists(oldFile)) return;

			string newRelativePath = typeof(Setting).GetCustomAttribute<FileLocationAttribute>()?.fileName;
			if (string.IsNullOrEmpty(newRelativePath)) return;
			// FileLocation has no extension: the database adds it, File.Exists / WriteAllText need it.
			if (!newRelativePath.EndsWith(SettingAsset.kExtension, StringComparison.OrdinalIgnoreCase)) newRelativePath += SettingAsset.kExtension;
			string newFile = Path.GetFullPath(Path.Combine(EnvPath.kUserDataPath, newRelativePath));
			if (IsSameFile(oldFile, newFile)) return;

			log.Info($"Migrating settings from {oldFile} to {newFile}");
			try
			{
				ILocalAssetDatabase userDatabase = AssetDatabase.user;
				SettingAsset legacyAsset = userDatabase.GetAssets<SettingAsset>().FirstOrDefault(asset => asset.name == kLegacySettingsName);
				SettingAsset.Fragment oldFragment = legacyAsset?.FirstOrDefault(fragment => IsSameFile(fragment.meta.path, oldFile));

				// 1. Write the old data to the new file, under the new section name.
				// If the new file already exists, it is the most recent one and already indexed: keep it as is.
				bool newFileWritten = false;
				if (!File.Exists(newFile))
				{
					Variant data = oldFragment?.variant ?? ReadSettingsFile(oldFile, kLegacySettingsName);
					if (data != null)
					{
						Directory.CreateDirectory(Path.GetDirectoryName(newFile));
						File.WriteAllText(newFile, $"{kSettingsName}\n{data.ToJSON()}\n");
						newFileWritten = true;
					}
				}

				// 2. Detach the old file from the database. DeleteEntryFromDatabase also deletes it from disk (with its .cid).
				if (oldFragment != null)
				{
					userDatabase.dataSource.DeleteEntryFromDatabase(oldFragment.guid);
					Traverse.Create(legacyAsset).Field("m_SettingFragments").GetValue<HashSet<SettingAsset.Fragment>>().Remove(oldFragment);
				}
				if (File.Exists(oldFile)) File.Delete(oldFile);
				if (File.Exists(oldFile + ".cid")) File.Delete(oldFile + ".cid");

				// 3. Index the new file, like the game does at startup: this parses it and adds it to the
				// kSettingsName setting asset, so LoadSettings reads it and saves into it.
				if (newFileWritten) userDatabase.AddAsset<SettingAsset>(AssetDataPath.Create(newRelativePath, EscapeStrategy.None));

				log.Info("Settings migrated.");
			}
			catch (Exception e)
			{
				log.Error(e, "Failed to migrate the settings file.");
			}
		}

		private static bool IsSameFile(string pathA, string pathB)
		{
			if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB)) return false;
			return string.Equals(Path.GetFullPath(pathA), Path.GetFullPath(pathB), StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Reads a section of a single-section .coc file ("name" line followed by a JSON object).</summary>
		private static Variant ReadSettingsFile(string path, string sectionName)
		{
			string text = File.ReadAllText(path);
			int start = text.IndexOf('{');
			if (start < 0 || !text.Substring(0, start).Trim().Equals(sectionName)) return null;
			return JSON.Load(text.Substring(start));
		}
	}
}
