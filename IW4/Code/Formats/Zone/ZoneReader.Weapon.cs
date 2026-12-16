namespace IW4.Formats;

public enum WeaponKind { Bullet, Grenade, Projectile, RiotShield }
public enum WeaponClass { Rifle, Sniper, MachineGun, Smg, Spread, Pistol, Grenade, RocketLauncher, Turret, ThrowingKnife, NonPlayer, Item }
public enum WeaponInventory { Primary, Offhand, Item, AltMode, Exclusive, Scavenger }
public enum WeaponFire { FullAuto, SingleShot, Burst2, Burst3, Burst4, DoubleBarrel }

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
	public bool SticksToPeople;
	/// <summary>The damage of its blast in the middle and at its radius, and the radius a flash is at its full within.</summary>
	public int InnerDamage, OuterDamage, Radius, RadiusMin;
	/// <summary>How far off straight ahead its blast reaches.</summary>
	public float ConeAngle;
	public BlastKind Blast;
	/// <summary>Which row of the game's effects for each surface it uses, or -1 for none.</summary>
	public int ImpactRow;
	public string BlastEffect, BlastSound;
	/// <summary>For each surface, the share of its speed it keeps sliding along it and striking it square, and the sound.</summary>
	public float[] BounceAlong = new float[31], BounceInto = new float[31];
	public string[] BounceSounds = new string[31];
	/// <summary>The smoke or light it leaves behind it as it flies.</summary>
	public string Trail;
	/// <summary>Set for what a launcher fires, which goes off at what it strikes.</summary>
	public FlightData Flight;
}

/// <summary>How a rocket or a launched grenade flies. Times in seconds, angles in degrees.</summary>
public sealed class FlightData
{
	/// <summary>Whether it flies straight and by itself, where a launched grenade falls.</summary>
	public bool Rocket;
	/// <summary>How far it has to go before it will go off at what it strikes. Short of that it is a dud.</summary>
	public float ActivateDistance;
	/// <summary>How long it flies before it goes off anyway.</summary>
	public float LifeTime;
	/// <summary>A rocket's wander: how far it goes before it starts, how often it changes, and the fastest it turns in a second.</summary>
	public float WanderDistance, WanderTime, WanderTurn;
	/// <summary>What it sounds like going by, and what a dud does when it breaks up.</summary>
	public string Sound, DudEffect, DudSound;
}

public sealed class WeaponData
{
	/// <summary>Set for a weapon that is thrown.</summary>
	public ThrowData Thrown;
	/// <summary>What it fires, set for a launcher of grenades or rockets.</summary>
	public ThrowData Launched;
	/// <summary>The weapon's other mode, such as the grenade launcher or shotgun under a rifle's barrel, by name.</summary>
	public string AltWeapon;
	/// <summary>How long it takes to change to this weapon from its other mode, in seconds.</summary>
	public float AltRaiseTime;
	/// <summary>The rocket in the launcher as its holder sees it, and how far into a reload it is there again, in seconds.</summary>
	public string RocketModel;
	public float RocketShownTime;
	/// <summary>Whether it only fires from the shoulder: the trigger raises the sights, and it goes off once they are up.</summary>
	public bool AimToFire;
	public string Name, DisplayName, GunModel, HandModel, WorldModel, AmmoName, ClipName, HudIcon, KillIcon, ProjectileModel, KnifeModel;
	/// <summary>Effects played at the muzzle and the ejection port when firing, seen in first person and by others.</summary>
	public string ViewFlash, WorldFlash, ViewShell, WorldShell, ViewLastShell, WorldLastShell;
	/// <summary>The magazine on its own, as it is in the hand of someone changing it.</summary>
	public string ClipModel;
	/// <summary>The damage it does to a player when someone who is not one fires it.</summary>
	public int PlayerDamage;
	/// <summary>
	/// How well a computer's soldier shoots it by distance: pairs of a share of 4000 units and the chance of a hit, at
	/// others of its kind and at players. Null for one it has no numbers for.
	/// </summary>
	public float[][] AccuracyGraphs = new float[2][];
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
	public int ExplosionRadius, ExplosionDamage, ExplosionMinDamage, ProjectileSpeed;
	/// <summary>What is seen of its shells on their way and as they go off, and what is heard of that.</summary>
	public string ShellTrail, ShellBlast, ShellSound;
	/// <summary>The streak its bullets draw, if any.</summary>
	public TracerData Tracer;
	/// <summary>Which of the game's sets of impact effects its shots have.</summary>
	public int ImpactRow;
	/// <summary>Times in seconds.</summary>
	public float MeleeDelay, MeleeTime;
	/// <summary>The same for a swing that lunges, and how long the gun takes to come back up after either.</summary>
	public float MeleeChargeDelay, MeleeChargeTime, QuickRaiseTime, QuickDropTime;
	/// <summary>What kind of thing is thrown: 1 for frags, 2 and 3 for the special grenades, 4 for the knife and 5 for the rest.</summary>
	public int OffhandClass;
	/// <summary>Whether the game's key for smoke, stun and flash grenades throws it, rather than the one for frags.</summary>
	public bool IsSpecial => OffhandClass is 2 or 3;
	/// <summary>Whether it is thrown to go off by itself, and not a charge that is set.</summary>
	public bool IsGrenade => Thrown is { Timed: true };
	/// <summary>The model to show in the world and in others' hands. A grenade's own is a bag of them.</summary>
	public string HeldModel => IsGrenade && Thrown.Model is not null ? Thrown.Model : WorldModel;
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
	/// <summary>Seconds the game fits an animation into, by role. One that is not here plays at its own speed.</summary>
	public Dictionary<string, float> AnimTimes = [];
	/// <summary>Sound alias names by role: fire, reload, raise...</summary>
	public Dictionary<string, string> Sounds = [];
	/// <summary>Sound aliases played by animation events of the given names.</summary>
	public Dictionary<string, string> NoteSounds = new( StringComparer.OrdinalIgnoreCase );
	public List<string> HideTags = [];
}

/// <summary>The streak of light a bullet draws: every how many shots, how fast it goes, how long and wide it is, and its colours from its tail to its head.</summary>
public sealed class TracerData
{
	public string Material;
	public int Every;
	public float Speed, Length, Width;
	public float[][] Colors;
}

public static partial class ZoneReader
{
	static TracerData ReadTracer( Zone zone, uint tracer )
	{
		if ( !zone.IsValid( tracer, 0x78 ) ) return null;
		var data = new TracerData
		{
			Material = NameOf( zone, XAssetType.Material, zone.U32( tracer + 8 ) )?.TrimStart( ',' ),
			Every = zone.I32( tracer + 0x10 ),
			Speed = zone.F32( tracer + 0x14 ),
			Length = zone.F32( tracer + 0x18 ),
			Width = zone.F32( tracer + 0x1C ),
			Colors = new float[5][],
		};
		for ( uint i = 0; i < 5; i++ )
		{
			uint at = tracer + 0x28 + i * 16;
			data.Colors[i] = [zone.F32( at ), zone.F32( at + 4 ), zone.F32( at + 8 ), zone.F32( at + 12 )];
		}
		return data.Every > 0 && data.Speed > 0 ? data : null;
	}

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
	public static WeaponData ReadWeapon( Zone zone, uint variant )
	{
		uint weapon = zone.U32( variant + 8 );
		var data = new WeaponData { Name = zone.String( zone.U32( variant ) ) };
		if ( !zone.IsValid( weapon, 0x890 ) ) return data;

		string Text( uint at ) { uint p = zone.U32( at ); return zone.IsValid( p ) ? zone.String( p ) : null; }
		string Asset( XAssetType type, uint at ) { var name = NameOf( zone, type, zone.U32( at ) ); return string.IsNullOrEmpty( name ) ? null : name; }
		// guns and their models in the world are lists of 16, one for each camouflage
		string Model( uint at ) { uint list = zone.U32( at ); return zone.IsValid( list, 8 ) ? Asset( XAssetType.XModel, list ) : null; }
		float Seconds( uint at ) => zone.I32( at ) / 1000f;
		T Enum<T>( uint offset, int count ) where T : struct => (T)(object)Math.Clamp( zone.I32( weapon + offset ), 0, count - 1 );
		float F( uint offset ) => zone.F32( weapon + offset );
		int I( uint offset ) => zone.I32( weapon + offset );

		// what attachments change
		data.DisplayName = Text( variant + 0x10 );
		data.AimFov = zone.F32( variant + 0x28 );
		data.AimInTime = Seconds( variant + 0x2C );
		data.AimOutTime = Seconds( variant + 0x30 );
		data.ClipSize = zone.I32( variant + 0x34 );
		data.FireTime = Seconds( variant + 0x3C );
		data.AimKick[4] = zone.F32( variant + 0x48 );
		data.HipKick[4] = zone.F32( variant + 0x4C );
		data.AltWeapon = Text( variant + 0x50 ) is { Length: > 0 } other ? other : null;
		data.AltRaiseTime = Seconds( variant + 0x5C );
		data.KillIcon = Asset( XAssetType.Material, variant + 0x60 );
		data.FirstRaiseTime = Seconds( variant + 0x74 );

		data.GunModel = Model( weapon + 8 );
		data.HandModel = Asset( XAssetType.XModel, weapon + 0x10 );
		data.WorldModel = Model( weapon + 0x2E0 );
		data.ProjectileModel = Asset( XAssetType.XModel, weapon + 0x580 );
		data.Kind = Enum<WeaponKind>( 0x54, 4 );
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
			uint knots = zone.U32( weapon + 0x6B0 + i * 8 );
			int count = zone.U16( variant + 0x84 + i * 2 );
			if ( count is > 0 and < 64 && zone.IsValid( knots, count * 8 ) )
				data.AccuracyGraphs[i] = Enumerable.Range( 0, count * 2 ).Select( k => zone.F32( knots + (uint)k * 4 ) ).ToArray();
		}
		data.MinDamage = I( 0x750 );
		data.MaxDamageRange = F( 0x758 );
		data.MinDamageRange = F( 0x75C );
		uint parts = zone.U32( weapon + 0x770 );
		data.LocationDamage = Enumerable.Range( 0, 19 ).Select( i => zone.IsValid( parts, 4 * 20 ) ? zone.F32( parts + (uint)i * 4 ) : 1 ).ToArray();
		data.RocketModel = Asset( XAssetType.XModel, weapon + 0x2F0 );
		data.RocketShownTime = Seconds( weapon + 0x3B8 );
		data.AimToFire = zone.U8( weapon + 0x86D ) != 0;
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
		data.ImpactRow = zone.I32( variant + 0x38 );
		data.ProjectileSpeed = I( 0x560 );
		data.OffhandClass = I( 0x68 );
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
		data.BoltAction = zone.U8( weapon + 0x866 ) != 0;
		data.HasAim = zone.U8( weapon + 0x867 ) != 0;
		data.SegmentedReload = zone.U8( weapon + 0x876 ) != 0;

		uint anims = zone.U32( variant + 0x20 );
		if ( zone.IsValid( anims, 8 * 37 ) )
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
			uint stub = zone.U32( at );
			return zone.IsValid( stub, 8 ) && Text( stub ) is { Length: > 0 } alias ? alias : null;
		}
		data.ShellSound = SoundAt( weapon + 0x5A0 );
		data.Tracer = ReadTracer( zone, zone.U32( weapon + 0x788 ) );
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
				CooksOff = zone.U8( weapon + 0x86A ) != 0,
				SticksToPeople = zone.U8( weapon + 0x87C ) != 0,
				HasDetonator = zone.U8( weapon + 0x87D ) != 0,
				Timed = zone.U8( weapon + 0x87F ) != 0,
				Tumbles = zone.U8( weapon + 0x880 ) != 0,
				HoldsStill = zone.U8( weapon + 0x882 ) != 0,
				// the game's table of effects goes by the weapon's kind of impact
				ImpactRow = zone.I32( variant + 0x38 ) is >= 7 and <= 10 and var impact ? impact - 7 + BounceRow : -1,
			};
			uint along = zone.U32( weapon + 0x5C0 ), into = zone.U32( weapon + 0x5C8 ), heard = zone.U32( weapon + 0x1F8 );
			for ( uint i = 0; i < thrown.BounceAlong.Length; i++ )
			{
				if ( zone.IsValid( along, 31 * 4 ) ) thrown.BounceAlong[i] = zone.F32( along + i * 4 );
				if ( zone.IsValid( into, 31 * 4 ) ) thrown.BounceInto[i] = zone.F32( into + i * 4 );
				if ( zone.IsValid( heard, 31 * 8 ) ) thrown.BounceSounds[i] = SoundAt( heard + i * 8 );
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

		// multiplayer's weapons were left without goggles: they get what every campaign weapon has
		if ( data.GogglesOnPower <= 0 ) (data.GogglesOnTime, data.GogglesOnBlack, data.GogglesOnPower) = (1.5f, 0.6f, 1);
		if ( data.GogglesOffPower <= 0 ) (data.GogglesOffTime, data.GogglesOffPower, data.GogglesOffBlack) = (1.5f, 0.3f, 0.45f);
		data.Sounds.TryAdd( "nvg_on", "nightvision_wear_plr_default" );
		data.Sounds.TryAdd( "nvg_on_world", "nightvision_wear_npc_default" );
		data.Sounds.TryAdd( "nvg_off", "nightvision_remove_plr_default" );
		data.Sounds.TryAdd( "nvg_off_world", "nightvision_remove_npc_default" );

		// script strings: up to 32 tags to hide, then 16 animation event names and the 16 sounds they play
		uint hidden = zone.U32( variant + 0x18 ), notes = zone.U32( weapon + 0x30 ), played = zone.U32( weapon + 0x38 );
		for ( uint i = 0; i < 32 && zone.IsValid( hidden, 2 * 32 ); i++ )
		{
			var tag = zone.ScriptString( zone.U16( hidden + i * 2 ) );
			if ( !string.IsNullOrEmpty( tag ) ) data.HideTags.Add( tag );
		}
		for ( uint i = 0; i < 16 && zone.IsValid( notes, 2 * 16 ) && zone.IsValid( played, 2 * 16 ); i++ )
		{
			var note = zone.ScriptString( zone.U16( notes + i * 2 ) );
			var sound = zone.ScriptString( zone.U16( played + i * 2 ) );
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
	public static string[][] ReadImpacts( Zone zone )
	{
		foreach ( var (type, table) in zone.Loaded )
		{
			if ( type != XAssetType.ImpactFx ) continue;
			uint entries = zone.U32( table + 8 );
			if ( !zone.IsValid( entries, ImpactRows * ImpactColumns * 8 ) ) continue;
			return Enumerable.Range( 0, ImpactRows ).Select( row => Enumerable.Range( 0, ImpactColumns ).Select( i =>
				NameOf( zone, XAssetType.Fx, zone.U32( entries + (uint)(row * ImpactColumns + i) * 8 ) )?.TrimStart( ',' ) ).ToArray() ).ToArray();
		}
		return null;
	}

	/// <summary>
	/// The sound files of a sound alias list: 0x88 byte entries, each with a file at +0x28 that is either a sound loaded
	/// with the zone or a streamed file's directory and name.
	/// </summary>
	public static List<string> ReadSoundAlias( Zone zone, uint list )
	{
		var files = new List<string>();
		uint aliases = zone.U32( list + 8 );
		int count = zone.I32( list + 0x10 );
		if ( count <= 0 || count > 256 || !zone.IsValid( aliases, 0x88 * count ) ) return files;

		for ( uint i = 0; i < count; i++ )
			if ( SoundAliasFile( zone, aliases + i * 0x88 ) is { } path ) files.Add( path );
		return files;
	}

	static string SoundAliasFile( Zone zone, uint alias )
	{
		uint file = zone.U32( alias + 0x28 );
		if ( !zone.IsValid( file, 0x18 ) ) return null;
		string path;
		if ( zone.U8( file ) == 1 )
		{
			path = NameOf( zone, XAssetType.LoadedSound, zone.U32( file + 8 ) )?.TrimStart( ',' );
		}
		else
		{
			uint dir = zone.U32( file + 8 ), name = zone.U32( file + 0x10 );
			path = zone.IsValid( name ) ? zone.String( name ) : null;
			if ( path is not null && zone.IsValid( dir ) && zone.String( dir ) is { Length: > 0 } d ) path = d + "/" + path;
		}
		return string.IsNullOrEmpty( path ) ? null : path.Replace( '\\', '/' );
	}
}
