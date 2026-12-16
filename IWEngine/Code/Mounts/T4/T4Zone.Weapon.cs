using IWEngine.Formats;

namespace IWEngine.T4;

sealed partial class T4Zone
{
	/// <summary>The animations the game fits to a time of the weapon's, and where that is (its g_animRateOffsets).</summary>
	static readonly (string Name, uint Offset)[] WeaponAnimTimes =
	[
		("hold_fire", 0x454), ("melee", 0x45C), ("melee_charge", 0x460), ("reload", 0x464), ("reload_empty", 0x46C), ("reload_start", 0x478),
		("reload_end", 0x480), ("raise", 0x488), ("raise_first", 0x49C), ("drop", 0x484), ("quick_raise", 0x498), ("quick_drop", 0x494),
		("sprint_in", 0x4A8), ("sprint_loop", 0x4AC), ("sprint_out", 0x4B0), ("nvg_on", 0x4BC), ("nvg_off", 0x4C8),
		("alt_raise", 0x490), ("alt_drop", 0x48C),
	];

	static readonly (string Name, uint Offset)[] WeaponAnims =
	[
		("idle", 0x54), ("idle_empty", 0x58), ("fire", 0x5C), ("fire_last", 0x64), ("rechamber", 0x68), ("melee", 0x6C), ("melee_charge", 0x70),
		("reload", 0x74), ("reload_empty", 0x78), ("reload_start", 0x7C), ("reload_end", 0x80), ("raise", 0x84),
		("raise_first", 0x88), ("drop", 0x8C), ("quick_raise", 0x98), ("quick_drop", 0x9C), ("sprint_in", 0xA8), ("sprint_loop", 0xAC), ("sprint_out", 0xB0),
		("ads_fire", 0xC8), ("ads_fire_last", 0xCC), ("ads_rechamber", 0xD0), ("ads_up", 0xD4), ("ads_down", 0xD8), ("nvg_on", 0xC0), ("nvg_off", 0xC4),
		("hold_fire", 0x60), ("detonate", 0xBC), ("alt_raise", 0x90), ("alt_drop", 0x94),
	];

	static readonly (string Name, uint Offset)[] WeaponSounds =
	[
		("pickup", 0x188), ("fire", 0x1A4), ("fire_world", 0x1A0), ("fire_loop", 0x1AC), ("fire_stop", 0x1B4), ("fire_empty", 0x1C4),
		("reload", 0x1EC), ("raise", 0x254), ("raise_first", 0x25C), ("melee", 0x1D4), ("melee_world", 0x1D0),
		("nvg_on", 0x23C), ("nvg_on_world", 0x238), ("nvg_off", 0x244), ("nvg_off_world", 0x240),
		("pin", 0x19C), ("pin_world", 0x198), ("detonate", 0x234), ("detonate_world", 0x230),
		("alt_switch", 0x24C), ("alt_switch_world", 0x248),
		("flame_ready", 0x1CC), ("flame_start", 0x1D0), ("flame_loop", 0x1D4), ("flame_stop", 0x1D8),
	];

	/// <summary>The kinds of weapon, in the order the game numbers them, which ends with gas, bombs and mines.</summary>
	static readonly WeaponKind[] Kinds =
	[
		WeaponKind.Bullet, WeaponKind.Grenade, WeaponKind.Projectile, WeaponKind.Binoculars, WeaponKind.Bullet, WeaponKind.Grenade, WeaponKind.Grenade,
	];

	/// <summary>The classes of weapon, in the order the game numbers them.</summary>
	static readonly WeaponClass[] Classes =
	[
		WeaponClass.Rifle, WeaponClass.MachineGun, WeaponClass.Smg, WeaponClass.Spread, WeaponClass.Pistol, WeaponClass.Grenade,
		WeaponClass.RocketLauncher, WeaponClass.Turret, WeaponClass.NonPlayer, WeaponClass.MachineGun, WeaponClass.Item,
	];

	/// <summary>WeaponDef (0x9AC): strings, models and sound names by pointer, then settings. Times are milliseconds.</summary>
	public override WeaponData ReadWeapon( uint weapon )
	{
		string Text( uint offset ) { uint p = U32( weapon + offset ); return IsValid( p ) ? String( p ) : null; }
		string Asset( XAssetType type, uint offset ) { var name = NameOf( type, U32( weapon + offset ) ); return string.IsNullOrEmpty( name ) ? null : name.TrimStart( ',' ); }
		float Seconds( uint offset ) => I32( weapon + offset ) / 1000f;
		T Enum<T>( uint offset, int count ) where T : struct => (T)(object)Math.Clamp( I32( weapon + offset ), 0, count - 1 );

		var data = new WeaponData
		{
			Name = Text( 0 ),
			DisplayName = Text( 4 ),
			GunModel = Asset( XAssetType.XModel, 0xC ),
			HandModel = Asset( XAssetType.XModel, 0x4C ),
			WorldModel = Asset( XAssetType.XModel, 0x384 ),
			ProjectileModel = Asset( XAssetType.XModel, 0x680 ),
			KnifeModel = Asset( XAssetType.XModel, 0x3CC ),
			ClipModel = Asset( XAssetType.XModel, 0x3C4 ),
			ViewFlash = Asset( XAssetType.Fx, 0x17C ),
			WorldFlash = Asset( XAssetType.Fx, 0x180 ),
			ViewShell = Asset( XAssetType.Fx, 0x28C ),
			WorldShell = Asset( XAssetType.Fx, 0x290 ),
			ViewLastShell = Asset( XAssetType.Fx, 0x294 ),
			WorldLastShell = Asset( XAssetType.Fx, 0x298 ),
			HudIcon = Asset( XAssetType.Material, 0x3D8 ),
			KillIcon = Asset( XAssetType.Material, 0x610 ),
			Kind = Kinds[Math.Clamp( I32( weapon + 0x144 ), 0, Kinds.Length - 1 )],
			Class = Classes[Math.Clamp( I32( weapon + 0x148 ), 0, Classes.Length - 1 )],
			Inventory = Enum<WeaponInventory>( 0x154, 4 ),
			Fire = Enum<WeaponFire>( 0x158, 5 ),
			StartAmmo = I32( weapon + 0x3EC ),
			AmmoName = Text( 0x3F0 ),
			ClipName = Text( 0x3F8 ),
			MaxAmmo = I32( weapon + 0x404 ),
			ClipSize = I32( weapon + 0x408 ),
			ShotCount = I32( weapon + 0x40C ),
			Damage = I32( weapon + 0x420 ),
			PlayerDamage = I32( weapon + 0x42C ),
			MeleeDamage = I32( weapon + 0x430 ),
			MinDamage = I32( weapon + 0x914 ),
			MaxDamageRange = F32( weapon + 0x91C ),
			MinDamageRange = F32( weapon + 0x920 ),
			LocationDamage = Enumerable.Range( 0, 19 ).Select( i => F32( weapon + 0x930 + (uint)i * 4 ) ).ToArray(),
			MeleeDelay = Seconds( 0x43C ),
			MeleeTime = Seconds( 0x45C ),
			MeleeChargeDelay = Seconds( 0x440 ),
			MeleeChargeTime = Seconds( 0x460 ),
			QuickRaiseTime = Seconds( 0x498 ),
			QuickDropTime = Seconds( 0x494 ),
			// 1 for frags, 2 and 3 for the special grenades
			IsSpecial = I32( weapon + 0x174 ) != 1,
			GogglesOnTime = Seconds( 0x4BC ),
			GogglesOnBlack = Seconds( 0x4C0 ),
			GogglesOnPower = Seconds( 0x4C4 ),
			GogglesOffTime = Seconds( 0x4C8 ),
			GogglesOffPower = Seconds( 0x4CC ),
			GogglesOffBlack = Seconds( 0x4D0 ),
			FireTime = Seconds( 0x448 ),
			BulletRow = I32( weapon + 0x150 ) switch { 2 => 2, 3 => 6, 4 => 4, _ => 0 },
			BulletSound = I32( weapon + 0x150 ) switch { 2 => "bullet_large", 3 => "bullet_ap", _ => "bullet_small" },
			ReloadTime = Seconds( 0x464 ),
			ReloadEmptyTime = Seconds( 0x46C ),
			ReloadAddTime = Seconds( 0x470 ),
			ReloadStartTime = Seconds( 0x478 ),
			ReloadEndTime = Seconds( 0x480 ),
			DropTime = Seconds( 0x484 ),
			RaiseTime = Seconds( 0x488 ),
			FirstRaiseTime = Seconds( 0x49C ),
			SpreadMin = F32( weapon + 0x53C ),
			SpreadMax = F32( weapon + 0x548 ),
			SpreadDecay = F32( weapon + 0x554 ),
			SpreadFireAdd = F32( weapon + 0x558 ),
			CrouchSpreadMin = F32( weapon + 0x540 ),
			CrouchSpreadMax = F32( weapon + 0x54C ),
			SpreadTurnAdd = F32( weapon + 0x55C ),
			SpreadMoveAdd = F32( weapon + 0x560 ),
			CrouchSpreadDecay = F32( weapon + 0x564 ),
			AimFov = F32( weapon + 0x510 ),
			AimOverlay = Asset( XAssetType.Material, 0x51C ),
			AimOverlayWidth = F32( weapon + 0x52C ),
			AimOverlayHeight = F32( weapon + 0x530 ),
			AimInTime = Seconds( 0x570 ),
			AimOutTime = Seconds( 0x574 ),
			AimSpread = F32( weapon + 0x830 ),
			BoltAction = I32( weapon + 0x5D4 ) != 0,
			SegmentedReload = I32( weapon + 0x628 ) != 0,
			ExplosionRadius = I32( weapon + 0x650 ),
			ExplosionDamage = I32( weapon + 0x658 ),
			ProjectileSpeed = I32( weapon + 0x664 ),
			AltWeapon = Text( 0x638 ),
			AltRaiseTime = Seconds( 0x490 ),
			RocketModel = Asset( XAssetType.XModel, 0x3C8 ),
			RocketShownTime = Seconds( 0x468 ),
			AimToFire = I32( weapon + 0x5F8 ) != 0,
			FlameTable = I32( weapon + 0x144 ) == 4 ? Text( 0x994 ) : null,
			HeatRate = F32( weapon + 0x164 ),
			CoolRate = F32( weapon + 0x168 ),
			CoolEnough = F32( weapon + 0x16C ),
		};

		// how well someone who is no player shoots it at each share of 4000 units, at others like them and at players
		for ( uint i = 0; i < 2; i++ )
		{
			uint knots = U32( weapon + 0x888 + i * 4 );
			int count = I32( weapon + 0x898 + i * 4 );
			if ( IsValid( knots ) && count is > 0 and < 64 )
				data.AccuracyGraphs[i] = Enumerable.Range( 0, count ).Select( k => new Vector2( F32( knots + (uint)k * 8 ), F32( knots + (uint)k * 8 + 4 ) ) ).ToArray();
		}

		for ( uint i = 0; i < 5; i++ )
		{
			data.AimKick[i] = F32( weapon + 0x814 + i * 4 );
			data.HipKick[i] = F32( weapon + 0x85C + i * 4 );
		}
		data.ReticleSideSize = I32( weapon + 0x2A8 );
		data.ReticleMinOffset = I32( weapon + 0x2AC );
		data.ReticleSide = Asset( XAssetType.Material, 0x2A0 );
		data.ReticleCenter = Asset( XAssetType.Material, 0x29C );
		data.ReticleCenterSize = I32( weapon + 0x2A4 );
		data.ReticleSidePos = F32( weapon + 0x56C );
		data.AimCrosshairInFrac = F32( weapon + 0x7E4 );
		data.HasAim = I32( weapon + 0x5D8 ) != 0;
		data.AimOverlayed = I32( weapon + 0x524 ) != 0;
		for ( uint i = 0; i < 6; i++ )
		{
			data.HipSway[i] = F32( weapon + 0x598 + i * 4 );
			data.AimSway[i] = F32( weapon + 0x5B4 + i * 4 );
		}
		(data.AimIdle, data.HipIdle, data.AimIdleSpeed, data.HipIdleSpeed, data.CrouchIdle, data.ProneIdle) =
			(F32( weapon + 0x578 ), F32( weapon + 0x57C ), F32( weapon + 0x580 ), F32( weapon + 0x584 ), F32( weapon + 0x588 ), F32( weapon + 0x58C ));
		data.AimBob = F32( weapon + 0x534 );
		data.AimViewBob = F32( weapon + 0x538 );
		data.AimPitch = F32( weapon + 0x7E0 );
		data.AimGunKick[0] = I32( weapon + 0x7EC );
		data.HipGunKick[0] = I32( weapon + 0x834 );
		for ( uint i = 1; i < 10; i++ )
		{
			data.AimGunKick[i] = F32( weapon + 0x7EC + i * 4 );
			data.HipGunKick[i] = F32( weapon + 0x834 + i * 4 );
		}
		data.GunMaxPitch = F32( weapon + 0x590 );
		data.GunMaxYaw = F32( weapon + 0x594 );
		for ( uint i = 0; i < 3; i++ )
		{
			data.StandMove[i] = F32( weapon + 0x2B4 + i * 4 );
			data.StandRot[i] = F32( weapon + 0x2C0 + i * 4 );
			data.CrouchOffset[i] = F32( weapon + 0x2CC + i * 4 );
			data.CrouchMove[i] = F32( weapon + 0x2D8 + i * 4 );
			data.CrouchRot[i] = F32( weapon + 0x32C + i * 4 );
		}
		data.SprintMove = [F32( weapon + 0x308 ), F32( weapon + 0x30C ), F32( weapon + 0x310 )];
		data.SprintRot = [F32( weapon + 0x314 ), F32( weapon + 0x318 ), F32( weapon + 0x31C )];
		data.SprintBobAcross = F32( weapon + 0x320 );
		data.SprintBobUp = F32( weapon + 0x324 );
		data.SprintPace = F32( weapon + 0x328 );
		data.SprintIn = I32( weapon + 0x4A8 ) / 1000f;
		data.SprintOut = I32( weapon + 0x4B0 ) / 1000f;
		data.MoveRate = F32( weapon + 0x35C );
		data.StandMoveMinSpeed = F32( weapon + 0x364 );
		data.CrouchMoveMinSpeed = F32( weapon + 0x368 );
		data.RotRate = F32( weapon + 0x370 );
		data.StandRotMinSpeed = F32( weapon + 0x378 );
		data.CrouchRotMinSpeed = F32( weapon + 0x37C );

		foreach ( var (name, offset) in WeaponAnims )
		{
			var anim = Text( offset );
			if ( !string.IsNullOrEmpty( anim ) ) data.Anims[name] = anim;
		}
		foreach ( var (name, offset) in WeaponAnimTimes )
			if ( Seconds( offset ) is > 0 and var time ) data.AnimTimes[name] = time;

		// a sound is a pointer to the pointer to its alias name
		string SoundAt( uint at )
		{
			uint stub = U32( at );
			if ( !IsValid( stub, 4 ) ) return null;
			uint text = U32( stub );
			var alias = IsValid( text ) ? String( text ) : null;
			return string.IsNullOrEmpty( alias ) ? null : alias;
		}
		foreach ( var (name, offset) in WeaponSounds )
			if ( SoundAt( weapon + offset ) is { } alias ) data.Sounds[name] = alias;

		if ( data.Kind is WeaponKind.Grenade or WeaponKind.Projectile )
		{
			var thrown = new ThrowData
			{
				Model = data.ProjectileModel,
				Delay = Seconds( 0x438 ),
				DetonateDelay = Seconds( 0x444 ),
				Time = Seconds( 0x448 ),
				HoldTime = Seconds( 0x454 ),
				DetonateTime = Seconds( 0x458 ),
				Fuse = Seconds( 0x4D4 ),
				CooksOff = I32( weapon + 0x5E8 ) != 0,
				Radius = I32( weapon + 0x650 ),
				RadiusMin = I32( weapon + 0x654 ),
				InnerDamage = I32( weapon + 0x658 ),
				OuterDamage = I32( weapon + 0x65C ),
				ConeAngle = F32( weapon + 0x660 ),
				Speed = I32( weapon + 0x664 ),
				SpeedUp = I32( weapon + 0x668 ),
				SpeedForward = I32( weapon + 0x66C ),
				Trail = Asset( XAssetType.Fx, 0x7BC ),
				// fire and napalm, which are its own, go off like a grenade does
				Blast = I32( weapon + 0x684 ) is var blast and >= 0 and < 7 ? (BlastKind)blast : BlastKind.Grenade,
				BlastEffect = Asset( XAssetType.Fx, 0x688 ),
				BlastSound = SoundAt( weapon + 0x694 ),
				Sticks = Enum<Stickiness>( 0x6A8, 4 ),
				HasDetonator = I32( weapon + 0x6AC ) != 0,
				Timed = I32( weapon + 0x6B0 ) != 0,
				Tumbles = I32( weapon + 0x6B4 ) != 0,
				Breaks = data.Kind == WeaponKind.Grenade && I32( weapon + 0x6A4 ) != 0,
				HoldsStill = I32( weapon + 0x6BC ) != 0,
				// the table of effects goes by the weapon's kind of impact: see ReadImpacts for its rows
				ImpactRow = I32( weapon + 0x150 ) switch { 5 => 8, 6 or 7 => 9, 8 => 10, 9 => 11, 10 => 12, 11 => 13, _ => -1 },
			};
			uint bounce = U32( weapon + 0x270 );
			bool heard = IsValid( bounce, 31 * 4 );
			for ( uint i = 0; i < 29; i++ )
			{
				thrown.BounceAlong[i] = F32( weapon + 0x6C4 + i * 4 );
				thrown.BounceInto[i] = F32( weapon + 0x740 + i * 4 );
				if ( heard ) thrown.BounceSounds[i] = SoundAt( bounce + i * 4 );
			}

			// the mine is only a model to the game: its scripts have it wait, leap and go off, each mode's in its own way
			if ( data.Name == "mine_bouncing_betty_mp" )
				thrown.Leap = new LeapData { Radius = 150, Height = 36, ArmTime = 0.5f, Delay = 0.1f, Speed = 296, Time = 0.45f, Sound = "betty_activated", Trail = "weapon/bouncing_betty/fx_betty_trail" };
			else if ( data.Name == "mine_bouncing_betty" )
				thrown.Leap = new LeapData { Radius = 80, Height = 64, ArmTime = 2, Delay = 0.1f, Speed = 240, Time = 0.2f, Sound = "betty_activated", Trail = "weapon/bouncing_betty/fx_betty_trail" };

			if ( data.Kind == WeaponKind.Grenade ) data.Thrown = thrown;
			else
			{
				data.Launched = thrown;
				float life = F32( weapon + 0x674 );
				thrown.Flight = new FlightData
				{
					Rocket = data.Class != WeaponClass.Grenade,
					ActivateDistance = I32( weapon + 0x670 ),
					LifeTime = life > 0 ? Math.Min( life, 60 ) : 30,
					WanderTime = F32( weapon + 0x924 ),
					WanderTurn = F32( weapon + 0x928 ),
					WanderDistance = I32( weapon + 0x92C ),
					Sound = SoundAt( weapon + 0x194 ),
					DudEffect = Asset( XAssetType.Fx, 0x690 ),
					DudSound = SoundAt( weapon + 0x698 ),
				};
			}
		}

		data.IsGrenade = data.Thrown is not null && data.Inventory == WeaponInventory.Offhand;
		data.HeldModel = data.WorldModel;

		// multiplayer's weapons were left without goggles: they get what every campaign weapon has
		if ( data.GogglesOnTime <= 0 ) (data.GogglesOnTime, data.GogglesOnBlack, data.GogglesOnPower) = (1.5f, 0.6f, 1);
		if ( data.GogglesOffTime <= 0 ) (data.GogglesOffTime, data.GogglesOffPower, data.GogglesOffBlack) = (1.5f, 0.3f, 0.45f);
		data.Sounds.TryAdd( "nvg_on", "nightvision_wear_plr_default" );
		data.Sounds.TryAdd( "nvg_on_world", "nightvision_wear_npc_default" );
		data.Sounds.TryAdd( "nvg_off", "nightvision_remove_plr_default" );
		data.Sounds.TryAdd( "nvg_off_world", "nightvision_remove_npc_default" );

		// script strings: 8 tags to hide, then 16 animation event names and the 16 sounds they play
		for ( uint i = 0; i < 8; i++ )
		{
			var tag = ScriptString( U16( weapon + 0xE0 + i * 2 ) );
			if ( !string.IsNullOrEmpty( tag ) ) data.HideTags.Add( tag );
		}
		for ( uint i = 0; i < 16; i++ )
		{
			var note = ScriptString( U16( weapon + 0xF0 + i * 2 ) );
			var sound = ScriptString( U16( weapon + 0x118 + i * 2 ) );
			if ( !string.IsNullOrEmpty( note ) && !string.IsNullOrEmpty( sound ) ) data.NoteSounds[note] = sound;
		}
		return data;
	}

	/// <summary>
	/// The game's effects for something striking or going off at a surface: 16 rows by kind of impact, each with an effect
	/// for the 31 surfaces and then four for bodies. They are given in the order Call of Duty 4 has them, which leaves out
	/// shots under water and the surfaces only this game has, and then its shells of mortars and tanks.
	/// </summary>
	public override string[][] ReadImpacts()
	{
		foreach ( var (type, table) in Loaded )
		{
			if ( type != XAssetType.ImpactFx ) continue;
			uint entries = U32( table + 4 );
			if ( !IsValid( entries, 16 * 35 * 4 ) ) continue;
			int[] rows = [0, 1, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14];
			return rows.Select( row => Enumerable.Range( 0, 35 ).Where( i => i is not (29 or 30) )
				.Select( i => NameOf( XAssetType.Fx, U32( entries + (uint)(row * 35 + i) * 4 ) )?.TrimStart( ',' ) ).ToArray() ).ToArray();
		}
		return null;
	}
}
