namespace ExtendedRadio.Streams
{
	/// <summary>A web radio added by the player. Saved in the settings: don't rename the fields.</summary>
	public class WebStation
	{
		public string Name;
		public string Url;
		/// <summary>URL of an image, or null. See <see cref="StationIcons"/>.</summary>
		public string Icon;
		/// <summary>Shown under the name. Null to show the domain of the URL.</summary>
		public string Description;
	}
}
