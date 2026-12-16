namespace IWEngine.Formats;

// The kinds of each thing that any of the games has. Each numbers them its own way, which its zone turns into these.
public enum WeaponKind { Bullet, Grenade, Projectile, Binoculars, RiotShield }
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
	/// <summary>Whether it goes off at the first thing it strikes, as a bottle of petrol does.</summary>
	public bool Breaks;
	/// <summary>Set for a mine that waits for someone and leaps up at them.</summary>
	public LeapData Leap;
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
	public float[] BounceAlong = new float[Contents.SurfaceTypes.Length], BounceInto = new float[Contents.SurfaceTypes.Length];
	public string[] BounceSounds = new string[Contents.SurfaceTypes.Length];
	/// <summary>The smoke or light it leaves behind it as it flies.</summary>
	public string Trail;
	/// <summary>Set for what a launcher fires, which goes off at what it strikes.</summary>
	public FlightData Flight;
}

/// <summary>A mine that leaps up before it goes off: how near someone has to come, how long it takes to be ready, and the leap.</summary>
public sealed class LeapData
{
	/// <summary>How near, how far above, and how long after it is set before it looks for anyone.</summary>
	public float Radius, Height, ArmTime;
	/// <summary>How long after it is trodden on it leaps, how fast, and how long after that it goes off.</summary>
	public float Delay, Speed, Time;
	public string Sound, Trail;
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
	/// <summary>Set for a flamethrower: the name of the table its stream goes by, and how fast it heats and cools, out of a hundred.</summary>
	public string FlameTable;
	public float HeatRate, CoolRate, CoolEnough;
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
	/// How well a computer's soldier shoots it by distance: shares of 4000 units against the chance of a hit, at others of
	/// its kind and at players. Null for one it has no numbers for.
	/// </summary>
	public Vector2[][] AccuracyGraphs = new Vector2[2][];
	/// <summary>What its bullets count as where they strike: a row of the game's effects for each surface, and the start of the sound's name.</summary>
	public int BulletRow;
	/// <summary>The same as the game numbers it, which for the guns of aircraft and sentries is the row itself.</summary>
	public int ImpactKind;
	public string BulletSound;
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
	/// <summary>Times in seconds.</summary>
	public float MeleeDelay, MeleeTime;
	/// <summary>The same for a swing that lunges, and how long the gun takes to come back up after either.</summary>
	public float MeleeChargeDelay, MeleeChargeTime, QuickRaiseTime, QuickDropTime;
	/// <summary>Whether the game's key for smoke, stun and flash grenades throws it, rather than the one for frags.</summary>
	public bool IsSpecial;
	/// <summary>Whether it is thrown to go off by itself, and not a charge that is set.</summary>
	public bool IsGrenade;
	/// <summary>The model to show in the world and in others' hands, where a grenade's own may be a bag of them.</summary>
	public string HeldModel;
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
	/// <summary>
	/// Where a sprint takes the gun and how it turns it, for a game that moves the gun itself rather than have animations
	/// for it; how long it takes to get there and back; and how much more it bobs (across and up) and how fast it steps.
	/// </summary>
	public float[] SprintMove, SprintRot;
	public float SprintIn, SprintOut, SprintBobAcross = 1, SprintBobUp = 1, SprintPace = 1;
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

/// <summary>The streak of light a bullet draws: every how many shots, how fast it goes, how long and wide it is, and its colours from its tail to its head.</summary>
public sealed class TracerData
{
	public string Material;
	public int Every;
	public float Speed, Length, Width;
	public float[][] Colors;
}
