using IWEngine.Formats;
using System.Collections.Concurrent;

namespace IWEngine;

/// <summary>A weapon's definition with what playing it needs: its name, and how long each animation is and what it sounds.</summary>
sealed class WeaponInfo
{
	/// <summary>
	/// Where the hands and gun are with the gun at the hip and at the eye, from the bone the game's aim animation moves. All
	/// but the rocket launchers begin where their other animations have them.
	/// </summary>
	public Transform Hip = global::Transform.Zero, Aimed = global::Transform.Zero;
	public WeaponData Data;
	public string Title;
	/// <summary>Seconds each animation lasts, by role.</summary>
	public Dictionary<string, float> Durations = [];
	/// <summary>Sound aliases an animation plays, with the seconds into it, by role.</summary>
	public Dictionary<string, List<(float Time, string Alias)>> Notes = [];
}

public abstract partial class IWGameMount
{
	readonly ConcurrentDictionary<string, WeaponData> _weaponData = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, string> _weaponTitles = new( StringComparer.Ordinal );
	readonly ConcurrentDictionary<string, WeaponInfo> _weaponInfo = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, SoundFile[]> _aliasSounds = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The animations a view model is given, by their role in the weapon's definition.</summary>
	internal static readonly string[] ViewAnims =
	[
		"idle", "idle_empty", "fire", "fire_last", "rechamber", "reload", "reload_empty", "reload_start", "reload_end",
		"raise", "raise_first", "drop", "sprint_in", "sprint_loop", "sprint_out", "melee", "melee_charge", "quick_raise", "quick_drop",
		"ads_up", "ads_down", "ads_fire", "ads_fire_last", "ads_rechamber", "nvg_on", "nvg_off",
		"hold_fire", "detonate", "alt_raise", "alt_drop",
	];

	/// <summary>
	/// The name an animation of a launcher's has with no rocket in it. Those it is fired and reloaded with have their own
	/// moments for the rocket to go and come back, and the idle for an empty one has none.
	/// </summary>
	internal static string EmptyRole( string role ) => role is "fire" or "fire_last" or "ads_fire" or "ads_fire_last" or "reload" or "reload_empty" or "idle_empty" ? null : role + "_norocket";

	/// <summary>
	/// What the multiplayer game has to throw by hand. Its other weapons of the kind are for calling things in and for its
	/// objectives.
	/// </summary>
	static readonly HashSet<string> Thrown = new( StringComparer.OrdinalIgnoreCase )
	{
		"frag_grenade_mp", "smoke_grenade_mp", "flash_grenade_mp", "concussion_grenade_mp", "c4_mp", "claymore_mp",
	};

	/// <summary>
	/// Guns only in name: what the multiplayer game's scripts do damage with, such as a car blowing up, and the map an
	/// airstrike is called in on.
	/// </summary>
	static readonly HashSet<string> Stands = new( StringComparer.OrdinalIgnoreCase ) { "brick_blaster_mp", "artillery_mp", "destructible_car", "location_selector_mp" };

	/// <summary>
	/// The launchers that are weapons of their own. The rest of the kind are what aircraft fire, guided ones that need
	/// something to lock on to, and copies for moments of the campaign.
	/// </summary>
	static readonly HashSet<string> RocketLaunchers = new( StringComparer.OrdinalIgnoreCase ) { "rpg_mp", "at4" };

	/// <summary>The grenade launcher a rifle has for its other mode, or null. It is never offered by itself.</summary>
	internal WeaponData LauncherOf( WeaponData w ) =>
		w is { Kind: WeaponKind.Bullet } && GetWeaponData( w.AltWeapon ) is { Launched.Flight.Rocket: false, Inventory: WeaponInventory.AltMode, ClipSize: > 0 } alt && Shows( alt ) ? alt : null;

	/// <summary>
	/// The hands that hold a weapon. The campaign's weapons leave theirs to the level; its launcher gets the ones the
	/// multiplayer game's weapons have.
	/// </summary>
	internal static string HandsOf( WeaponData w ) => w.HandModel ?? (RocketLaunchers.Contains( w.Name ?? "" ) ? "viewmodel_base_viewhands" : null);

	/// <summary>Whether the models and animations it takes to hold and fire a weapon are all there.</summary>
	bool Shows( WeaponData w ) =>
		Has( XAssetType.XModel, w.GunModel ) && Has( XAssetType.XModel, HandsOf( w ) ) && Has( XAssetType.XModel, w.WorldModel ) && w.Anims.ContainsKey( "idle" ) && w.Anims.ContainsKey( "fire" );

	/// <summary>
	/// Guns that fire bullets can be used, two launchers of rockets, and what is thrown. Where the single player and multiplayer games both have a weapon, the
	/// multiplayer one is offered.
	/// </summary>
	bool IsUsable( WeaponData w )
	{
		if ( w.Thrown is not null ) { if ( !Thrown.Contains( w.Name ?? "" ) || !Has( XAssetType.XModel, w.Thrown.Model ) ) return false; }
		else if ( w.Launched is not null ) { if ( !RocketLaunchers.Contains( w.Name ?? "" ) || !Has( XAssetType.XModel, w.Launched.Model ) ) return false; }
		else if ( w.Kind != WeaponKind.Bullet || w.Inventory != WeaponInventory.Primary || w.ClipSize <= 0 ) return false;
		else if ( w.Class is WeaponClass.Turret or WeaponClass.NonPlayer or WeaponClass.Item or WeaponClass.Grenade or WeaponClass.RocketLauncher ) return false;
		if ( string.IsNullOrEmpty( w.Name ) || Stands.Contains( w.Name ) || w.Name.StartsWith( "defaultweapon", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( !Shows( w ) ) return false;
		return w.Name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) || !_weaponData.ContainsKey( w.Name + "_mp" );
	}

	internal static string AmmoIdent( string name )
	{
		var chars = (name ?? "").ToLowerInvariant().Select( c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '_' ).ToArray();
		var ident = new string( chars ).Trim( '_' );
		while ( ident.Contains( "__" ) ) ident = ident.Replace( "__", "_" );
		return ident.Length > 0 ? ident : "bullets";
	}

	internal static string ViewModelPath( string weapon ) => "viewmodels/" + SafeName( weapon );
	internal static string PickupPath( string weapon ) => $"entities/items/weapon_{SafeName( weapon )}.prefab";
	internal static string AmmoPath( string ammo ) => $"ammo/{AmmoIdent( ammo )}.ammo";

	void MountWeapons( MountContext context )
	{
		var ammo = new Dictionary<string, (string Title, int Max)>();
		var kinds = new Dictionary<string, List<WeaponData>>();
		var launchers = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var w in _weaponData.Values.OrderBy( w => w.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !IsUsable( w ) ) continue;
			context.Add( ResourceType.Model, ViewModelPath( w.Name ), new ViewModelLoader( w.Name ) );
			var pickup = new WeaponPickupLoader( w.Name );
			pickup.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, PickupPath( w.Name ), pickup );
			AddAmmo( w );

			// a rifle's launcher is seen in the hands, but is not something to pick up
			if ( LauncherOf( w ) is not { } launcher ) continue;
			AddAmmo( launcher );
			if ( launchers.Add( launcher.Name ) ) context.Add( ResourceType.Model, ViewModelPath( launcher.Name ), new ViewModelLoader( launcher.Name ) );
		}

		void AddAmmo( WeaponData w )
		{
			var ident = AmmoIdent( w.AmmoName );
			int max = Math.Max( w.MaxAmmo, ammo.TryGetValue( ident, out var known ) ? known.Max : 0 );
			// the multiplayer game allows two grenades or rockets a life, with no way to get more; the campaign lets more be carried
			if ( w.Launched is not null ) max = Math.Max( max, _weaponData.Values.Where( o => o.Launched is not null && AmmoIdent( o.AmmoName ) == ident ).Max( o => o.MaxAmmo ) );
			if ( w.Thrown is null ) { if ( !kinds.TryGetValue( ident, out var users ) ) kinds[ident] = users = []; users.Add( w ); }
			ammo[ident] = (w.Thrown is null ? w.AmmoName ?? "Bullets" : WeaponTitle( w ), max);
		}
		foreach ( var (ident, (title, max)) in ammo )
			context.Add( ResourceType.GameResource, $"ammo/{ident}.ammo", new AmmoLoader( title, max ) );

		foreach ( var (ident, users) in kinds )
		{
			if ( AmmoModel( users ) is not { } model ) continue;
			int clip = users.Max( w => w.ClipSize );
			var pickup = new AmmoPickupLoader( AmmoTitle( users ), users[0].AmmoName, model, users[0].Launched is null ? clip * 2 : 2 );
			pickup.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/ammo_{ident}.prefab", pickup );
		}
	}

	/// <summary>What ammunition lies about as: the grenade or rocket itself, or a box of bullets.</summary>
	string AmmoModel( List<WeaponData> users ) =>
		((string[])[users[0].Launched?.Model, users[0].Launched is null ? "bc_ammo_box_762" : null, users.Select( w => w.ClipModel ).FirstOrDefault( m => m is not null ), "weapon_ak47_clip"])
			.FirstOrDefault( m => m is not null && Has( XAssetType.XModel, m ) );

	/// <summary>What to call ammunition: the guns that take it, since the game's own names for it are calibres.</summary>
	string AmmoTitle( List<WeaponData> users )
	{
		if ( users[0].Launched is { } launched )
			return launched.Flight is { Rocket: true } ? WeaponTitle( users[0] ) + " Rockets"
				: users[0].AmmoName.Equals( "vog-25", StringComparison.OrdinalIgnoreCase ) ? "Launcher Grenades (AK-47)" : $"Launcher Grenades ({users[0].AmmoName.ToUpperInvariant()})";
		// a gun's variants are named after it with what they have on them after
		var guns = users.Select( w => WeaponTitle( w ).Split( " (" )[0] ).OrderBy( t => t.Length ).DistinctBy( t => t.Split( ' ' )[0] ).ToList();
		return string.Join( ", ", guns ) + " Ammo";
	}

	internal WeaponData GetWeaponData( string name ) => name is not null && _weaponData.TryGetValue( name, out var data ) ? data : null;

	internal WeaponInfo GetWeaponInfo( string name )
	{
		if ( GetWeaponData( name ) is not { } data ) return null;
		return _weaponInfo.GetOrAdd( name, _ =>
		{
			var info = new WeaponInfo { Data = data, Title = WeaponTitle( data ) };
			// Raising the sights moves one bone, which carries the hands and the gun. The game plays this all the time, stopped at
			// its first frame while the gun is at the hip. An RPG's moves the torso, which its idle says nothing of, so it is
			// what holds the RPG at the hip as well.
			if ( WeaponAnim( data, "ads_up" ) is { } up )
			{
				static AnimTrack Of( AnimData anim, string bone ) => anim?.Tracks.FirstOrDefault( t => t.Bone.Equals( bone, StringComparison.OrdinalIgnoreCase ) );
				if ( (Of( up, "tag_ads" ) ?? (Of( WeaponAnim( data, "idle" ), "tag_torso" ) is null ? Of( up, "tag_torso" ) : null)) is { } track )
				{
					info.Hip = PoseAt( track, 0 );
					info.Aimed = PoseAt( track, up.FrameCount );
				}
			}

			foreach ( var role in ViewAnims )
			{
				if ( WeaponAnim( data, role ) is not { } anim ) continue;
				float duration = AnimDuration( data, role, anim );
				info.Durations[role] = duration;

				// animation events play the sounds the weapon maps them to
				var notes = new List<(float, string)>();
				foreach ( var (note, time) in anim.Notifies )
					if ( data.NoteSounds.TryGetValue( note, out var alias ) ) notes.Add( (time * duration, alias) );
				if ( notes.Count > 0 ) info.Notes[role] = notes.OrderBy( n => n.Item1 ).ToList();
			}
			return info;
		} );
	}

	static Transform PoseAt( AnimTrack track, float frame )
	{
		Span<float> q = stackalloc float[4];
		Span<float> t = stackalloc float[3];
		return new Transform( AnimData.Translation( track, frame, t ) ? new Vector3( t[0], t[1], t[2] ) : default,
			AnimData.Rotation( track, frame, q ) ? new Rotation( q[0], q[1], q[2], q[3] ) : Rotation.Identity );
	}

	/// <summary>How long an animation of a weapon's lasts, in seconds: the time the weapon gives it, or else its own.</summary>
	internal static float AnimDuration( WeaponData data, string role, AnimData anim ) =>
		data.AnimTimes.TryGetValue( role, out float time ) ? time : Math.Max( 1, anim.FrameCount ) / (anim.FrameRate > 0 ? anim.FrameRate : 30);

	/// <summary>The game names weapons by a key into its localised strings.</summary>
	string WeaponTitle( WeaponData data )
	{
		if ( data.DisplayName is not null && _weaponTitles.TryGetValue( data.DisplayName, out var title ) && !string.IsNullOrWhiteSpace( title ) )
		{
			// variants share their gun's name
			var name = data.Name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ? data.Name[..^3] : data.Name;
			foreach ( var (suffix, label) in new[] { ("_acog", "ACOG"), ("_reflex", "Red Dot"), ("_silencer", "Silenced"), ("_grip", "Grip"), ("_gl", "Grenade Launcher") } )
				if ( name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) && !title.Contains( label, StringComparison.OrdinalIgnoreCase ) ) return $"{title} ({label})";
			return title;
		}
		return data.Name.Replace( '_', ' ' ).ToUpperInvariant();
	}

	/// <summary>One of the sounds of a sound alias, or null if it has none that can be played.</summary>
	internal SoundFile PickSound( string alias )
	{
		if ( string.IsNullOrEmpty( alias ) ) return null;
		var files = _aliasSounds.GetOrAdd( alias, _ =>
		{
			if ( !Find( XAssetType.Sound, alias, out var zone, out var address ) ) return [];
			var list = new List<SoundFile>();
			foreach ( var file in zone.ReadSoundAlias( address ) )
			{
				var path = file.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) ? file : "sound/" + file;
				path = ResourcePath( SafeName( PathUtil.StripExtension( path ) ), ".vsnd" );
				if ( GetByPath( path ) is null ) continue;
				if ( SoundFile.Load( path ) is { IsValid: true } sound ) list.Add( sound );
			}
			return list.ToArray();
		} );
		return files.Length == 0 ? null : files[Game.Random.Int( 0, files.Length - 1 )];
	}

	/// <summary>The image a weapon is shown as in menus.</summary>
	/// <summary>The picture a flat material shows, such as a scope's overlay.</summary>
	internal Texture MaterialImage( string name )
	{
		var material = name is null ? null : GetMaterialData( name );
		return material?.ColorMap is { Length: > 0 } image ? LoadImage( image ) : null;
	}

	internal Texture WeaponIcon( WeaponData data )
	{
		var material = GetMaterialData( data.HudIcon ?? data.KillIcon );
		return material?.ColorMap is { Length: > 0 } image ? LoadImage( image ) : null;
	}
}

sealed class AmmoLoader( string title, int maxReserve ) : ResourceLoader<IWGameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = Math.Max( 1, maxReserve ) };
}

/// <summary>A weapon lying in the world, to be picked up.</summary>
sealed class WeaponPickupLoader( string weaponName ) : ResourceLoader<IWGameMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var info = Host.GetWeaponInfo( weaponName );
		if ( info is null ) return null;
		var modelPath = Host.ResourcePath( Host.ModelPath( info.Data.WorldModel ), ".vmdl" );

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", info.Title ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, info.Title );
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( "removable" );
			root.Tags.Add( "nocollide_props" );

			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( modelPath );
			root.AddComponent<IWWeapon>().Setup( Host, info );

			var bounds = renderer.Model.Bounds;
			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = bounds.Size.ComponentMax( new Vector3( 2 ) );
			hull.Center = bounds.Center;
			root.AddComponent<Rigidbody>();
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
