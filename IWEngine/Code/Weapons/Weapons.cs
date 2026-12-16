using IWEngine.Formats;
using IWEngine.IW4;
using System.Collections.Concurrent;

namespace IWEngine;

/// <summary>A weapon's definition with what playing it needs: its name, and how long each animation is and what it sounds.</summary>
sealed class WeaponInfo
{
	/// <summary>
	/// Where the hands and gun are with the gun at the hip and at the eye, from the bone the game's aim animation moves. All
	/// but a few, rocket launchers mostly, begin where their other animations have them.
	/// </summary>
	public Transform Hip = global::Transform.Zero, Aimed = global::Transform.Zero;
	public WeaponData Data;
	public string Title;
	/// <summary>Seconds each animation lasts, by role.</summary>
	public Dictionary<string, float> Durations = [];
	/// <summary>Sound aliases an animation plays, with the seconds into it, by role.</summary>
	public Dictionary<string, List<(float Time, string Alias)>> Notes = [];
	/// <summary>Every event of the weapon's animations by its name, with when it comes: the games' scripts listen for some.</summary>
	public Dictionary<string, List<(float Time, string Name)>> Events = [];
}

public abstract partial class IWGameMount
{
	private protected readonly ConcurrentDictionary<string, WeaponData> _weaponData = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, string> _weaponTitles = new( StringComparer.Ordinal );
	readonly ConcurrentDictionary<string, WeaponInfo> _weaponInfo = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What sound aliases play, by the zone they are from: null for whichever has them first.</summary>
	readonly ConcurrentDictionary<(string Zone, string Alias), SoundFile[]> _aliasSounds = new();
	/// <summary>The sound files of the aliases every level of the campaign shares, and of those every multiplayer level does.</summary>
	readonly ConcurrentDictionary<(string Zone, string Alias), List<string>> _sharedSounds = new();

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

	/// <summary>What the game has to throw by hand, by the names of the weapons: the rest of the kind are for its scripts.</summary>
	private protected abstract HashSet<string> Throwables { get; }
	/// <summary>The launchers that are weapons of their own: the rest are what aircraft fire, and those that need something to lock on to.</summary>
	private protected abstract HashSet<string> Launchers { get; }
	/// <summary>Guns only in name: what the game's scripts do damage with, such as a car blowing up.</summary>
	private protected virtual HashSet<string> Stands { get; } = new( StringComparer.OrdinalIgnoreCase ) { "brick_blaster_mp", "artillery_mp", "destructible_car", "location_selector_mp" };

	/// <summary>The grenade launcher or shotgun a rifle has for its other mode, or null. It is never offered by itself.</summary>
	internal WeaponData UnderBarrel( WeaponData w ) =>
		w is { Kind: WeaponKind.Bullet, Inventory: WeaponInventory.Primary } && GetWeaponData( w.AltWeapon ) is { Inventory: WeaponInventory.AltMode, ClipSize: > 0 } alt
			&& (alt.Launched is { Flight.Rocket: false } || alt is { Kind: WeaponKind.Bullet, Class: WeaponClass.Spread }) && Shows( alt ) ? alt : null;

	/// <summary>Whether a localised string is what a weapon is called.</summary>
	private protected virtual bool NamesWeapon( string entry ) => entry.StartsWith( "WEAPON_", StringComparison.Ordinal );
	/// <summary>Whether a weapon that can be used is one to choose, rather than only for a level to give.</summary>
	private protected virtual bool IsOffered( WeaponData w ) => true;

	/// <summary>The hands that hold a weapon.</summary>
	internal virtual string HandsOf( WeaponData w ) => w.HandModel;
	/// <summary>What lies in the world for a weapon, and is seen in the hands of others.</summary>
	internal virtual string HeldModel( WeaponData w ) => w.HeldModel;

	/// <summary>Whether the models and animations it takes to hold and fire a weapon are all there.</summary>
	private protected bool Shows( WeaponData w ) =>
		Has( XAssetType.XModel, w.GunModel ) && Has( XAssetType.XModel, HandsOf( w ) ) && Has( XAssetType.XModel, HeldModel( w ) ) && w.Anims.ContainsKey( "idle" ) && w.Anims.ContainsKey( "fire" );

	/// <summary>
	/// Guns that fire bullets can be used, some launchers, and what is thrown. Of a weapon that the campaign and multiplayer
	/// both have, or that there is in many versions, each game says which are offered.
	/// </summary>
	internal virtual bool IsUsable( WeaponData w )
	{
		if ( w.Thrown is not null ) { if ( !Throwables.Contains( w.Name ?? "" ) || !Has( XAssetType.XModel, w.Thrown.Model ?? HeldModel( w ) ) ) return false; }
		else if ( w.Launched is not null ) { if ( !Launchers.Contains( w.Name ?? "" ) || !Has( XAssetType.XModel, w.Launched.Model ) ) return false; }
		else if ( w.Kind != WeaponKind.Bullet || w.Inventory != WeaponInventory.Primary || w.ClipSize <= 0 ) return false;
		else if ( w.Class is WeaponClass.Turret or WeaponClass.NonPlayer or WeaponClass.Item or WeaponClass.Grenade or WeaponClass.RocketLauncher ) return false;
		if ( string.IsNullOrEmpty( w.Name ) || Stands.Contains( w.Name ) || w.Name.StartsWith( "defaultweapon", StringComparison.OrdinalIgnoreCase ) ) return false;
		return Shows( w );
	}

	/// <summary>What a weapon's rounds are called, which weapons that share rounds have in common.</summary>
	internal virtual string AmmoName( WeaponData w ) => w.AmmoName;

	internal static string AmmoIdent( string name )
	{
		var chars = (name ?? "").ToLowerInvariant().Select( c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '_' ).ToArray();
		var ident = new string( chars ).Trim( '_' );
		while ( ident.Contains( "__" ) ) ident = ident.Replace( "__", "_" );
		return ident.Length > 0 ? ident : "bullets";
	}

	internal static string ViewModelPath( string weapon ) => "viewmodels/" + SafeName( weapon );
	internal virtual string PickupPath( string weapon ) => StreakOf( weapon ) is { } streak ? $"entities/items/{streak.Slug}.prefab" : $"entities/items/weapon_{SafeName( weapon )}.prefab";
	internal static string AmmoPath( string ammo ) => $"ammo/{AmmoIdent( ammo )}.ammo";

	void MountWeapons( MountContext context )
	{
		var ammo = new Dictionary<string, (string Title, int Max)>();
		var kinds = new Dictionary<string, List<WeaponData>>();
		var under = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var w in _weaponData.Values.OrderBy( w => w.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !IsUsable( w ) ) continue;
			context.Add( ResourceType.Model, ViewModelPath( w.Name ), new ViewModelLoader( w.Name ) );
			var pickup = new WeaponPickupLoader( w.Name );
			if ( IsOffered( w ) ) pickup.Tags.Add( "weapon" );
			else pickup.Flags = ResourceFlags.DeveloperOnly;
			context.Add( ResourceType.PrefabFile, PickupPath( w.Name ), pickup );
			if ( MountOwn( context, w ) ) continue;

			AddAmmo( w );
			// what is under a rifle's barrel is seen in the hands, but is not something to pick up
			if ( UnderBarrel( w ) is not { } alt ) continue;
			AddAmmo( alt );
			if ( under.Add( alt.Name ) ) context.Add( ResourceType.Model, ViewModelPath( alt.Name ), new ViewModelLoader( alt.Name ) );
		}

		void AddAmmo( WeaponData w )
		{
			var rounds = AmmoName( w );
			var ident = AmmoIdent( rounds );
			int max = Math.Max( w.MaxAmmo, ammo.TryGetValue( ident, out var known ) ? known.Max : 0 );
			// multiplayer allows a grenade or rocket or two a life; the campaign lets more of the same be carried
			if ( w.Launched is not null ) max = _weaponData.Values.Where( o => o.Launched is not null && SameRounds( w, o ) ).Select( o => o.MaxAmmo ).Append( max ).Max();
			ammo[ident] = (w.Thrown is null ? rounds ?? "Bullets" : WeaponTitle( w ), max);
			if ( w.Thrown is not null ) return;
			if ( !kinds.TryGetValue( ident, out var users ) ) kinds[ident] = users = [];
			users.Add( w );
		}

		foreach ( var (ident, (title, max)) in ammo )
			context.Add( ResourceType.GameResource, $"ammo/{ident}.ammo", new AmmoLoader( title, max ) );
		MountAmmo( context, kinds );
	}

	/// <summary>Mounts what only this game has for a weapon. True for one that takes no ammunition, and is done with.</summary>
	bool MountOwn( MountContext context, WeaponData w )
	{
		if ( StreakOf( w.Name ) is not { } streak ) return false;
		// it is called in as often as wanted: there is nothing to run out of
		context.Add( ResourceType.Model, StreakCardLoader.PathOf( streak ), new StreakCardLoader( streak ) { Flags = ResourceFlags.DeveloperOnly } );
		return true;
	}

	/// <summary>The killstreak of this game that a weapon calls in.</summary>
	internal StreakInfo StreakOf( string weapon ) => Streaks.Of( weapon ) is { } streak && streak.Game == Ident ? streak : null;
	/// <summary>
	/// A killstreak's picture above the weapon, and a camera between the two looking up at it, which is where the spawn menu
	/// takes its picture of the weapon from.
	/// </summary>
	internal void DressPickup( GameObject root, string weapon, BBox bounds )
	{
		if ( StreakOf( weapon ) is not { } streak ) return;
		const float distance = 18;
		var card = new GameObject( root, true, "picture" );
		card.LocalPosition = bounds.Center.WithZ( bounds.Maxs.z + distance + 1 );
		card.AddComponent<ModelRenderer>().Model = Model.Load( ResourcePath( StreakCardLoader.PathOf( streak ), ".vmdl" ) );
		card.AddComponent<Mw2StreakCard>();

		var eye = new GameObject( root, true, "picture camera" );
		eye.LocalPosition = bounds.Center.WithZ( bounds.Maxs.z + 1 );
		eye.LocalRotation = Rotation.LookAt( Vector3.Up, Vector3.Forward );
		eye.AddComponent<ThumbnailCamera>().FieldOfView = 2 * MathF.Atan( StreakCardLoader.Size / 2 / distance ).RadianToDegree();
		eye.AddComponent<Mw2StreakCard>();
	}
	/// <summary>Whether a launcher fires what another does.</summary>
	private protected virtual bool SameRounds( WeaponData w, WeaponData other ) => AmmoIdent( AmmoName( other ) ) == AmmoIdent( AmmoName( w ) );
	/// <summary>Mounts the ammunition there is to pick up, given the guns that take each kind.</summary>
	private protected abstract void MountAmmo( MountContext context, Dictionary<string, List<WeaponData>> kinds );

	/// <summary>Told of each event of the animations of the gun in the hands, for what the game's scripts do at them.</summary>
	internal virtual void Noted( IWWeaponView view, string note ) { }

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
				if ( anim.Notifies.Count() > 0 ) info.Events[role] = anim.Notifies.Select( n => (n.Item2 * duration, n.Item1) ).OrderBy( n => n.Item1 ).ToList();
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
	private protected virtual string WeaponTitle( WeaponData data ) => StreakOf( data.Name )?.Title ?? (
		data.DisplayName is not null && _weaponTitles.TryGetValue( data.DisplayName, out var title ) && !string.IsNullOrWhiteSpace( title ) ? title : data.Name.Replace( '_', ' ' ).ToUpperInvariant());

	/// <summary>
	/// The zone a weapon's sounds are from. The campaign and multiplayer have aliases of the same name that can differ, such
	/// as the shot of Modern Warfare 2's Intervention.
	/// </summary>
	internal string SoundZone( string weapon ) => weapon?.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) == true ? MultiplayerSoundZone : CampaignZone;

	/// <summary>One of the sounds of a sound alias, or null if it has none that can be played. A zone's own come first if one is given.</summary>
	internal SoundFile PickSound( string alias, string from = null )
	{
		if ( string.IsNullOrEmpty( alias ) ) return null;
		var files = _aliasSounds.GetOrAdd( (from, alias.ToLowerInvariant()), key =>
		{
			if ( from is null || !_sharedSounds.TryGetValue( key, out var paths ) )
			{
				if ( !Find( XAssetType.Sound, alias, out var zone, out var address ) ) return [];
				paths = zone.ReadSoundAlias( address );
			}
			var list = new List<SoundFile>();
			foreach ( var file in paths )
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

	/// <summary>The picture a flat material shows, such as a scope's overlay.</summary>
	internal Texture MaterialImage( string name )
	{
		var material = name is null ? null : GetMaterialData( name );
		return material?.ColorMap is { Length: > 0 } image ? LoadImage( image ) : null;
	}

	/// <summary>The image a weapon is shown as in menus.</summary>
	internal virtual Texture WeaponIcon( WeaponData data )
	{
		var material = GetMaterialData( StreakOf( data.Name )?.Icon ?? data.HudIcon ?? data.KillIcon );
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
		var modelPath = Host.ResourcePath( Host.ModelPath( Host.HeldModel( info.Data ) ), ".vmdl" );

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
			Host.DressPickup( root, weaponName, bounds );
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
