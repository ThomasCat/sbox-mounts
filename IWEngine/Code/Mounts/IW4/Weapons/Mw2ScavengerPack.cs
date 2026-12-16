namespace IWEngine.IW4;

/// <summary>
/// The bag multiplayer's scavengers find: it fills every weapon carried by whoever walks into it, each by what the game's
/// own script gives for it (_weapons.gsc, handleScavengerBagPickup). Only this game's weapons take from it: for someone
/// with none, or whose are all full, it stays where it is until that changes.
/// </summary>
[Title( "Modern Warfare 2 Scavenger Pack" ), Category( "Modern Warfare 2" ), Icon( "backpack" )]
public sealed class Mw2ScavengerPack : Component, Component.ICollisionListener, Component.ITriggerListener
{
	// those standing by it, who may yet have something it can fill
	readonly HashSet<GameObject> _near = [];
	TimeUntil _nextLook;

	void ICollisionListener.OnCollisionStart( Collision collision ) => Offer( collision.Other.GameObject?.Root );
	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || !other.IsValid() || other.Root.GetComponent<PlayerController>() is null ) return;
		_near.Add( other.Root );
		Offer( other.Root );
	}
	void ITriggerListener.OnTriggerExit( GameObject other )
	{
		if ( other.IsValid() ) _near.Remove( other.Root );
	}

	protected override void OnUpdate()
	{
		if ( _near.Count == 0 || !_nextLook ) return;
		_nextLook = 0.2f;
		_near.RemoveWhere( n => !n.IsValid() );
		foreach ( var player in _near.ToArray() ) Offer( player );
	}

	void Offer( GameObject player )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !player.IsValid() || player.GetComponent<PlayerController>() is null ) return;
		if ( player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;
		// every one of them has its share, in the hands or not
		if ( inventory.Items.OfType<IWWeapon>().ToList().Count( w => w.Scavenge() ) == 0 ) return;
		Taken( player );
		GameObject.Destroy();
	}

	/// <summary>Only whoever took it sees and hears that they did.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Taken( GameObject player )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || player.GetComponent<PlayerController>() is not { IsProxy: false } || Mw2Mount.Current is not { } mount ) return;
		if ( mount.PickSound( "scavenger_pack_pickup", mount.MultiplayerSoundZone ) is { } file && Sound.PlayFile( file ) is { } handle ) handle.SpacialBlend = 0;
		Mw2ScavengerMark.Show( Scene );
	}
}

/// <summary>The picture that comes up under the cross hair as a pack is taken, and fades (_damagefeedback.gsc).</summary>
[Hide]
public sealed class Mw2ScavengerMark : Component
{
	const float FadeTime = 2.5f;
	TimeSince _shown;

	internal static void Show( Scene scene )
	{
		var mark = scene.GetAllComponents<Mw2ScavengerMark>().FirstOrDefault();
		if ( mark is null )
		{
			var go = scene.CreateObject( true );
			go.Name = "scavenger pack picture";
			go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			mark = go.AddComponent<Mw2ScavengerMark>();
		}
		mark._shown = 0;
	}

	protected override void OnUpdate()
	{
		if ( _shown > FadeTime ) { GameObject.Destroy(); return; }
		if ( !Scene.Camera.IsValid() || Mw2Mount.Current?.MaterialImage( "scavenger_pickup" ) is not { } picture ) return;
		// on a 640 by 480 screen, from its middle
		var screen = Scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480;
		Scene.Camera.Hud.DrawTexture( picture, new Rect( screen.x / 2 - 36 * unit, screen.y / 2 + 32 * unit, 64 * unit, 32 * unit ), Color.White.WithAlpha( 1 - _shown / FadeTime ) );
	}
}

/// <summary>The prefab of the pack.</summary>
sealed class ScavengerPackLoader : ResourceLoader<Mw2Mount>
{
	internal const string ModelName = "weapon_scavenger_grenadebag";
	const string Title = "Scavenger Pack";
	PrefabFile _prefab;

	protected override object Load()
	{
		_prefab = AmmoPickupLoader.Build( Host, Path, Title, ModelName, root => root.AddComponent<Mw2ScavengerPack>() );
		return _prefab;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
