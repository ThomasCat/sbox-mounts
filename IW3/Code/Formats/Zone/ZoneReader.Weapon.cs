namespace IW3.Formats;

public enum WeaponKind { Bullet, Grenade, Projectile, Binoculars }
public enum WeaponClass { Rifle, MachineGun, Smg, Spread, Pistol, Grenade, RocketLauncher, Turret, NonPlayer, Item }
public enum WeaponInventory { Primary, Offhand, Item, AltMode }
public enum WeaponFire { FullAuto, SingleShot, Burst2, Burst3, Burst4 }

/// <summary>What a thrown weapon does when its time is up.</summary>
public enum BlastKind { Grenade, Rocket, Flashbang, None, Dud, Smoke, Heavy }
/// <summary>What a thrown weapon stays on: nothing, anything, the ground, or the ground facing the way it was thrown.</summary>
public enum Stickiness { None, All, Ground, GroundWithYaw }

/// <summary>How a grenade or an explosive charge is thrown, flies and goes off. Times in seconds, angles in degrees.</summary>
public sealed class ThrowData
{
	public string Model;
	/// <summary>How long the pin takes, how long after letting go it leaves the hand, and how long the throw takes.</summary>
	public float HoldTime, Delay, Time;
	/// <summary>How long it lasts, whether that runs out in the hand too, and whether it goes on running once it lies still.</summary>
	public float Fuse;
	public bool CooksOff, Timed;
	/// <summary>Set off by its thrower: how long after the trigger is pulled, and how long that takes.</summary>
	public bool HasDetonator;
	public float DetonateDelay, DetonateTime;
	/// <summary>How fast it is thrown: the way the thrower looks, straight up, and level.</summary>
	public float Speed, SpeedUp, SpeedForward;
	/// <summary>Whether it turns over as it flies, and whether its thrower cannot move while throwing it.</summary>
	public bool Tumbles, HoldsStill;
	public Stickiness Sticks;
	/// <summary>The damage of its blast in the middle and at its radius, and the radius a flash is at its full within.</summary>
	public int InnerDamage, OuterDamage, Radius, RadiusMin;
	/// <summary>How far off straight ahead its blast reaches.</summary>
	public float ConeAngle;
	public BlastKind Blast;
	/// <summary>Which row of the game's effects for each surface it uses, or -1 for none.</summary>
	public int ImpactRow;
	public string BlastEffect, BlastSound;
	/// <summary>For each surface, the share of its speed it keeps sliding along it and striking it square, and the sound.</summary>
	public float[] BounceAlong = new float[29], BounceInto = new float[29];
	public string[] BounceSounds = new string[29];
}

public sealed class WeaponData
{
	/// <summary>Set for a weapon that is thrown.</summary>
	public ThrowData Thrown;
	public string Name, DisplayName, GunModel, HandModel, WorldModel, AmmoName, ClipName, HudIcon, KillIcon, ProjectileModel, KnifeModel;
	/// <summary>Effects played at the muzzle and the ejection port when firing, seen in first person and by others.</summary>
	public string ViewFlash, WorldFlash, ViewShell, WorldShell, ViewLastShell, WorldLastShell;
	public WeaponKind Kind;
	public WeaponClass Class;
	public WeaponInventory Inventory;
	public WeaponFire Fire;
	public int StartAmmo, MaxAmmo, ClipSize, ShotCount, Damage, MinDamage, MeleeDamage;
	public float MaxDamageRange, MinDamageRange;
	/// <summary>
	/// How much of the damage each part of the body takes, in the game's order: none, helmet, head, neck, upper and lower
	/// torso, right and left upper arm, right and left lower arm, right and left hand, right and left upper leg, right and
	/// left lower leg, right and left foot, and the gun.
	/// </summary>
	public float[] LocationDamage;
	public int ExplosionRadius, ExplosionDamage, ProjectileSpeed;
	/// <summary>Times in seconds.</summary>
	public float MeleeDelay, MeleeTime;
	/// <summary>The same for a swing that lunges, and how long the gun takes to come back up after either.</summary>
	public float MeleeChargeDelay, MeleeChargeTime, QuickRaiseTime, QuickDropTime;
	/// <summary>For a grenade, which of the game's keys throws it: 1 for frags, 2 and 3 for the special ones.</summary>
	public int OffhandClass;
	/// <summary>
	/// Putting on night vision goggles, in seconds: how long it takes, when the view has gone black, and when the goggles
	/// come on. Then taking them off: how long it takes, when they go off, and when the view starts to come back.
	/// </summary>
	public float GogglesOnTime, GogglesOnBlack, GogglesOnPower, GogglesOffTime, GogglesOffPower, GogglesOffBlack;
	public float FireTime, ReloadTime, ReloadEmptyTime, ReloadAddTime, ReloadStartTime, ReloadEndTime, RaiseTime, DropTime, FirstRaiseTime;
	/// <summary>Spread in degrees when standing, at rest and at most.</summary>
	public float SpreadMin, SpreadMax;
	/// <summary>How far the spread opens with each shot, as a share of its range, and how fast it settles.</summary>
	public float SpreadFireAdd, SpreadDecay;
	/// <summary>The spread crouched, at rest and at most, and how many times faster it settles then.</summary>
	public float CrouchSpreadMin, CrouchSpreadMax, CrouchSpreadDecay;
	/// <summary>How fast turning and moving open the spread.</summary>
	public float SpreadTurnAdd, SpreadMoveAdd;
	/// <summary>Aiming down the sights: the view's field of view, the spread, and the seconds it takes to raise and lower.</summary>
	public float AimFov, AimSpread, AimInTime, AimOutTime;
	/// <summary>The material a scope fills the screen with once raised, and its size on a 640 by 480 screen.</summary>
	public string AimOverlay;
	/// <summary>
	/// How a shot throws the view, from the hip and aimed: the least and most turn upward, the least and most turn
	/// sideways, in degrees a second, and how hard the view is pulled back to rest, in degrees a second squared.
	/// </summary>
	public float[] HipKick = new float[5], AimKick = new float[5];
	/// <summary>The hip cross hair: the length of its side marks and how close to the middle they come, on a 640 by 480 screen.</summary>
	public int ReticleSideSize, ReticleCenterSize, ReticleMinOffset;
	public float AimOverlayWidth, AimOverlayHeight;
	/// <summary>The image of a cross hair side mark, drawn upright for the top one and turned for the rest.</summary>
	public string ReticleSide;
	/// <summary>The image in the middle of the cross hair.</summary>
	public string ReticleCenter;
	/// <summary>How far the side marks are drawn back toward the middle, as a share of their size.</summary>
	public float ReticleSidePos;
	/// <summary>The share of the raise to the sights over which the cross hair shrinks to half.</summary>
	public float AimCrosshairInFrac;
	/// <summary>Whether the weapon has sights to raise, and whether a raised one shows a scope's picture instead of the gun.</summary>
	public bool HasAim, AimOverlayed;
	/// <summary>
	/// How the gun lags the turning view, from the hip and aimed: the most turn it answers to (in degrees each sixtieth of
	/// a second), how fast it catches up, and how much it turns up and sideways and moves sideways and up for each degree.
	/// </summary>
	public float[] HipSway = new float[6], AimSway = new float[6];
	/// <summary>The gun's drift at rest from the hip and aimed (hundredths of a degree), how fast it drifts, and its share crouched and prone.</summary>
	public float HipIdle, AimIdle, HipIdleSpeed, AimIdleSpeed, CrouchIdle, ProneIdle;
	/// <summary>How much of the walking bob is left with the sights up.</summary>
	public float AimBob;
	/// <summary>
	/// Where moving takes the gun (forward, right, up), standing and crouched, and how it turns; where crouching puts it;
	/// the speeds they start at; and how fast the gun gets there.
	/// </summary>
	public float[] StandMove = new float[3], StandRot = new float[3], CrouchOffset = new float[3], CrouchMove = new float[3], CrouchRot = new float[3];
	public float StandMoveMinSpeed, CrouchMoveMinSpeed, StandRotMinSpeed, CrouchRotMinSpeed, MoveRate, RotRate;
	/// <summary>How much of the walking bob still moves the view with the sights up.</summary>
	public float AimViewBob;
	/// <summary>How far the gun tips up or down with the sights fully up.</summary>
	public float AimPitch;
	/// <summary>
	/// How a shot throws the gun in the hands, from the hip and aimed: shots fired at reduced kick, the share they keep,
	/// least and most turn up and sideways (degrees a second), how hard it is pulled back, its fastest turn, and how it
	/// slows in proportion and steadily.
	/// </summary>
	public float[] HipGunKick = new float[10], AimGunKick = new float[10];
	/// <summary>The furthest a shot turns the gun up and sideways.</summary>
	public float GunMaxPitch, GunMaxYaw;
	public bool BoltAction, SegmentedReload;
	/// <summary>Animation names by role: idle, fire, reload, raise...</summary>
	public Dictionary<string, string> Anims = [];
	/// <summary>How long the weapon makes an animation of a role last, in seconds, whatever its own length.</summary>
	public Dictionary<string, float> AnimTimes = [];
	/// <summary>Sound alias names by role: fire, reload, raise...</summary>
	public Dictionary<string, string> Sounds = [];
	/// <summary>Sound aliases played by animation events of the given names.</summary>
	public Dictionary<string, string> NoteSounds = new( StringComparer.OrdinalIgnoreCase );
	public List<string> HideTags = [];
}

public static partial class ZoneReader
{
	/// <summary>The animations the game fits to a time of the weapon's, and where that is (its g_animRateOffsets).</summary>
	static readonly (string Name, uint Offset)[] WeaponAnimTimes =
	[
		("hold_fire", 0x378), ("melee", 0x380), ("melee_charge", 0x384), ("reload", 0x388), ("reload_empty", 0x390), ("reload_start", 0x398),
		("reload_end", 0x3A0), ("raise", 0x3A8), ("raise_first", 0x3BC), ("drop", 0x3A4), ("quick_raise", 0x3B8), ("quick_drop", 0x3B4),
		("sprint_in", 0x3C8), ("sprint_loop", 0x3CC), ("sprint_out", 0x3D0), ("nvg_on", 0x3D4), ("nvg_off", 0x3E0),
	];

	static readonly (string Name, uint Offset)[] WeaponAnims =
	[
		("idle", 0x54), ("idle_empty", 0x58), ("fire", 0x5C), ("fire_last", 0x64), ("rechamber", 0x68), ("melee", 0x6C), ("melee_charge", 0x70),
		("reload", 0x74), ("reload_empty", 0x78), ("reload_start", 0x7C), ("reload_end", 0x80), ("raise", 0x84),
		("raise_first", 0x88), ("drop", 0x8C), ("quick_raise", 0x98), ("quick_drop", 0x9C), ("sprint_in", 0xA8), ("sprint_loop", 0xAC), ("sprint_out", 0xB0),
		("ads_fire", 0xC0), ("ads_fire_last", 0xC4), ("ads_rechamber", 0xC8), ("ads_up", 0xCC), ("ads_down", 0xD0), ("nvg_on", 0xB8), ("nvg_off", 0xBC),
		("hold_fire", 0x60), ("detonate", 0xB4),
	];

	static readonly (string Name, uint Offset)[] WeaponSounds =
	[
		("pickup", 0x158), ("fire", 0x174), ("fire_world", 0x170), ("fire_loop", 0x17C), ("fire_stop", 0x184), ("fire_empty", 0x194),
		("reload", 0x1B4), ("raise", 0x1F4), ("raise_first", 0x1FC), ("melee", 0x19C), ("melee_world", 0x198),
		("nvg_on", 0x1DC), ("nvg_on_world", 0x1D8), ("nvg_off", 0x1E4), ("nvg_off_world", 0x1E0),
		("pin", 0x16C), ("pin_world", 0x168), ("detonate", 0x1D4), ("detonate_world", 0x1D0),
	];

	/// <summary>WeaponDef (0x878): strings, models and sound names by pointer, then settings. Times are milliseconds.</summary>
	public static WeaponData ReadWeapon( Zone zone, uint weapon )
	{
		string Text( uint offset ) { uint p = zone.U32( weapon + offset ); return zone.IsValid( p ) ? zone.String( p ) : null; }
		string Asset( XAssetType type, uint offset ) { var name = NameOf( zone, type, zone.U32( weapon + offset ) ); return string.IsNullOrEmpty( name ) ? null : name.TrimStart( ',' ); }
		float Seconds( uint offset ) => zone.I32( weapon + offset ) / 1000f;
		T Enum<T>( uint offset, int count ) where T : struct => (T)(object)Math.Clamp( zone.I32( weapon + offset ), 0, count - 1 );

		var data = new WeaponData
		{
			Name = Text( 0 ),
			DisplayName = Text( 4 ),
			GunModel = Asset( XAssetType.XModel, 0xC ),
			HandModel = Asset( XAssetType.XModel, 0x4C ),
			WorldModel = Asset( XAssetType.XModel, 0x2BC ),
			ProjectileModel = Asset( XAssetType.XModel, 0x584 ),
			KnifeModel = Asset( XAssetType.XModel, 0x304 ),
			ViewFlash = Asset( XAssetType.Fx, 0x14C ),
			WorldFlash = Asset( XAssetType.Fx, 0x150 ),
			ViewShell = Asset( XAssetType.Fx, 0x20C ),
			WorldShell = Asset( XAssetType.Fx, 0x210 ),
			ViewLastShell = Asset( XAssetType.Fx, 0x214 ),
			WorldLastShell = Asset( XAssetType.Fx, 0x218 ),
			HudIcon = Asset( XAssetType.Material, 0x30C ),
			KillIcon = Asset( XAssetType.Material, 0x518 ),
			Kind = Enum<WeaponKind>( 0x12C, 4 ),
			Class = Enum<WeaponClass>( 0x130, 10 ),
			Inventory = Enum<WeaponInventory>( 0x13C, 4 ),
			Fire = Enum<WeaponFire>( 0x140, 5 ),
			StartAmmo = zone.I32( weapon + 0x320 ),
			AmmoName = Text( 0x324 ),
			ClipName = Text( 0x32C ),
			MaxAmmo = zone.I32( weapon + 0x334 ),
			ClipSize = zone.I32( weapon + 0x338 ),
			ShotCount = zone.I32( weapon + 0x33C ),
			Damage = zone.I32( weapon + 0x34C ),
			MeleeDamage = zone.I32( weapon + 0x354 ),
			MinDamage = zone.I32( weapon + 0x800 ),
			MaxDamageRange = zone.F32( weapon + 0x808 ),
			MinDamageRange = zone.F32( weapon + 0x80C ),
			LocationDamage = Enumerable.Range( 0, 19 ).Select( i => zone.F32( weapon + 0x81C + (uint)i * 4 ) ).ToArray(),
			MeleeDelay = Seconds( 0x360 ),
			MeleeTime = Seconds( 0x380 ),
			MeleeChargeDelay = Seconds( 0x364 ),
			MeleeChargeTime = Seconds( 0x384 ),
			QuickRaiseTime = Seconds( 0x3B8 ),
			QuickDropTime = Seconds( 0x3B4 ),
			OffhandClass = zone.I32( weapon + 0x144 ),
			GogglesOnTime = Seconds( 0x3D4 ),
			GogglesOnBlack = Seconds( 0x3D8 ),
			GogglesOnPower = Seconds( 0x3DC ),
			GogglesOffTime = Seconds( 0x3E0 ),
			GogglesOffPower = Seconds( 0x3E4 ),
			GogglesOffBlack = Seconds( 0x3E8 ),
			FireTime = Seconds( 0x36C ),
			ReloadTime = Seconds( 0x388 ),
			ReloadEmptyTime = Seconds( 0x390 ),
			ReloadAddTime = Seconds( 0x394 ),
			ReloadStartTime = Seconds( 0x398 ),
			ReloadEndTime = Seconds( 0x3A0 ),
			DropTime = Seconds( 0x3A4 ),
			RaiseTime = Seconds( 0x3A8 ),
			FirstRaiseTime = Seconds( 0x3BC ),
			SpreadMin = zone.F32( weapon + 0x450 ),
			SpreadMax = zone.F32( weapon + 0x45C ),
			SpreadDecay = zone.F32( weapon + 0x468 ),
			SpreadFireAdd = zone.F32( weapon + 0x46C ),
			CrouchSpreadMin = zone.F32( weapon + 0x454 ),
			CrouchSpreadMax = zone.F32( weapon + 0x460 ),
			SpreadTurnAdd = zone.F32( weapon + 0x470 ),
			SpreadMoveAdd = zone.F32( weapon + 0x474 ),
			CrouchSpreadDecay = zone.F32( weapon + 0x478 ),
			AimFov = zone.F32( weapon + 0x424 ),
			AimOverlay = Asset( XAssetType.Material, 0x430 ),
			AimOverlayWidth = zone.F32( weapon + 0x440 ),
			AimOverlayHeight = zone.F32( weapon + 0x444 ),
			AimInTime = Seconds( 0x484 ),
			AimOutTime = Seconds( 0x488 ),
			AimSpread = zone.F32( weapon + 0x71C ),
			BoltAction = zone.I32( weapon + 0x4E8 ) != 0,
			SegmentedReload = zone.I32( weapon + 0x530 ) != 0,
			ExplosionRadius = zone.I32( weapon + 0x554 ),
			ExplosionDamage = zone.I32( weapon + 0x55C ),
			ProjectileSpeed = zone.I32( weapon + 0x568 ),
		};

		for ( uint i = 0; i < 5; i++ )
		{
			data.AimKick[i] = zone.F32( weapon + 0x700 + i * 4 );
			data.HipKick[i] = zone.F32( weapon + 0x748 + i * 4 );
		}
		data.ReticleSideSize = zone.I32( weapon + 0x228 );
		data.ReticleMinOffset = zone.I32( weapon + 0x22C );
		data.ReticleSide = Asset( XAssetType.Material, 0x220 );
		data.ReticleCenter = Asset( XAssetType.Material, 0x21C );
		data.ReticleCenterSize = zone.I32( weapon + 0x224 );
		data.ReticleSidePos = zone.F32( weapon + 0x480 );
		data.AimCrosshairInFrac = zone.F32( weapon + 0x6D0 );
		data.HasAim = zone.I32( weapon + 0x4EC ) != 0;
		data.AimOverlayed = zone.I32( weapon + 0x438 ) != 0;
		for ( uint i = 0; i < 6; i++ )
		{
			data.HipSway[i] = zone.F32( weapon + 0x4AC + i * 4 );
			data.AimSway[i] = zone.F32( weapon + 0x4C8 + i * 4 );
		}
		(data.AimIdle, data.HipIdle, data.AimIdleSpeed, data.HipIdleSpeed, data.CrouchIdle, data.ProneIdle) =
			(zone.F32( weapon + 0x48C ), zone.F32( weapon + 0x490 ), zone.F32( weapon + 0x494 ), zone.F32( weapon + 0x498 ), zone.F32( weapon + 0x49C ), zone.F32( weapon + 0x4A0 ));
		data.AimBob = zone.F32( weapon + 0x448 );
		data.AimViewBob = zone.F32( weapon + 0x44C );
		data.AimPitch = zone.F32( weapon + 0x6CC );
		data.AimGunKick[0] = zone.I32( weapon + 0x6D8 );
		data.HipGunKick[0] = zone.I32( weapon + 0x720 );
		for ( uint i = 1; i < 10; i++ )
		{
			data.AimGunKick[i] = zone.F32( weapon + 0x6D8 + i * 4 );
			data.HipGunKick[i] = zone.F32( weapon + 0x720 + i * 4 );
		}
		data.GunMaxPitch = zone.F32( weapon + 0x4A4 );
		data.GunMaxYaw = zone.F32( weapon + 0x4A8 );
		for ( uint i = 0; i < 3; i++ )
		{
			data.StandMove[i] = zone.F32( weapon + 0x234 + i * 4 );
			data.StandRot[i] = zone.F32( weapon + 0x240 + i * 4 );
			data.CrouchOffset[i] = zone.F32( weapon + 0x24C + i * 4 );
			data.CrouchMove[i] = zone.F32( weapon + 0x258 + i * 4 );
			data.CrouchRot[i] = zone.F32( weapon + 0x264 + i * 4 );
		}
		data.MoveRate = zone.F32( weapon + 0x294 );
		data.StandMoveMinSpeed = zone.F32( weapon + 0x29C );
		data.CrouchMoveMinSpeed = zone.F32( weapon + 0x2A0 );
		data.RotRate = zone.F32( weapon + 0x2A8 );
		data.StandRotMinSpeed = zone.F32( weapon + 0x2B0 );
		data.CrouchRotMinSpeed = zone.F32( weapon + 0x2B4 );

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
			uint stub = zone.U32( at );
			if ( !zone.IsValid( stub, 4 ) ) return null;
			uint text = zone.U32( stub );
			var alias = zone.IsValid( text ) ? zone.String( text ) : null;
			return string.IsNullOrEmpty( alias ) ? null : alias;
		}
		foreach ( var (name, offset) in WeaponSounds )
			if ( SoundAt( weapon + offset ) is { } alias ) data.Sounds[name] = alias;

		if ( data.Kind == WeaponKind.Grenade )
		{
			var thrown = data.Thrown = new ThrowData
			{
				Model = data.ProjectileModel,
				Delay = Seconds( 0x35C ),
				DetonateDelay = Seconds( 0x368 ),
				Time = Seconds( 0x36C ),
				HoldTime = Seconds( 0x378 ),
				DetonateTime = Seconds( 0x37C ),
				Fuse = Seconds( 0x3EC ),
				CooksOff = zone.I32( weapon + 0x4FC ) != 0,
				Radius = zone.I32( weapon + 0x554 ),
				RadiusMin = zone.I32( weapon + 0x558 ),
				InnerDamage = zone.I32( weapon + 0x55C ),
				OuterDamage = zone.I32( weapon + 0x560 ),
				ConeAngle = zone.F32( weapon + 0x564 ),
				Speed = zone.I32( weapon + 0x568 ),
				SpeedUp = zone.I32( weapon + 0x56C ),
				SpeedForward = zone.I32( weapon + 0x570 ),
				Blast = Enum<BlastKind>( 0x588, 7 ),
				BlastEffect = Asset( XAssetType.Fx, 0x58C ),
				BlastSound = SoundAt( weapon + 0x598 ),
				Sticks = Enum<Stickiness>( 0x5A4, 4 ),
				HasDetonator = zone.I32( weapon + 0x5A8 ) != 0,
				Timed = zone.I32( weapon + 0x5AC ) != 0,
				Tumbles = zone.I32( weapon + 0x5B0 ) != 0,
				HoldsStill = zone.I32( weapon + 0x5B8 ) != 0,
				// the game's table of effects goes by the weapon's kind of impact
				ImpactRow = zone.I32( weapon + 0x138 ) switch { 5 => 8, 6 => 9, 7 => 10, 8 => 11, _ => -1 },
			};
			uint bounce = zone.U32( weapon + 0x208 );
			bool heard = zone.IsValid( bounce, 29 * 4 );
			for ( uint i = 0; i < 29; i++ )
			{
				thrown.BounceAlong[i] = zone.F32( weapon + 0x5C0 + i * 4 );
				thrown.BounceInto[i] = zone.F32( weapon + 0x634 + i * 4 );
				if ( heard ) thrown.BounceSounds[i] = SoundAt( bounce + i * 4 );
			}
		}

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
			var tag = zone.ScriptString( zone.U16( weapon + 0xD8 + i * 2 ) );
			if ( !string.IsNullOrEmpty( tag ) ) data.HideTags.Add( tag );
		}
		for ( uint i = 0; i < 16; i++ )
		{
			var note = zone.ScriptString( zone.U16( weapon + 0xE8 + i * 2 ) );
			var sound = zone.ScriptString( zone.U16( weapon + 0x108 + i * 2 ) );
			if ( !string.IsNullOrEmpty( note ) && !string.IsNullOrEmpty( sound ) ) data.NoteSounds[note] = sound;
		}
		return data;
	}

	/// <summary>
	/// The game's effects for something striking or going off at a surface: 12 rows by kind of impact, each with an effect
	/// for the 29 surfaces and then four for bodies.
	/// </summary>
	public static string[][] ReadImpacts( Zone zone )
	{
		foreach ( var (type, table) in zone.Loaded )
		{
			if ( type != XAssetType.ImpactFx ) continue;
			uint entries = zone.U32( table + 4 );
			if ( !zone.IsValid( entries, 12 * 33 * 4 ) ) continue;
			return Enumerable.Range( 0, 12 ).Select( row => Enumerable.Range( 0, 33 ).Select( i =>
				NameOf( zone, XAssetType.Fx, zone.U32( entries + (uint)(row * 33 + i) * 4 ) )?.TrimStart( ',' ) ).ToArray() ).ToArray();
		}
		return null;
	}

	/// <summary>
	/// The sound files of a sound alias list: 0x5C byte entries, each with a file at +16 that is either a sound loaded
	/// with the zone or a streamed file's directory and name.
	/// </summary>
	public static List<string> ReadSoundAlias( Zone zone, uint list )
	{
		var files = new List<string>();
		uint aliases = zone.U32( list + 4 );
		int count = zone.I32( list + 8 );
		if ( count <= 0 || count > 256 || !zone.IsValid( aliases, 0x5C * count ) ) return files;

		for ( uint i = 0; i < count; i++ )
			if ( SoundAliasFile( zone, aliases + i * 0x5C ) is { } path ) files.Add( path );
		return files;
	}

	static string SoundAliasFile( Zone zone, uint alias )
	{
		uint file = zone.U32( alias + 16 );
		if ( !zone.IsValid( file, 12 ) ) return null;
		string path;
		if ( zone.U8( file ) == 1 )
		{
			path = NameOf( zone, XAssetType.LoadedSound, zone.U32( file + 4 ) )?.TrimStart( ',' );
		}
		else
		{
			uint dir = zone.U32( file + 4 ), name = zone.U32( file + 8 );
			path = zone.IsValid( name ) ? zone.String( name ) : null;
			if ( path is not null && zone.IsValid( dir ) && zone.String( dir ) is { Length: > 0 } d ) path = d + "/" + path;
		}
		return string.IsNullOrEmpty( path ) ? null : path.Replace( '\\', '/' );
	}
}
