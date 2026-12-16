namespace IWEngine.Formats;

// What the rest of the mount asks of a zone. Each version of the engine answers the first part from its own structures.
public abstract partial class Zone
{
	/// <summary>The text of a raw file, or null when it has none.</summary>
	public abstract string RawFileText( uint file );
	/// <summary>The text a localized string's asset holds, or null.</summary>
	public abstract string LocalizedText( uint entry );

	/// <summary>A model with its bones and every level of detail.</summary>
	public abstract XModelData ReadModel( uint model );
	/// <summary>The names of a model's materials alone, without reading its surfaces.</summary>
	public abstract IEnumerable<string> ModelMaterials( uint model );
	/// <summary>The convex shapes physics moves a model by, each a list of points.</summary>
	public abstract List<float[]> ReadPhysicsHulls( uint model );
	/// <summary>The triangles a model is hit and walked on by.</summary>
	public abstract List<(int Contents, int Surface, float[] Triangles, int Bone)> ReadModelCollision( uint model );
	/// <summary>The name of the physics preset a model goes by, or null.</summary>
	public abstract string ModelPresetName( uint model );
	public abstract PhysPresetData ReadPhysPreset( uint preset );

	public abstract MaterialData ReadMaterial( uint material );
	/// <summary>The pixels a zone stores for an image, or null when the image is an .iwi file.</summary>
	public abstract EmbeddedImage ReadImage( uint image );
	/// <summary>The name of the image a light definition fades its lights by.</summary>
	public abstract string LightDefImage( uint definition );

	public abstract WorldData ReadWorld( uint world );
	/// <summary>The name of a level's sky image alone, without reading the level.</summary>
	public abstract string SkyImage( uint world );
	/// <summary>The points of a level where what is around is kept for what mirrors it.</summary>
	public abstract List<ProbeData> ReadProbes( uint world );
	/// <summary>The lights the level was lit with.</summary>
	public abstract List<LightData> ReadLights();
	public abstract ClipMapData ReadClipMap( uint clipMap );
	/// <summary>The loose objects of a collision map.</summary>
	public abstract List<DynEntData> ReadDynEnts( uint clipMap );
	/// <summary>The entity string of a level.</summary>
	public abstract string ReadMapEnts( uint mapEnts );

	public abstract FxEffectData ReadEffect( uint effect );
	/// <summary>The effects of something striking or going off at a surface, by kind of impact and then surface, or null.</summary>
	public abstract string[][] ReadImpacts();
	public abstract WeaponData ReadWeapon( uint weapon );
	/// <summary>The samples of a sound stored in the zone.</summary>
	public abstract SoundData ReadSound( uint sound );
	/// <summary>The sounds of a sound alias, any of which it plays.</summary>
	public abstract List<SoundAliasData> ReadSoundAliases( uint list );
	/// <summary>The files alone of a sound alias's sounds.</summary>
	public abstract List<string> ReadSoundAlias( uint list );

	// ---- what only some have -------------------------------------------------------------------

	/// <summary>Whether a sound or a sound alias is in a form that can be played here. Another zone may have one that is.</summary>
	public virtual bool Plays( XAssetType type, uint address ) => true;

	/// <summary>The boxes of a level's triggers, by the number their entities give.</summary>
	public virtual List<(float[] Min, float[] Max)> ReadTriggerBoxes( uint mapEnts ) => [];
	/// <summary>The panes of a level that can be broken.</summary>
	public virtual List<GlassPane> ReadGlass( uint fxWorld ) => [];

	/// <summary>Adds one letter of a font, which every version of the engine keeps alike.</summary>
	protected void ReadGlyph( FontData font, uint at )
	{
		var glyph = new FontGlyph
		{
			Letter = (char)U16( at ),
			Left = (sbyte)U8( at + 2 ),
			Top = (sbyte)U8( at + 3 ),
			Advance = U8( at + 4 ),
			Width = U8( at + 5 ),
			Height = U8( at + 6 ),
			U0 = F32( at + 8 ),
			V0 = F32( at + 12 ),
			U1 = F32( at + 16 ),
			V1 = F32( at + 20 ),
		};
		font.Glyphs.TryAdd( glyph.Letter, glyph );
	}
	public virtual VehicleSounds ReadVehicleSounds( uint vehicle ) => null;

	// ---- the same in every game ----------------------------------------------------------------

	/// <summary>Name of the asset a pointer leads to, without the reference marker.</summary>
	public string NameOf( XAssetType type, uint address ) => AssetName( type, address )?.TrimStart( ',' );

	/// <summary>The scripts of a level that say what is heard all over it.</summary>
	public IEnumerable<string> AmbienceScripts()
	{
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile || AssetName( type, file ) is not { } name ) continue;
			if ( name.EndsWith( "_amb.gsc", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "maps/mp/mp_", StringComparison.OrdinalIgnoreCase ) && name.EndsWith( ".gsc", StringComparison.OrdinalIgnoreCase ) )
				yield return ReadRawFile( name );
		}
	}

	/// <summary>What the game says in the player's language for a name of its own, or null.</summary>
	public string Localized( string name )
	{
		foreach ( var (type, entry) in Loaded )
			if ( type == XAssetType.Localize && string.Equals( AssetName( type, entry ), name, StringComparison.OrdinalIgnoreCase ) ) return LocalizedText( entry );
		return null;
	}

	/// <summary>The text of a raw file, by name, or null.</summary>
	public string ReadRawFile( string fileName )
	{
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile || !string.Equals( AssetName( type, file ), fileName, StringComparison.OrdinalIgnoreCase ) ) continue;
			return RawFileText( file );
		}
		return null;
	}

	/// <summary>Whether a level's effects script, a raw file named for the level and ending _fx.gsc, loads a rain effect.</summary>
	public bool HasRain() => LoadsEffect( "weather/rain" );

	/// <summary>Whether a level's effects script loads a snow effect.</summary>
	public bool HasSnow() => LoadsEffect( "weather/snow" );

	bool LoadsEffect( string effect )
	{
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = AssetName( type, file ) ?? "";
			if ( !name.EndsWith( "_fx.gsc", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( RawFileText( file ) is not { } text ) continue;
			foreach ( var raw in text.Split( '\n' ) )
			{
				var line = raw.Trim();
				if ( !line.StartsWith( "//" ) && line.Contains( "loadfx", StringComparison.OrdinalIgnoreCase ) && line.Contains( effect, StringComparison.OrdinalIgnoreCase ) ) return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The fog a level starts with. Its art script (a raw file under maps/createart) sets it, and the main function of the
	/// level's own script has the last word where it sets fog too.
	/// </summary>
	public FogData ReadFog()
	{
		FogData art = null, level = null;
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = (AssetName( type, file ) ?? "").Replace( '\\', '/' );
			bool isArt = name.Contains( "createart", StringComparison.OrdinalIgnoreCase );
			bool isLevel = name.Equals( $"maps/{Name}.gsc", StringComparison.OrdinalIgnoreCase ) || name.Equals( $"maps/mp/{Name}.gsc", StringComparison.OrdinalIgnoreCase );
			if ( !isArt && !isLevel ) continue;
			if ( RawFileText( file ) is not { } text ) continue;

			var script = Scripts.Comments.Replace( text, " " );
			if ( isLevel ) level ??= Scripts.FogIn( Scripts.MainOf( script ) );
			else art ??= Scripts.FogIn( script );
		}
		return level ?? art;
	}

	/// <summary>
	/// The look a level starts with: the name of its vision file, and its fog. Where its scripts do not say which vision file,
	/// it is the one of the level's own name.
	/// </summary>
	/// <param name="hasVision">Whether there is a vision file of a name.</param>
	public abstract (string Vision, FogData Fog) ReadLook( Func<string, bool> hasVision );

	/// <summary>
	/// The effects a level places, from its createfx script: each made by a call to createOneshotEffect or createLoopEffect
	/// with the id of an effect its effects script loads, then given an origin, angles and a delay. Places that only sound,
	/// made by createLoopSound, are among them.
	/// </summary>
	/// <param name="exploders">Whether to have what its scripts set off later instead, each with the number it goes by.</param>
	public List<FxPlacement> ReadPlacedEffects( bool exploders = false )
	{
		var ids = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		List<FxPlacement> placed = [], later = [];
		foreach ( var (type, file) in Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = AssetName( type, file ) ?? "";
			if ( !name.EndsWith( "_fx.gsc", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( RawFileText( file ) is not { } text ) continue;
			if ( name.Contains( "createfx", StringComparison.OrdinalIgnoreCase ) ) Scripts.ReadCreateFx( text, placed, later );
			else Scripts.ReadLoadFx( text, ids );
		}

		if ( exploders ) placed = later;
		// what places only a sound has no effect, and what places an effect may have a sound with it
		foreach ( var p in placed ) p.Effect = ids.GetValueOrDefault( p.Id ?? "" );
		placed.RemoveAll( p => p.Effect is null && p.Sound is null );
		return placed;
	}
}
