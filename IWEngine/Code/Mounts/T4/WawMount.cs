using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>
/// Call of Duty: World at War (Steam, PC), which Treyarch made on Call of Duty 4's engine. Its archives are the same, and
/// its zones are of a version of their own.
/// </summary>
public sealed partial class WawMount : IWGameMount
{
	internal const string Name = "waw";

	public override string Ident => Name;
	public override string Title => "Call of Duty: World at War";
	internal override int Engine => 3;
	/// <summary>Its multiplayer sounds are with everything else multiplayer levels share, whatever the language.</summary>
	internal override string MultiplayerSoundZone => MultiplayerZone;
	// what is shared in multiplayer has no table of its own
	internal override string ImpactZone => CampaignZone;
	internal override bool LayersSounds => true;

	/// <summary>How loud all of it is together. The game has itself five decibels down; this is a little more, to sit with the sandbox's own guns.</summary>
	const float Loudness = 0.5f;
	(float[] Buses, float[][] Curves)? _mix;
	bool _mixRead;

	/// <summary>The game turns whole groups of sounds down (a level's ambience to half), and each fades along a curve of its own.</summary>
	private protected override void Mix( List<SoundAliasData> sounds )
	{
		if ( !_mixRead )
		{
			_mix = (GetZone( "code_post_gfx" )?.Zone as T4Zone)?.ReadSoundMix();
			_mixRead = true;
		}
		var (buses, curves) = _mix ?? ([], []);
		foreach ( var sound in sounds )
		{
			float loud = Loudness * (sound.Bus >= 0 && sound.Bus < buses.Length ? buses[sound.Bus] : 1);
			// Der Riese's sirens carry over the whole of it, and are wearing at the game's own level
			if ( sound.File.Contains( "air_raid", StringComparison.OrdinalIgnoreCase ) ) loud *= 0.5f;
			(sound.MinVolume, sound.MaxVolume) = (sound.MinVolume * loud, sound.MaxVolume * loud);
			if ( sound.Curve >= 0 && sound.Curve < curves.Length ) sound.Fade = curves[sound.Curve];
		}
	}

	// levels have sounds of their own by the same names: Berlin has another of the mystery box's tune, which never ends
	internal override bool BorrowsSounds => false;
	// the beam over the mystery box starts under the floor and goes up, and a zombie's eyes shine ahead of him
	internal override bool StreaksLead => true;
	protected override long AppId => 10090;
	protected override Zone ReadZone( string name, Stream file, int upTo ) => T4Zone.Load( name, file, upTo );

	/// <summary>Some of its levels are an empty stage for a film.</summary>
	protected override bool IsLevel( string path ) => !path.EndsWith( "/credits" ) && !path.EndsWith( "/default" ) && !path.EndsWith( "/intro_pac" ) && !path.EndsWith( "/outro" );

	/// <summary>The zombies levels: what each is called, and its loading picture.</summary>
	static readonly Dictionary<string, (string Title, string Picture)> Zombies = new( StringComparer.OrdinalIgnoreCase )
	{
		["nazi_zombie_prototype"] = ("Nacht der Untoten", "loadscreen_zombie1"),
		["nazi_zombie_asylum"] = ("Verrückt", "loadscreen_zombie_asylum"),
		["nazi_zombie_sumpf"] = ("Shi No Numa", "loadscreen_zombie_sumpf"),
		["nazi_zombie_factory"] = ("Der Riese", "loadscreen_zombie_factory"),
	};

	/// <summary>The campaign's levels, whose loading pictures are under other names than their own.</summary>
	internal override (string Title, string Picture) LevelCard( string map ) =>
		Zombies.TryGetValue( map, out var zombies ) ? zombies
		: map.ToLowerInvariant() switch
		{
			"mak" => (null, "loadscreen_sp_makin"),
			"pby_fly" => (null, "loadscreen_sp_pby"),
			{ } name when !name.StartsWith( "mp_" ) => (null, "loadscreen_sp_" + name),
			_ => default,
		};

	/// <summary>A layer of a sky, which slides over the ones behind it.</summary>
	private protected override Material CreateSkyLayer( MaterialData data, string path )
	{
		var material = Material.Create( path, "shaders/t4/sky.shader" );
		if ( data.Additive ) material.SetFeature( "F_ADDITIVE", 1 );
		else if ( data.Blend ) material.SetFeature( "F_TRANSLUCENT", 1 );
		material.Set( "g_tColor", LoadImage( data.ColorMap ) ?? Texture.White );
		if ( data.Scroll is { } slide ) material.Set( "g_vSlide", new Vector2( slide[0], slide[1] ) );
		return material;
	}

	/// <summary>The lightning in the Wunderwaffe's tubes goes by its animations' events.</summary>
	internal override void Noted( IWWeaponView view, string note )
	{
		if ( view.Weapon is { WeaponName: "tesla_gun" or "tesla_gun_upgraded" } ) view.GetOrAddComponent<WawTeslaView>().Noted( note );
	}

	internal override string StunSoundLevel => null;
	internal override bool HasChargeLights => false;
}
