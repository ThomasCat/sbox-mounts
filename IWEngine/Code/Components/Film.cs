using IWEngine.Formats;
using Sandbox.Rendering;

namespace IWEngine;

/// <summary>
/// The game's film grading and glow for a level, from its vision file: desaturation, contrast, brightness and a tint that
/// runs from its dark to its light colour, and a glow around what is brighter than a cutoff.
/// </summary>
[Title( "Call of Duty Film and Glow" ), Category( "Post Processing" ), Hide]
[Alias( "IW3.Cod4Film", "Cod4Film" )]
public sealed class IWFilm : BasePostProcess<IWFilm>
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	/// <summary>
	/// The vision file to look through in place of the level's own, by its name without folder or ending, such as ac130 or
	/// sepia. Nothing is the level's own. Takes effect at once.
	/// </summary>
	[ConVar( "cod4.vision", Help = "Call of Duty 4 vision file to use instead of the level's own, such as ac130, ac130_inverted or sepia (empty for the level's own; cod4.visions lists them)" )]
	public static string VisionOverride { get; set; } = "";

	[ConCmd( "cod4.visions", Help = "Lists the Call of Duty 4 vision files that cod4.vision can be set to" )]
	public static void ListVisions()
	{
		foreach ( var mount in IWGameMount.All.Where( m => m.IsMounted ) ) Log.Info( $"In {mount.Title}, cod4.vision can be: {string.Join( ", ", mount.VisionNames() )}" );
	}

	/// <summary>
	/// The vision file a level is seen through: the one of its name, but for two. The gunship's level has the thermal
	/// picture of the gunship's camera, which is no way to see it on foot, so it has the game's plain one. The sniper's
	/// escape has a strong glow that the game's scripts take away once the player leaves the hotel room it starts in, so
	/// it has the one they change to for the rest of the level.
	/// </summary>
	internal static string LevelDefault( string level ) => level.ToLowerInvariant() switch
	{
		"ac130" => "default",
		"sniperescape" => "sniperescape_outside",
		_ => level,
	};

	/// <summary>The vision file of the level, used unless another is asked for.</summary>
	[Property] public string LevelVision { get; set; }
	[Property] public float Desaturation { get; set; }
	[Property] public float Contrast { get; set; } = 1;
	[Property] public float Brightness { get; set; }
	[Property] public Vector3 DarkTint { get; set; } = Vector3.One;
	[Property] public Vector3 LightTint { get; set; } = Vector3.One;
	/// <summary>Whether the grading is on; the glow can be on without it.</summary>
	[Property] public bool FilmEnabled { get; set; } = true;
	[Property] public float GlowCutoff { get; set; } = 0.5f;
	[Property] public float GlowIntensity { get; set; }
	[Property] public float GlowDesaturation { get; set; }
	/// <summary>How far the glow spreads, in lines of the game's 480 line screen.</summary>
	[Property] public float GlowRadius { get; set; } = 6;

	static Material _shader;
	string _asked = "";

	/// <summary>Takes the settings of the vision file asked for, or the level's own if none is or there is no such file.</summary>
	internal void Apply( IWGameMount mount )
	{
		_asked = VisionOverride ?? "";
		var name = _asked.Trim();
		if ( name.EndsWith( ".vision", StringComparison.OrdinalIgnoreCase ) ) name = name[..^7];
		var text = name.Length > 0 ? mount.ReadVision( name ) : null;
		if ( text is null )
		{
			if ( name.Length > 0 ) Log.Warning( $"There is no Call of Duty 4 vision file called {name}; cod4.visions lists them" );
			text = mount.ReadVision( LevelVision );
		}

		var vision = VisionSettings.Read( text );
		(FilmEnabled, Desaturation, Contrast, Brightness, DarkTint, LightTint) = (vision.Film, vision.Desaturation, vision.Contrast, vision.Brightness, vision.DarkTint, vision.LightTint);
		(GlowIntensity, GlowCutoff, GlowDesaturation, GlowRadius) = (vision.GlowIntensity, vision.GlowCutoff, vision.GlowDesaturation, vision.GlowRadius);
	}

	public override void Render()
	{
		if ( _asked != (VisionOverride ?? "") && ContentMount is { } mount ) Apply( mount );
		if ( !FilmEnabled && GlowIntensity <= 0 ) return;
		// night vision goggles show the world by their own grading in place of this
		if ( IWNightVision.Shows( Camera ) ) return;

		_shader ??= Material.FromShader( "shaders/iw3/film.shader" );
		if ( _shader is null ) return;

		Attributes.Set( "Desaturation", GetWeighted( x => x.Desaturation ) );
		Attributes.Set( "Contrast", GetWeighted( x => x.Contrast, 1f ) );
		Attributes.Set( "Brightness", GetWeighted( x => x.Brightness ) );
		Attributes.Set( "DarkTint", GetWeighted( x => x.DarkTint, Vector3.One ) );
		Attributes.Set( "LightTint", GetWeighted( x => x.LightTint, Vector3.One ) );
		Attributes.Set( "Film", GetWeighted( x => x.FilmEnabled ? 1f : 0f ) );
		Attributes.Set( "GlowCutoff", GetWeighted( x => x.GlowCutoff, 0.5f ) );
		Attributes.Set( "GlowIntensity", GetWeighted( x => x.GlowIntensity ) );
		Attributes.Set( "GlowDesaturation", GetWeighted( x => x.GlowDesaturation ) );
		Attributes.Set( "GlowRadius", GetWeighted( x => x.GlowRadius, 6f ) );
		Blit( BlitMode.WithBackbuffer( _shader, Stage.BeforePostProcess, 9000, mip: GetWeighted( x => x.GlowIntensity ) > 0 ), "Call of Duty Film and Glow" );
	}
}

/// <summary>What a vision file of the game sets: how the picture is graded, and the glow around what is bright.</summary>
sealed class VisionSettings
{
	public bool Film;
	public float Desaturation, Contrast = 1, Brightness, GlowCutoff = 0.5f, GlowIntensity, GlowDesaturation, GlowRadius = 6;
	public Vector3 DarkTint = Vector3.One, LightTint = Vector3.One;

	public static VisionSettings Read( string text )
	{
		var s = new VisionSettings();
		var vision = Scripts.ReadVision( text );
		float Number( string key, float fallback ) => float.TryParse( vision.GetValueOrDefault( key ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : fallback;
		Vector3 Tint( string key ) => MapLoader.Floats( vision.GetValueOrDefault( key ), 3 ) is { } t ? new Vector3( t[0], t[1], t[2] ) : Vector3.One;

		s.Film = vision.GetValueOrDefault( "r_filmEnable" ) == "1";
		s.Desaturation = Number( "r_filmDesaturation", 0.2f );
		s.Contrast = Number( "r_filmContrast", 1 );
		s.Brightness = Number( "r_filmBrightness", 0 );
		s.DarkTint = Tint( "r_filmDarkTint" );
		s.LightTint = Tint( "r_filmLightTint" );
		if ( vision.GetValueOrDefault( "r_filmInvert" ) == "1" )
		{
			// the game inverts by turning the contrast's slope over and lifting the result by one; the shader works its
			// middle out from the contrast it is given, so what that moves is taken back off here
			s.Brightness += 1 - s.Contrast;
			s.Contrast = -s.Contrast;
		}

		s.GlowIntensity = vision.GetValueOrDefault( "r_glow" ) == "1" ? Number( "r_glowBloomIntensity0", 1 ) : 0;
		s.GlowCutoff = Number( "r_glowBloomCutoff", 0.5f );
		s.GlowDesaturation = Number( "r_glowBloomDesaturation", 0 );
		s.GlowRadius = Number( "r_glowRadius0", 6 );
		return s;
	}
}
