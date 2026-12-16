using IWEngine.Formats;

namespace IWEngine.IW3;

sealed partial class IW3Zone
{
	/// <summary>The animations the game fits to a time of the weapon's, and where that is (its g_animRateOffsets).</summary>
	static readonly (string Name, uint Offset)[] WeaponAnimTimes =
	[
		("hold_fire", 0x378), ("melee", 0x380), ("melee_charge", 0x384), ("reload", 0x388), ("reload_empty", 0x390), ("reload_start", 0x398),
		("reload_end", 0x3A0), ("raise", 0x3A8), ("raise_first", 0x3BC), ("drop", 0x3A4), ("quick_raise", 0x3B8), ("quick_drop", 0x3B4),
		("sprint_in", 0x3C8), ("sprint_loop", 0x3CC), ("sprint_out", 0x3D0), ("nvg_on", 0x3D4), ("nvg_off", 0x3E0),
		("alt_raise", 0x3B0), ("alt_drop", 0x3AC),
	];

	static readonly (string Name, uint Offset)[] WeaponAnims =
	[
		("idle", 0x54), ("idle_empty", 0x58), ("fire", 0x5C), ("fire_last", 0x64), ("rechamber", 0x68), ("melee", 0x6C), ("melee_charge", 0x70),
		("reload", 0x74), ("reload_empty", 0x78), ("reload_start", 0x7C), ("reload_end", 0x80), ("raise", 0x84),
		("raise_first", 0x88), ("drop", 0x8C), ("quick_raise", 0x98), ("quick_drop", 0x9C), ("sprint_in", 0xA8), ("sprint_loop", 0xAC), ("sprint_out", 0xB0),
		("ads_fire", 0xC0), ("ads_fire_last", 0xC4), ("ads_rechamber", 0xC8), ("ads_up", 0xCC), ("ads_down", 0xD0), ("nvg_on", 0xB8), ("nvg_off", 0xBC),
		("hold_fire", 0x60), ("detonate", 0xB4), ("alt_raise", 0x90), ("alt_drop", 0x94),
	];

	static readonly (string Name, uint Offset)[] WeaponSounds =
	[
		("pickup", 0x158), ("fire", 0x174), ("fire_world", 0x170), ("fire_loop", 0x17C), ("fire_stop", 0x184), ("fire_empty", 0x194),
		("reload", 0x1B4), ("raise", 0x1F4), ("raise_first", 0x1FC), ("melee", 0x19C), ("melee_world", 0x198),
		("nvg_on", 0x1DC), ("nvg_on_world", 0x1D8), ("nvg_off", 0x1E4), ("nvg_off_world", 0x1E0),
		("pin", 0x16C), ("pin_world", 0x168), ("detonate", 0x1D4), ("detonate_world", 0x1D0),
		("alt_switch", 0x1EC), ("alt_switch_world", 0x1E8),
	];

	/// <summary>The classes of weapon, in the order the game numbers them.</summary>
	static readonly WeaponClass[] Classes =
	[
		WeaponClass.Rifle, WeaponClass.MachineGun, WeaponClass.Smg, WeaponClass.Spread, WeaponClass.Pistol, WeaponClass.Grenade,
		WeaponClass.RocketLauncher, WeaponClass.Turret, WeaponClass.NonPlayer, WeaponClass.Item,
	];

	/// <summary>WeaponDef (0x878): strings, models and sound names by pointer, then settings. Times are milliseconds.</summary>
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
			WorldModel = Asset( XAssetType.XModel, 0x2BC ),
			ProjectileModel = Asset( XAssetType.XModel, 0x584 ),
			KnifeModel = Asset( XAssetType.XModel, 0x304 ),
			ClipModel = Asset( XAssetType.XModel, 0x2FC ),
			ViewFlash = Asset( XAssetType.Fx, 0x14C ),
			WorldFlash = Asset( XAssetType.Fx, 0x150 ),
			ViewShell = Asset( XAssetType.Fx, 0x20C ),
			WorldShell = Asset( XAssetType.Fx, 0x210 ),
			ViewLastShell = Asset( XAssetType.Fx, 0x214 ),
			WorldLastShell = Asset( XAssetType.Fx, 0x218 ),
			HudIcon = Asset( XAssetType.Material, 0x30C ),
			KillIcon = Asset( XAssetType.Material, 0x518 ),
			Kind = Enum<WeaponKind>( 0x12C, 4 ),
			Class = Classes[Math.Clamp( I32( weapon + 0x130 ), 0, Classes.Length - 1 )],
			Inventory = Enum<WeaponInventory>( 0x13C, 4 ),
			Fire = Enum<WeaponFire>( 0x140, 5 ),
			StartAmmo = I32( weapon + 0x320 ),
			AmmoName = Text( 0x324 ),
			ClipName = Text( 0x32C ),
			MaxAmmo = I32( weapon + 0x334 ),
			ClipSize = I32( weapon + 0x338 ),
			ShotCount = I32( weapon + 0x33C ),
			Damage = I32( weapon + 0x34C ),
			PlayerDamage = I32( weapon + 0x350 ),
			MeleeDamage = I32( weapon + 0x354 ),
			MinDamage = I32( weapon + 0x800 ),
			MaxDamageRange = F32( weapon + 0x808 ),
			MinDamageRange = F32( weapon + 0x80C ),
			LocationDamage = Enumerable.Range( 0, 19 ).Select( i => F32( weapon + 0x81C + (uint)i * 4 ) ).ToArray(),
			MeleeDelay = Seconds( 0x360 ),
			MeleeTime = Seconds( 0x380 ),
			MeleeChargeDelay = Seconds( 0x364 ),
			MeleeChargeTime = Seconds( 0x384 ),
			QuickRaiseTime = Seconds( 0x3B8 ),
			QuickDropTime = Seconds( 0x3B4 ),
			// 1 for frags, 2 and 3 for the special grenades
			IsSpecial = I32( weapon + 0x144 ) != 1,
			GogglesOnTime = Seconds( 0x3D4 ),
			GogglesOnBlack = Seconds( 0x3D8 ),
			GogglesOnPower = Seconds( 0x3DC ),
			GogglesOffTime = Seconds( 0x3E0 ),
			GogglesOffPower = Seconds( 0x3E4 ),
			GogglesOffBlack = Seconds( 0x3E8 ),
			FireTime = Seconds( 0x36C ),
			BulletRow = I32( weapon + 0x138 ) switch { 2 => 2, 3 => 6, 4 => 4, _ => 0 },
			BulletSound = I32( weapon + 0x138 ) switch { 2 => "bullet_large", 3 => "bullet_ap", _ => "bullet_small" },
			ReloadTime = Seconds( 0x388 ),
			ReloadEmptyTime = Seconds( 0x390 ),
			ReloadAddTime = Seconds( 0x394 ),
			ReloadStartTime = Seconds( 0x398 ),
			ReloadEndTime = Seconds( 0x3A0 ),
			DropTime = Seconds( 0x3A4 ),
			RaiseTime = Seconds( 0x3A8 ),
			FirstRaiseTime = Seconds( 0x3BC ),
			SpreadMin = F32( weapon + 0x450 ),
			SpreadMax = F32( weapon + 0x45C ),
			SpreadDecay = F32( weapon + 0x468 ),
			SpreadFireAdd = F32( weapon + 0x46C ),
			CrouchSpreadMin = F32( weapon + 0x454 ),
			CrouchSpreadMax = F32( weapon + 0x460 ),
			SpreadTurnAdd = F32( weapon + 0x470 ),
			SpreadMoveAdd = F32( weapon + 0x474 ),
			CrouchSpreadDecay = F32( weapon + 0x478 ),
			AimFov = F32( weapon + 0x424 ),
			AimOverlay = Asset( XAssetType.Material, 0x430 ),
			AimOverlayWidth = F32( weapon + 0x440 ),
			AimOverlayHeight = F32( weapon + 0x444 ),
			AimInTime = Seconds( 0x484 ),
			AimOutTime = Seconds( 0x488 ),
			AimSpread = F32( weapon + 0x71C ),
			BoltAction = I32( weapon + 0x4E8 ) != 0,
			SegmentedReload = I32( weapon + 0x530 ) != 0,
			ExplosionRadius = I32( weapon + 0x554 ),
			ExplosionDamage = I32( weapon + 0x55C ),
			ProjectileSpeed = I32( weapon + 0x568 ),
			AltWeapon = Text( 0x53C ),
			AltRaiseTime = Seconds( 0x3B0 ),
			RocketModel = Asset( XAssetType.XModel, 0x300 ),
			RocketShownTime = Seconds( 0x38C ),
			AimToFire = I32( weapon + 0x504 ) != 0,
		};

		// how well someone who is no player shoots it at each share of 4000 units, at others like them and at players
		for ( uint i = 0; i < 2; i++ )
		{
			uint knots = U32( weapon + 0x774 + i * 4 );
			int count = I32( weapon + 0x784 + i * 4 );
			if ( IsValid( knots ) && count is > 0 and < 64 )
				data.AccuracyGraphs[i] = Enumerable.Range( 0, count ).Select( k => new Vector2( F32( knots + (uint)k * 8 ), F32( knots + (uint)k * 8 + 4 ) ) ).ToArray();
		}

		for ( uint i = 0; i < 5; i++ )
		{
			data.AimKick[i] = F32( weapon + 0x700 + i * 4 );
			data.HipKick[i] = F32( weapon + 0x748 + i * 4 );
		}
		data.ReticleSideSize = I32( weapon + 0x228 );
		data.ReticleMinOffset = I32( weapon + 0x22C );
		data.ReticleSide = Asset( XAssetType.Material, 0x220 );
		data.ReticleCenter = Asset( XAssetType.Material, 0x21C );
		data.ReticleCenterSize = I32( weapon + 0x224 );
		data.ReticleSidePos = F32( weapon + 0x480 );
		data.AimCrosshairInFrac = F32( weapon + 0x6D0 );
		data.HasAim = I32( weapon + 0x4EC ) != 0;
		data.AimOverlayed = I32( weapon + 0x438 ) != 0;
		for ( uint i = 0; i < 6; i++ )
		{
			data.HipSway[i] = F32( weapon + 0x4AC + i * 4 );
			data.AimSway[i] = F32( weapon + 0x4C8 + i * 4 );
		}
		(data.AimIdle, data.HipIdle, data.AimIdleSpeed, data.HipIdleSpeed, data.CrouchIdle, data.ProneIdle) =
			(F32( weapon + 0x48C ), F32( weapon + 0x490 ), F32( weapon + 0x494 ), F32( weapon + 0x498 ), F32( weapon + 0x49C ), F32( weapon + 0x4A0 ));
		data.AimBob = F32( weapon + 0x448 );
		data.AimViewBob = F32( weapon + 0x44C );
		data.AimPitch = F32( weapon + 0x6CC );
		data.AimGunKick[0] = I32( weapon + 0x6D8 );
		data.HipGunKick[0] = I32( weapon + 0x720 );
		for ( uint i = 1; i < 10; i++ )
		{
			data.AimGunKick[i] = F32( weapon + 0x6D8 + i * 4 );
			data.HipGunKick[i] = F32( weapon + 0x720 + i * 4 );
		}
		data.GunMaxPitch = F32( weapon + 0x4A4 );
		data.GunMaxYaw = F32( weapon + 0x4A8 );
		for ( uint i = 0; i < 3; i++ )
		{
			data.StandMove[i] = F32( weapon + 0x234 + i * 4 );
			data.StandRot[i] = F32( weapon + 0x240 + i * 4 );
			data.CrouchOffset[i] = F32( weapon + 0x24C + i * 4 );
			data.CrouchMove[i] = F32( weapon + 0x258 + i * 4 );
			data.CrouchRot[i] = F32( weapon + 0x264 + i * 4 );
		}
		data.MoveRate = F32( weapon + 0x294 );
		data.StandMoveMinSpeed = F32( weapon + 0x29C );
		data.CrouchMoveMinSpeed = F32( weapon + 0x2A0 );
		data.RotRate = F32( weapon + 0x2A8 );
		data.StandRotMinSpeed = F32( weapon + 0x2B0 );
		data.CrouchRotMinSpeed = F32( weapon + 0x2B4 );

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
				Delay = Seconds( 0x35C ),
				DetonateDelay = Seconds( 0x368 ),
				Time = Seconds( 0x36C ),
				HoldTime = Seconds( 0x378 ),
				DetonateTime = Seconds( 0x37C ),
				Fuse = Seconds( 0x3EC ),
				CooksOff = I32( weapon + 0x4FC ) != 0,
				Radius = I32( weapon + 0x554 ),
				RadiusMin = I32( weapon + 0x558 ),
				InnerDamage = I32( weapon + 0x55C ),
				OuterDamage = I32( weapon + 0x560 ),
				ConeAngle = F32( weapon + 0x564 ),
				Speed = I32( weapon + 0x568 ),
				SpeedUp = I32( weapon + 0x56C ),
				SpeedForward = I32( weapon + 0x570 ),
				Trail = Asset( XAssetType.Fx, 0x6A8 ),
				Blast = Enum<BlastKind>( 0x588, 7 ),
				BlastEffect = Asset( XAssetType.Fx, 0x58C ),
				BlastSound = SoundAt( weapon + 0x598 ),
				Sticks = Enum<Stickiness>( 0x5A4, 4 ),
				HasDetonator = I32( weapon + 0x5A8 ) != 0,
				Timed = I32( weapon + 0x5AC ) != 0,
				Tumbles = I32( weapon + 0x5B0 ) != 0,
				HoldsStill = I32( weapon + 0x5B8 ) != 0,
				// the game's table of effects goes by the weapon's kind of impact
				ImpactRow = I32( weapon + 0x138 ) switch { 5 => 8, 6 => 9, 7 => 10, 8 => 11, _ => -1 },
			};
			uint bounce = U32( weapon + 0x208 );
			bool heard = IsValid( bounce, 29 * 4 );
			for ( uint i = 0; i < 29; i++ )
			{
				thrown.BounceAlong[i] = F32( weapon + 0x5C0 + i * 4 );
				thrown.BounceInto[i] = F32( weapon + 0x634 + i * 4 );
				if ( heard ) thrown.BounceSounds[i] = SoundAt( bounce + i * 4 );
			}

			if ( data.Kind == WeaponKind.Grenade ) data.Thrown = thrown;
			else
			{
				data.Launched = thrown;
				float life = F32( weapon + 0x578 );
				thrown.Flight = new FlightData
				{
					Rocket = data.Class != WeaponClass.Grenade,
					ActivateDistance = I32( weapon + 0x574 ),
					LifeTime = life > 0 ? Math.Min( life, 60 ) : 30,
					WanderTime = F32( weapon + 0x810 ),
					WanderTurn = F32( weapon + 0x814 ),
					WanderDistance = I32( weapon + 0x818 ),
					Sound = SoundAt( weapon + 0x164 ),
					DudEffect = Asset( XAssetType.Fx, 0x594 ),
					DudSound = SoundAt( weapon + 0x59C ),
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
			var tag = ScriptString( U16( weapon + 0xD8 + i * 2 ) );
			if ( !string.IsNullOrEmpty( tag ) ) data.HideTags.Add( tag );
		}
		for ( uint i = 0; i < 16; i++ )
		{
			var note = ScriptString( U16( weapon + 0xE8 + i * 2 ) );
			var sound = ScriptString( U16( weapon + 0x108 + i * 2 ) );
			if ( !string.IsNullOrEmpty( note ) && !string.IsNullOrEmpty( sound ) ) data.NoteSounds[note] = sound;
		}
		return data;
	}

	/// <summary>
	/// The game's effects for something striking or going off at a surface: 12 rows by kind of impact, each with an effect
	/// for the 29 surfaces and then four for bodies.
	/// </summary>
	public override string[][] ReadImpacts()
	{
		foreach ( var (type, table) in Loaded )
		{
			if ( type != XAssetType.ImpactFx ) continue;
			uint entries = U32( table + 4 );
			if ( !IsValid( entries, 12 * 33 * 4 ) ) continue;
			return Enumerable.Range( 0, 12 ).Select( row => Enumerable.Range( 0, 33 ).Select( i =>
				NameOf( XAssetType.Fx, U32( entries + (uint)(row * 33 + i) * 4 ) )?.TrimStart( ',' ) ).ToArray() ).ToArray();
		}
		return null;
	}

	/// <summary>
	/// The sound files of a sound alias list: 0x5C byte entries, each with a file at +16 that is either a sound loaded
	/// with the zone or a streamed file's directory and name.
	/// </summary>
	public override List<string> ReadSoundAlias( uint list )
	{
		var files = new List<string>();
		uint aliases = U32( list + 4 );
		int count = I32( list + 8 );
		if ( count <= 0 || count > 256 || !IsValid( aliases, 0x5C * count ) ) return files;

		for ( uint i = 0; i < count; i++ )
			if ( SoundAliasFile( aliases + i * 0x5C ) is { } path ) files.Add( path );
		return files;
	}

	string SoundAliasFile( uint alias )
	{
		uint file = U32( alias + 16 );
		if ( !IsValid( file, 12 ) ) return null;
		string path;
		if ( U8( file ) == 1 )
		{
			path = NameOf( XAssetType.LoadedSound, U32( file + 4 ) )?.TrimStart( ',' );
		}
		else
		{
			uint dir = U32( file + 4 ), name = U32( file + 8 );
			path = IsValid( name ) ? String( name ) : null;
			if ( path is not null && IsValid( dir ) && String( dir ) is { Length: > 0 } d ) path = d + "/" + path;
		}
		return string.IsNullOrEmpty( path ) ? null : path.Replace( '\\', '/' );
	}
}
