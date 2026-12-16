using IWEngine.Formats;

namespace IWEngine.IW4;

// Which of Modern Warfare 2's weapons are offered, and what they and their ammunition are called.
public sealed partial class Mw2Mount
{
	/// <summary>What multiplayer's guns can have fitted, as it stands in their names.</summary>
	static readonly HashSet<string> Attachments = new( StringComparer.OrdinalIgnoreCase )
		{ "acog", "reflex", "silencer", "grip", "gl", "shotgun", "eotech", "xmags", "tactical", "thermal", "heartbeat", "fmj", "rof", "akimbo" };
	/// <summary>Those that are not offered: they make no difference here, or need what is not there (heat, the heartbeat screen, a second gun).</summary>
	static readonly HashSet<string> AttachmentsLeftOut = new( StringComparer.OrdinalIgnoreCase ) { "thermal", "heartbeat", "fmj", "rof", "akimbo" };

	/// <summary>The guns only the campaign has. The rest of its weapons are multiplayer's over again, in other paint or for a scene.</summary>
	static readonly HashSet<string> CampaignGuns = new( StringComparer.OrdinalIgnoreCase )
		{ "colt45", "dragunov", "m14ebr", "m14_scoped", "m40a3", "m60e4", "remington700", "saw", "saw_reflex", "saw_acog", "skorpion", "winchester1200", "uzi_sd", "tavor_mars", "fn2000_scope", "aug_scope" };

	/// <summary>
	/// Multiplayer's throwing knife is thrown as a grenade is but works as nothing else here does, and its other weapons of
	/// the kind are for calling things in and for its objectives.
	/// </summary>
	private protected override HashSet<string> Throwables { get; } = new( StringComparer.OrdinalIgnoreCase )
	{
		"frag_grenade_mp", "semtex_mp", "smoke_grenade_mp", "flash_grenade_mp", "concussion_grenade_mp", "c4_mp", "claymore_mp", Mw2Insertion.Weapon,
	};

	/// <summary>The Stinger and the Javelin fire at nothing they have not locked on to, and the rest are what aircraft fire.</summary>
	private protected override HashSet<string> Launchers { get; } = new( StringComparer.OrdinalIgnoreCase ) { "rpg_mp", "at4_mp", "m79_mp" };

	/// <summary>
	/// The game has a weapon for every pair of attachments a gun can have, over a thousand in all; a gun is offered by itself
	/// and with each one. The campaign's are offered where multiplayer has none.
	/// </summary>
	internal override bool IsUsable( WeaponData w )
	{
		if ( Streaks.Of( w.Name ) is { } streak )
			return Has( XAssetType.XModel, w.GunModel ) && Has( XAssetType.XModel, w.HandModel ) && Has( XAssetType.XModel, HeldModel( w ) )
				&& Has( XAssetType.Material, streak.Icon ) && w.Anims.ContainsKey( "idle" );
		if ( !base.IsUsable( w ) ) return false;
		if ( !w.Name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ) return CampaignGuns.Contains( w.Name );
		var fitted = w.Name.Split( '_' ).Where( Attachments.Contains ).ToList();
		return fitted.Count == 0 || fitted.Count == 1 && !AttachmentsLeftOut.Contains( fitted[0] );
	}

	/// <summary>
	/// Multiplayer's guns leave the name of their rounds empty, each having its own, whatever is fitted to it: those are
	/// called after the gun. What is under a barrel has its own as well.
	/// </summary>
	internal override string AmmoName( WeaponData w )
	{
		if ( !string.IsNullOrWhiteSpace( w.AmmoName ) ) return w.AmmoName;
		if ( w.Inventory == WeaponInventory.AltMode ) return WeaponTitle( w );
		var gun = string.Join( '_', w.Name.Split( '_' ).Where( part => !Attachments.Contains( part ) ) );
		return WeaponTitle( GetWeaponData( gun ) ?? w );
	}

	private protected override bool SameRounds( WeaponData w, WeaponData other ) =>
		w.Name.Equals( other.Name + "_mp", StringComparison.OrdinalIgnoreCase )
		|| w.Inventory == WeaponInventory.AltMode && other.Inventory == WeaponInventory.AltMode && other.DisplayName == w.DisplayName;

	private protected override string WeaponTitle( WeaponData data ) => Streaks.Of( data.Name )?.Title ?? base.WeaponTitle( data );

	internal override Texture WeaponIcon( WeaponData data ) => Streaks.Of( data.Name ) is { } streak ? MaterialImage( streak.Icon ) : base.WeaponIcon( data );

	internal override string PickupPath( string weapon ) => Streaks.Of( weapon ) is { } streak ? $"entities/items/{streak.Slug}.prefab" : base.PickupPath( weapon );

	/// <summary>
	/// The game has nothing for the button most killstreaks are called in with, which to its holder is C4's, so that is what
	/// others see. The tactical insertion has only the flare its script sets down.
	/// </summary>
	internal override string HeldModel( WeaponData w )
	{
		if ( Mw2Insertion.Weapon.Equals( w.Name, StringComparison.OrdinalIgnoreCase ) ) return Mw2Insertion.ModelName;
		if ( Streaks.Of( w.Name ) is not { } streak || !string.IsNullOrEmpty( w.WorldModel ) ) return w.HeldModel;
		return streak.Use == StreakUse.Marker ? w.Thrown?.Model : "weapon_c4";
	}

	/// <summary>A killstreak is called in as often as wanted: there is nothing to run out of.</summary>
	private protected override bool MountOwn( MountContext context, WeaponData w )
	{
		if ( Streaks.Of( w.Name ) is not { } streak ) return false;
		context.Add( ResourceType.Model, StreakCardLoader.PathOf( streak ), new StreakCardLoader( streak ) { Flags = ResourceFlags.DeveloperOnly } );
		return true;
	}

	/// <summary>One thing to pick up for every gun: what it holds depends on who takes it.</summary>
	private protected override void MountAmmo( MountContext context, Dictionary<string, List<WeaponData>> kinds )
	{
		if ( !Has( XAssetType.XModel, ScavengerPackLoader.ModelName ) ) return;
		var pack = new ScavengerPackLoader();
		pack.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, "entities/items/scavenger_pack.prefab", pack );
	}

	/// <summary>
	/// A killstreak's picture above the weapon, and a camera between the two looking up at it, which is where the spawn menu
	/// takes its picture of the weapon from.
	/// </summary>
	internal override void DressPickup( GameObject root, string weapon, BBox bounds )
	{
		if ( Streaks.Of( weapon ) is not { } streak ) return;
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
}
