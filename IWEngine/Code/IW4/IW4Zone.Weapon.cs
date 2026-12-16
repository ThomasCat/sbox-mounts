using IWEngine.Formats;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	TracerData ReadTracer( uint tracer )
	{
		if ( !IsValid( tracer, 0x78 ) ) return null;
		var data = new TracerData
		{
			Material = NameOf( XAssetType.Material, U32( tracer + 8 ) ),
			Every = I32( tracer + 0x10 ),
			Speed = F32( tracer + 0x14 ),
			Length = F32( tracer + 0x18 ),
			Width = F32( tracer + 0x1C ),
			Colors = new float[5][],
		};
		for ( uint i = 0; i < 5; i++ )
		{
			uint at = tracer + 0x28 + i * 16;
			data.Colors[i] = [F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 )];
		}
		return data.Every > 0 && data.Speed > 0 ? data : null;
	}

	/// <summary>The kinds of weapon, in the order the game numbers them. Of the rest, it has every class, use and way of firing there is.</summary>
	static readonly WeaponKind[] Kinds = [WeaponKind.Bullet, WeaponKind.Grenade, WeaponKind.Projectile, WeaponKind.RiotShield];

	/// <summary>The places of the animations among a weapon's 37.</summary>
	static readonly (string Name, uint Index)[] WeaponAnims =
	[
		("idle", 1), ("idle_empty", 2), ("fire", 3), ("fire_last", 5), ("rechamber", 6), ("melee", 7), ("melee_charge", 8), ("reload", 9),
		("reload_empty", 10), ("reload_start", 11), ("reload_end", 12), ("raise", 13), ("raise_first", 14), ("drop", 16),
		("quick_raise", 19), ("quick_drop", 20),
		("sprint_in", 23), ("sprint_loop", 24), ("sprint_out", 25),
		("ads_fire", 32), ("ads_fire_last", 33), ("ads_rechamber", 34), ("ads_up", 35), ("ads_down", 36),
		("hold_fire", 4), ("detonate", 29), ("nvg_on", 30), ("nvg_off", 31), ("alt_raise", 17), ("alt_drop", 18),
	];

	/// <summary>Where a weapon has the times its animations are made to last (GetWeaponAnimRate), all but the first raise's.</summary>
	static readonly (string Name, uint Offset)[] WeaponAnimTimes =
	[
		("melee", 0x3AC), ("reload", 0x3B4), ("reload_empty", 0x3BC), ("reload_start", 0x3C4), ("reload_end", 0x3CC), ("drop", 0x3D0),
		("raise", 0x3D4), ("sprint_in", 0x3F0), ("sprint_loop", 0x3F4), ("sprint_out", 0x3F8),
		("melee_charge", 0x3B0), ("quick_raise", 0x3E0), ("quick_drop", 0x3DC), ("hold_fire", 0x3A4), ("detonate", 0x3A8),
	];

	static readonly (string Name, uint Offset)[] WeaponSounds =
	[
		("pickup", 0x80), ("fire", 0xC0), ("fire_world", 0xB8), ("fire_loop", 0xD8), ("fire_stop", 0xE8), ("fire_empty", 0x108),
		("reload", 0x148), ("raise", 0x1C8), ("raise_first", 0x1D8),
		("melee", 0x118), ("melee_world", 0x110), ("nvg_on", 0x198), ("nvg_on_world", 0x190), ("nvg_off", 0x1A8), ("nvg_off_world", 0x1A0),
		("pin", 0xB0), ("pin_world", 0xA8), ("detonate", 0x188), ("detonate_world", 0x180),
	];

	/// <summary>
	/// A weapon is in two parts: what its attachments change (0xA0), which points at +8 to the settings it shares with the
	/// others of its kind (0x890). Strings, models and sound names are by pointer. Times are milliseconds.
	/// </summary>
	public override WeaponData ReadWeapon( uint variant )
	{
		uint weapon = U32( variant + 8 );
		var data = new WeaponData { Name = String( U32( variant ) ) };
		if ( !IsValid( weapon, 0x890 ) ) return data;

		string Text( uint at ) { uint p = U32( at ); return IsValid( p ) ? String( p ) : null; }
		string Asset( XAssetType type, uint at ) { var name = NameOf( type, U32( at ) ); return string.IsNullOrEmpty( name ) ? null : name; }
		// guns and their models in the world are lists of 16, one for each camouflage
		string Model( uint at ) { uint list = U32( at ); return IsValid( list, 8 ) ? Asset( XAssetType.XModel, list ) : null; }
		float Seconds( uint at ) => I32( at ) / 1000f;
		T Enum<T>( uint offset, int count ) where T : struct => (T)(object)Math.Clamp( I32( weapon + offset ), 0, count - 1 );
		float F( uint offset ) => F32( weapon + offset );
		int I( uint offset ) => I32( weapon + offset );

		// what attachments change
		data.DisplayName = Text( variant + 0x10 );
		data.AimFov = F32( variant + 0x28 );
		data.AimInTime = Seconds( variant + 0x2C );
		data.AimOutTime = Seconds( variant + 0x30 );
		data.ClipSize = I32( variant + 0x34 );
		data.FireTime = Seconds( variant + 0x3C );
		data.AimKick[4] = F32( variant + 0x48 );
		data.HipKick[4] = F32( variant + 0x4C );
		data.AltWeapon = Text( variant + 0x50 ) is { Length: > 0 } other ? other : null;
		data.AltRaiseTime = Seconds( variant + 0x5C );
		data.KillIcon = Asset( XAssetType.Material, variant + 0x60 );
		data.FirstRaiseTime = Seconds( variant + 0x74 );

		data.GunModel = Model( weapon + 8 );
		data.HandModel = Asset( XAssetType.XModel, weapon + 0x10 );
		data.WorldModel = Model( weapon + 0x2E0 );
		data.ProjectileModel = Asset( XAssetType.XModel, weapon + 0x580 );
		data.Kind = Kinds[Math.Clamp( I( 0x54 ), 0, Kinds.Length - 1 )];
		data.Class = Enum<WeaponClass>( 0x58, 12 );
		data.Inventory = Enum<WeaponInventory>( 0x60, 6 );
		data.Fire = Enum<WeaponFire>( 0x64, 6 );
		data.ViewFlash = Asset( XAssetType.Fx, weapon + 0x70 );
		data.WorldFlash = Asset( XAssetType.Fx, weapon + 0x78 );
		data.ViewShell = Asset( XAssetType.Fx, weapon + 0x200 );
		data.WorldShell = Asset( XAssetType.Fx, weapon + 0x208 );
		data.ViewLastShell = Asset( XAssetType.Fx, weapon + 0x210 );
		data.WorldLastShell = Asset( XAssetType.Fx, weapon + 0x218 );
		data.HudIcon = Asset( XAssetType.Material, weapon + 0x308 );
		data.StartAmmo = I( 0x338 );
		data.AmmoName = Text( weapon + 0x340 );
		data.ClipName = Text( weapon + 0x350 );
		data.MaxAmmo = I( 0x35C );
		data.ShotCount = I( 0x360 );
		data.Damage = I( 0x378 );
		data.PlayerDamage = I( 0x37C );
		data.MeleeDamage = I( 0x380 );
		data.ClipModel = Asset( XAssetType.XModel, weapon + 0x2E8 );
		for ( uint i = 0; i < 2; i++ )
		{
			uint knots = U32( weapon + 0x6B0 + i * 8 );
			int count = U16( variant + 0x84 + i * 2 );
			if ( count is > 0 and < 64 && IsValid( knots, count * 8 ) )
				data.AccuracyGraphs[i] = Enumerable.Range( 0, count ).Select( k => new Vector2( F32( knots + (uint)k * 8 ), F32( knots + (uint)k * 8 + 4 ) ) ).ToArray();
		}
		data.MinDamage = I( 0x750 );
		data.MaxDamageRange = F( 0x758 );
		data.MinDamageRange = F( 0x75C );
		uint parts = U32( weapon + 0x770 );
		data.LocationDamage = Enumerable.Range( 0, 19 ).Select( i => IsValid( parts, 4 * 20 ) ? F32( parts + (uint)i * 4 ) : 1 ).ToArray();
		data.RocketModel = Asset( XAssetType.XModel, weapon + 0x2F0 );
		data.RocketShownTime = Seconds( weapon + 0x3B8 );
		data.AimToFire = U8( weapon + 0x86D ) != 0;
		data.ReloadTime = Seconds( weapon + 0x3B4 );
		data.ReloadEmptyTime = Seconds( weapon + 0x3BC );
		data.ReloadAddTime = Seconds( weapon + 0x3C0 );
		data.ReloadStartTime = Seconds( weapon + 0x3C4 );
		data.ReloadEndTime = Seconds( weapon + 0x3CC );
		data.DropTime = Seconds( weapon + 0x3D0 );
		data.RaiseTime = Seconds( weapon + 0x3D4 );
		data.ExplosionRadius = I( 0x544 );
		data.ExplosionDamage = I( 0x54C );
		data.ExplosionMinDamage = I( 0x550 );
		data.ShellTrail = Asset( XAssetType.Fx, weapon + 0x5D0 );
		data.ShellBlast = Asset( XAssetType.Fx, weapon + 0x590 );
		int kindOfImpact = I32( variant + 0x38 );
		data.ImpactKind = kindOfImpact;
		data.BulletRow = kindOfImpact switch { 1 => 0, 5 or 6 => 5, _ => 2 };
		data.BulletSound = kindOfImpact switch { 2 => "bullet_large", 3 or 4 => "bullet_ap", _ => "bullet_small" };
		data.ProjectileSpeed = I( 0x560 );
		// 1 for frags, 2 and 3 for the special grenades, 4 for the knife and 5 for the rest
		data.IsSpecial = I( 0x68 ) is 2 or 3;
		data.KnifeModel = Asset( XAssetType.XModel, weapon + 0x2F8 );
		data.MeleeDelay = Seconds( weapon + 0x38C );
		data.MeleeChargeDelay = Seconds( weapon + 0x390 );
		data.MeleeTime = Seconds( weapon + 0x3AC );
		data.MeleeChargeTime = Seconds( weapon + 0x3B0 );
		data.QuickDropTime = Seconds( weapon + 0x3DC );
		data.QuickRaiseTime = Seconds( weapon + 0x3E0 );
		data.GogglesOnTime = Seconds( weapon + 0x408 );
		data.GogglesOnBlack = Seconds( weapon + 0x40C );
		data.GogglesOnPower = Seconds( weapon + 0x410 );
		data.GogglesOffTime = Seconds( weapon + 0x414 );
		data.GogglesOffPower = Seconds( weapon + 0x418 );
		data.GogglesOffBlack = Seconds( weapon + 0x41C );

		data.ReticleSide = Asset( XAssetType.Material, weapon + 0x228 );
		data.ReticleCenter = Asset( XAssetType.Material, weapon + 0x220 );
		data.ReticleCenterSize = I( 0x230 );
		data.ReticleSideSize = I( 0x234 );
		data.ReticleMinOffset = I( 0x238 );
		data.ReticleSidePos = F( 0x4C0 );
		data.AimOverlay = Asset( XAssetType.Material, weapon + 0x450 );
		data.AimOverlayed = data.AimOverlay is not null;
		data.AimOverlayWidth = F( 0x478 );
		data.AimOverlayHeight = F( 0x47C );
		data.AimBob = F( 0x488 );
		data.AimViewBob = F( 0x48C );
		data.SpreadMin = F( 0x490 );
		data.SpreadMax = F( 0x49C );
		data.SpreadDecay = F( 0x4A8 );
		data.SpreadFireAdd = F( 0x4AC );
		data.CrouchSpreadMin = F( 0x494 );
		data.CrouchSpreadMax = F( 0x4A0 );
		data.SpreadTurnAdd = F( 0x4B0 );
		data.SpreadMoveAdd = F( 0x4B4 );
		data.CrouchSpreadDecay = F( 0x4B8 );
		data.AimSpread = F( 0x654 );
		data.AimPitch = F( 0x608 );
		data.AimCrosshairInFrac = F( 0x60C );
		(data.AimIdle, data.HipIdle, data.AimIdleSpeed, data.HipIdleSpeed, data.CrouchIdle, data.ProneIdle) = (F( 0x4C4 ), F( 0x4C8 ), F( 0x4CC ), F( 0x4D0 ), F( 0x4D4 ), F( 0x4D8 ));
		data.GunMaxPitch = F( 0x4DC );
		data.GunMaxYaw = F( 0x4E0 );
		for ( uint i = 0; i < 6; i++ )
		{
			data.HipSway[i] = F( 0x4E4 + i * 4 );
			data.AimSway[i] = F( 0x500 + i * 4 );
		}
		for ( uint i = 0; i < 4; i++ )
		{
			data.AimKick[i] = F( 0x63C + i * 4 );
			data.HipKick[i] = F( 0x680 + i * 4 );
		}
		data.AimGunKick[0] = I( 0x614 );
		data.HipGunKick[0] = I( 0x658 );
		for ( uint i = 1; i < 10; i++ )
		{
			data.AimGunKick[i] = F( 0x614 + i * 4 );
			data.HipGunKick[i] = F( 0x658 + i * 4 );
		}
		for ( uint i = 0; i < 3; i++ )
		{
			data.StandMove[i] = F( 0x240 + i * 4 );
			data.StandRot[i] = F( 0x24C + i * 4 );
			data.CrouchOffset[i] = F( 0x270 + i * 4 );
			data.CrouchMove[i] = F( 0x27C + i * 4 );
			data.CrouchRot[i] = F( 0x288 + i * 4 );
		}
		data.MoveRate = F( 0x2B8 );
		data.StandMoveMinSpeed = F( 0x2C0 );
		data.CrouchMoveMinSpeed = F( 0x2C4 );
		data.RotRate = F( 0x2CC );
		data.StandRotMinSpeed = F( 0x2D4 );
		data.CrouchRotMinSpeed = F( 0x2D8 );
		// switches, a byte each
		data.BoltAction = U8( weapon + 0x866 ) != 0;
		data.HasAim = U8( weapon + 0x867 ) != 0;
		data.SegmentedReload = U8( weapon + 0x876 ) != 0;

		uint anims = U32( variant + 0x20 );
		if ( IsValid( anims, 8 * 37 ) )
		{
			foreach ( var (name, index) in WeaponAnims )
			{
				var anim = Text( anims + index * 8 );
				if ( !string.IsNullOrEmpty( anim ) ) data.Anims[name] = anim;
			}
		}

		foreach ( var (name, offset) in WeaponAnimTimes )
			if ( Seconds( weapon + offset ) is > 0 and var time ) data.AnimTimes[name] = time;
		if ( data.AltRaiseTime > 0 ) data.AnimTimes["alt_raise"] = data.AltRaiseTime;
		if ( data.FirstRaiseTime > 0 ) data.AnimTimes["raise_first"] = data.FirstRaiseTime;

		// a sound is a pointer to the pointer to its alias name
		string SoundAt( uint at )
		{
			uint stub = U32( at );
			return IsValid( stub, 8 ) && Text( stub ) is { Length: > 0 } alias ? alias : null;
		}
		data.ShellSound = SoundAt( weapon + 0x5A0 );
		data.Tracer = ReadTracer( U32( weapon + 0x788 ) );
		foreach ( var (name, offset) in WeaponSounds )
			if ( SoundAt( weapon + offset ) is { } alias ) data.Sounds[name] = alias;

		if ( data.Kind is WeaponKind.Grenade or WeaponKind.Projectile )
		{
			var thrown = new ThrowData
			{
				Model = data.ProjectileModel,
				Delay = Seconds( weapon + 0x388 ),
				DetonateDelay = Seconds( weapon + 0x394 ),
				Time = data.FireTime,
				HoldTime = Seconds( weapon + 0x3A4 ),
				DetonateTime = Seconds( weapon + 0x3A8 ),
				Fuse = Seconds( weapon + 0x420 ),
				Radius = I( 0x544 ),
				RadiusMin = I( 0x548 ),
				InnerDamage = I( 0x54C ),
				OuterDamage = I( 0x550 ),
				ConeAngle = F( 0x554 ),
				Trail = data.ShellTrail,
				Speed = I( 0x560 ),
				SpeedUp = I( 0x564 ),
				SpeedForward = I( 0x568 ),
				Blast = Enum<BlastKind>( 0x588, 7 ),
				BlastEffect = Asset( XAssetType.Fx, weapon + 0x590 ),
				BlastSound = SoundAt( weapon + 0x5A0 ),
				Sticks = I( 0x5B0 ) switch { 1 => Stickiness.All, 2 => Stickiness.Ground, 4 => Stickiness.GroundWithYaw, _ => Stickiness.None },
				CooksOff = U8( weapon + 0x86A ) != 0,
				SticksToPeople = U8( weapon + 0x87C ) != 0,
				HasDetonator = U8( weapon + 0x87D ) != 0,
				Timed = U8( weapon + 0x87F ) != 0,
				Tumbles = U8( weapon + 0x880 ) != 0,
				HoldsStill = U8( weapon + 0x882 ) != 0,
				// the game's table of effects goes by the weapon's kind of impact
				ImpactRow = kindOfImpact is >= 7 and <= 10 ? kindOfImpact - 7 + BounceRow : -1,
			};
			uint along = U32( weapon + 0x5C0 ), into = U32( weapon + 0x5C8 ), heard = U32( weapon + 0x1F8 );
			for ( uint i = 0; i < thrown.BounceAlong.Length; i++ )
			{
				if ( IsValid( along, 31 * 4 ) ) thrown.BounceAlong[i] = F32( along + i * 4 );
				if ( IsValid( into, 31 * 4 ) ) thrown.BounceInto[i] = F32( into + i * 4 );
				if ( IsValid( heard, 31 * 8 ) ) thrown.BounceSounds[i] = SoundAt( heard + i * 8 );
			}

			if ( data.Kind == WeaponKind.Grenade ) data.Thrown = thrown;
			else
			{
				data.Launched = thrown;
				float life = F( 0x570 );
				thrown.Flight = new FlightData
				{
					Rocket = data.Class != WeaponClass.Grenade,
					ActivateDistance = I( 0x56C ),
					LifeTime = life > 0 ? Math.Min( life, 60 ) : 30,
					WanderTime = F( 0x760 ),
					WanderTurn = F( 0x764 ),
					WanderDistance = I( 0x768 ),
					Sound = SoundAt( weapon + 0xA0 ),
					DudEffect = Asset( XAssetType.Fx, weapon + 0x598 ),
					DudSound = SoundAt( weapon + 0x5A8 ),
				};
			}
		}

		data.IsGrenade = data.Thrown is { Timed: true };
		data.HeldModel = data.IsGrenade && data.Thrown.Model is not null ? data.Thrown.Model : data.WorldModel;

		// multiplayer's weapons were left without goggles: they get what every campaign weapon has
		if ( data.GogglesOnPower <= 0 ) (data.GogglesOnTime, data.GogglesOnBlack, data.GogglesOnPower) = (1.5f, 0.6f, 1);
		if ( data.GogglesOffPower <= 0 ) (data.GogglesOffTime, data.GogglesOffPower, data.GogglesOffBlack) = (1.5f, 0.3f, 0.45f);
		data.Sounds.TryAdd( "nvg_on", "nightvision_wear_plr_default" );
		data.Sounds.TryAdd( "nvg_on_world", "nightvision_wear_npc_default" );
		data.Sounds.TryAdd( "nvg_off", "nightvision_remove_plr_default" );
		data.Sounds.TryAdd( "nvg_off_world", "nightvision_remove_npc_default" );

		// script strings: up to 32 tags to hide, then 16 animation event names and the 16 sounds they play
		uint hidden = U32( variant + 0x18 ), notes = U32( weapon + 0x30 ), played = U32( weapon + 0x38 );
		for ( uint i = 0; i < 32 && IsValid( hidden, 2 * 32 ); i++ )
		{
			var tag = ScriptString( U16( hidden + i * 2 ) );
			if ( !string.IsNullOrEmpty( tag ) ) data.HideTags.Add( tag );
		}
		for ( uint i = 0; i < 16 && IsValid( notes, 2 * 16 ) && IsValid( played, 2 * 16 ); i++ )
		{
			var note = ScriptString( U16( notes + i * 2 ) );
			var sound = ScriptString( U16( played + i * 2 ) );
			if ( !string.IsNullOrEmpty( note ) && !string.IsNullOrEmpty( sound ) ) data.NoteSounds[note] = sound;
		}

		// a grenade's animations sound its pin and its throw to the thrower; what they leave out is what everyone hears
		foreach ( var role in (string[])["pin", "fire"] )
			if ( data.IsGrenade && !data.NoteSounds.Keys.Any( n => n.Contains( $"_{role}_" ) ) && data.Sounds.TryGetValue( role + "_world", out var everyone )
				&& !(everyone.EndsWith( "_npc" ) && data.NoteSounds.ContainsValue( everyone[..^4] + "_plr" )) ) data.Sounds.TryAdd( role, everyone );
		return data;
	}

	/// <summary>
	/// <summary>The rows of effects for a grenade's bounce; its blast, a rocket's and a dud's come after it.</summary>
	public const int BounceRow = 11;
	const int ImpactRows = 15, ImpactColumns = 35;

	/// <summary>
	/// The game's effects for something striking or going off at a surface: 15 rows by kind of impact, each with an effect
	/// for the 31 surfaces and then four for bodies.
	/// </summary>
	public override string[][] ReadImpacts()
	{
		foreach ( var (type, table) in Loaded )
		{
			if ( type != XAssetType.ImpactFx ) continue;
			uint entries = U32( table + 8 );
			if ( !IsValid( entries, ImpactRows * ImpactColumns * 8 ) ) continue;
			return Enumerable.Range( 0, ImpactRows ).Select( row => Enumerable.Range( 0, ImpactColumns ).Select( i =>
				NameOf( XAssetType.Fx, U32( entries + (uint)(row * ImpactColumns + i) * 8 ) )?.TrimStart( ',' ) ).ToArray() ).ToArray();
		}
		return null;
	}

	/// <summary>
	/// The sound files of a sound alias list: 0x88 byte entries, each with a file at +0x28 that is either a sound loaded
	/// with the zone or a streamed file's directory and name.
	/// </summary>
	public override List<string> ReadSoundAlias( uint list )
	{
		var files = new List<string>();
		uint aliases = U32( list + 8 );
		int count = I32( list + 0x10 );
		if ( count <= 0 || count > 256 || !IsValid( aliases, 0x88 * count ) ) return files;

		for ( uint i = 0; i < count; i++ )
			if ( SoundAliasFile( aliases + i * 0x88 ) is { } path ) files.Add( path );
		return files;
	}

	string SoundAliasFile( uint alias )
	{
		uint file = U32( alias + 0x28 );
		if ( !IsValid( file, 0x18 ) ) return null;
		string path;
		if ( U8( file ) == 1 )
		{
			path = NameOf( XAssetType.LoadedSound, U32( file + 8 ) )?.TrimStart( ',' );
		}
		else
		{
			uint dir = U32( file + 8 ), name = U32( file + 0x10 );
			path = IsValid( name ) ? String( name ) : null;
			if ( path is not null && IsValid( dir ) && String( dir ) is { Length: > 0 } d ) path = d + "/" + path;
		}
		return string.IsNullOrEmpty( path ) ? null : path.Replace( '\\', '/' );
	}
}
