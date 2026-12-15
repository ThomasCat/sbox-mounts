using IW4.Formats;
using System.Collections.Concurrent;

namespace IW4;

/// <summary>The triangles the game traces shots against for one bone of a model, in the model's space.</summary>
sealed class HitZone
{
	public string Bone;
	public List<Vector3> Triangles = [];
	public BBox Bounds;
	public string Surface = "default";
}

/// <summary>What a model is to the things that break: where shots land on it, and where its bones are.</summary>
sealed class ModelShape
{
	public List<HitZone> Zones = [];
	/// <summary>Each bone's place in the model as it is built.</summary>
	public Dictionary<string, Transform> Bones = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> Parents = new( StringComparer.OrdinalIgnoreCase );
	public string Preset;
}

public sealed partial class Mw2Mount
{
	/// <summary>The script that declares the destructibles, which the campaign and multiplayer share.</summary>
	volatile string _destructibleScript;
	Dictionary<string, DestructibleType> _destructibles;
	/// <summary>The model levels place each destructible as: the script leaves that to them.</summary>
	readonly ConcurrentDictionary<string, string> _destructibleModels = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The televisions levels place to be broken, by model, and the destructible each is.</summary>
	readonly ConcurrentDictionary<string, string> _screens = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Things levels leave about that break, by model: the first of each that a level holds.</summary>
	readonly ConcurrentDictionary<string, DynEntData> _breakables = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, ModelShape> _shapes = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, PhysPresetData> _presets = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The barrels of fuel that burn and blow up when shot.</summary>
	static readonly string[] BarrelModels = ["com_barrel_benzin", "com_barrel_benzin_dirt", "com_barrel_russian_fuel_dirt"];

	internal static string PropPath( string name ) => $"entities/destructibles/{SafeName( name )}.prefab";

	/// <summary>Takes note of what a zone holds that the destructibles need, while the zones are first gone through.</summary>
	void NoteProps( Zone zone, XAssetType type, uint address, string name )
	{
		if ( type == XAssetType.RawFile && name is not null && name.EndsWith( "/_destructible_types.gsc", StringComparison.OrdinalIgnoreCase ) )
			_destructibleScript ??= ZoneReader.ReadRawFile( zone, name );
		else if ( type == XAssetType.MapEnts )
		{
			foreach ( var e in MapLoader.ParseEntities( ZoneReader.ReadMapEnts( zone, address ) ) )
				if ( e.GetValueOrDefault( "destructible_type" ) is { Length: > 0 } destructible && e.GetValueOrDefault( "model" ) is { Length: > 0 } model && model[0] != '*' )
				{
					_destructibleModels.TryAdd( destructible, model );
					if ( destructible.StartsWith( "toy_tv_", StringComparison.OrdinalIgnoreCase ) || destructible.StartsWith( "toy_tubetv_", StringComparison.OrdinalIgnoreCase ) ) _screens.TryAdd( model, destructible );
				}
		}
		else if ( type is XAssetType.ClipMapSp or XAssetType.ClipMapMp )
		{
			foreach ( var ent in ZoneReader.ReadDynEnts( zone, address ) )
				if ( ent.Breaks ) _breakables.TryAdd( ent.Model, ent );
		}
	}

	internal Dictionary<string, DestructibleType> Destructibles => _destructibles ??= ZoneReader.ReadDestructibleTypes( _destructibleScript );

	/// <summary>
	/// Levels also place things already broken (dead screens, burst fuse boxes, crushed filing cabinets) as plain scenery that
	/// shows what a destructible breaks into. Here those are whole, and break, unless this is on.
	/// </summary>
	[ConVar( "mw2.brokenprops", ConVarFlags.Saved, Help = "Leave the props that Modern Warfare 2's levels place already broken as they are (counts from the next time a level is loaded)" )]
	public static bool KeepBroken { get; set; }

	/// <summary>The destructible each broken model is what is left of, and the model that is whole.</summary>
	volatile Dictionary<string, (string Type, string Model)> _mended;

	/// <summary>
	/// What a model of something broken was: the destructible that shows it once it has been hit, and what that looks like
	/// before. Only the smaller things are mended; a burnt out car is part of how a level plays. A destructible may also go on to a
	/// model with nothing wrong with it, such as a bin that has lost its lid, which the model's name tells.
	/// </summary>
	internal (string Type, string Model)? GetMended( string model )
	{
		if ( KeepBroken || string.IsNullOrEmpty( model ) ) return null;
		if ( _mended is not { } mended )
		{
			mended = new( StringComparer.OrdinalIgnoreCase );
			foreach ( var type in Destructibles.Values.OrderBy( t => t.Name, StringComparer.OrdinalIgnoreCase ) )
			{
				if ( !type.Name.StartsWith( "toy_", StringComparison.OrdinalIgnoreCase ) || !_destructibleModels.TryGetValue( type.Name, out var whole ) || !Has( XAssetType.XModel, whole ) ) continue;
				foreach ( var state in type.Parts[0].Skip( 1 ) )
					if ( state.Model is { Length: > 0 } broken && !broken.Equals( whole, StringComparison.OrdinalIgnoreCase )
						&& System.Text.RegularExpressions.Regex.IsMatch( broken, @"_(d|des|dest|destroyed|dam|dmg|broken)(_\d+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase ) )
						mended.TryAdd( broken, (type.Name, whole) );
			}
			_mended = mended;
		}
		return mended.TryGetValue( model, out var found ) ? found : null;
	}

	/// <summary>
	/// The destructible a whole television is. The game's scenery never breaks, but a television that is scenery looks just
	/// like the ones beside it that do, so here both do.
	/// </summary>
	internal string GetScreen( string model ) => model is not null && _screens.TryGetValue( model, out var type ) && GetDestructible( type ) is not null ? type : null;

	/// <summary>A destructible by the name a level gives it.</summary>
	internal DestructibleType GetDestructible( string name ) => name is not null && Destructibles.TryGetValue( name, out var type ) ? type : null;

	internal DynEntData GetBreakable( string model ) => model is not null && _breakables.TryGetValue( model, out var data ) ? data : null;

	internal PhysPresetData GetPreset( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		return _presets.GetOrAdd( name, n => Find( XAssetType.PhysPreset, n, out var zone, out var address ) ? ZoneReader.ReadPhysPreset( zone, address ) : null );
	}

	internal Model LoadModel( string name )
	{
		if ( !Has( XAssetType.XModel, name ) ) return null;
		var model = Model.Load( ResourcePath( ModelPath( name ), ".vmdl" ) );
		return model is { IsError: false } ? model : null;
	}

	internal ModelShape GetShape( string model )
	{
		if ( string.IsNullOrEmpty( model ) ) return null;
		return _shapes.GetOrAdd( model, name =>
		{
			var shape = new ModelShape();
			if ( !Find( XAssetType.XModel, name, out var zone, out var address ) ) return shape;
			var data = ZoneReader.ReadModel( zone, address );
			foreach ( var bone in data.Bones )
			{
				if ( string.IsNullOrEmpty( bone.Name ) ) continue;
				shape.Bones[bone.Name] = new Transform( ModelBuild.ToVector( bone.Position ), ModelBuild.ToRotation( bone.Rotation ) );
				if ( bone.Parent >= 0 && bone.Parent < data.Bones.Count ) shape.Parents[bone.Name] = data.Bones[bone.Parent].Name;
			}
			shape.Preset = ZoneReader.ModelPresetName( zone, address );

			foreach ( var (contents, surface, triangles, bone) in ZoneReader.ReadModelCollision( zone, address ) )
			{
				if ( Contents.Kind( contents ) is CollisionKind.None or CollisionKind.PlayerClip ) continue;
				var boneName = bone >= 0 && bone < data.Bones.Count ? data.Bones[bone].Name ?? "" : "";
				var hit = shape.Zones.FirstOrDefault( z => z.Bone.Equals( boneName, StringComparison.OrdinalIgnoreCase ) );
				if ( hit is null ) shape.Zones.Add( hit = new HitZone { Bone = boneName, Surface = ModelBuild.SurfaceName( surface ) } );
				hit.Triangles.AddRange( ModelBuild.Points( triangles ) );
			}
			foreach ( var hit in shape.Zones ) hit.Bounds = BBox.FromPoints( hit.Triangles );
			return shape;
		} );
	}

	/// <summary>Plays one of a sound alias's sounds at a place.</summary>
	internal SoundHandle PlaySound( string alias, Vector3 position )
	{
		if ( Application.IsDedicatedServer || PickSound( alias ) is not { } file ) return null;
		var handle = Sound.PlayFile( file );
		if ( handle is not null ) handle.Position = position;
		return handle;
	}

	/// <summary>
	/// What can be spawned to be destroyed: the destructibles of the game's script that some level places, its fuel barrels,
	/// and the breakable things levels leave about.
	/// </summary>
	void MountProps( MountContext context )
	{
		var props = new List<(string Name, PropLoader Loader)>();
		foreach ( var type in Destructibles.Values.OrderBy( t => t.Name, StringComparer.OrdinalIgnoreCase ) )
			if ( _destructibleModels.TryGetValue( type.Name, out var model ) && Has( XAssetType.XModel, model ) )
				props.Add( (type.Name, new PropLoader( PropKind.Vehicle, type.Name, model )) );
		foreach ( var model in BarrelModels )
			if ( Has( XAssetType.XModel, model ) && Has( XAssetType.XModel, "com_barrel_piece" ) ) props.Add( (model, new PropLoader( PropKind.Barrel, model, model )) );
		foreach ( var model in _breakables.Keys.OrderBy( m => m, StringComparer.OrdinalIgnoreCase ) )
			if ( Has( XAssetType.XModel, model ) ) props.Add( (model, new PropLoader( PropKind.Breakable, model, model )) );

		foreach ( var (name, loader) in props )
		{
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, PropPath( name ), loader );
		}
	}

	/// <summary>A readable name for a model or script name: "vehicle_80s_sedan1_green" is "80s Sedan1 Green".</summary>
	internal static string PropTitle( string name )
	{
		foreach ( var prefix in (string[])["vehicle_", "toy_", "com_", "me_"] )
			if ( name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) { name = name[prefix.Length..]; break; }
		return string.Join( ' ', name.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Select( w => char.ToUpperInvariant( w[0] ) + w[1..] ) );
	}
}

public enum PropKind { Vehicle, Barrel, Television, Breakable }

/// <summary>Something that can be destroyed, as a thing to spawn.</summary>
sealed class PropLoader( PropKind kind, string name, string model ) : ResourceLoader<Mw2Mount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var modelPath = Host.ResourcePath( Host.ModelPath( model ), ".vmdl" );
		// the model is not loaded here: the spawn menu loads every one of these to list it, and their models are spread over
		// most of the game's levels, each of which takes a good part of a second to open
		if ( !Host.Has( XAssetType.XModel, model ) ) return null;
		var title = Mw2Mount.PropTitle( name );

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( "removable" );
			Mw2Props.Build( root, kind, name, model, movable: true );
		}
		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}

/// <summary>Puts together the things that break, for a level that places them and for the spawn menu alike.</summary>
static class Mw2Props
{
	/// <summary>
	/// Gives an object what it needs to be one of the things that break. What a level places stays where it is, as in the
	/// game; what is spawned can be moved about.
	/// </summary>
	public static void Build( GameObject root, PropKind kind, string name, string model, bool movable )
	{
		if ( kind == PropKind.Vehicle )
		{
			var vehicle = root.AddComponent<Mw2Destructible>();
			vehicle.TypeName = name;
			vehicle.ModelName = model;
			vehicle.Movable = movable;
			if ( movable ) root.AddComponent<Rigidbody>().MassOverride = name.StartsWith( "vehicle_", StringComparison.OrdinalIgnoreCase ) ? 1200 : 60;
			return;
		}

		var prop = root.AddComponent<Mw2Breakable>();
		prop.Kind = kind;
		prop.ModelName = model;
		prop.Movable = movable;
		if ( movable || kind == PropKind.Breakable ) root.AddComponent<Rigidbody>().StartAsleep = !movable;
	}
}
