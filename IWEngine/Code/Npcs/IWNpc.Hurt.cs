using IWEngine.Formats;
using System.Collections;

namespace IWEngine;

public sealed partial class IWNpc
{
	/// <summary>The parts of the body the game's scripts pick how someone is hurt by.</summary>
	enum Part { Other, Head, Chest, Stomach, LeftArm, RightArm, Legs }

	bool _gone, _crawls;
	float _flashedUntil;
	float _noPainUntil;

	bool Ally => Faction == Sandbox.Npcs.Factions.Ally;

	static Part PartOf( DamageInfo damage )
	{
		var tags = damage.Tags;
		if ( tags.Has( "head" ) || tags.Has( "neck" ) ) return Part.Head;
		if ( tags.Has( "leg" ) || tags.Has( "foot" ) || tags.Has( "ankle" ) ) return Part.Legs;
		if ( tags.Has( "arm" ) || tags.Has( "hand" ) ) return tags.Has( "left" ) ? Part.LeftArm : Part.RightArm;
		if ( tags.Has( "stomach" ) || tags.Has( "pelvis" ) ) return Part.Stomach;
		return tags.Has( "chest" ) || tags.Has( "spine" ) || tags.Has( "clavicle" ) ? Part.Chest : Part.Other;
	}

	/// <summary>Which way he was hit from, in degrees to his left from straight ahead.</summary>
	float HitYaw( DamageInfo damage, GameObject by )
	{
		var from = damage.Origin != default ? damage.Origin : by.IsValid() ? by.WorldPosition : WorldPosition + WorldRotation.Forward;
		var to = (from - WorldPosition).WithZ( 0 );
		return to.Length < 1 ? 0 : YawOff( from );
	}

	// nothing of the engine's own: it would turn him on his friends and call off what he does
	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		var attacker = e.Instigator.IsValid() ? e.Instigator.Root : null;
		if ( attacker.IsValid() )
		{
			Learn( attacker, attacker.WorldPosition );
			if ( _contacts.TryGetValue( attacker, out var contact ) ) (contact.Hurt, contact.Known) = (Time.Now, Time.Now);
			Battle.HearCry( this, attacker, IWBattle.PainRange );
		}
		if ( Health < 1 || Data is null || _crawls ) return;
		if ( Helpless )
		{
			if ( !IsDog && Time.Now > _noPainUntil ) { Cry( "pain" ); _noPainUntil = Time.Now + 1; }
			return;
		}
		if ( IsZombie ) { HurtZombie( e.DamageInfo, e.AcceptedDamage ); return; }
		if ( IsDog && Undead ) return;
		if ( IsDog ) { if ( Time.Now > _noPainUntil ) Become( DogPain() ); return; }
		if ( Time.Now < _noPainUntil || _swings || e.AcceptedDamage < 1 ) return;
		var part = PartOf( e.DamageInfo );

		// badly hit in the legs, he may go down and crawl off
		if ( Health < MaxHealth * 0.4f && part == Part.Legs && MayCrawl( e.DamageInfo, part, true ) ) { Become( Crawl() ); return; }
		Become( Pain( part, HitYaw( e.DamageInfo, attacker ), e.AcceptedDamage ) );
	}

	/// <summary>Reels from a hit by where it was, and is back in the fight as soon as he can raise his gun.</summary>
	IEnumerator Pain( Part part, float from, float damage )
	{
		if ( Game.Random.Float() < 0.7f ) Cry( "pain" );
		_holdsGrenade = false;
		bool ran = Body.Gait is Gait.Run or Gait.RunAndGun or Gait.Sprint;
		string anim;
		if ( Spot is { } spot && WorldPosition.Distance( spot.Position ) < 12 && HideAnim( "pain" ) is { } hidden ) anim = hidden;
		else if ( ran )
		{
			anim = Any( "run_pain_fallonknee", "run_pain_fallonknee_02", "run_pain_fallonknee_03", "run_pain_stomach", "run_pain_stumble", "run_pain_shoulder", "run_pain_fall" );
			var ahead = WorldPosition + WorldRotation.Forward * 240;
			if ( Solid( WorldPosition + Vector3.Up * 36, ahead + Vector3.Up * 36 ).Radius( 12 ).Run().Hit ) anim = First( "exposed_pain_leg", "run_pain_leg" );
		}
		else if ( _crouched ) anim = part switch
		{
			Part.Head => "exposed_crouch_pain_headsnap",
			Part.LeftArm => "exposed_crouch_pain_left_arm",
			Part.RightArm => "exposed_crouch_pain_right_arm",
			Part.Chest => "exposed_crouch_pain_chest",
			_ => "exposed_crouch_pain_flinch",
		};
		else if ( Pistol ) anim = part switch
		{
			Part.Head => "pistol_stand_pain_head",
			Part.LeftArm => "pistol_stand_pain_leftshoulder",
			Part.RightArm => "pistol_stand_pain_rightshoulder",
			Part.Stomach or Part.Legs => "pistol_stand_pain_groin",
			_ => "pistol_stand_pain_chest",
		};
		else if ( damage > MaxHealth * 0.4f && Game.Random.Float() < 0.6f ) { anim = "exposed_pain_2_crouch"; }
		else
		{
			anim = part switch
			{
				Part.Head => Any( "exposed_pain_face", "stand_exposed_extendedpain_neck" ),
				Part.LeftArm => Any( "exposed_pain_left_arm", "stand_exposed_extendedpain_shoulderswing" ),
				Part.RightArm => "exposed_pain_right_arm",
				Part.Legs => Any( "exposed_pain_leg", "stand_exposed_extendedpain_hip", "stand_exposed_extendedpain_thigh" ),
				Part.Stomach => Any( "exposed_pain_groin", "stand_exposed_extendedpain_hip" ),
				_ => null,
			};
			anim ??= MathF.Abs( from ) > 120 ? First( "exposed_pain_back", "exposed_pain_2_crouch" )
				: Any( "exposed_pain_back", "exposed_pain_dropgun" ) ?? Any( "stand_extendedpainB", "exposed_pain_right_arm", "exposed_pain_face" );
		}
		yield return Do( anim, 0.1f, "start_aim", Game.Random.Float( 0.9f, 1.1f ) );
		if ( anim == "exposed_pain_2_crouch" ) _crouched = true;
		// he is not knocked about by every bullet of a burst
		_noPainUntil = Time.Now + Game.Random.Float( 0.3f, 1.2f );
	}

	// ---- flashed -----------------------------------------------------------------------------------

	/// <summary>Blinded and deafened by a flashbang for a while.</summary>
	internal void Flash( float time )
	{
		if ( _gone || _crawls || Undead || Helpless || time < 0.3f || Time.Now + time < _flashedUntil ) return;
		_flashedUntil = Time.Now + time;
		Become( IsDog ? DogFlashed() : Flashed() );
	}

	IEnumerator Flashed()
	{
		LeaveCover();
		Cry( "flashbang" );
		_crouched = false;
		while ( Time.Now < _flashedUntil )
		{
			var anim = Nth( "exposed_flashbang_v", 5 );
			Plant();
			_said.Clear();
			if ( Body.Play( anim, 0.2f, again: true ) is null ) { yield return _flashedUntil - Time.Now; break; }
			(Body.Aim, Body.Breathes) = (AimSet.None, false);
			Body.TakeMotion();
			while ( !Body.ActionDone && Time.Now < _flashedUntil )
			{
				yield return null;
				var (move, yaw) = Body.TakeMotion();
				Slide( WorldPosition + WorldRotation * move );
				Face( BodyYaw + yaw );
			}
		}
		_yaw = BodyYaw;
		_flashedUntil = 0;
	}

	// ---- going down slowly -------------------------------------------------------------------------

	/// <summary>
	/// The game lets one in several of the enemy who are killed some way off from a player go down hurt instead, to crawl off
	/// and draw a pistol.
	/// </summary>
	bool MayCrawl( DamageInfo damage, Part part, bool legs )
	{
		if ( Ally || IsDog || _crawls || Pistol || part is Part.Head or Part.LeftArm or Part.RightArm ) return false;
		if ( damage.Tags.Has( "explosion" ) || damage.Tags.Has( "melee" ) || Spot is not null && WorldPosition.Distance( Spot.Position ) < 24 ) return false;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( player.WorldPosition.Distance( WorldPosition ) < 175 ) return false;
		// with room behind to go down in
		if ( Solid( WorldPosition + Vector3.Up * 20, WorldPosition - WorldRotation.Forward * 110 + Vector3.Up * 20 ).Radius( 10 ).Run().Hit ) return false;
		return Battle.TakeCrawl( legs );
	}

	IEnumerator Crawl()
	{
		_crawls = true;
		_noPainUntil = float.PositiveInfinity;
		LeaveCover();
		Cry( "pain" );
		bool onBack = Game.Random.Float() < 0.6f;
		string down = onBack
			? _crouched ? "dying_crouch_2_back" : Nth( "dying_stand_2_back_v", 3 )
			: _crouched ? "dying_crouch_2_crawl" : Nth( "dying_stand_2_crawl_v", 3 );
		float began = Time.Now;
		_sidearm = true;
		yield return Do( down, 0.15f );
		// from here one more bullet is enough
		Health = 1;
		float until = Time.Now + Game.Random.Float( 4, 20 );
		_turnHeld = true;
		if ( !onBack )
		{
			int strokes = Game.Random.Int( 1, 5 );
			for ( int i = 0; i < strokes; i++ )
			{
				var ahead = WorldPosition + WorldRotation.Forward * 40;
				if ( Solid( WorldPosition + Vector3.Up * 16, ahead + Vector3.Up * 16 ).Run().Hit ) break;
				yield return Do( "dying_crawl", 0.1f );
			}
			if ( Game.Random.Float() < 0.4f ) { yield return Do( Nth( "dying_crawl_death_v", 2 ), 0.1f ); Expire(); yield break; }
			yield return Do( "dying_crawl_2_back", 0.1f );
			_turnHeld = true;
		}

		float nextShot = Time.Now + Game.Random.Float( 0.3f, 1 );
		Pose( "dying_back_idle", AimSet.Back );
		while ( Time.Now < until )
		{
			if ( _foe is not { } foe ) { yield return null; continue; }
			float off = MathX.DeltaDegrees( BodyYaw, YawTo( foe.At ) );
			// he can only bring the pistol round so far, and gives up if they get behind him
			Body.AimYaw = Body.AimYaw.Approach( Math.Clamp( off, -60, 60 ), 150 * Time.Delta );
			if ( MathF.Abs( off ) > 100 && Time.Now - began > 8 ) break;
			if ( EnemyVisible && MathF.Abs( off ) < 65 && Time.Now > nextShot )
			{
				nextShot = Time.Now + Game.Random.Float( 0.5f, 1.4f );
				Body.Play( "dying_back_fire", 0.05f, again: true );
				Body.Aim = AimSet.Back;
				PistolShot( foe );
				yield return 0.35f;
			}
			else if ( Body.ActionDone ) Pose( "dying_back_idle", AimSet.Back );
			yield return null;
		}
		yield return Do( Nth( "dying_back_death_v", 3 ), 0.15f, "start_ragdoll" );
		Expire();
	}

	/// <summary>Whether what he holds now is the pistol he drew.</summary>
	bool _sidearm;

	/// <summary>A shot of the pistol he has on him, which is not a weapon of his that anyone can pick up.</summary>
	void PistolShot( Contact foe )
	{
		var mount = ContentMount;
		if ( mount?.UsableWeapon( Data.Sidearm ) is not { } name || mount.GetWeaponInfo( name ) is not { } info ) return;
		var from = Body.TryGetBone( "tag_weapon_right", out var hand ) ? hand.Position + hand.Rotation.Forward * 8 : Eye;
		var at = EyeOf( foe.Who ) - Vector3.Up * 12;
		bool hits = Game.Random.Float() < 0.35f * Exposure( foe );
		if ( !hits ) at += Rotation.LookAt( at - from ).Left * (Game.Random.Float() < 0.5f ? -1 : 1) * Game.Random.Float( 14, 40 );
		var tr = Scene.Trace.Ray( from, from + (at - from).Normal * 4096 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "playercontroller" ).UseHitboxes().Run();
		ShowPistolShot( name, from, tr.EndPosition );
		if ( !tr.Hit || !tr.GameObject.IsValid() ) return;
		var damage = new DamageInfo { Damage = info.Data.Damage, Attacker = GameObject, Weapon = GameObject, Origin = from, Position = tr.EndPosition, Impulse = tr.Direction * 1000 };
		damage.Tags.Add( "bullet" );
		if ( tr.GameObject.Root.GetComponent<PlayerController>() is not null ) damage.Damage = mount.PlayerDamage( name, 35 ) * PlayerShare;
		tr.GameObject.GetComponentInParent<Component.IDamageable>()?.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowPistolShot( string weapon, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount || mount.GetWeaponInfo( weapon )?.Data is not { } data ) return;
		if ( data.Sounds.TryGetValue( "fire_world", out var alias ) || data.Sounds.TryGetValue( "fire", out alias ) ) mount.PlaySound( alias, from );
		IWFx.Play( Scene, mount, data.WorldFlash, new Transform( from, Rotation.LookAt( to - from ) ) );
	}

	/// <summary>He dies of what he already has.</summary>
	void Expire()
	{
		_expired = true;
		((Component.IDamageable)this).OnDamage( new DamageInfo { Damage = MathF.Max( Health, 1 ) * 10, Attacker = _foe?.Who, Origin = WorldPosition + WorldRotation.Forward * 50, Position = WorldPosition } );
	}

	bool _expired;

	// ---- dying -------------------------------------------------------------------------------------

	IEnumerator _dying;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BleedOut( int row, bool head, Vector3 at, Vector3 way ) => ContentMount?.BleedOut( Scene, row, head, at, way );

	/// <summary>
	/// The game plays out a death by how he stood, where he was hit and from which side, and lets his body go limp part way
	/// through, at a point most of the animations have marked.
	/// </summary>
	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		if ( Data is null || !Body.IsValid() || Body.Rig is null ) { _gone = true; return false; }
		var attacker = death.Instigator.IsValid() ? death.Instigator.Root : null;
		var damage = death.DamageInfo;
		var part = PartOf( damage );
		NotePush( damage );
		if ( !_expired && damage.Tags.Has( "bullet" ) && damage.Position != default && (damage.Position - damage.Origin).Normal is { Length: > 0.5f } way )
			BleedOut( damage.Weapon?.GetComponent<IWWeapon>()?.Info?.Data.BulletRow ?? 0, damage.Tags.Has( "head" ) && !damage.Tags.Has( "neck" ), damage.Position, way );

		// with no ground under him there is nothing to play a death out on
		bool helpless = Helpless;
		_gone = true;
		bool ran = !IsDog && Body.Gait is Gait.Run or Gait.RunAndGun or Gait.Sprint;
		var at = Spot;
		bool hid = at is not null && WorldPosition.Distance( at.Position ) < 14;
		string covered = hid && Body.Aim == AimSet.None ? HideAnim( "death" ) : null;
		Drop();
		StopShooting();
		LetGo( true );
		LeaveCover();
		if ( attacker.IsValid() ) Battle.HearCry( this, attacker, IWBattle.DeathRange );
		if ( IsDog ) { _dying = DogDeath( damage, helpless ); return true; }
		if ( IsZombie ) { _dying = ZombieDeath( damage ); return _dying is not null; }

		if ( !_expired ) Cry( "death" );
		if ( part == Part.Head && ContentMount?.GetCharacter( Body.Character )?.Hat is { } hat ) LoseHat( hat, damage.Impulse ?? default );
		foreach ( var friend in Battle.Soldiers )
			if ( friend != this && friend.IsValid() && !friend._gone && friend.SameSide( this ) && friend.WorldPosition.Distance( WorldPosition ) < 800 ) { if ( Game.Random.Float() < 0.5f ) friend.Call( "reaction_casualty_generic", 6 ); break; }

		// those already down go limp where they lie
		if ( _expired || _crawls || helpless ) { _dying = null; return false; }
		if ( !hid && LoseLimb( damage, HitYaw( damage, attacker ) ) is { } torn ) _dying = Die( torn );
		else _dying = Die( covered ?? DeathAnim( damage, part, HitYaw( damage, attacker ), ran ) );
		_dying.MoveNext();
		return true;
	}

	string DeathAnim( DamageInfo damage, Part part, float from, bool ran )
	{
		float off = MathF.Abs( from );
		if ( damage.Tags.Has( "explosion" ) )
		{
			// he is thrown the way away from it
			bool right = WorldPosition.Distance( damage.Origin ) < 40;
			if ( right && !ran ) return Nth( "death_explosion_stand_UP_v", 2 ) ?? "death_explosion_up10";
			string pose = ran ? "run" : "stand";
			return off < 45 ? Nth( $"death_explosion_{pose}_B_v", ran ? 2 : 4 )
				: off > 135 ? Nth( $"death_explosion_{pose}_F_v", 4 )
				: from > 0 ? Nth( $"death_explosion_{pose}_R_v", 2 )
				: Nth( $"death_explosion_{pose}_L_v", ran ? 2 : 3 );
		}
		if ( ran ) return off < 60 && Game.Random.Float() < 0.6f ? Any( "run_death_fallonback", "run_death_fallonback_02", "run_death_flop" ) : Any( "run_death_facedown", "run_death_roll" );
		if ( _crouched ) return Any( "exposed_crouch_death_fetal", "exposed_crouch_death_flip", "exposed_crouch_death_twist" );
		if ( Pistol && part != Part.Head ) return Any( "pistol_death_1", "pistol_death_2", "pistol_death_3", "pistol_death_4" );

		var choices = new List<string>();
		if ( Game.Random.Float() < 0.66f ) choices.Add( "exposed_death" );
		if ( Game.Random.Float() < 0.66f ) choices.Add( "exposed_death_02" );
		if ( Automatic && off < 60 && Game.Random.Float() < 0.66f ) choices.Add( "exposed_death_firing_02" );
		switch ( part )
		{
			case Part.Head: choices.Clear(); choices.AddRange( ["exposed_death_headshot", "exposed_death_headtwist", "exposed_death_flop"] ); if ( damage.Damage <= 70 ) choices.Add( "exposed_death_neckgrab" ); break;
			case Part.Stomach or Part.Legs: choices.AddRange( ["exposed_death_groin", "stand_death_leg"] ); break;
			case Part.LeftArm: choices.AddRange( ["stand_death_shoulder_spin", "stand_death_shoulderback"] ); break;
			case Part.Chest: choices.Add( "exposed_death_nerve" ); if ( off < 45 ) choices.Add( "stand_death_tumbleback" ); break;
		}
		if ( part != Part.Head )
		{
			if ( off < 45 ) choices.AddRange( ["exposed_death_firing", "exposed_death_falltoknees_02"] );
			else if ( off > 135 ) choices.AddRange( ["exposed_death_falltoknees", "exposed_death_falltoknees_02", "stand_death_tumbleforward", "stand_death_stumbleforward"] );
			else if ( from > 0 ) choices.AddRange( ["exposed_death_twist", "exposed_death_falltoknees_02"] );
			else choices.Add( "exposed_death_falltoknees_02" );
		}
		return Any( [.. choices] ) ?? "exposed_death";
	}

	IEnumerator Die( string anim, float share = 0.35f )
	{
		Plant();
		_said.Clear();
		if ( Body.Play( anim, 0.1f, again: true ) is not { } clip ) yield break;
		(Body.Aim, Body.Breathes) = (AimSet.None, false);
		_sprays = clip.HasNote( "fire_spray" );
		// he lets go of his gun at once, unless the animation has him do something with it
		if ( !_sprays && !clip.HasNote( "dropgun" ) && !clip.HasNote( "gun_drop" ) && !clip.HasNote( "gun_keep" ) ) DropGun();
		Body.TakeMotion();
		float limp = clip.NoteTime( "start_ragdoll", clip.Length * share );
		while ( Body.ActionTime < limp )
		{
			yield return null;
			var (move, yaw) = Body.TakeMotion();
			var was = WorldPosition;
			Slide( was + WorldRotation * move );
			Face( BodyYaw + yaw );
			// up against something, there is no more of it to play
			if ( move.WithZ( 0 ).Length > 0.5f && WorldPosition.Distance( was ) < 0.05f ) break;
		}
		_sprays = false;
	}

	/// <summary>
	/// The body goes on as it was moving, and is knocked the way the last hit came from: by the game's own numbers, harder
	/// for an explosion than for a bullet.
	/// </summary>
	protected override GameObject CreateRagdoll()
	{
		if ( Body.IsValid() ) Body.FitRagdoll();
		var corpse = base.CreateRagdoll();
		if ( Renderer.GetComponent<ModelPhysics>() is not { } physics ) return corpse;
		foreach ( var body in physics.Bodies )
		{
			if ( body.Component is not { IsValid: true } part ) continue;
			// the pose can jump from one frame to the next as one animation gives way to another; a body does not
			part.Velocity = part.Velocity.ClampLength( FastestLimb );
			part.AngularVelocity = part.AngularVelocity.ClampLength( FastestSpin );
			if ( _push == default ) continue;
			float share = _pushAll ? 1 : MathF.Max( 0, 1 - part.WorldPosition.Distance( _pushAt ) / 24 );
			part.Velocity += _push * share;
		}
		return corpse;
	}

	const float FastestLimb = 350, FastestSpin = 12;
	Vector3 _push, _pushAt;
	bool _pushAll;

	void NotePush( DamageInfo damage )
	{
		if ( _expired ) return;
		_pushAll = damage.Tags.Has( "explosion" );
		_pushAt = damage.Position;
		var way = (damage.Position != default ? damage.Position : WorldPosition + Vector3.Up * 40) - damage.Origin;
		if ( damage.Origin == default || way.Length < 1 ) return;
		way = (way.Normal + Vector3.Up * (_pushAll ? 0.8f : 0.5f)).Normal;
		_push = way * (_pushAll ? 320 : 170);
	}

	bool _droppedGun;

	void DropGun()
	{
		if ( _droppedGun || !Gun.IsValid() || Inventory is not { } inventory ) return;
		_droppedGun = true;
		var gun = Gun;
		if ( gun.WorldModel.IsValid() ) (gun.WorldPosition, gun.WorldRotation) = (gun.WorldModel.WorldPosition, gun.WorldModel.WorldRotation);
		inventory.Drop( gun );
	}

	/// <summary>His hat flies off and lies where it falls.</summary>
	void LoseHat( string hat, Vector3 push )
	{
		Body.HatGone = true;
		ThrowHat( hat, Body.TryGetBone( "j_head", out var head ) ? head.Position : Eye, push.IsNearlyZero() ? Vector3.Up : push.Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ThrowHat( string hat, Vector3 at, Vector3 way )
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount ) return;
		var model = Model.Load( mount.ResourcePath( mount.ModelPath( hat ), ".vmdl" ) );
		if ( !model.IsValid() || model.IsError ) return;
		var go = Scene.CreateObject();
		go.Name = "hat";
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "debris" );
		go.WorldTransform = new Transform( at - WorldRotation * model.Bounds.Center + Vector3.Up * 6, WorldRotation );
		go.AddComponent<SkinnedModelRenderer>().Model = model;
		var box = go.AddComponent<BoxCollider>();
		(box.Center, box.Scale) = (model.Bounds.Center, model.Bounds.Size * 0.8f);
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = way * 120 + Vector3.Up * 140;
		body.AngularVelocity = Vector3.Random * 12;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 20;
	}
}
