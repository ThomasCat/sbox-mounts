using IWEngine.Formats;
using Sandbox.Rendering;

namespace IWEngine;

/// <summary>
/// The game's film grading and glow for a level, from its vision file: a desaturation that may differ between the dark and the
/// light, contrast, brightness, a tint that runs from its dark colour through its middle one to its light one, and a glow
/// around what is brighter than a cutoff.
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
	[ConVar( "cod4.vision", Help = "Call of Duty vision file to use instead of the level's own, such as ac130, ac130_inverted or sepia (empty for the level's own; cod4.visions lists them)" )]
	public static string VisionOverride { get; set; } = "";

	[ConCmd( "cod4.visions", Help = "Lists the Call of Duty vision files that cod4.vision can be set to" )]
	public static void ListVisions()
	{
		foreach ( var mount in IWGameMount.All.Where( m => m.IsMounted ) ) Log.Info( $"In {mount.Title}, cod4.vision can be: {string.Join( ", ", mount.VisionNames() )}" );
	}

	/// <summary>The vision file of the level, used unless another is asked for.</summary>
	[Property] public string LevelVision { get; set; }
	[Property] public float Desaturation { get; set; }
	/// <summary>The desaturation where the picture is black; below nothing it deepens colour.</summary>
	[Property] public float DesaturationDark { get; set; }
	[Property] public float Contrast { get; set; } = 1;
	[Property] public float Brightness { get; set; }
	[Property] public Vector3 DarkTint { get; set; } = Vector3.One;
	[Property] public Vector3 MediumTint { get; set; } = Vector3.One;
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
			if ( name.Length > 0 ) Log.Warning( $"There is no vision file of {mount.Title}'s called {name}; cod4.visions lists them" );
			text = mount.ReadVision( LevelVision );
		}

		var vision = VisionSettings.Read( text );
		(FilmEnabled, Contrast, Brightness) = (vision.Film, vision.Contrast, vision.Brightness);
		(Desaturation, DesaturationDark) = (vision.Desaturation, vision.DesaturationDark);
		(DarkTint, MediumTint, LightTint) = (vision.DarkTint, vision.MediumTint, vision.LightTint);
		(GlowIntensity, GlowCutoff, GlowDesaturation, GlowRadius) = (vision.GlowIntensity, vision.GlowCutoff, vision.GlowDesaturation, vision.GlowRadius);
	}

	public override void Render()
	{
		if ( _asked != (VisionOverride ?? "") && ContentMount is { } mount ) Apply( mount );
		if ( !FilmEnabled && GlowIntensity <= 0 ) return;
		// night vision goggles and the cameras of killstreaks show the world by their own grading in place of this
		if ( IWNightVision.Shows( Camera ) || IW4.Mw2RideView.Shows( Camera ) ) return;

		_shader ??= Material.FromShader( "shaders/iw/film.shader" );
		if ( _shader is null ) return;

		Attributes.Set( "Desaturation", GetWeighted( x => x.Desaturation ) );
		Attributes.Set( "DesaturationDark", GetWeighted( x => x.DesaturationDark ) );
		Attributes.Set( "GlowTrue", ContentMount?.LightsTruly == true ? 1f : 0f );
		Attributes.Set( "Contrast", GetWeighted( x => x.Contrast, 1f ) );
		Attributes.Set( "Brightness", GetWeighted( x => x.Brightness ) );
		Attributes.Set( "DarkTint", GetWeighted( x => x.DarkTint, Vector3.One ) );
		Attributes.Set( "MediumTint", GetWeighted( x => x.MediumTint, Vector3.One ) );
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
	public float Desaturation, DesaturationDark, Contrast = 1, Brightness, GlowCutoff = 0.5f, GlowIntensity, GlowDesaturation, GlowRadius = 6;
	public Vector3 DarkTint = Vector3.One, MediumTint = Vector3.One, LightTint = Vector3.One;

	public static VisionSettings Read( string text )
	{
		var s = new VisionSettings();
		var vision = Scripts.ReadVision( text );
		float Number( string key, float fallback ) => float.TryParse( vision.GetValueOrDefault( key ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : fallback;
		Vector3 Tint( string key ) => MapLoader.Floats( vision.GetValueOrDefault( key ), 3 ) is { } t ? new Vector3( t[0], t[1], t[2] ) : Vector3.One;

		s.Film = vision.GetValueOrDefault( "r_filmEnable" ) == "1";
		s.Desaturation = Number( "r_filmDesaturation", 0.2f );
		s.DesaturationDark = Number( "r_filmDesaturationDark", s.Desaturation );
		s.Contrast = Number( "r_filmContrast", 1 );
		s.Brightness = Number( "r_filmBrightness", 0 );
		s.DarkTint = Tint( "r_filmDarkTint" );
		s.LightTint = Tint( "r_filmLightTint" );
		// half way between the two others is no lean at all
		s.MediumTint = vision.ContainsKey( "r_filmMediumTint" ) ? Tint( "r_filmMediumTint" ) : (s.DarkTint + s.LightTint) * 0.5f;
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

	/// <summary>Part of the way from one to another.</summary>
	public static VisionSettings Between( VisionSettings from, VisionSettings to, float share )
	{
		if ( share >= 1 ) return to;
		float Mix( float a, float b ) => MathX.Lerp( a, b, share );
		return new VisionSettings
		{
			Film = from.Film || to.Film,
			Desaturation = Mix( from.Desaturation, to.Desaturation ),
			DesaturationDark = Mix( from.DesaturationDark, to.DesaturationDark ),
			Contrast = Mix( from.Contrast, to.Contrast ),
			Brightness = Mix( from.Brightness, to.Brightness ),
			GlowCutoff = Mix( from.GlowCutoff, to.GlowCutoff ),
			GlowIntensity = Mix( from.GlowIntensity, to.GlowIntensity ),
			GlowDesaturation = Mix( from.GlowDesaturation, to.GlowDesaturation ),
			GlowRadius = Mix( from.GlowRadius, to.GlowRadius ),
			DarkTint = Vector3.Lerp( from.DarkTint, to.DarkTint, share ),
			MediumTint = Vector3.Lerp( from.MediumTint, to.MediumTint, share ),
			LightTint = Vector3.Lerp( from.LightTint, to.LightTint, share ),
		};
	}
}
