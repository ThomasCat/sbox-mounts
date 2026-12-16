namespace NS2;

public enum WeaponKind
{
	Rifle, Pistol, Axe, Shotgun, Hmg, Flamethrower, Welder, GrenadeLauncher, Cluster, Pulse, Gas, Mine
}

public sealed partial class MarineWeapon : BaseCombatWeapon
{
	[Property] public WeaponKind Kind { get; set; }
	[Property] public SoundEvent ReloadSound { get; set; }
	[Property] public SoundEvent LoopSound { get; set; }
	[Property] public float MeleeDamage { get; set; }
	[Property] public float WeldRate { get; set; }
	internal bool Throwable => Kind is WeaponKind.Cluster or WeaponKind.Pulse or WeaponKind.Gas;

	const float Scale = MapLoader.Scale;
	TimeSince? pinPulled;
	TimeUntil nextUse;
	SoundHandle reload;

	internal static SoundEvent SoundFor( string cue ) => cue is null ? null :
		GameResource.Load<SoundEvent>( $"mount://ns2/sounds/marine/{cue}.sound" );

	protected override void OnEnabled()
	{
		base.OnEnabled();
		UpdatePickup();
	}

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		UpdatePickup();
	}

	void UpdatePickup()
	{
		if ( GetComponent<ModelRenderer>( true ) is { } renderer )
			renderer.Enabled = !IsHeld;
	}

	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !player.IsValid() ) return base.OnDrop();

		var eye = player.EyeTransform;
		var velocity = player.Velocity + eye.Forward * 200 + Vector3.Up * 100;
		if ( !base.OnDrop() ) return false;

		WorldPosition = eye.Position;
		WorldRotation = Rotation.FromYaw( eye.Rotation.Yaw() );
		if ( GetComponent<Rigidbody>( true ) is { } body ) body.Velocity = velocity;
		return true;
	}

	public override void PrimaryAttack()
	{
		if ( Throwable )
		{
			pinPulled = 0;
			GameObject.PlaySound( SoundFor( "grenades/pin" ) );
		}
		else if ( Kind == WeaponKind.Axe )
		{
			primary = true;
		}
		else if ( Kind is WeaponKind.Mine or WeaponKind.Welder or WeaponKind.Flamethrower or WeaponKind.GrenadeLauncher )
			UseEquipment( AimRay.Forward );
		else
			base.PrimaryAttack();
	}

	protected override void Think()
	{
		if ( Input.Released( "attack1" ) ) StopLoop();
		if ( pinPulled is not { } held || held < PrimaryDelay ) return;
		if ( Input.Pressed( "attack2" ) )
		{
			pinPulled = null;
			bashing = 0.2f;
		}
		else if ( !Input.Down( "attack1" ) )
		{
			pinPulled = null;
			UseEquipment( AimRay.Forward );
		}
	}

	public override bool CanPrimaryAttack() => !pinPulled.HasValue && base.CanPrimaryAttack();

	public override bool CanSecondaryAttack() => Kind == WeaponKind.Rifle && NextPrimaryFire <= 0 && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		SetNextFire( SecondaryDelay );
		ShootBullet( 1.1f * Scale, 7, MeleeDamage, 1400, ["melee"] );
		Bash();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Bash()
	{
		if ( Application.IsDedicatedServer ) return;
		GameObject.PlaySound( SoundFor( "rifle/alt_swing" ) );
		bashing = 0.6f;
	}

	protected override bool OnValidateShotClaim( in ShotClaim claim )
	{
		if ( !IsActive || claim.Pellets.Length > Ballistics.Pellets ) return false;
		var bash = Kind == WeaponKind.Rifle && claim.Damage == MeleeDamage && claim.Force == 1400;
		float range = (bash ? 1.1f * Scale : Ballistics.Range) + Scale;
		foreach ( var pellet in claim.Pellets )
			if ( (pellet.Origin - pellet.Position).LengthSquared > range * range ) return false;
		if ( bash ) return true;
		return Kind is WeaponKind.Axe or WeaponKind.Rifle or WeaponKind.Pistol or WeaponKind.Shotgun or WeaponKind.Hmg
			&& claim.Damage == Ballistics.Damage && claim.Force == (Kind == WeaponKind.Axe ? 1200 : Ballistics.Force);
	}

	// Only the aim is supplied by the owner. Placement, ammo and persistent objects belong to the host.
	[Rpc.Host( NetFlags.OwnerOnly )]
	void UseEquipment( Vector3 direction )
	{
		if ( !IsActive || IsReloading || nextUse > 0 || !Attacker.IsValid() || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		var aim = new Ray( AimRay.Position, direction.Normal );
		switch ( Kind )
		{
			case WeaponKind.Welder:
			case WeaponKind.Flamethrower:
				if ( !TakePrimaryAmmo() ) return;
				var weld = Kind == WeaponKind.Welder;
				var hit = BulletTrace( aim, Ballistics.Range, weld ? 3 : 12 ).Run();
				if ( weld && hit.GameObject?.GetComponentInParent<IDamageable>() is { Health: > 0, MaxArmour: > 0 } target
					&& hit.GameObject.GetComponentInParent<AlienNpc>() is null )
					target.Armour = System.Math.Min( target.MaxArmour, target.Armour + WeldRate * PrimaryDelay );
				else
					ShootBullet( hit, Ballistics.Damage, 0, ["fire"], false );
				break;
			case WeaponKind.Mine:
				var surface = Scene.Trace.Ray( aim, 2 * Scale ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
				if ( !surface.Hit || surface.StartedSolid || surface.GameObject.GetComponentInParent<IDamageable>() is not null || !TakePrimaryAmmo() ) return;
				Ordnance.Place( this, surface );
				break;
			case WeaponKind.GrenadeLauncher:
			case WeaponKind.Cluster:
			case WeaponKind.Pulse:
			case WeaponKind.Gas:
				if ( !TakePrimaryAmmo() ) return;
				Ordnance.Launch( this, aim );
				break;
			default:
				return;
		}
		nextUse = PrimaryDelay;
		EquipmentEffects();
		if ( Throwable || Kind == WeaponKind.Mine ) _ = RemoveSpent( Inventory );
	}

	async Task RemoveSpent( BaseInventoryComponent inventory )
	{
		// Holstering disables the component while the throw animation finishes.
		await GameTask.DelaySeconds( 0.5f );
		if ( !this.IsValid() || !inventory.IsValid() || Inventory != inventory || HasPrimaryAmmo() ) return;
		if ( IsActive ) inventory.Remove( this );
		else GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void EquipmentEffects() => OnShootEffects( default );

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer || shot.NoEvents ) return;
		if ( Kind != WeaponKind.Axe && !Throwable && view.IsValid() ) primary = true;
		if ( LoopSound is not null && Active && IsActive ) StartLoop();
	}

	void OnAxeTag( string tag )
	{
		if ( tag == "swipe_sound" ) ShootEffects();
		if ( tag != "hit" ) return;

		float pitch = AimRay.Forward.z;
		var hit = ShootBullet( Ballistics.Range + 0.8f * pitch * pitch * Scale, 7, Ballistics.Damage, 1200, ["melee"] );
		if ( hit.Hit )
			ShootEffects( new ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface, NoEvents: true ) );
	}

	protected override void OnUpdate()
	{
		UpdateLoop();
		base.OnUpdate();
		UpdateGraph();
	}

	protected override void OnDisabled()
	{
		StopLoop( playEnd: false );
		reload?.Stop();
		base.OnDisabled();
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		StopLoop();
		if ( !Application.IsDedicatedServer && ReloadSound is not null )
			reload = GameObject.PlaySound( ReloadSound );
	}

	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		if ( !Application.IsDedicatedServer )
			GameObject.PlaySound( SoundFor( Kind == WeaponKind.Shotgun ? "shotgun/load_shell" : "grenade_launcher/reload" ) );
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( !Application.IsDedicatedServer && IncrementalReloading )
			GameObject.PlaySound( SoundFor( Kind == WeaponKind.Shotgun ? "shotgun/end_reload" : "grenade_launcher/reload_end" ) );
	}

	protected override void OnReloadCancelled()
	{
		base.OnReloadCancelled();
		reload?.Stop();
	}

	protected override void OnHolstered()
	{
		pinPulled = null;
		primary = false;
		bashing = 0;
		StopLoop( playEnd: false );
		reload?.Stop();
		base.OnHolstered();
	}
}
