using IWEngine.Formats;
using IWEngine.T4;
using System.Collections;

namespace IWEngine;

// World at War's dead, by the scripts of its zombies levels (_zombiemode, _zombiemode_spawner and the melee of theirs).
public sealed partial class IWNpc
{
	/// <summary>How near one has to be to swing at someone, and how much further its arms get.</summary>
	const float ClawReach = 64, ClawLeeway = 20, ClawHeight = 72;
	/// <summary>The game's 125, of which a player takes two fifths.</summary>
	const float ClawDamage = 125, ClawPlayerDamage = 50;

	/// <summary>How fast it comes: the game's walk in the first rounds, and more and more of them run and then sprint.</summary>
	enum Haste { Walk, Run, Sprint }
	Haste _haste;

	/// <summary>The limb it is without, and whether it is without its head. The game takes one limb and no more.</summary>
	Limb _lost;
	bool _headless, _burning;
	string _whole;
	bool Crawls => _lost is Limb.RightLeg or Limb.LeftLeg or Limb.BothLegs;
	float _nextGroan;

	bool Japanese => Voice == "japanese";

	static string[] Numbered( string stem, params int[] numbers ) => [.. numbers.Select( n => stem + n )];

	static readonly string[]
		ZombieWalks = Numbered( "ai_zombie_walk_v", 1, 2, 3, 4, 6, 7, 8 ),
		ZombieRuns = [.. Numbered( "ai_zombie_walk_fast_v", 1, 2, 3 ), "ai_zombie_run_v2", "ai_zombie_run_v4"],
		ZombieSprints = Numbered( "ai_zombie_sprint_v", 1, 2 ),
		JapaneseWalks = [.. Numbered( "ai_zombie_walk_v", 1, 2, 3, 4 ), .. Numbered( "ai_zombie_jap_walk_v", 1, 2, 3 )],
		JapaneseRuns = [.. Numbered( "ai_zombie_walk_fast_v", 1, 2, 3 ), .. Numbered( "ai_zombie_jap_run_v", 1, 2 )],
		JapaneseSprints = [.. Numbered( "ai_zombie_sprint_v", 1, 2 ), "ai_zombie_jap_run_v3"],
		ZombieCrawls = ["ai_zombie_crawl", .. Numbered( "ai_zombie_crawl_v", 1, 2, 3, 4 )],
		ZombieStumps = ["ai_zombie_walk_on_hands_a", "ai_zombie_walk_on_hands_b"],
		ZombieSwings = [.. Numbered( "ai_zombie_attack_forward_v", 1, 2 ), .. Numbered( "ai_zombie_attack_v", 1, 2, 1, 4, 6 )],
		ZombieWalkSwings = Numbered( "ai_zombie_walk_attack_v", 1, 2, 3, 4 ),
		ZombieRunSwings = Numbered( "ai_zombie_run_attack_v", 1, 2, 3 ),
		JapaneseSwings = Numbered( "ai_zombie_jap_attack_v", 1, 2, 3, 4, 5, 6 ),
		JapaneseRunSwings = Numbered( "ai_zombie_jap_run_attack_v", 1, 2 ),
		CrawlSwings = ["ai_zombie_attack_crawl", "ai_zombie_attack_crawl_lunge"],
		StumpSwings = ["ai_zombie_walk_on_hands_shot_a", "ai_zombie_walk_on_hands_shot_b"],
		ZombieDeaths = ["ch_dazed_a_death", "ch_dazed_b_death", "ch_dazed_c_death", "ch_dazed_d_death"],
		CrawlDeaths = ["ai_zombie_crawl_death_v1", "ai_zombie_crawl_death_v2"],
		TeslaDeaths = [.. "abcde".Select( c => "ai_zombie_tesla_death_" + c )],
		TeslaCrawlDeaths = ["ai_zombie_tesla_crawl_death_a", "ai_zombie_tesla_crawl_death_b"],
		ZombieTaunts = [.. Numbered( "ai_zombie_taunts_", 4, 7, 9 ), .. "bcdef".Select( c => "ai_zombie_taunts_5" + c )];

	string ZombieIdle => Crawls ? First( "ai_zombie_idle_crawl_delta", "ai_zombie_idle_crawl" ) : CharacterLoader.ZombieStanding;

	void PickGait() => Body.OwnGait = Any( _lost == Limb.BothLegs ? ZombieStumps : Crawls ? ZombieCrawls : (_haste, Japanese) switch
	{
		(Haste.Walk, false) => ZombieWalks,
		(Haste.Walk, true) => JapaneseWalks,
		(Haste.Run, false) => ZombieRuns,
		(Haste.Run, true) => JapaneseRuns,
		(_, false) => ZombieSprints,
		_ => JapaneseSprints,
	} );

	string PickSwing() => Any( _lost == Limb.BothLegs ? StumpSwings : Crawls ? CrawlSwings
		: Japanese ? _haste == Haste.Walk ? JapaneseSwings : [.. JapaneseSwings, .. JapaneseRunSwings]
		: [.. ZombieSwings, .. _haste == Haste.Walk ? ZombieWalkSwings : ZombieRunSwings] );

	/// <summary>
	/// It goes straight for whoever is nearest and swings at them until they are dead, with no thought for itself. Only a
	/// monkey bomb takes its mind off them.
	/// </summary>
	IEnumerator LiveAsZombie()
	{
		if ( Body.OwnGait is null )
		{
			_haste = (Haste)Game.Random.Int( 0, 2 );
			PickGait();
		}
		while ( true )
		{
			Groan();
			if ( WawMonkey.Near( Scene, WorldPosition ) is { } monkey ) { yield return Flock( monkey ); continue; }
			if ( _foe is not { } foe || !foe.Who.IsValid() )
			{
				yield return Linger( 0.1f );
				continue;
			}
			if ( Reachable( foe.Who ) )
			{
				yield return Maul( foe );
				continue;
			}
			if ( AtWindow() is { } window )
			{
				yield return ClimbIn( window );
				continue;
			}
			if ( WayIn( foe ) is { } barrier )
			{
				yield return BreakIn( barrier, foe );
				continue;
			}
			var was = foe.At;
			if ( Scene.NavMesh.GetClosestPoint( foe.At, 256 ) is { } ground )
				yield return Go( ground, 24, () => Groan() || Distracted || _foe != foe || Reachable( foe.Who ) || AtWindow() is not null || foe.At.Distance( was ) > 32, ends: false );
			if ( !_arrived && _agent.Velocity.Length > 5 || Distracted || _foe != foe || Reachable( foe.Who ) ) continue;
			// as near as it can get, it can only rage
			if ( Crawls || Game.Random.Float() < 0.6f ) yield return Linger( Game.Random.Float( 0.4f, 1.2f ) );
			else yield return Do( Any( ZombieTaunts ), 0.3f, turns: false );
		}
	}

	IEnumerator Linger( float time )
	{
		Pose( ZombieIdle, blend: 0.3f );
		yield return time;
	}

	bool Distracted => WawMonkey.Near( Scene, WorldPosition ) is not null;

	bool Reachable( GameObject who )
	{
		if ( !who.IsValid() ) return false;
		var to = who.WorldPosition - WorldPosition;
		return to.WithZ( 0 ).Length < ClawReach && MathF.Abs( to.z ) < ClawHeight;
	}

	/// <summary>Swings at someone, turned to where they were as it began.</summary>
	IEnumerator Maul( Contact foe )
	{
		Plant();
		_said.Clear();
		if ( Body.Play( PickSwing(), 0.2f, again: true ) is null ) { yield return 0.5f; yield break; }
		(Body.Aim, Body.Breathes) = (AimSet.None, false);
		Body.Say( "attack_vocals" );
		Body.TakeMotion();
		float facing = YawTo( foe.Who.WorldPosition );
		_turnHeld = true;
		try
		{
			while ( !Body.ActionDone )
			{
				yield return null;
				float off = MathX.DeltaDegrees( BodyYaw, facing );
				Face( BodyYaw + Math.Clamp( off, -400 * Time.Delta, 400 * Time.Delta ) );
				var (move, _) = Body.TakeMotion();
				// nobody left to swing at
				if ( !foe.Who.IsValid() || !IsLiveTarget( foe.Who ) ) break;
				// up against them it goes no further
				if ( foe.Who.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) < 34 && move.x > 0 ) move = default;
				if ( !move.IsNearZeroLength ) Slide( WorldPosition + WorldRotation * move );
			}
		}
		finally
		{
			_turnHeld = false;
			_yaw = BodyYaw;
		}
	}

	/// <summary>What a swing catches where the animation has it land.</summary>
	void Claw()
	{
		if ( _foe is not { } foe || !foe.Who.IsValid() || _gone ) return;
		var to = foe.Who.WorldPosition - WorldPosition;
		if ( to.WithZ( 0 ).Length > ClawReach + ClawLeeway || MathF.Abs( to.z ) > ClawHeight || MathF.Abs( YawOff( foe.Who.WorldPosition ) ) > 60 ) return;
		Strike( foe, foe.Player ? ClawPlayerDamage / PlayerShare : ClawDamage, null );
	}

	/// <summary>Gathers round a monkey bomb and stands there groaning until it goes off.</summary>
	IEnumerator Flock( WawMonkey monkey )
	{
		var at = monkey.WorldPosition;
		// each has a place of its own round it
		var spot = at + Rotation.FromYaw( (GameObject.Id.GetHashCode() & 0xff) / 256f * 360 ).Forward * 45;
		if ( WorldPosition.WithZ( 0 ).Distance( spot.WithZ( 0 ) ) > 40 && Scene.NavMesh.GetClosestPoint( spot, 128 ) is { } ground )
		{
			yield return Go( ground, 20, () => !monkey.IsValid() || monkey.WorldPosition.Distance( at ) > 32 );
			if ( !monkey.IsValid() || monkey.WorldPosition.Distance( at ) > 32 ) yield break;
		}
		_yaw = YawTo( at );
		Pose( ZombieIdle, blend: 0.3f );
		if ( Time.Now > _nextGroan && WorldPosition.Distance( at ) < 500 )
		{
			_nextGroan = Time.Now + Game.Random.Float( 2, 3 );
			Body.Say( "zombie_groan_monkey" );
		}
		yield return 0.2f;
	}

	/// <summary>Lets a player who has not turned round know that it is right behind them. Always false, to be put among tests.</summary>
	bool Groan()
	{
		if ( Time.Now < _nextGroan || _foe is not { Player: true } foe || !foe.Who.IsValid() ) return false;
		float near = _haste switch { Haste.Walk => 200, Haste.Run => 250, _ => 275 };
		if ( foe.Who.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > near || foe.Who.GetComponent<PlayerController>() is not { } player ) return false;
		float behind = MathX.DeltaDegrees( player.EyeTransform.Rotation.Yaw(), Rotation.LookAt( WorldPosition - player.WorldPosition ).Yaw() );
		if ( MathF.Abs( behind ) < 95 ) return false;
		_nextGroan = Time.Now + Game.Random.Float( 3, 6 );
		Body.Say( "behind_vocals" );
		return false;
	}

	// ---- coming apart --------------------------------------------------------------------------------

	static readonly (string Bone, Limb[] Limbs)[] LimbsAt =
	[
		("j_spinelower", [Limb.Guts, Limb.RightArm]), ("j_spineupper", [Limb.Guts, Limb.RightArm]), ("j_spine4", [Limb.Guts, Limb.RightArm]),
		("j_shoulder_le", [Limb.LeftArm]), ("j_elbow_le", [Limb.LeftArm]), ("j_wrist_le", [Limb.LeftArm]),
		("j_shoulder_ri", [Limb.RightArm]), ("j_elbow_ri", [Limb.RightArm]), ("j_wrist_ri", [Limb.RightArm]),
		("j_hip_le", [Limb.LeftLeg, Limb.BothLegs]), ("j_knee_le", [Limb.LeftLeg, Limb.BothLegs]), ("j_ankle_le", [Limb.LeftLeg, Limb.BothLegs]),
		("j_hip_ri", [Limb.RightLeg, Limb.BothLegs]), ("j_knee_ri", [Limb.RightLeg, Limb.BothLegs]), ("j_ankle_ri", [Limb.RightLeg, Limb.BothLegs]),
	];

	static WeaponClass? ClassOf( DamageInfo damage ) => damage.Weapon?.GetComponent<IWWeapon>()?.Info?.Data.Class;

	/// <summary>
	/// What a hit takes off, as zombie_gib_on_damage has it: a shot of a player's from anything but a pistol, or a blast,
	/// that does at least a tenth of what it had left. Its head goes when it is nearly dead, and then it bleeds out.
	/// </summary>
	void Tear( DamageInfo damage, float amount )
	{
		bool blast = damage.Tags.Has( "explosion" ), bullet = damage.Tags.Has( "bullet" );
		if ( !blast && (!bullet || ClassOf( damage ) == WeaponClass.Pistol || damage.Attacker?.Root.GetComponent<PlayerController>() is null) ) return;
		if ( amount < (amount + MathF.Max( Health, 0 )) * 0.1f ) return;

		var part = PartOf( damage );
		var from = damage.Position != default ? damage.Position : damage.Origin;
		bool head = blast ? Body.TryGetBone( "j_head", out var skull ) && skull.Position.Distance( from ) < 55 : part == Part.Head;
		if ( head && !_headless && Health <= MaxHealth * 0.1f )
		{
			LoseHead( damage );
			return;
		}
		if ( _lost != Limb.None || part == Part.Head && !blast ) return;

		Limb[] choices = [];
		if ( blast )
		{
			float least = float.PositiveInfinity;
			foreach ( var (bone, limbs) in LimbsAt )
				if ( Body.TryGetBone( bone, out var at ) && at.Position.Distance( from ) is var far && far < least ) (least, choices) = (far, limbs);
		}
		else choices = part switch
		{
			Part.Chest or Part.Stomach => [Limb.Guts, Limb.RightArm],
			Part.RightArm => [Limb.RightArm],
			Part.LeftArm => [Limb.LeftArm],
			// bullets only take its legs as they kill it
			Part.Legs when Health <= 0 => damage.Tags.Has( "left" ) ? [Limb.LeftLeg, Limb.LeftLeg, Limb.LeftLeg, Limb.BothLegs] : [Limb.RightLeg, Limb.RightLeg, Limb.RightLeg, Limb.BothLegs],
			Part.Legs => [],
			_ => [Limb.Guts, Limb.RightArm, Limb.LeftArm],
		};
		if ( choices.Length > 0 ) TakeOff( choices[Game.Random.Int( 0, choices.Length - 1 )] );
	}

	void HurtZombie( DamageInfo damage, float amount )
	{
		bool crawled = Crawls;
		Tear( damage, amount );
		if ( damage.Tags.Has( "burn" ) ) Burn();
		if ( !Crawls || crawled ) return;
		// off its legs, it comes on on what it has left
		PickGait();
		Sink();
		Drop();
	}

	/// <summary>One on the ground is not in the way as one who stands is.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Sink()
	{
		if ( GetComponentInChildren<BoxCollider>() is not { } box ) return;
		box.Scale = box.Scale.WithZ( 28 );
		box.Center = Vector3.Up * 14;
	}

	/// <summary>Puts him in the look that is without a limb, or without a head as well, and throws the limb off.</summary>
	bool TakeOff( Limb limb )
	{
		if ( ContentMount is not WawMount mount ) return false;
		_whole ??= Body.Character;
		var look = WawMount.WoundedLook( _whole, limb, _headless );
		if ( mount.GetCharacter( look ) is null || mount.GetCharacter( _whole )?.Wounds is not { } wounds ) return false;
		var off = new List<(string Model, Transform At)>();
		foreach ( var (wound, bone) in WawMount.Thrown( limb ) )
			if ( mount.OneOf( wounds.GetValueOrDefault( wound ) ) is { } model && Body.TryGetBone( bone, out var at ) ) off.Add( (model, at) );
		_lost = limb;
		Body.Character = look;
		foreach ( var (model, at) in off )
			ThrowLimb( model, at.Position, at.Rotation, (at.Position - WorldPosition).WithZ( 0 ).Normal * Game.Random.Float( 100, 260 ) + Vector3.Up * Game.Random.Float( 180, 320 ) );
		Body.Say( "death_gibs" );
		return true;
	}

	void LoseHead( DamageInfo damage )
	{
		if ( ContentMount is not WawMount mount ) return;
		_whole ??= Body.Character;
		var look = WawMount.WoundedLook( _whole, _lost, true );
		if ( mount.GetCharacter( look ) is null ) return;
		_headless = true;
		Body.Character = look;
		Body.Say( "zombie_head_gib" );
		if ( GetComponent<WawDead>() is { } dead ) dead.Eyeless = true;
		ShowOn( "impacts/flesh_hit_head_fatal_lg_exit", "j_neck", 1, 0 );
		ShowOn( "misc/fx_zombie_bloodsplat", "j_neck", 1, 0 );
		ShowOn( damage.Tags.Has( "shock" ) ? "maps/zombie/fx_zombie_tesla_neck_spurt" : "misc/fx_zombie_bloodspurt", "j_neck", 4, 0.3f );
		if ( Health > 0 ) _ = LoseBlood( damage.Attacker );
	}

	/// <summary>Without its head it loses a fifth of what it had left every second.</summary>
	async Task LoseBlood( GameObject by )
	{
		float each = MathF.Max( Health * 0.2f, 1 );
		while ( this.IsValid() && !_gone && Health > 0 )
		{
			await GameTask.DelaySeconds( 1 );
			if ( !this.IsValid() || _gone ) return;
			((Component.IDamageable)this).OnDamage( new DamageInfo { Damage = each, Attacker = by, Origin = WorldPosition, Position = WorldPosition } );
		}
	}

	void Burn()
	{
		if ( _burning ) return;
		_burning = true;
		ShowOn( "env/fire/fx_fire_player_torso", "j_spinelower", 12, 0 );
		ShowOn( "env/fire/fx_fire_player_md", "j_spineupper", 12, 0 );
	}

	/// <summary>Plays an effect on a bone of his for a while, everywhere.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowOn( string effect, string bone, float time, float delay ) => WawOnBone.Play( Body, effect, bone, time, delay );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ThrowLimb( string model, Vector3 at, Rotation turned, Vector3 velocity ) => WawLimb.Throw( Scene, model, new Transform( at, turned ), velocity );

	// ---- the end of it -------------------------------------------------------------------------------

	/// <summary>How it goes down, or null to fall at once.</summary>
	IEnumerator ZombieDeath( DamageInfo damage )
	{
		bool crawled = Crawls;
		Tear( damage, damage.Damage );
		if ( GetComponent<WawDead>() is { } dead ) dead.Eyeless = true;
		bool shocked = damage.Tags.Has( "shock" );
		Body.Say( shocked ? "elec_vocals_tesla" : "death_vocals" );
		if ( shocked ) ShowOn( "maps/zombie/fx_zombie_tesla_shock_eyes", "j_eyeball_le", 3, 0 );
		if ( damage.Tags.Has( "burn" ) ) Burn();
		// a blast throws it as it is
		if ( damage.Tags.Has( "explosion" ) ) return null;
		var anim = shocked ? Any( crawled ? TeslaCrawlDeaths : TeslaDeaths )
			: crawled ? Any( CrawlDeaths )
			: _lost == Limb.BothLegs ? First( "ai_gib_bothlegs_gib" )
			: Any( ZombieDeaths );
		if ( anim is null ) return null;
		var dying = Die( anim, 0.9f );
		dying.MoveNext();
		return dying;
	}

	/// <summary>The game's 165 of damage, against multiplayer's weapons, which do half.</summary>
	const float LimbDamage = 82;

	/// <summary>
	/// A soldier killed by a blast or by a shotgun close by may lose a limb to it. Gives the animation of that, or null if
	/// he keeps himself together.
	/// </summary>
	string LoseLimb( DamageInfo damage, float from )
	{
		if ( ContentMount is not WawMount mount || mount.GetCharacter( Body.Character )?.Wounds is null ) return null;
		bool blast = damage.Tags.Has( "explosion" );
		if ( damage.Damage < LimbDamage || !blast && ClassOf( damage ) != WeaponClass.Spread ) return null;
		Limb[] choices;
		if ( blast ) choices = MathF.Abs( from ) is < 45 or > 135 ? [Limb.RightArm, Limb.LeftArm, Limb.RightLeg, Limb.LeftLeg, Limb.BothLegs, Limb.Guts]
			: from > 0 ? [Limb.LeftArm, Limb.LeftLeg] : [Limb.RightArm, Limb.RightLeg];
		else choices = PartOf( damage ) switch
		{
			Part.LeftArm => [Limb.LeftArm],
			Part.RightArm => [Limb.RightArm],
			Part.Legs => [Limb.LeftLeg, Limb.RightLeg],
			Part.Head => [],
			_ => [Limb.Guts, Limb.RightArm, Limb.LeftArm],
		};
		if ( choices.Length == 0 || !TakeOff( choices[Game.Random.Int( 0, choices.Length - 1 )] ) ) return null;
		string side = MathF.Abs( from ) < 90 ? "front" : "back";
		return First( _lost switch
		{
			Limb.Guts => "ai_gib_torso_gib",
			Limb.BothLegs => "ai_gib_bothlegs_gib",
			Limb.LeftLeg => $"ai_gib_leftleg_{side}_gib",
			Limb.RightLeg => $"ai_gib_rightleg_{side}_gib",
			Limb.LeftArm => $"ai_gib_leftarm_{side}_gib",
			_ => $"ai_gib_rightarm_{side}_gib",
		} );
	}
}
