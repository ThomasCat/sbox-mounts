using IW4.Formats;
using System.Collections.Concurrent;

namespace IW4;

/// <summary>A weapon's definition with what playing it needs: its name, and how long each animation is and what it sounds.</summary>
sealed class WeaponInfo
{
	/// <summary>Where raising the gun to the eye moves the hands and gun, from the bone the game's aim animation moves.</summary>
	public Vector3 AimPosition;
	public Rotation AimRotation = Rotation.Identity;
	public WeaponData Data;
	public string Title;
	/// <summary>Seconds each animation lasts, by role.</summary>
	public Dictionary<string, float> Durations = [];
	/// <summary>Sound aliases an animation plays, with the seconds into it, by role.</summary>
	public Dictionary<string, List<(float Time, string Alias)>> Notes = [];
}

public sealed partial class Mw2Mount
{
	readonly ConcurrentDictionary<string, WeaponData> _weaponData = new( StringComparer.OrdinalIgnoreCase );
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
		"hold_fire", "detonate",
	];

	/// <summary>What multiplayer's guns can have fitted, as it stands in their names.</summary>
	static readonly HashSet<string> Attachments = new( StringComparer.OrdinalIgnoreCase )
		{ "acog", "reflex", "silencer", "grip", "gl", "shotgun", "eotech", "xmags", "tactical", "thermal", "heartbeat", "fmj", "rof", "akimbo" };
	/// <summary>Those that are not offered: they make no difference here, or need what is not there (heat, the heartbeat screen, a second gun).</summary>
	static readonly HashSet<string> AttachmentsLeftOut = new( StringComparer.OrdinalIgnoreCase ) { "thermal", "heartbeat", "fmj", "rof", "akimbo" };

	/// <summary>The guns only the campaign has. The rest of its weapons are multiplayer's over again, in other paint or for a scene.</summary>
	static readonly HashSet<string> CampaignGuns = new( StringComparer.OrdinalIgnoreCase )
		{ "colt45", "dragunov", "m14ebr", "m14_scoped", "m40a3", "m60e4", "remington700", "saw", "saw_reflex", "saw_acog", "skorpion", "winchester1200", "uzi_sd", "tavor_mars", "fn2000_scope", "aug_scope" };

	/// <summary>
	/// What the multiplayer game has to throw by hand. Its throwing knife is thrown as a grenade is but works as nothing else
	/// here does, and its other weapons of the kind are for calling things in and for its objectives.
	/// </summary>
	static readonly HashSet<string> Thrown = new( StringComparer.OrdinalIgnoreCase )
	{
		"frag_grenade_mp", "semtex_mp", "smoke_grenade_mp", "flash_grenade_mp", "concussion_grenade_mp", "c4_mp", "claymore_mp", Mw2Insertion.Weapon,
	};

	/// <summary>
	/// Guns only in name: what the multiplayer game's scripts do damage with, such as a car blowing up, and the map an
	/// airstrike is called in on.
	/// </summary>
	static readonly HashSet<string> Stands = new( StringComparer.OrdinalIgnoreCase ) { "brick_blaster_mp", "artillery_mp", "destructible_car", "location_selector_mp" };

	/// <summary>
	/// Guns that fire bullets can be used, and what is thrown: multiplayer's, and the guns only the campaign has. The game has a
	/// weapon for every pair of attachments a gun can have, over a thousand in all; a gun is offered by itself and with each one.
	/// </summary>
	bool IsUsable( WeaponData w )
	{
		if ( Streaks.Of( w.Name ) is { } streak )
			return Has( XAssetType.XModel, w.GunModel ) && Has( XAssetType.XModel, w.HandModel ) && Has( XAssetType.XModel, HeldModel( w ) )
				&& Has( XAssetType.Material, streak.Icon ) && w.Anims.ContainsKey( "idle" );
		if ( w.Thrown is not null ) { if ( !Thrown.Contains( w.Name ?? "" ) || !Has( XAssetType.XModel, w.Thrown.Model ?? HeldModel( w ) ) ) return false; }
		else if ( w.Kind != WeaponKind.Bullet || w.Inventory != WeaponInventory.Primary || w.ClipSize <= 0 ) return false;
		else if ( w.Class is WeaponClass.Turret or WeaponClass.NonPlayer or WeaponClass.Item or WeaponClass.Grenade or WeaponClass.RocketLauncher ) return false;
		if ( string.IsNullOrEmpty( w.Name ) || Stands.Contains( w.Name ) || w.Name.StartsWith( "defaultweapon", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( !Has( XAssetType.XModel, w.GunModel ) || !Has( XAssetType.XModel, w.HandModel ) || !Has( XAssetType.XModel, HeldModel( w ) ) ) return false;
		if ( !w.Anims.ContainsKey( "idle" ) || !w.Anims.ContainsKey( "fire" ) ) return false;
		if ( !w.Name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ) return CampaignGuns.Contains( w.Name );
		var fitted = w.Name.Split( '_' ).Where( Attachments.Contains ).ToList();
		return fitted.Count == 0 || fitted.Count == 1 && !AttachmentsLeftOut.Contains( fitted[0] );
	}

	/// <summary>
	/// What a gun's rounds are called, which guns that share rounds have in common. Multiplayer's leave it empty, each gun
	/// having its own, whatever is fitted to it: those are called after the gun.
	/// </summary>
	internal string AmmoName( WeaponData w )
	{
		if ( !string.IsNullOrWhiteSpace( w.AmmoName ) ) return w.AmmoName;
		var gun = string.Join( '_', w.Name.Split( '_' ).Where( part => !Attachments.Contains( part ) ) );
		return WeaponTitle( GetWeaponData( gun ) ?? w );
	}

	internal static string AmmoIdent( string name )
	{
		var chars = (name ?? "").ToLowerInvariant().Select( c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '_' ).ToArray();
		var ident = new string( chars ).Trim( '_' );
		while ( ident.Contains( "__" ) ) ident = ident.Replace( "__", "_" );
		return ident.Length > 0 ? ident : "bullets";
	}

	internal static string ViewModelPath( string weapon ) => "viewmodels/" + SafeName( weapon );
	internal static string PickupPath( string weapon ) => Streaks.Of( weapon ) is { } streak ? $"entities/items/{streak.Slug}.prefab" : $"entities/items/weapon_{SafeName( weapon )}.prefab";

	/// <summary>
	/// What lies in the world for a weapon, and is seen in the hands of others. The game has nothing for the button most
	/// killstreaks are called in with, which to its holder is C4's, so that is what others see. The tactical insertion has only
	/// the flare its script sets down.
	/// </summary>
	internal static string HeldModel( WeaponData w )
	{
		if ( Mw2Insertion.Weapon.Equals( w.Name, StringComparison.OrdinalIgnoreCase ) ) return Mw2Insertion.ModelName;
		if ( Streaks.Of( w.Name ) is not { } streak || !string.IsNullOrEmpty( w.WorldModel ) ) return w.HeldModel;
		return streak.Use == StreakUse.Marker ? w.Thrown?.Model : "weapon_c4";
	}
	internal static string AmmoPath( string ammo ) => $"ammo/{AmmoIdent( ammo )}.ammo";

	void MountWeapons( MountContext context )
	{
		var ammo = new Dictionary<string, (string Title, int Max)>();
		foreach ( var w in _weaponData.Values.OrderBy( w => w.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !IsUsable( w ) ) continue;
			context.Add( ResourceType.Model, ViewModelPath( w.Name ), new ViewModelLoader( w.Name ) );
			var pickup = new WeaponPickupLoader( w.Name );
			pickup.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, PickupPath( w.Name ), pickup );
			if ( Streaks.Of( w.Name ) is { } streak )
			{
				// called in as often as wanted: there is nothing to run out of
				context.Add( ResourceType.Model, StreakCardLoader.PathOf( streak ), new StreakCardLoader( streak ) { Flags = ResourceFlags.DeveloperOnly } );
				continue;
			}

			var rounds = AmmoName( w );
			var ident = AmmoIdent( rounds );
			int max = Math.Max( w.MaxAmmo, ammo.TryGetValue( ident, out var known ) ? known.Max : 0 );
			ammo[ident] = (rounds, max);
		}
		foreach ( var (ident, (title, max)) in ammo )
			context.Add( ResourceType.GameResource, $"ammo/{ident}.ammo", new AmmoLoader( title, max ) );
	}

	internal WeaponData GetWeaponData( string name ) => name is not null && _weaponData.TryGetValue( name, out var data ) ? data : null;

	internal WeaponInfo GetWeaponInfo( string name )
	{
		if ( GetWeaponData( name ) is not { } data ) return null;
		return _weaponInfo.GetOrAdd( name, _ =>
		{
			var info = new WeaponInfo { Data = data, Title = WeaponTitle( data ) };
			// raising the sights moves one bone, which carries the hands and the gun; where it ends is the aimed pose
			if ( WeaponAnim( data, "ads_up" ) is { } up )
			{
				if ( up.Tracks.FirstOrDefault( t => t.Bone.Equals( "tag_ads", StringComparison.OrdinalIgnoreCase ) ) is { } track )
				{
					Span<float> q = stackalloc float[4];
					Span<float> t = stackalloc float[3];
					if ( AnimData.Translation( track, up.FrameCount, t ) ) info.AimPosition = new Vector3( t[0], t[1], t[2] );
					if ( AnimData.Rotation( track, up.FrameCount, q ) ) info.AimRotation = new Rotation( q[0], q[1], q[2], q[3] );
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

	/// <summary>
	/// How long a weapon's animation lasts. The game speeds up or slows down most of them to fit the time the weapon gives
	/// for what they show, so that a shell is in by the time the next one is due.
	/// </summary>
	internal static float AnimDuration( WeaponData data, string role, AnimData anim ) =>
		data.AnimTimes.TryGetValue( role, out float time ) ? time : Math.Max( 1, anim.FrameCount ) / (anim.FrameRate > 0 ? anim.FrameRate : 30);

	/// <summary>The game names weapons by a key into its localised strings.</summary>
	string WeaponTitle( WeaponData data )
	{
		if ( Streaks.Of( data.Name ) is { } streak ) return streak.Title;
		if ( data.DisplayName is not null && _weaponTitles.TryGetValue( data.DisplayName, out var title ) && !string.IsNullOrWhiteSpace( title ) )
			return title;
		return data.Name.Replace( '_', ' ' ).ToUpperInvariant();
	}

	/// <summary>
	/// The zone a weapon's sounds are from. The campaign and multiplayer have aliases of the same name that differ, such as
	/// the Intervention's shot.
	/// </summary>
	internal static string SoundZone( string weapon ) => weapon?.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) == true ? MultiplayerSoundZone : CampaignZone;

	/// <summary>One of the sounds of a sound alias, or null if it has none that can be played. A zone's own come first if one is given.</summary>
	internal SoundFile PickSound( string alias, string from = null )
	{
		if ( string.IsNullOrEmpty( alias ) ) return null;
		var files = _aliasSounds.GetOrAdd( (from, alias.ToLowerInvariant()), key =>
		{
			if ( from is null || !_sharedSounds.TryGetValue( key, out var paths ) )
			{
				if ( !Find( XAssetType.Sound, alias, out var zone, out var address ) ) return [];
				paths = ZoneReader.ReadSoundAlias( zone, address );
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
	internal Texture WeaponIcon( WeaponData data )
	{
		if ( Streaks.Of( data.Name ) is { } streak ) return MaterialImage( streak.Icon );
		var material = GetMaterialData( data.HudIcon ?? data.KillIcon );
		return material?.ColorMap is { Length: > 0 } image ? LoadImage( image ) : null;
	}
}

sealed class AmmoLoader( string title, int maxReserve ) : ResourceLoader<Mw2Mount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = Math.Max( 1, maxReserve ) };
}

/// <summary>A weapon lying in the world, to be picked up.</summary>
sealed class WeaponPickupLoader( string weaponName ) : ResourceLoader<Mw2Mount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var info = Host.GetWeaponInfo( weaponName );
		if ( info is null ) return null;
		var modelPath = Host.ResourcePath( Host.ModelPath( Mw2Mount.HeldModel( info.Data ) ), ".vmdl" );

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
			root.AddComponent<Mw2Weapon>().Setup( Host, info );

			var bounds = renderer.Model.Bounds;
			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = bounds.Size.ComponentMax( new Vector3( 2 ) );
			hull.Center = bounds.Center;
			root.AddComponent<Rigidbody>();
			if ( Streaks.Of( weaponName ) is { } streak ) AddCard( root, streak, bounds );
		}
		return _prefab = builder.Create();
	}

	/// <summary>
	/// The killstreak's picture above the weapon, and a camera between the two looking up at it, which is where the spawn
	/// menu takes its picture of the weapon from.
	/// </summary>
	void AddCard( GameObject root, StreakInfo streak, BBox bounds )
	{
		const float distance = 18;
		var card = new GameObject( root, true, "picture" );
		card.LocalPosition = bounds.Center.WithZ( bounds.Maxs.z + distance + 1 );
		card.AddComponent<ModelRenderer>().Model = Model.Load( Host.ResourcePath( StreakCardLoader.PathOf( streak ), ".vmdl" ) );
		card.AddComponent<Mw2StreakCard>();

		var eye = new GameObject( root, true, "picture camera" );
		eye.LocalPosition = bounds.Center.WithZ( bounds.Maxs.z + 1 );
		eye.LocalRotation = Rotation.LookAt( Vector3.Up, Vector3.Forward );
		eye.AddComponent<ThumbnailCamera>().FieldOfView = 2 * MathF.Atan( StreakCardLoader.Size / 2 / distance ).RadianToDegree();
		eye.AddComponent<Mw2StreakCard>();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
