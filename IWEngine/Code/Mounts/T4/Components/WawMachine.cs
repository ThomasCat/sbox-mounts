using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>
/// Something players use in a zombies level. The host works it and everyone sees and hears it. Nothing is charged for
/// here, where nobody has points: what the script asks is kept for a game mode that has them.
/// </summary>
public abstract class WawMachine : Component
{
	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }
	/// <summary>What the script charges to use it, in points.</summary>
	[Property] public int Cost { get; set; }

	/// <summary>How far a player may be from what they press.</summary>
	const float Reach = 250;

	internal static WawMount Mount => IWGameMount.Of( WawMount.Name ) as WawMount;

	/// <summary>What using it does for a player as it is now, or null if it can't be used.</summary>
	internal abstract (string Title, string Icon)? Offer( PlayerController who );

	/// <summary>On the host: a player uses it.</summary>
	protected abstract void Used( PlayerController who );

	/// <summary>The seconds between one use and the next while the button is held, or none if each takes a press.</summary>
	internal virtual float Again => 0;

	/// <summary>On the host: anyone may use it, as long as they are near and it has something for them.</summary>
	[Rpc.Host]
	internal void Ask()
	{
		var caller = Rpc.Caller;
		var who = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.Network.Owner == caller ) ?? Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !who.IsValid() || Mount is null ) return;
		if ( GetComponentsInChildren<WawUse>().Min( u => (float?)u.WorldPosition.Distance( who.WorldPosition ) ) is not < Reach ) return;
		if ( Offer( who ) is not null ) Used( who );
	}

	/// <summary>Plays one of the level's sounds at a place, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void Hear( string alias, Vector3 at ) => Mount?.PlayAt( alias, Map, at );

	/// <summary>The same, for what belongs to the machine and is no part of it.</summary>
	internal void Tell( string alias, Vector3 at ) => Hear( alias, at );

	SoundHandle _song;
	TimeSince _sang = 1000;

	/// <summary>Whether a tune of the machine's is still going. A host that hears nothing goes by how long they are.</summary>
	internal bool IsSinging => Application.IsDedicatedServer ? _sang < 35 : _song is { IsPlaying: true };

	/// <summary>Plays one of the machine's tunes, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Sing( string alias, Vector3 at ) => (_song, _sang) = (Mount?.PlayAt( alias, Map, at ), 0);

	/// <summary>Plays an effect at a place, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void Show( string effect, Vector3 at, Vector3 forward ) => ShowHere( effect, at, forward );

	protected IWFx.Instance ShowHere( string effect, Vector3 at, Vector3 forward ) =>
		Application.IsDedicatedServer || Mount is not { } mount ? null : IWFx.Play( Scene, mount, effect, new Transform( at, Rotation.LookAt( forward ) ) );

	/// <summary>Keeps a sound that goes round and round playing at a place as long as it is wanted and near enough to hear.</summary>
	protected void Hum( ref SoundHandle handle, string alias, Vector3 at, bool on )
	{
		if ( Application.IsDedicatedServer ) return;
		bool near = on && Mount is { } mount && at.Distance( Sound.Listener.Position ) < mount.Reach( alias, Map );
		if ( !near )
		{
			handle?.Stop( 0.1f );
			handle = null;
		}
		else if ( handle is not { IsPlaying: true } ) handle = Mount?.PlayAt( alias, Map, at );
	}

	/// <summary>
	/// How far along something moved by MoveTo or RotateTo is, from 0 to 1: it picks up speed for the first of its times and
	/// slows down for the second, and goes evenly between.
	/// </summary>
	internal static float Along( float since, float time, float accelerates = 0, float slows = 0 )
	{
		if ( since <= 0 ) return 0;
		if ( since >= time ) return 1;
		float speed = 1 / MathF.Max( time - accelerates / 2 - slows / 2, 0.0001f );
		if ( since < accelerates ) return speed * since * since / (2 * accelerates);
		if ( since > time - slows ) return 1 - speed * (time - since) * (time - since) / (2 * slows);
		return speed * (since - accelerates / 2);
	}

	// ---- what players are given ----------------------------------------------------------------------

	/// <summary>The weapon of this name a player has, or what Pack-a-Punch made of it.</summary>
	internal static IWWeapon Carried( PlayerController who, string weapon ) =>
		who?.GetComponent<BaseInventoryComponent>()?.Items.OfType<IWWeapon>().FirstOrDefault( w => w.GameIdent == WawMount.Name && Plain( w.WeaponName ) == Plain( weapon ) );

	static string Plain( string weapon )
	{
		weapon = (weapon ?? "").ToLowerInvariant();
		return weapon.EndsWith( "_upgraded" ) ? weapon[..^"_upgraded".Length] : weapon;
	}

	/// <summary>Gives a player a weapon with all it holds, or fills the one they have, and puts it in their hands. On the host.</summary>
	internal static IWWeapon Give( PlayerController who, string weapon )
	{
		if ( Mount is not { } mount || who?.GetComponent<BaseInventoryComponent>() is not { } inventory ) return null;
		var carried = Carried( who, weapon ) ?? inventory.Pickup( mount.ResourcePath( mount.PickupPath( weapon ), "" ) ) as IWWeapon;
		if ( !carried.IsValid() ) return null;
		if ( carried.PrimaryAmmoType is { } ammo ) inventory.GiveAmmo( ammo, ammo.MaxReserve );
		inventory.Switch( carried, false );
		return carried;
	}

	internal static string TitleOf( string weapon ) => Mount?.GetWeaponInfo( weapon )?.Title is { } title ? title.Replace( " (Zombies)", "" ).Replace( ", Zombies)", ")" ) : weapon;
}

/// <summary>Where a machine is used: the level's own trigger for it.</summary>
[Title( "World at War Use Trigger" ), Category( "Call of Duty" ), Hide]
public sealed class WawUse : Component, Component.IPressable
{
	TimeSince _asked;

	WawMachine Machine => GetComponentInParent<WawMachine>();

	static PlayerController Who( Component.IPressable.Event e ) => e.Source as PlayerController ?? e.Source?.GetComponentInParent<PlayerController>();

	bool IPressable.CanPress( IPressable.Event e ) => Machine?.Offer( Who( e ) ) is not null;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		Machine is { } machine && machine.Offer( Who( e ) ) is var (title, icon) && title.Length > 0 ? new IPressable.Tooltip( title, icon, "" ) : null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Machine is not { } machine || machine.Offer( Who( e ) ) is null ) return false;
		_asked = 0;
		machine.Ask();
		return true;
	}

	bool IPressable.Pressing( IPressable.Event e )
	{
		if ( Machine is not { Again: > 0 } machine || machine.Offer( Who( e ) ) is null ) return false;
		if ( _asked < machine.Again ) return true;
		_asked = 0;
		machine.Ask();
		return true;
	}
}

/// <summary>The switch that brings the level's power on (master_electric_switch, power_electric_switch): once, and for good.</summary>
[Title( "World at War Power Switch" ), Category( "Call of Duty" ), Icon( "power" )]
public sealed class WawPower : WawMachine
{
	[Property] public GameObject Lever { get; set; }
	[Property] public Vector3 SparkAt { get; set; }
	[Sync( SyncFlags.FromHost )] public bool On { get; set; }

	const float Throws = 0.3f;
	Rotation _rest;
	float _thrown;
	// what comes on with it
	bool _lit;
	readonly List<IWFx.Instance> _lights = [];

	/// <summary>Whether a level's power is on, which it is where there is no switch for it.</summary>
	internal static bool IsOn( Scene scene ) => scene.GetAllComponents<WawPower>().FirstOrDefault() is not { } power || power.On;

	internal override (string Title, string Icon)? Offer( PlayerController who ) => On ? null : ("Turn on the power", "power");

	protected override void Used( PlayerController who )
	{
		On = true;
		Hear( "switch_flip", Lever.IsValid() ? Lever.WorldPosition : WorldPosition );
		Show( "env/electrical/fx_elec_wire_spark_burst", SparkAt, Vector3.Up );
	}

	protected override void OnStart()
	{
		if ( Lever.IsValid() ) _rest = Lever.WorldRotation;
	}

	/// <summary>What a level's effects script keeps for when the power comes on.</summary>
	const int PowerExploder = 600;

	protected override void OnDestroy()
	{
		foreach ( var light in _lights ) light.End();
		_lights.Clear();
	}

	protected override void OnUpdate()
	{
		if ( On && !_lit )
		{
			_lit = true;
			_lights.AddRange( IWLevelEffects.Explode( Scene, Mount, Map, PowerExploder ) );
		}
		if ( !Lever.IsValid() || _thrown >= Throws || !On ) return;
		_thrown = MathF.Min( _thrown + Time.Delta, Throws );
		Lever.WorldRotation = _rest * Rotation.FromRoll( -90 * _thrown / Throws );
	}
}

/// <summary>
/// A part of a level that its script moves out of the way as the level starts, and that comes back once the power is on.
/// Whoever would fall where it is not yet is kept back until it is there.
/// </summary>
[Title( "World at War Raised Part" ), Category( "Call of Duty" ), Hide]
public sealed class WawRaised : Component
{
	[Property] public string Map { get; set; }
	/// <summary>How it is turned against where the level has it while the power is off, for what starts away from there.</summary>
	[Property] public Angles Off { get; set; }
	/// <summary>How far it goes once the power is on, for what starts where the level has it.</summary>
	[Property] public Vector3 Slide { get; set; }
	[Property] public List<GameObject> Clips { get; set; } = [];
	[Property] public string MoveSound { get; set; }
	[Property] public string EndSound { get; set; }
	[Property] public Vector3 SoundAt { get; set; }
	[Property] public int Exploder { get; set; }

	/// <summary>The script's times: the bridge takes four seconds, and the door four and a half in all.</summary>
	const float SwingTime = 4, SwingStarts = 0.5f, SwingSlows = 1.5f, SlideTime = 4.5f, SlideStarts = 1;

	Vector3 _at;
	Rotation _rest;
	TimeSince _since;
	bool _moving, _done;
	readonly List<IWFx.Instance> _steam = [];

	protected override void OnStart()
	{
		(_at, _rest) = (WorldPosition, WorldRotation);
		Put( 0 );
	}

	protected override void OnDestroy()
	{
		foreach ( var steam in _steam ) steam.End();
	}

	void Put( float share )
	{
		WorldRotation = _rest * Rotation.From( Off * (1 - share) );
		WorldPosition = _at + Slide * share;
	}

	protected override void OnUpdate()
	{
		if ( _done || !WawPower.IsOn( Scene ) ) return;
		var mount = WawMachine.Mount;
		if ( !_moving )
		{
			(_moving, _since) = (true, 0);
			mount?.PlayAt( Slide != default ? "packa_door_2" : MoveSound, Map, Slide != default ? _at : SoundAt );
			if ( Exploder > 0 ) _steam.AddRange( IWLevelEffects.Explode( Scene, mount, Map, Exploder ) );
		}
		float time = Slide != default ? SlideTime : SwingTime;
		Put( Slide != default ? WawMachine.Along( _since, time, SlideStarts ) : WawMachine.Along( _since, time, SwingStarts, SwingSlows ) );
		if ( _since < time ) return;
		_done = true;
		mount?.PlayAt( EndSound, Map, SoundAt );
		foreach ( var clip in Clips )
			if ( clip.IsValid() ) clip.Destroy();
		// the dead can walk on it from now on
		if ( Slide != default || GetComponent<Collider>() is not { } solid ) return;
		GameObject.Tags.Remove( "nonav" );
		Scene.NavMesh.RequestTilesGeneration( solid.GetWorldBounds().Grow( 64 ) );
	}
}

/// <summary>A lamp that is dark until the power is on.</summary>
[Title( "World at War Powered Lamp" ), Category( "Call of Duty" ), Hide]
public sealed class WawPowered : Component
{
	[Property] public string On { get; set; }
	[Property] public string Off { get; set; }
	bool? _shown;
	TimeUntil _next;

	protected override void OnUpdate()
	{
		if ( !_next ) return;
		_next = 0.25f;
		bool on = WawPower.IsOn( Scene );
		if ( on == _shown || GetComponent<ModelRenderer>() is not { } renderer || WawMachine.Mount?.LoadModel( on ? On : Off ) is not { } model ) return;
		_shown = on;
		renderer.Model = model;
	}
}

/// <summary>
/// A weapon chalked on a wall (weapon_spawn_think). The first one bought comes out of the wall and stays there to be seen;
/// having it already, a player gets rounds for it. The cabinet, the mines and the bowie knife work the same.
/// </summary>
[Title( "World at War Wall Weapon" ), Category( "Call of Duty" ), Icon( "hardware" )]
public sealed class WawWallWeapon : WawMachine
{
	internal const string Betty = "mine_bouncing_betty", Bowie = "zombie_bowie_flourish";

	[Property] public string Weapon { get; set; }
	[Property] public GameObject Shown { get; set; }
	[Property] public GameObject LeftDoor { get; set; }
	[Property] public GameObject RightDoor { get; set; }

	[Sync( SyncFlags.FromHost )] bool Sold { get; set; }
	/// <summary>The way it comes out of the wall: to the side the first to buy it stood on.</summary>
	[Sync( SyncFlags.FromHost )] Vector3 Comes { get; set; }

	const float ComesFrom = 8, ComesIn = 1, Opens = 0.3f;
	float _since = -1;
	Vector3 _rest;
	Rotation _left, _right;

	protected override void OnStart()
	{
		if ( Shown.IsValid() )
		{
			_rest = Shown.WorldPosition;
			Shown.Enabled = Sold;
		}
		if ( LeftDoor.IsValid() ) _left = LeftDoor.WorldRotation;
		if ( RightDoor.IsValid() ) _right = RightDoor.WorldRotation;
	}

	internal override (string Title, string Icon)? Offer( PlayerController who )
	{
		if ( Weapon == Bowie ) return WawPerks.Has( who, WawPerk.Bowie ) || WawPerks.Busy( who ) ? null : ("Take the Bowie Knife", "hardware");
		if ( Mount?.GetWeaponData( Weapon ) is null ) return null;
		return (Carried( who, Weapon ).IsValid() ? $"Take ammo for the {TitleOf( Weapon )}" : $"Take the {TitleOf( Weapon )}", "hardware");
	}

	protected override void Used( PlayerController who )
	{
		bool had = Weapon != Bowie && Carried( who, Weapon ).IsValid();
		if ( Weapon == Bowie ) WawPerks.Drink( who, WawPerk.Bowie );
		else if ( !Give( who, Weapon ).IsValid() ) return;
		Hear( "cha_ching", WorldPosition );
		if ( Sold ) return;
		if ( Shown.IsValid() )
		{
			// the gun lies along the wall, so out of it is to one side or the other of the gun
			var side = Rotation.FromYaw( Shown.WorldRotation.Yaw() + 90 ).Forward;
			Comes = side.Dot( who.WorldPosition - Shown.WorldPosition ) > 0 ? -side : side;
			if ( !had || Shown.IsValid() ) Hear( "weap_wall", Shown.WorldPosition );
		}
		Sold = true;
	}

	protected override void OnUpdate()
	{
		if ( !Sold || _since > ComesIn ) return;
		if ( _since < 0 )
		{
			_since = 0;
			if ( Shown.IsValid() ) Shown.Enabled = true;
		}
		else _since += Time.Delta;
		if ( Shown.IsValid() ) Shown.WorldPosition = _rest + Comes * ComesFrom * (1 - Along( _since, ComesIn ));
		float open = 120 * Along( _since, Opens, 0.2f, 0.1f );
		if ( LeftDoor.IsValid() ) LeftDoor.WorldRotation = Rotation.FromYaw( open ) * _left;
		if ( RightDoor.IsValid() ) RightDoor.WorldRotation = Rotation.FromYaw( -open ) * _right;
	}
}
