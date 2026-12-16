namespace IWEngine.IW4;

/// <summary>
/// A tactical insertion that has been set down (the game's monitorTIUse and what follows from it): a flare that burns
/// green to whoever set it and red to everyone else, and is where they next come back to life. Whoever set it can pick it
/// up again, and anyone else can smash it or shoot it out.
/// </summary>
[Title( "Modern Warfare 2 Tactical Insertion" ), Hide]
public sealed class Mw2Insertion : Mw2Streak, Component.IDamageable
{
	internal const string Weapon = "flare_mp", ModelName = "mil_emergency_flare_mp";

	/// <summary>It goes out once it has taken more than this.</summary>
	const float Toughness = 20;
	/// <summary>How long the burnt out flare is left lying there.</summary>
	const float LieTime = 2.5f;
	/// <summary>A crate this close to where its owner would stand has crushed it.</summary>
	const float CrateNear = 64;
	/// <summary>How near whoever uses it has to be, and how close to straight at it they have to look.</summary>
	const float UseReach = 128, UseAim = 0.8f;
	/// <summary>Everyone comes back with a new one, once the inventory has been given its other weapons.</summary>
	const float GiveAfter = 0.5f;

	/// <summary>Whoever set it, by their connection: the body they had is gone by the time it is needed.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Setter { get; set; }
	/// <summary>The body they had when they set it.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Body { get; set; }
	/// <summary>Where they come back, and facing which way.</summary>
	[Sync( SyncFlags.FromHost )] public Vector3 Stand { get; set; }
	[Sync( SyncFlags.FromHost )] public float Yaw { get; set; }
	/// <summary>Whether it has gone out and only lies there, and whether its owner has come back at it.</summary>
	[Sync( SyncFlags.FromHost )] public bool Burnt { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Used { get; set; }

	bool Lit => !Burnt && !Used;
	bool IsSetter => Setter != Guid.Empty && Connection.Local?.Id == Setter;

	float _taken;
	TimeUntil _over;
	IWFx.Instance _flame;
	SoundHandle _burning;
	ModelRenderer _shown;
	Texture _badge;
	bool _arrived, _asked;
	int _settling;
	TimeSince _blocked = 100;

	/// <summary>Sets one down where somebody last stood, in place of any they have out. On the host.</summary>
	internal static void Set( Scene scene, GameObject setter, Vector3 stand, float yaw )
	{
		var owner = setter.Network.Owner?.Id ?? Connection.Local.Id;
		foreach ( var old in scene.GetAllComponents<Mw2Insertion>().Where( i => i.Setter == owner && i.Lit ).ToList() ) old.GoOut();
		if ( Hurts( scene, stand ) ) return;

		var ground = Hull( scene, setter, stand + Vector3.Up * 16, stand + Vector3.Down * 2048 );
		// under a low roof there is no room to start from so far up
		if ( ground.StartedSolid ) ground = Hull( scene, setter, stand + Vector3.Up, stand + Vector3.Down * 2048 );
		var go = scene.CreateObject( true );
		go.Name = "Tactical Insertion";
		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( "removable" );
		go.WorldPosition = ground.EndPosition + Vector3.Up;
		go.WorldRotation = Rotation.FromYaw( yaw );
		var flare = go.AddComponent<Mw2Insertion>();
		(flare.Caller, flare.Setter, flare.Body, flare.Stand, flare.Yaw) = (setter, owner, setter.Id, stand, yaw);
		go.NetworkSpawn();
	}

	static SceneTraceResult Hull( Scene scene, GameObject who, Vector3 from, Vector3 to ) =>
		scene.Trace.Box( new BBox( new Vector3( -15, -15, 0 ), new Vector3( 15, 15, 70 ) ), from, to )
			.WithoutTags( "trigger", "bulletclip", "debris", IWMapCollision.ModelTag, IWGrenade.ThrownTag ).IgnoreGameObjectHierarchy( who ).Run();

	/// <summary>Whether somebody stands on firm ground with room to come back there.</summary>
	internal static bool CanStand( PlayerController player ) =>
		player.IsOnGround && !Hull( player.Scene, player.GameObject, player.WorldPosition + Vector3.Up, player.WorldPosition + Vector3.Up * 2 ).StartedSolid;

	/// <summary>The game has none set down inside what hurts whoever is in it.</summary>
	static bool Hurts( Scene scene, Vector3 stand ) =>
		scene.FindInPhysics( new Sphere( stand + Vector3.Up * 36, 16 ) ).Any( go => go.Components.GetAll().Any( c => c.GetType().Name == "TriggerHurt" ) );

	protected override void OnStart()
	{
		if ( Mount?.LoadModel( ModelName ) is not { } model ) return;
		_shown = AddComponent<ModelRenderer>();
		_shown.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		_shown.Model = model;
		_shown.LodOverride = 0;

		// it can be shot, and is in nobody's way
		IWMapCollision.Ensure( Scene );
		if ( !IsProxy ) Tags.Add( IWMapCollision.ModelTag );
		var box = AddComponent<BoxCollider>();
		box.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		box.Center = model.Bounds.Center;
		box.Scale = model.Bounds.Size;
	}

	protected override void OnDestroy() => PutOut();

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer )
		{
			Burn();
			ComeBack();
			if ( Lit && Mw2RideView.Local is null && Mw2TargetMap.Local is null )
			{
				if ( IsSetter ) DrawBadge();
				Offer();
			}
			if ( _blocked < LieTime ) DrawBlocked();
		}
		if ( !Networking.IsHost ) return;
		if ( Lit )
		{
			// it goes with whoever set it
			if ( Connection.Find( Setter ) is null && Connection.Local.Id != Setter ) GoOut();
			return;
		}
		if ( !_over ) return;
		if ( Used ) GiveNew();
		GameObject.Destroy();
	}

	// before anything is drawn from where the level would have had them
	protected override void OnPreRender() => ComeBack();

	// ---- what is seen and heard of it --------------------------------------------------------

	void Burn()
	{
		if ( _shown.IsValid() ) _shown.Enabled = !Used;
		if ( !Lit ) { PutOut(); return; }
		if ( _flame is not null || !_shown.IsValid() ) return;
		var tag = Mount?.GetShape( ModelName )?.Bones.TryGetValue( "tag_fire_fx", out var bone ) == true ? bone : global::Transform.Zero;
		_flame = IWFx.Play( Scene, Mw2Mount.Current, IsSetter ? "misc/flare_ambient_green" : "misc/flare_ambient", WorldTransform.ToWorld( tag ) );
		_burning ??= Mount?.PlayAt( "emt_road_flare_burn", SoundZone, WorldPosition );
	}

	void PutOut()
	{
		_flame?.Stop();
		_burning?.Stop( 0.1f );
		_flame = null;
		_burning = null;
	}

	/// <summary>Whose side a player is on in a level, by its badge and the voice that speaks for it. The game's own choice without a level to go by is the US Army.</summary>
	(string Badge, string Voice) Side => Mw2MapInfo.Of( Scene )?.Map?.ToLowerInvariant() switch
	{
		"mp_checkpoint" or "mp_subbase" => ("faction_128_seals", "NS_"),
		"mp_abandon" or "mp_compact" or "mp_crash" or "mp_overgrown" or "mp_storm" or "mp_afghan" or "mp_boneyard" or "mp_brecourt" or "mp_derail" or "mp_estate"
			or "mp_favela" or "mp_quarry" or "mp_rundown" or "mp_underpass" => ("faction_128_taskforce141", "UK_"),
		_ => ("faction_128_rangers", "US_"),
	};

	/// <summary>Their side's badge over it, ten units across, which whoever set it sees through walls.</summary>
	void DrawBadge()
	{
		const float size = 10, up = 20;
		if ( !Scene.Camera.IsValid() || (_badge ??= Mount?.LoadImage( Side.Badge )) is not { } badge ) return;
		var at = WorldPosition + Vector3.Up * up;
		var screen = Scene.Camera.ScreenRect.Size;
		var middle = Scene.Camera.PointToScreenPixels( at, out bool behind );
		float ahead = (at - Scene.Camera.WorldPosition).Dot( Scene.Camera.WorldRotation.Forward );
		if ( behind || ahead < 8 ) return;
		float wide = size * screen.x / 2 / (MathF.Tan( Scene.Camera.FieldOfView.DegreeToRadian() / 2 ) * ahead);
		Scene.Camera.Hud.DrawTexture( badge, new Rect( middle.x - wide / 2, middle.y - wide / 2, wide, wide ), Color.White.WithAlpha( 0.8f ) );
	}

	void DrawBlocked()
	{
		if ( !Scene.Camera.IsValid() ) return;
		var screen = Scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480f;
		var color = Color.White.WithAlpha( Math.Clamp( (LieTime - _blocked) * 2, 0, 1 ) );
		Mw2Text.Draw( Scene.Camera.Hud, Mw2Text.Say( "SPLASHES_DESTROYED_INSERTION", "Blocked your TI!" ), new Vector2( screen.x / 2, 115 * unit ), 18 * unit, color, 0.5f );
	}

	// ---- coming back at it -------------------------------------------------------------------

	/// <summary>
	/// The game's spawnPlayer: whoever set it stands where they last stood when they did, facing the same way. Each player's
	/// own machine moves them, so theirs sees to it as soon as they have a new body.
	/// </summary>
	void ComeBack()
	{
		if ( !IsSetter || Body == Guid.Empty || Application.IsDedicatedServer ) return;
		if ( !_arrived && (!Lit || _asked) ) return;
		if ( _arrived && _settling <= 0 ) return;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy && p.Active && p.Network.Owner?.Id == Setter && p.GameObject.Id != Body );
		if ( !player.IsValid() ) return;

		if ( !_arrived )
		{
			_asked = true;
			if ( Scene.GetAllComponents<Mw2Crate>().Any( c => c.WorldPosition.Distance( Stand ) <= CrateNear ) )
			{
				HostCrushed();
				return;
			}
			_arrived = true;
			_settling = 4;
			HostArrived();
		}
		// a new body takes a moment to find its feet, and would look the way the level had it
		_settling--;
		player.WorldPosition = Stand + Vector3.Up;
		player.EyeAngles = new Angles( 0, Yaw, 0 );
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		player.GameObject.Transform.ClearInterpolation();
	}

	[Rpc.Host]
	void HostArrived()
	{
		if ( !Lit || Rpc.Caller.Id != Setter ) return;
		Used = true;
		_over = GiveAfter;
		HearArrival();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HearArrival()
	{
		if ( IsSetter ) PlayInHead( "tactical_spawn" );
		else Mount?.PlayAt( "tactical_spawn", SoundZone, Stand );
	}

	[Rpc.Host]
	void HostCrushed()
	{
		if ( !Lit || Rpc.Caller.Id != Setter ) return;
		GoOut();
		TellBlocked( false );
	}

	/// <summary>In the game it is part of what its owner chose to carry, so each life has one.</summary>
	void GiveNew()
	{
		if ( PlayerOf( Setter ) is { } player ) Give( player );
	}

	PlayerController PlayerOf( Guid connection ) => Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.Network.Owner?.Id == connection );

	static void Give( PlayerController player )
	{
		if ( Mount is not { } mount || player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return;
		var carried = inventory.Items.OfType<IWWeapon>().FirstOrDefault( w => Weapon.Equals( w.WeaponName, StringComparison.OrdinalIgnoreCase ) );
		if ( !carried.IsValid() ) inventory.Pickup( mount.ResourcePath( mount.PickupPath( Weapon ), "" ) );
		else if ( carried.PrimaryAmmoType is { } ammo && inventory.GetAmmo( ammo ) < 1 ) inventory.GiveAmmo( ammo, 1 );
	}

	// ---- putting it out ----------------------------------------------------------------------

	void GoOut()
	{
		if ( !Lit ) return;
		Burnt = true;
		_over = LieTime;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !Lit ) return;
		_taken += damage.Damage;
		if ( _taken <= Toughness ) return;
		GoOut();
		var by = damage.Attacker.IsValid() ? damage.Attacker.GetComponentInParent<PlayerController>() : null;
		if ( damage.Attacker.IsValid() && by?.Network.Owner?.Id != Setter ) TellBlocked( true );
	}

	/// <summary>Lets whoever set it know that they will not be coming back there.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void TellBlocked( bool spoken )
	{
		if ( !IsSetter || Application.IsDedicatedServer ) return;
		_blocked = 0;
		if ( spoken ) PlayInHead( Side.Voice + "1mc_ti_blocked" );
	}

	/// <summary>What the player at this machine can do with it from close by: pick up their own, or smash another's.</summary>
	void Offer()
	{
		if ( StreakWorld.LocalPlayer( Scene ) is not { } player || player.Hovered.IsValid() ) return;
		var eye = player.EyeTransform;
		var to = WorldPosition - eye.Position;
		if ( to.Length > UseReach || to.Normal.Dot( eye.Rotation.Forward ) < UseAim ) return;
		if ( !StreakWorld.Clear( Scene, eye.Position, WorldPosition + Vector3.Up * 2, GameObject ) ) return;
		Mw2Text.Hint( Scene, IsSetter
			? Mw2Text.Say( "MP_PICKUP_TI", "Press ^3&&1^7 to pick up Tactical Insertion", Mw2Text.Key( "use" ) )
			: Mw2Text.Say( "MP_DESTROY_TI", "Press ^3&&1^7 to smash Tactical Insertion", Mw2Text.Key( "use" ) ) );
		if ( Input.Pressed( "use" ) ) HostUse();
	}

	[Rpc.Host]
	void HostUse()
	{
		if ( !Lit || PlayerOf( Rpc.Caller.Id ) is not { } player || player.WorldPosition.Distance( WorldPosition ) > UseReach * 2 ) return;
		GoOut();
		if ( Rpc.Caller.Id != Setter )
		{
			TellBlocked( true );
			return;
		}
		Hear( "chemlight_pu", player.WorldPosition );
		Give( player );
	}
}
