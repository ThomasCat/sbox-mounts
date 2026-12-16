namespace IWEngine;

/// <summary>
/// Ammunition lying in the world: whoever walks into it with room for more takes it for their reserve. One at the limit
/// leaves it where it is.
/// </summary>
[Title( "Call of Duty Ammo" ), Category( "Call of Duty" ), Icon( "workspaces" )]
public sealed class IWAmmoPickup : Component, Component.ICollisionListener, Component.ITriggerListener
{
	/// <summary>The mounted game it comes from.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string GameIdent { get; set; }
	/// <summary>What kind it is, by the name the game's weapons know it by.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string AmmoName { get; set; }
	/// <summary>How many rounds there are.</summary>
	[Property] public int Amount { get; set; } = 30;

	IWGameMount ContentMount => Sandbox.Mounting.Directory.Get( GameIdent ) as IWGameMount;

	void ICollisionListener.OnCollisionStart( Collision collision ) => Offer( collision.Other.GameObject );
	void ITriggerListener.OnTriggerEnter( GameObject other ) => Offer( other );

	void Offer( GameObject to )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !to.IsValid() || to.Root.GetComponent<PlayerController>() is null ) return;
		if ( to.Root.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory || ContentMount is not { } mount ) return;
		if ( GameResource.Load<BaseAmmoResource>( mount.ResourcePath( IWGameMount.AmmoPath( AmmoName ), "" ) ) is not { } ammo ) return;
		if ( inventory.GiveAmmo( ammo, Amount ) <= 0 ) return;
		Taken( WorldPosition );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Taken( Vector3 at )
	{
		if ( Application.IsDedicatedServer || ContentMount?.PickSound( "weap_ammo_pickup" ) is not { } file || Sound.PlayFile( file, ContentMount.Level( "weap_ammo_pickup" ) ) is not { } handle ) return;
		handle.Position = at;
	}
}

/// <summary>A prefab of one kind of ammunition to pick up.</summary>
sealed class AmmoPickupLoader( string title, string ammo, string model, int amount ) : ResourceLoader<IWGameMount>
{
	PrefabFile _prefab;

	protected override object Load() => _prefab = Build( Host, Path, title, model, root =>
	{
		var pickup = root.AddComponent<IWAmmoPickup>();
		(pickup.GameIdent, pickup.AmmoName, pickup.Amount) = (Host.Ident, ammo, amount);
	} );

	/// <summary>Puts together the prefab of something small that is taken by walking into it.</summary>
	internal static PrefabFile Build( IWGameMount host, string path, string title, string model, Action<GameObject> fill )
	{
		var modelPath = host.ResourcePath( host.ModelPath( model ), ".vmdl" );
		var builder = new PrefabBuilder().WithName( path ).WithMetadata( "Title", title ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( "removable" );

			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( modelPath );
			fill( root );

			var bounds = renderer.Model.Bounds;
			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = bounds.Size.ComponentMax( new Vector3( 2 ) );
			hull.Center = bounds.Center;
			// small as these are they would be stepped over, so they are taken from a little way around
			var reach = root.AddComponent<SphereCollider>();
			reach.IsTrigger = true;
			reach.Center = bounds.Center;
			reach.Radius = 16;
			root.AddComponent<Rigidbody>();
		}
		return builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
