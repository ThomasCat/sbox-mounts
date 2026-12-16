using IWEngine.Formats;

namespace IWEngine;

/// <summary>A gun from the game: its settings come from the weapon's definition, read when its pickup is made.</summary>
[Hide]
[Alias( "IW3.Cod4Weapon", "Cod4Weapon" )]
public sealed partial class IWWeapon : BaseCombatWeapon
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	internal IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	/// <summary>The weapon's name in the game, such as ak47_mp.</summary>
	[Property] public string WeaponName { get; set; }
	[Property] public float ReloadFullTime { get; set; }
	[Property] public float ReloadEmptyTime { get; set; }

	WeaponInfo _info;
	/// <summary>The weapon as it is now: itself, or what it is in its other mode.</summary>
	internal WeaponInfo Info => AltMode && AltInfo is { } alt ? alt : MainInfo;
	internal bool Segmented => IncrementalReloading;

	internal void Setup( IWGameMount mount, WeaponInfo info )
	{
		var w = info.Data;
		_info = info;
		GameIdent = mount.Ident;
		WeaponName = w.Name;
		DisplayName = info.Title;
		DisplayIcon = mount.WeaponIcon( w );
		(PreferredSlot, HoldType) = w.Class switch
		{
			WeaponClass.Pistol => (1, WeaponHolds.PistolTwoHanded),
			WeaponClass.Smg => (2, WeaponHolds.Smg),
			WeaponClass.Spread => (3, WeaponHolds.Shotgun),
			WeaponClass.MachineGun => (4, WeaponHolds.Rifle),
			WeaponClass.RocketLauncher => (5, WeaponHolds.Shoulder),
			WeaponClass.Grenade when w.Launched is not null => (5, WeaponHolds.Shotgun),
			WeaponClass.Grenade => (5, w.IsGrenade ? WeaponHolds.Throwable : WeaponHolds.Item),
			_ => (3, WeaponHolds.Rifle),
		};

		if ( Streak is not null ) { SetupStreak( w ); return; }

		UsesAmmo = UsesClips = w.FlameTable is null;
		StartingAmmo = Reserve( w );
		Fit( info );
	}

	void Fit( WeaponInfo info )
	{
		var (w, mount) = (info.Data, ContentMount);
		ClipMaxSize = w.ClipSize;
		PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( mount.ResourcePath( IWGameMount.AmmoPath( mount.AmmoName( w ) ), "" ) );

		if ( w.Thrown is not null ) { SetupThrown( w ); return; }

		// a bolt or pump is worked between shots
		PrimaryDelay = Math.Max( 0.05f, w.FireTime );
		if ( w.BoltAction ) PrimaryDelay += info.Durations.GetValueOrDefault( "rechamber", 0.8f );
		_ownDelay = PrimaryDelay;
		PrimaryAutomatic = w.Fire == WeaponFire.FullAuto;
		DeployTime = w.RaiseTime;

		// the game's spread is the angle off the middle; the engine's is the width of the cone
		float spread = w.SpreadMin > 0 ? w.SpreadMin * 2 : 1;
		float most = Math.Max( w.SpreadMax * 2, spread );
		Ballistics = new BallisticConfig
		{
			Damage = w.Damage,
			Pellets = Math.Max( 1, w.ShotCount ),
			Range = 8192,
			SpreadBase = new Vector2( spread, spread ),
			SpreadGrowth = new Vector2( most - spread, most - spread ) * Math.Clamp( w.SpreadFireAdd, 0, 1 ),
			SpreadRecovery = w.SpreadDecay > 0 ? Math.Clamp( 1f / w.SpreadDecay, 0.05f, 1f ) : 0.2f,
		};

		// rounds go in one at a time, or the magazine is changed, which takes longer when it has to be chambered
		IncrementalReloading = w.SegmentedReload;
		ReloadStartTime = w.SegmentedReload ? w.ReloadStartTime : 0;
		ReloadFullTime = Math.Max( 0.1f, w.ReloadTime );
		ReloadEmptyTime = w.ReloadEmptyTime > 0 && !w.SegmentedReload ? w.ReloadEmptyTime : ReloadFullTime;
		ReloadTime = ReloadFullTime;
		CanCancelReload = w.SegmentedReload;
	}

	protected override async System.Threading.Tasks.Task OnLoad()
	{
		await base.OnLoad();
		if ( ContentMount is null ) await Sandbox.Mounting.Directory.Mount( GameIdent );
		if ( !IsValid || ContentMount is not { } mount || Info is not { } info ) return;
		FitMode();
		foreach ( var fired in (ThrowData[])[MainInfo.Data.Thrown, MainInfo.Data.Launched, AltInfo?.Data.Launched] )
			if ( fired is not null ) mount.ReadyThrown( fired );
		if ( Streak is null ) PrimaryAmmoType ??= GameResource.Load<BaseAmmoResource>( mount.ResourcePath( IWGameMount.AmmoPath( mount.AmmoName( info.Data ) ), "" ) );
		if ( DisplayIcon is not { IsError: false } ) DisplayIcon = mount.WeaponIcon( info.Data );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		QuickenFire();
		AddReloadAmmo();
		SendRide();
		if ( GetComponent<ModelRenderer>( true ) is { } loose ) loose.Enabled = !IsHeld;
		ShowThrown();
		UpdateAim();
		UpdateFlame();
	}

	/// <summary>The view the game shows from the hip, which its weapons give their aimed views against.</summary>
	const float HipFov = 65;

	/// <summary>How far the gun has been raised to the eye, from none to all the way.</summary>
	internal float Aim { get; private set; }
	internal bool Aiming { get; private set; }
	/// <summary>Running flat out with the gun lowered, as the game's sprint: no aiming and no firing until it is over.</summary>
	internal bool Sprinting { get; private set; }
	// firing, aiming or reloading ends a sprint until the run button is pressed again
	bool _sprintBroken;
	TimeSince _runPressed = 10;
	/// <summary>Run and reload pressed within this long of each other mean the sprint is wanted, whichever came first.</summary>
	const float TogetherTime = 0.4f;
	// the gun cannot fire until it has come back up from a sprint
	TimeUntil _sprintRecovered;
	/// <summary>Holds the sights up without the button, for looking at the aimed view while testing.</summary>
	public static bool ForceAim { get; set; }
	internal bool Scoped => Aim >= 0.95f && Info?.Data.AimOverlay is not null;

	Texture _scope;

	// the second trigger raises the sights; these guns have nothing else on it
	protected override bool WantsSecondaryAttack() => false;

	void UpdateAim()
	{
		if ( IsProxy || Info is not { } info ) return;
		bool held = IsHeld && IsActive && ViewModel.IsValid() && Holder is PlayerController;
		UpdateSprint( held );
		if ( !IsHeld || !IsActive || IsReloading || Sprinting || Clip1 <= 0 ) _burstLeft = 0;
		Aiming = held && info.Data.Thrown is null && !IsReloading && !Sprinting && !Busy
			&& (info.Data.Launched is null || info.Data.HasAim) && (Input.Down( "attack2" ) || ForceAim || _sightsAsked);

		float time = Aiming ? info.Data.AimInTime : info.Data.AimOutTime;
		Aim = Aim.Approach( Aiming ? 1 : 0, Time.Delta / MathF.Max( time, 0.05f ) );
		UpdateKick();
		if ( held && Holder is PlayerController player )
			_motion.Update( info.Data, Time.Delta, player.EyeAngles, player.Velocity, player.IsOnGround, player.IsDucking, Aim, Scene.PhysicsWorld.Gravity.Length, Sprinting );

		if ( IsActive && Holder is PlayerController shooter ) UpdateSpread( shooter, info.Data );

		if ( ViewModel.IsValid() && ViewModel.GetComponent<SkinnedModelRenderer>() is { } hands )
			hands.RenderOptions.Overlay = !Scoped;
		if ( held && Scoped ) DrawScope( info.Data );
		else if ( held ) DrawCrosshair( info.Data );
	}

	/// <summary>
	/// The game's sprint: holding run while moving forward on the ground lowers the gun, and drops the sights if they were
	/// up. Firing, aiming or starting a reload ends it, and it does not start again until run is pressed afresh; pressing
	/// run during a reload gives the reload up, as the game does. Once it ends the gun comes back up through its sprint out
	/// animation before it can fire.
	/// </summary>
	void UpdateSprint( bool held )
	{
		bool was = Sprinting;
		Sprinting = false;
		if ( !held || Holder is not PlayerController player ) { _sprintBroken = false; return; }

		bool run = Input.Down( player.AltMoveButton ) != player.RunByDefault;
		if ( !run ) _sprintBroken = false;
		if ( Input.Pressed( player.AltMoveButton ) ) _runPressed = 0;
		if ( Input.Pressed( "attack1" ) || Input.Pressed( "attack2" ) ) _sprintBroken = run;
		// a reload ends a sprint that was under way, but not one only just asked for
		else if ( Input.Pressed( "reload" ) ) _sprintBroken = run && _runPressed > TogetherTime;

		float forward = player.WishVelocity.WithZ( 0 ).Dot( player.EyeAngles.WithPitch( 0 ).Forward );
		bool could = run && player.IsOnGround && !player.IsDucking && forward > player.WalkSpeed + 10;
		// a reload begun while running holds the sprint off; run pressed afresh while one is under way ends the reload, as
		// soon as the player is moving fast enough to sprint
		if ( IsReloading && Input.Pressed( player.AltMoveButton ) ) _sprintBroken = false;
		if ( IsReloading && could && !_sprintBroken ) CancelReload();
		Sprinting = could && !_sprintBroken && !IsReloading && !Busy;
		if ( was && !Sprinting )
			_sprintRecovered = Info is { } info ? info.Durations.TryGetValue( "sprint_out", out float time ) ? time : info.Data.SprintOut : 0;
	}

	// what is thrown works the trigger itself
	public override bool CanPrimaryAttack() => Info?.Data.Thrown is null && !Sprinting && !Busy && _sprintRecovered && base.CanPrimaryAttack();

	/// <summary>How long after a burst the gun will not fire, as the game's player_burstFireCooldown.</summary>
	const float BurstCooldown = 0.2f;
	// the rounds of the burst under way still to be fired
	int _burstLeft;

	int BurstSize => Info?.Data.Fire switch { WeaponFire.Burst2 => 2, WeaponFire.Burst3 => 3, WeaponFire.Burst4 => 4, _ => 1 };

	// a burst once begun is fired to its end whether or not the trigger is held; the next needs the trigger pulled afresh
	protected override bool WantsPrimaryAttack() => Info?.Data.Thrown is null && (_burstLeft > 0 || AsksToLaunch( base.WantsPrimaryAttack() ));

	void CountBurst()
	{
		int size = BurstSize;
		if ( size <= 1 ) return;
		_burstLeft = _burstLeft > 0 ? _burstLeft - 1 : size - 1;
		if ( Clip1 <= 0 ) _burstLeft = 0;
		if ( _burstLeft == 0 ) SetNextPrimaryFire( BurstCooldown );
	}

	/// <summary>Bullets go by the shape of a body, not the box it walks about in.</summary>
	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius ) => base.BulletTrace( ray, distance, radius ).WithoutTags( "trigger", "playerclip", "playercontroller" );

	// the line the next bullet is fired along, while a shot is worked one bullet at a time
	Ray? _bulletRay;
	public override Ray AimRay => _bulletRay ?? base.AimRay;

	/// <summary>
	/// The game's shot: each bullet does the weapon's damage out to its full damage range, falls off evenly to its least
	/// damage at its least damage range, and is multiplied by the weapon's share for the part of the body it hits.
	/// Each bullet is traced first to find how far it goes and what it hits, then fired along that same line.
	/// </summary>
	public override void PrimaryAttack()
	{
		if ( Info is not { } info ) { base.PrimaryAttack(); return; }
		if ( Launches ) { Launch( info ); return; }
		if ( IsFlamethrower ) { Burn( info ); return; }
		if ( IsHeld && !TakePrimaryAmmo() ) { _burstLeft = 0; return; }
		CountBurst();

		var config = Ballistics;
		var spread = CurrentSpread;
		var aim = base.AimRay;
		var volley = new ShotEffect[config.Pellets];
		try
		{
			for ( int i = 0; i < volley.Length; i++ )
			{
				var ray = aim with { Forward = Stray( aim.Forward, spread.x / 2 ) };
				var look = BulletTrace( ray, config.Range, config.Radius ).Run();
				_bulletRay = ray;
				var tr = ShootBullets( 1, Vector2.Zero, config.Range, config.Radius, BulletDamage( info.Data, look ), config.Force )[0];
				volley[i] = new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, NoEvents: i > 0 );
			}
		}
		finally { _bulletRay = null; }

		TimeSinceShoot = 0;
		OpenSpreadForShot( info.Data );
		ShootEffects( volley );
	}

	/// <summary>Whether the gun has a silencer, and is heard by hardly anyone.</summary>
	bool Quiet => !AltMode && (WeaponName?.Contains( "silence" ) == true || WeaponName?.Contains( "_sd" ) == true);

	/// <summary>Whether it is held by someone who is seen and heard from outside, as a computer's soldier is even on the host's own machine.</summary>
	bool Outside => IsProxy || IsHeld && Holder is not PlayerController;

	/// <summary>Where the gun's barrel ends and the way it points, as it is held by someone seen from outside.</summary>
	internal bool TryGetMuzzle( out Transform muzzle )
	{
		muzzle = default;
		return WorldModel.IsValid() && WorldModel.GetComponent<SkinnedModelRenderer>() is { } renderer && renderer.TryGetBoneTransform( "tag_flash", out muzzle );
	}

	bool _clipHidden;

	/// <summary>Takes the magazine off the gun as others see it, while it is in the hand of who holds it.</summary>
	internal void HideClip( bool hide )
	{
		if ( hide == _clipHidden || !WorldModel.IsValid() || WorldModel.GetComponent<SkinnedModelRenderer>() is not { SceneModel: { } model } renderer ) return;
		_clipHidden = hide;
		if ( renderer.Model.Bones.GetBone( "tag_clip" ) is not { } bone ) return;
		if ( hide ) model.SetBoneOverride( bone.Index, bone.LocalTransform.WithScale( 0.001f ) );
		else model.ClearBoneOverrides();
	}

	/// <summary>
	/// A shot by one of the game's soldiers, who does not fire along where he looks but at a spot picked for him to hit or
	/// to miss by. His bullets do players the damage given. False when the magazine is empty.
	/// </summary>
	internal bool FireFrom( Ray ray, float playerDamage )
	{
		if ( Info is not { } info || Clip1 <= 0 ) return false;
		Clip1--;
		var config = Ballistics;
		var volley = new ShotEffect[config.Pellets];
		try
		{
			for ( int i = 0; i < volley.Length; i++ )
			{
				// the pellets of a shotgun spread; a single bullet goes where it is meant to
				var line = volley.Length > 1 ? ray with { Forward = Stray( ray.Forward, config.SpreadBase.x / 2 ) } : ray;
				var look = BulletTrace( line, config.Range, config.Radius ).Run();
				bool player = look.GameObject?.Root.GetComponent<PlayerController>() is not null;
				_bulletRay = line;
				var tr = ShootBullets( 1, Vector2.Zero, config.Range, config.Radius, player ? playerDamage : BulletDamage( info.Data, look ), config.Force )[0];
				volley[i] = new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, NoEvents: i > 0 );
			}
		}
		finally { _bulletRay = null; }
		TimeSinceShoot = 0;
		ShootEffects( volley );
		return true;
	}

	/// <summary>Fills the magazine, for someone who never runs out.</summary>
	internal void Refill() => Clip1 = ClipMaxSize;

	/// <summary>One bullet's damage, as the game works it out for a hit at this distance on this part of the body.</summary>
	static float BulletDamage( WeaponData w, in SceneTraceResult tr )
	{
		float damage = w.Damage;
		float near = w.MaxDamageRange, far = w.MinDamageRange;
		if ( w.MinDamage != w.Damage && far > near )
		{
			if ( tr.Distance >= far ) damage = w.MinDamage;
			else if ( tr.Distance > near )
			{
				float t = (tr.Distance - near) / (far - near);
				damage = w.Damage * (1 - t) + w.MinDamage * t;
			}
		}
		damage = (int)damage;
		if ( !tr.Hit || tr.Hitbox?.Tags is not { } tags || w.LocationDamage is not { Length: 19 } share ) return damage;

		int location = BodyLocation( tags );
		float multiplier = location < 0 ? 1 : share[location];
		// Sandbox's own player already doubles any hit tagged head (the neck as well), so the game's share is halved for it
		if ( tags.Has( "head" ) && tr.GameObject?.Root.Components.GetAll().Any( c => c.GetType().Name == "Player" ) == true )
			multiplier /= 2;
		return damage * multiplier;
	}

	/// <summary>The game's part of the body for a hitbox, by its tags, or -1 for none.</summary>
	static int BodyLocation( ITagSet tags )
	{
		bool right = tags.Has( "right" ), left = tags.Has( "left" );
		if ( tags.Has( "neck" ) ) return 3;
		if ( tags.Has( "head" ) ) return 2;
		if ( tags.Has( "hand" ) ) return right ? 10 : left ? 11 : -1;
		if ( tags.Has( "ankle" ) || tags.Has( "foot" ) ) return right ? 16 : left ? 17 : -1;
		if ( tags.Has( "clavicle" ) ) return 4;
		if ( tags.Has( "arm" ) ) return tags.Has( "lower" ) ? (right ? 8 : 9) : (right ? 6 : 7);
		if ( tags.Has( "leg" ) ) return tags.Has( "lower" ) ? (right ? 14 : 15) : (right ? 12 : 13);
		if ( tags.Has( "chest" ) || tags.Has( "spine" ) ) return 4;
		if ( tags.Has( "stomach" ) || tags.Has( "pelvis" ) ) return 5;
		return -1;
	}

	static float Smooth( float t ) => t * t * (3 - 2 * t);

	// what a shot does to the view: how fast it is turning, and how far it has turned (pitch, yaw, roll)
	Vector3 _kickSpeed, _kick;

	/// <summary>A shot sets the view turning up and to a side at a random speed in the weapon's range, and rolling against it.</summary>
	void Kick()
	{
		if ( Info is not { } info ) return;
		var kick = Aim >= 1 ? info.Data.AimKick : info.Data.HipKick;
		float pitch = -Game.Random.Float( kick[0], kick[1] ), yaw = Game.Random.Float( kick[2], kick[3] );
		_kickSpeed = new Vector3( pitch, yaw, yaw * -0.5f );
	}

	/// <summary>
	/// The game's view kick, worked in steps of 5 ms: the weapon's centring pulls the turn back, the view comes back toward
	/// the middle at only six hundredths of its speed (so a burst rides up and settles slowly), it stops where it crosses
	/// the middle, and it goes no further than ten degrees.
	/// </summary>
	void UpdateKick()
	{
		if ( Info is not { } info || (_kick == default && _kickSpeed == default) ) return;
		float centring = (Aim > 0.5f ? info.Data.AimKick : info.Data.HipKick)[4];
		float left = Time.Delta;
		while ( left > 0 )
		{
			float dt = MathF.Min( left, 0.005f );
			left -= dt;
			for ( int axis = 0; axis < 3; axis++ )
			{
				float angle = _kick[axis], speed = _kickSpeed[axis];
				if ( angle == 0 && speed == 0 ) continue;
				if ( angle != 0 ) speed += (angle > 0 ? -1 : 1) * centring * dt;
				float step = dt * speed;
				if ( step * angle < 0 ) step *= 0.06f;
				float next = angle + step;
				if ( angle * next < 0 || next == 0 ) (angle, speed) = (0, 0);
				else
				{
					angle = next;
					if ( MathF.Abs( angle ) > 10 ) (angle, speed) = (MathF.Sign( angle ) * 10, 0);
				}
				_kick[axis] = angle;
				_kickSpeed[axis] = speed;
			}
		}
	}

	/// <summary>How the weapon's animation turns the view, as a reload does: its camera bone against the hands' own frame.</summary>
	Rotation CameraSway()
	{
		if ( !ViewModel.IsValid() || ViewModel.GetComponent<SkinnedModelRenderer>() is not { } hands ) return Rotation.Identity;
		if ( hands.GetBoneObject( "tag_camera" ) is not { } bone ) return Rotation.Identity;
		// a sprint's animations swing their camera bone with the run, which the view's own step bob already does
		if ( ViewModel.GetComponent<IWWeaponView>() is { Sprinting: true } ) return Rotation.Identity;
		var sway = ViewModel.WorldRotation.Inverse * bone.WorldRotation;
		return sway.Angle() is > 0.01f and < 30 ? sway : Rotation.Identity;
	}

	Rotation _sway = Rotation.Identity;
	readonly GunMotion _motion = new();

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() ) return;
		float t = Smooth( Aim );
		var raised = Info is { } info ? new Transform( Vector3.Lerp( info.Hip.Position, info.Aimed.Position, t ), Rotation.Slerp( info.Hip.Rotation, info.Aimed.Rotation, t ) ) : global::Transform.Zero;

		// the animation turns the view against the gun, so the gun stays where it was
		var steady = new Transform( view.Position, view.Rotation * _sway.Inverse );
		// the game's lag, drift and bob of the gun in the hands
		var moved = new Transform( _motion.GunOffset + Vector3.Down * Lowered, _motion.GunAngles.ToRotation() );
		ViewModel.WorldTransform = steady.ToWorld( moved ).ToWorld( raised );
	}

	/// <summary>
	/// The game's hip cross hair: its side mark image four times, turned to face the middle, as far out as the shot can
	/// stray, on a 640 by 480 screen. It fades to half as it opens, shrinks to half as the sights come up and is gone once
	/// they are.
	/// </summary>
	void DrawCrosshair( WeaponData data )
	{
		if ( AtTablet ) return;
		if ( data.Thrown is not null ) { DrawThrowMark( data ); return; }
		if ( Launches && Aim < 1 && !CrosshairAway ) DrawMiddleMark( data );
		if ( !Scene.Camera.IsValid() || Aim >= 1 || data.ReticleSideSize <= 0 || CrosshairAway ) return;
		// launchers have a size for side marks and none to draw
		if ( string.IsNullOrEmpty( data.ReticleSide ) ) return;
		var marks = SideMarks( data.ReticleSide );
		var screen = Scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480f;

		float shrink = 1;
		float inFrac = data.AimCrosshairInFrac > 0 ? data.AimCrosshairInFrac : 1;
		if ( Aim > 0 && Aim - (1 - inFrac) > 0 ) shrink = 1 - (Aim - (1 - inFrac)) / inFrac * 0.5f;

		float size = data.ReticleSideSize * shrink * unit;
		float tanHalfY = MathF.Tan( Scene.Camera.FieldOfView.DegreeToRadian() / 2 ) * screen.y / screen.x;
		float stray = MathF.Tan( (CurrentSpread.x / 2 * shrink).DegreeToRadian() ) * (screen.y / 2) / tanHalfY;
		float gap = MathF.Max( data.ReticleMinOffset * unit, stray ) - size * data.ReticleSidePos;
		var middle = screen / 2;
		var hud = Scene.Camera.Hud;
		var color = Color.White.WithAlpha( MathF.Max( 1 - _spread, 0.5f ) );
		if ( marks is null )
		{
			// no image: its line, a third as wide as it is long
			foreach ( var way in (Vector2[])[new( 1, 0 ), new( -1, 0 ), new( 0, 1 ), new( 0, -1 )] )
				hud.DrawLine( middle + way * gap, middle + way * (gap + size * 0.75f), MathF.Max( 1, size / 3 ), color );
			return;
		}
		hud.DrawTexture( marks[0], new Rect( middle.x - size / 2, middle.y - gap - size, size, size ), color );
		hud.DrawTexture( marks[1], new Rect( middle.x + gap, middle.y - size / 2, size, size ), color );
		hud.DrawTexture( marks[2], new Rect( middle.x - size / 2, middle.y + gap, size, size ), color );
		hud.DrawTexture( marks[3], new Rect( middle.x - gap - size, middle.y - size / 2, size, size ), color );
	}

	static readonly Dictionary<(string Game, string Material), Texture[]> _sideMarks = [];

	/// <summary>A side mark image upright (for the top) and turned a quarter at a time clockwise, each pointing at the middle.</summary>
	Texture[] SideMarks( string material )
	{
		if ( string.IsNullOrEmpty( material ) || ContentMount is not { } mount ) return null;
		if ( _sideMarks.TryGetValue( (GameIdent, material), out var made ) ) return made;
		var image = mount.MaterialImage( material );
		if ( image is null ) return null;
		if ( image.Width != image.Height || image.Width <= 0 ) return _sideMarks[(GameIdent, material)] = null;
		var pixels = image.GetPixels();
		int n = image.Width;
		var turns = new Texture[4];
		for ( int turn = 0; turn < 4; turn++ )
		{
			var data = new byte[n * n * 4];
			for ( int y = 0; y < n; y++ )
				for ( int x = 0; x < n; x++ )
				{
					var (sx, sy) = turn switch { 0 => (x, y), 1 => (y, n - 1 - x), 2 => (n - 1 - x, n - 1 - y), _ => (n - 1 - y, x) };
					var p = pixels[sy * n + sx];
					int o = (y * n + x) * 4;
					(data[o], data[o + 1], data[o + 2], data[o + 3]) = (p.r, p.g, p.b, p.a);
				}
			turns[turn] = Texture.Create( n, n ).WithData( data ).Finish();
		}
		return _sideMarks[(GameIdent, material)] = turns;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		_sway = CameraSway();
		view.Rotation *= _sway * new Angles( _kick.x, _kick.y, _kick.z ).ToRotation() * _motion.ViewTurn.ToRotation();
		// the steps bob the view up and down and side to side, and it dips on landing
		view.Position += Vector3.Up * _motion.ViewUp + view.Rotation.Right * _motion.ViewRight;
		if ( Aim <= 0 || Info is not { } info || info.Data.AimFov <= 0 ) return;

		// the same share of the hip view, whatever field of view the player has chosen
		float zoom = MathF.Tan( info.Data.AimFov.DegreeToRadian() / 2 ) / MathF.Tan( HipFov.DegreeToRadian() / 2 );
		float aimed = MathF.Atan( MathF.Tan( view.FieldOfView.DegreeToRadian() / 2 ) * zoom ).RadianToDegree() * 2;
		view.FieldOfView = MathX.Lerp( view.FieldOfView, aimed, Smooth( Aim ) );
	}

	/// <summary>A scope's picture fills the height of the screen as it does the game's 480 lines, with black to its sides.</summary>
	void DrawScope( WeaponData data )
	{
		if ( !Scene.Camera.IsValid() || ContentMount is not { } mount ) return;
		_scope ??= mount.MaterialImage( data.AimOverlay ) ?? Texture.Transparent;
		if ( _scope == Texture.Transparent ) return;

		var screen = Scene.Camera.ScreenRect.Size;
		float scale = screen.y / 480f;
		var size = new Vector2( data.AimOverlayWidth > 0 ? data.AimOverlayWidth : 480, data.AimOverlayHeight > 0 ? data.AimOverlayHeight : 480 ) * scale;
		var rect = new Rect( (screen - size) / 2, size );

		var hud = Scene.Camera.Hud;
		hud.DrawTexture( _scope, rect );
		if ( rect.Left > 0 )
		{
			hud.DrawRect( new Rect( 0, 0, rect.Left + 1, screen.y ), Color.Black );
			hud.DrawRect( new Rect( rect.Right - 1, 0, screen.x - rect.Right + 1, screen.y ), Color.Black );
		}
		if ( rect.Top > 0 )
		{
			hud.DrawRect( new Rect( 0, 0, screen.x, rect.Top + 1 ), Color.Black );
			hud.DrawRect( new Rect( 0, rect.Bottom - 1, screen.x, screen.y - rect.Bottom + 1 ), Color.Black );
		}

		// the scope's cross hairs
		var middle = screen / 2;
		hud.DrawLine( new Vector2( rect.Left, middle.y ), new Vector2( rect.Right, middle.y ), MathF.Max( 1, scale ), Color.Black );
		hud.DrawLine( new Vector2( middle.x, rect.Top ), new Vector2( middle.x, rect.Bottom ), MathF.Max( 1, scale ), Color.Black );
	}

	public override void Reload()
	{
		ReloadTime = (Clip1 <= 0 ? ReloadEmptyTime : ReloadFullTime) * ReloadScale;
		if ( Segmented ) ReloadStartTime = (Info?.Data.ReloadStartTime ?? 0) * ReloadScale;
		base.Reload();
	}

	/// <summary>How long a reload takes whoever holds it, against the weapon's own time.</summary>
	internal float ReloadScale => T4.WawPerks.Has( Holder as PlayerController, T4.WawPerk.SpeedCola ) ? T4.WawPerks.ReloadScale : 1;

	/// <summary>The time from one shot to the next as the weapon has it, without what its holder has drunk.</summary>
	float _ownDelay;

	/// <summary>Fires quicker in the hands of someone who has drunk Double Tap.</summary>
	void QuickenFire()
	{
		if ( Info?.Data.Thrown is not null ) return;
		if ( _ownDelay <= 0 ) _ownDelay = PrimaryDelay;
		PrimaryDelay = _ownDelay * (T4.WawPerks.Has( Holder as PlayerController, T4.WawPerk.DoubleTap ) ? T4.WawPerks.FireScale : 1);
	}

	TimeSince _reloadStarted;
	bool _ammoAdded;

	protected override void OnReloadStarted()
	{
		_reloadStarted = 0;
		_ammoAdded = false;
		base.OnReloadStarted();
	}

	/// <summary>
	/// The game puts the rounds in the gun at the weapon's reload add time (PM_Weapon_ReloadDelayedAction), before the
	/// animation is over, so a reload given up after that keeps them. The engine's reload then finds the magazine full when
	/// it ends. Rounds loaded one at a time are already added as each goes in.
	/// </summary>
	void AddReloadAmmo()
	{
		if ( !Networking.IsHost || !IsReloading || _ammoAdded || Segmented || Info is not { } info ) return;
		float add = info.Data.ReloadAddTime * ReloadScale;
		if ( add <= 0 || _reloadStarted < add ) return;
		_ammoAdded = true;
		int want = ReloadFillTarget - Clip1;
		if ( want > 0 ) Clip1 += TakeReserveAmmo( PrimaryAmmoType, want );
	}

	public override void DryFire()
	{
		base.DryFire();
		PlayRole( "fire_empty" );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		bool outside = Outside;
		if ( !shot.NoEvents ) PlayRole( outside ? "fire_world" : "fire" );
		if ( !shot.NoEvents && outside ) WorldFireEffects();
		if ( Networking.IsHost && !Launches ) Scene.GetSystem<IWBattle>()?.HearBullet( Holder?.GameObject, WorldPosition, shot.HitPosition, !shot.NoEvents, Quiet );
		if ( !outside && IsHeld )
		{
			Kick();
			if ( Info is { } info ) _motion.Kick( info.Data, Aim );
		}
	}

	/// <summary>
	/// Water splashes and a body bleeds, each with the sound of it, as the game has it; anything else is marked as the
	/// engine does. The game's bullets end at water, so what is under it is not marked.
	/// </summary>
	protected override void OnShootImpact( in ShotEffect shot )
	{
		bool flesh = shot.Hit && IsFlesh( shot.HitObject, shot.Surface );
		if ( shot.Hit || shot.HitPosition != default )
		{
			var from = shot.Origin ?? (!IsProxy ? AimRay.Position : Owner is { } owner && owner.IsValid() ? owner.EyeTransform.Position : GetMuzzleTransform().Position);
			if ( IWWater.Meets( Scene, from, shot.HitPosition, shot.HitObject, shot.Normal, out var at, out var normal ) )
			{
				IWWater.Splash( Scene, ContentMount, Info?.Data.BulletRow ?? 0, Info?.Data.BulletSound ?? "bullet_small", at, normal );
				if ( !flesh ) return;
			}
		}
		if ( !flesh || ContentMount is not { } mount ) { base.OnShootImpact( shot ); return; }
		mount.Bleed( Scene, Info?.Data, new Transform( shot.HitPosition, Rotation.LookAt( shot.Normal.Length > 0.5f ? shot.Normal : -GetShotDirection( shot ) ) ) );
	}

	// others see the world model's flash and the brass it throws
	void WorldFireEffects()
	{
		if ( Info?.Data is not { } data || WorldModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		if ( renderer.TryGetBoneTransform( "tag_flash", out var flash ) ) IWFx.Play( Scene, ContentMount, data.WorldFlash, flash );
		var shell = Clip1 == 0 && data.WorldLastShell is not null ? data.WorldLastShell : data.WorldShell;
		if ( renderer.TryGetBoneTransform( "tag_brass", out var brass ) ) IWFx.Play( Scene, ContentMount, shell, brass );
	}

	/// <summary>Plays the sound the weapon has for something it does.</summary>
	internal void PlayRole( string role )
	{
		if ( Info?.Data.Sounds.TryGetValue( role, out var alias ) == true ) PlayAlias( alias );
	}

	internal void PlayAlias( string alias )
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount ) return;
		if ( mount.PlayLayers( alias, mount.SoundZone( WeaponName ), IsHeld && !Outside ? null : WorldPosition ) is not null ) return;
		if ( mount.PickSound( alias, mount.SoundZone( WeaponName ) ) is not { } file ) return;
		var handle = Sound.PlayFile( file, mount.Level( alias, mount.SoundZone( WeaponName ) ) );
		if ( handle is null ) return;
		handle.Position = WorldPosition;
		handle.Parent = GameObject;
		handle.FollowParent = true;

		// the holder hears their own weapon in their head
		if ( IsHeld && !Outside ) handle.SpacialBlend = 0;
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController ) return;
		if ( ContentMount is not { } mount || WeaponName is null ) return;
		var model = Model.Load( mount.ResourcePath( IWGameMount.ViewModelPath( Info?.Data.Name ?? WeaponName ), ".vmdl" ) );
		if ( !model.IsValid() || model.IsError ) return;

		var go = new GameObject( GameObject, false, DisplayName );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.CreateBoneObjects = true;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		// The game keeps the hands and the gun out of its shadow maps (they are drawn with a flag its shadow views cull), so
		// they never shade themselves.
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		var view = go.AddComponent<IWWeaponView>();
		view.Renderer = renderer;
		view.Weapon = this;
		view.EjectBrass = null;

		go.Enabled = true;
		ViewModel = go;
		view.OnDeploy();
	}

	/// <summary>
	/// Where the hand holds the game's world models. They are all made with the front of the grip ten units behind their
	/// origin, as one pose holds every gun; this is the point of the grip that the engine's hold bone stands for, going by
	/// where its own guns have it: some two units behind the trigger and one and a half below the barrel.
	/// </summary>
	static readonly Vector3 WorldGrip = new( -11.2f, 0, -1.3f );

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( !HolderRenderer.IsValid() || ContentMount is not { } mount || Info is not { } info ) return;
		var model = Model.Load( mount.ResourcePath( mount.ModelPath( mount.HeldModel( info.Data ) ), ".vmdl" ) );
		if ( !model.IsValid() || model.IsError ) return;

		var go = new GameObject( HolderRenderer.GetBoneObject( HoldBone ) ?? GameObject, true, DisplayName );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.LocalPosition = info.Data.Thrown is null ? -WorldGrip : -model.Bounds.Center;
		go.AddComponent<SkinnedModelRenderer>().Model = model;
		WorldModel = go;
	}

	protected override void OnDestroy()
	{
		DestroyWorldModel();
		EndFlame();
		if ( IsActive || _outline.IsValid() ) StopStreak();
		base.OnDestroy();
	}
}

/// <summary>
/// The hands and gun in front of the camera. Plays the weapon's animations by their role and the sounds they call for.
/// </summary>
[Hide]
[Alias( "IW3.Cod4WeaponView", "Cod4WeaponView" )]
public sealed class IWWeaponView : BaseWeaponModel
{
	const string MuzzleBone = "tag_flash";

	internal IWWeapon Weapon;

	string _role, _next;
	float _time, _duration;
	bool _loop, _applied;
	// the animation showing, which for a launcher goes by whether its rocket is in it
	string _showing;
	List<(float Time, string Alias)> _notes;
	List<(float Time, string Name)> _events;
	int _note, _event;

	/// <summary>Whether a magazine or a round is going in, rather than the hands getting ready for it or finishing.</summary>
	internal bool Reloading => _role is "reload" or "reload_empty";
	/// <summary>Whether a sprint animation is playing: going into the sprint, running, or coming out of it.</summary>
	internal bool Sprinting => _role is "sprint_in" or "sprint_loop" or "sprint_out";

	bool Has( string role ) => Weapon?.Info?.Durations.ContainsKey( role ) == true;

	/// <summary>Plays an animation, and another after it if one is given, before going back to idling.</summary>
	internal bool Play( string role, string next = null )
	{
		var info = Weapon?.Info;
		if ( info is null || !info.Durations.TryGetValue( role, out _duration ) ) return false;
		_role = role;
		_next = next;
		_time = 0;
		_loop = role is "idle" or "idle_empty" or "sprint_loop";
		_notes = info.Notes.GetValueOrDefault( role );
		_events = info.Events.GetValueOrDefault( role );
		_note = _event = 0;
		_applied = false;
		return true;
	}

	internal void Idle()
	{
		if ( !(Weapon.IsValid() && Weapon.Spent && Play( "idle_empty" )) ) Play( "idle" );
	}

	public override void OnDeploy()
	{
		if ( Weapon.IsValid() && Weapon.OffhandThrow ) { Idle(); return; }
		if ( Weapon.IsValid() && Weapon.Changing && Play( "alt_raise" ) ) return;
		if ( Weapon.IsValid() && Weapon.TakenBack && Play( "quick_raise" ) ) return;
		if ( !Play( "raise" ) ) Idle();
		Weapon?.PlayRole( "raise" );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		bool last = Weapon.IsValid() && Weapon.Clip1 == 0;
		if ( Weapon.IsValid() && Weapon.Aim > 0.5f && Has( "ads_fire" ) )
		{
			string after = last ? null : Has( "ads_rechamber" ) ? "ads_rechamber" : Has( "rechamber" ) ? "rechamber" : null;
			if ( !(last && Play( "ads_fire_last" )) ) Play( "ads_fire", after );
		}
		else if ( !(last && Play( "fire_last" )) ) Play( "fire", Has( "rechamber" ) && !last ? "rechamber" : null );
		FireEffects( last );
	}

	// the weapon's own flash, moving with the muzzle, and its brass thrown from the ejection port; the engine's stand-ins
	// only when the weapon has none
	void FireEffects( bool last )
	{
		var data = Weapon?.Info?.Data;
		if ( !MuzzleGameObject.IsValid() ) MuzzleGameObject = Renderer.GetBoneObject( MuzzleBone );
		if ( data?.ViewFlash is null || MuzzleGameObject is null || IWFx.Play( Scene, Weapon.ContentMount, data.ViewFlash, MuzzleGameObject.WorldTransform, MuzzleGameObject ) is null ) DoMuzzleEffect();

		var shell = last && data?.ViewLastShell is not null ? data.ViewLastShell : data?.ViewShell;
		var brass = Renderer.GetBoneObject( "tag_brass" );
		if ( shell is not null && brass.IsValid() ) IWFx.Play( Scene, Weapon?.ContentMount, shell, brass.WorldTransform );
	}

	public override void OnDryFire() { }

	public override void OnReloadStart()
	{
		if ( Weapon.IsValid() && Weapon.Segmented ) { Play( "reload_start" ); return; }
		if ( !(Weapon.IsValid() && Weapon.Clip1 == 0 && Play( "reload_empty" )) ) Play( "reload" );
	}

	public override void OnIncrementalReload()
	{
		if ( Weapon.IsValid() && Weapon.Clip1 < Weapon.ClipMaxSize ) Play( "reload" );
	}

	// a reload given up leaves the gun at rest, from where it can drop into a sprint
	// unless something else, such as the knife, has already taken over from it
	public override void OnReloadCancel()
	{
		if ( _role is null or "reload" or "reload_empty" or "reload_start" or "reload_end" ) Idle();
	}

	public override void OnReloadFinish()
	{
		if ( Weapon.IsValid() && Weapon.Segmented ) Play( "reload_end" );
	}

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || !Weapon.IsValid() ) return;
		if ( !MuzzleGameObject.IsValid() ) MuzzleGameObject = Renderer.GetBoneObject( MuzzleBone );
		if ( _role is null ) Idle();
		if ( _role is null ) return;

		// the gun drops into its sprint from rest, and comes back up when the sprint ends
		bool sprinting = _role is "sprint_in" or "sprint_loop";
		if ( Weapon.Sprinting && !sprinting && _role is "idle" or "idle_empty" or "sprint_out" )
		{
			if ( !Play( "sprint_in", "sprint_loop" ) ) Play( "sprint_loop" );
		}
		else if ( !Weapon.Sprinting && sprinting && !Play( "sprint_out" ) ) Idle();

		_time += _role is "reload" or "reload_empty" or "reload_start" or "reload_end" ? Time.Delta / Weapon.ReloadScale : Time.Delta;
		while ( _notes is not null && _note < _notes.Count && _notes[_note].Time <= _time )
			Weapon.PlayAlias( _notes[_note++].Alias );
		while ( _events is not null && _event < _events.Count && _events[_event].Time <= _time )
			Weapon.ContentMount?.Noted( this, _events[_event++].Name );

		if ( _time >= _duration )
		{
			if ( _loop )
			{
				_time %= MathF.Max( _duration, 0.001f );
				_note = _event = 0;
			}
			else if ( _next is not null && Play( _next ) ) { }
			// the pin is out, and the arm stays back until it is let go
			else if ( Weapon.Flaming && _role is "fire" ) _time = 0;
			else if ( _role is "hold_fire" or "quick_drop" || Weapon.Throwing && _role is "fire" or "fire_last" or "detonate" ) _time = _duration;
			else if ( Weapon.IsReloading && _role is "reload_start" or "reload" ) _time = _duration;
			else Idle();
		}

		if ( !Renderer.SceneModel.IsValid() ) return;
		string show = Weapon.Info?.Data.RocketModel is not null && Weapon.Spent && IWGameMount.EmptyRole( _role ) is { } empty ? empty : _role;
		if ( !_applied || show != _showing )
		{
			Renderer.Sequence.Name = _showing = show;
			Renderer.Sequence.Looping = _loop;
			Renderer.Sequence.PlaybackRate = 0;
			_applied = true;
		}
		Renderer.Sequence.Time = MathF.Min( _time, _duration );
	}
}
