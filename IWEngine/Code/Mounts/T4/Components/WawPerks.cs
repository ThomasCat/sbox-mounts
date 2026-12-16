using IWEngine.Formats;

namespace IWEngine.T4;

[Flags]
public enum WawPerk { None, Juggernog = 1, QuickRevive = 2, SpeedCola = 4, DoubleTap = 8, Bowie = 16, Knuckles = 32 }

/// <summary>
/// What a player has drunk, for as long as they live (_zombiemode_perks). It is an object of its own beside the player,
/// whom the game mode makes and a mount can add nothing lasting to.
/// </summary>
[Title( "World at War Perks" ), Category( "Call of Duty" ), Hide]
public sealed class WawPerks : Component
{
	[Sync( SyncFlags.FromHost )] public PlayerController Player { get; set; }
	[Sync( SyncFlags.FromHost )] public WawPerk Drunk { get; set; }
	/// <summary>Whether the player has a bottle at their mouth.</summary>
	[Sync( SyncFlags.FromHost )] public bool Drinking { get; set; }
	/// <summary>The perks in the order they were drunk, which is how the game shows them.</summary>
	[Sync( SyncFlags.FromHost )] public string Order { get; set; } = "";

	/// <summary>The script's health with Jugger-Nog, and the engine's own numbers for the other two and for the knife.</summary>
	const float JuggernogHealth = 160;
	internal const float ReloadScale = 0.5f, FireScale = 0.75f, BowieDamage = 1000;

	static readonly List<WawPerks> All = [];

	internal static readonly Dictionary<WawPerk, (string Name, string Weapon, string Icon, string Sting)> Known = new()
	{
		[WawPerk.Juggernog] = ("Jugger-Nog", "zombie_perk_bottle_jugg", "specialty_juggernaut_zombies", "mx_jugger_sting"),
		[WawPerk.QuickRevive] = ("Quick Revive", "zombie_perk_bottle_revive", "specialty_quickrevive_zombies", "mx_revive_sting"),
		[WawPerk.SpeedCola] = ("Speed Cola", "zombie_perk_bottle_sleight", "specialty_fastreload_zombies", "mx_speed_sting"),
		[WawPerk.DoubleTap] = ("Double Tap Root Beer", "zombie_perk_bottle_doubletap", "specialty_doubletap_zombies", "mx_doubletap_sting"),
		[WawPerk.Bowie] = ("Bowie Knife", WawWallWeapon.Bowie, null, null),
		[WawPerk.Knuckles] = ("Knuckle Crack", "zombie_knuckle_crack", null, null),
	};

	/// <summary>Whether a weapon is one of those that are only an animation of the hands.</summary>
	internal static bool IsGesture( string weapon ) => Known.Values.Any( k => k.Weapon.Equals( weapon, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>What such a weapon is called, or null for any other.</summary>
	internal static string GestureTitle( string weapon ) => Known.Values.FirstOrDefault( k => k.Weapon.Equals( weapon, StringComparison.OrdinalIgnoreCase ) ).Name;

	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );

	internal static WawPerks Of( PlayerController who ) => All.Count == 0 || !who.IsValid() ? null : All.FirstOrDefault( p => p.IsValid() && p.Player == who );
	internal static bool Has( PlayerController who, WawPerk perk ) => Of( who ) is { } perks && (perks.Drunk & perk) != 0;
	internal static bool Busy( PlayerController who ) => Of( who ) is { Drinking: true };

	/// <summary>On the host: a player takes a drink, or cracks their knuckles, and then has what it gives.</summary>
	internal static void Drink( PlayerController who, WawPerk perk )
	{
		if ( !Networking.IsHost || !who.IsValid() ) return;
		if ( Of( who ) is not { } perks )
		{
			var go = who.Scene.CreateObject( true );
			go.Name = "perks";
			go.Flags |= GameObjectFlags.NotSaved;
			perks = go.AddComponent<WawPerks>();
			perks.Player = who;
			go.NetworkSpawn();
		}
		if ( !perks.Drinking ) _ = perks.Swallow( perk );
	}

	async Task Swallow( WawPerk perk )
	{
		Drinking = true;
		var inventory = Player.GetComponent<BaseInventoryComponent>();
		var (mount, weapon) = (WawMachine.Mount, Known[perk].Weapon);
		if ( inventory.IsValid() && mount?.GetWeaponInfo( weapon ) is { } info )
		{
			var before = inventory.ActiveItem;
			if ( inventory.Pickup( mount.ResourcePath( mount.PickupPath( weapon ), "" ) ) is { } bottle )
			{
				inventory.Switch( bottle, false );
				// bringing it up is the whole of it: the drink, the belch and the bottle thrown away
				await GameTask.DelaySeconds( MathF.Max( info.Data.RaiseTime, info.Durations.GetValueOrDefault( "raise", 1 ) ) );
				if ( !this.IsValid() || !inventory.IsValid() ) return;
				if ( bottle.IsValid() ) inventory.Remove( bottle );
				if ( bottle.IsValid() ) bottle.GameObject.Destroy();
				if ( before.IsValid() && inventory.Items.Contains( before ) ) inventory.Switch( before, false );
				else inventory.SwitchToBest();
			}
		}
		if ( !this.IsValid() ) return;
		Drinking = false;
		if ( perk == WawPerk.Knuckles || !Player.IsValid() ) return;
		Drunk |= perk;
		Order += (Order.Length > 0 ? " " : "") + perk;
		if ( perk == WawPerk.Juggernog ) Strengthen();
	}

	/// <summary>
	/// Raises the player's health to what the script makes it. The player is the game mode's, and what a mount knows of it is
	/// only whether it has health to set.
	/// </summary>
	void Strengthen()
	{
		foreach ( var part in Player.GetComponents<Component>() )
		{
			if ( part is not Component.IDamageable || Game.TypeLibrary.GetType( part.GetType() ) is not { } type ) continue;
			if ( type.GetProperty( "MaxHealth" ) is not { CanWrite: true } most || type.GetProperty( "Health" ) is not { CanWrite: true } health || most.PropertyType != typeof( float ) || health.PropertyType != typeof( float ) ) continue;
			// the script's number is against the game's hundred
			float full = JuggernogHealth / 100 * (float)most.GetValue( part );
			most.SetValue( part, full );
			health.SetValue( part, full );
			return;
		}
	}

	protected override void OnUpdate()
	{
		// they go with whoever drank them
		if ( Networking.IsHost && !Player.IsValid() ) { GameObject.Destroy(); return; }
		if ( Application.IsDedicatedServer || !Player.IsValid() || Player.IsProxy || Order.Length == 0 ) return;
		if ( Scene.Camera is not { } camera || WawMachine.Mount is not { } mount ) return;
		// 24 across and 30 apart, on the game's screen 480 high, over where a game mode has the player's health
		float scale = Screen.Height / 480, across = 14 * scale;
		foreach ( var name in Order.Split( ' ' ) )
		{
			if ( !Enum.TryParse( name, out WawPerk perk ) || Known[perk].Icon is not { } icon || (mount.MaterialImage( icon ) ?? mount.LoadImage( icon )) is not { } image ) continue;
			camera.Hud.DrawTexture( image, new Rect( across, Screen.Height - 100 * scale, 24 * scale, 24 * scale ) );
			across += 30 * scale;
		}
	}
}

/// <summary>A perk machine (vending_trigger_think): dark until the power is on, then it shakes itself awake, hums, and sells its drink.</summary>
[Title( "World at War Perk Machine" ), Category( "Call of Duty" ), Icon( "local_drink" )]
public sealed class WawPerkMachine : WawMachine
{
	/// <summary>The game's name for the perk.</summary>
	[Property] public string Perk { get; set; }
	[Property] public string ModelName { get; set; }
	[Property] public GameObject Stand { get; set; }

	const float Wakes = 3;
	bool? _on;
	TimeSince _since;
	Vector3 _rest;
	IWFx.Instance _glow;
	SoundHandle _hum;
	readonly WawJingle _jingle;

	/// <summary>Its song, and where in the level that is heard from.</summary>
	[Property] public string Song { get; set; }
	[Property] public Vector3 SongAt { get; set; }

	public WawPerkMachine() => _jingle = new WawJingle( this );

	WawPerk Sells => Perk switch
	{
		"specialty_armorvest" => WawPerk.Juggernog,
		"specialty_quickrevive" => WawPerk.QuickRevive,
		"specialty_fastreload" => WawPerk.SpeedCola,
		"specialty_rof" => WawPerk.DoubleTap,
		_ => WawPerk.None,
	};

	/// <summary>What the script charges for each, and the light in front of it.</summary>
	(int Cost, string Glow) About => Sells switch
	{
		WawPerk.Juggernog => (2500, "misc/fx_zombie_cola_jugg_on"),
		WawPerk.QuickRevive => (1500, "misc/fx_zombie_cola_revive_on"),
		WawPerk.SpeedCola => (3000, "misc/fx_zombie_cola_on"),
		_ => (2000, "misc/fx_zombie_cola_dtap_on"),
	};

	/// <summary>The machine lit up: some levels have it so already, and some have the price on it.</summary>
	string LitModel => ModelName.Contains( "_on" ) ? ModelName : ModelName.EndsWith( "_price" ) ? ModelName[..^"_price".Length] + "_on_price" : ModelName + "_on";

	protected override void OnStart()
	{
		Cost = About.Cost;
		if ( Stand.IsValid() ) _rest = Stand.WorldPosition;
	}

	protected override void OnDisabled()
	{
		_glow?.Stop();
		_hum?.Stop( 0.1f );
	}

	internal override (string Title, string Icon)? Offer( PlayerController who )
	{
		if ( Sells == WawPerk.None || !WawPower.IsOn( Scene ) ) return null;
		return WawPerks.Has( who, Sells ) || WawPerks.Busy( who ) ? null : ("Drink " + WawPerks.Known[Sells].Name, "local_drink");
	}

	protected override void Used( PlayerController who )
	{
		Hear( "bottle_dispense3d", WorldPosition );
		if ( !IsSinging && !WawSecret.Singing ) Sing( WawPerks.Known[Sells].Sting, WorldPosition );
		WawPerks.Drink( who, Sells );
	}

	protected override void OnUpdate()
	{
		if ( !Stand.IsValid() || Mount is not { } mount ) return;
		bool on = WawPower.IsOn( Scene );
		if ( on != _on )
		{
			bool woke = _on is false;
			_on = on;
			_since = woke ? 0 : 100;
			if ( on && mount.LoadModel( LitModel ) is { } lit && Stand.GetComponent<ModelRenderer>() is { } renderer ) renderer.Model = lit;
			if ( woke ) mount.PlayAt( "perks_power_on", Map, Stand.WorldPosition );
		}
		_jingle.Tick( on, Song, SongAt );
		if ( !on ) return;
		if ( _since < Wakes )
		{
			// it rocks from side to side, less and less
			float rock = MathF.Sin( _since / 0.3f * MathF.PI * 2 ) * 0.4f * (1 - _since / Wakes);
			Stand.WorldPosition = _rest + Stand.WorldRotation.Left * rock;
		}
		else if ( _glow is null )
		{
			Stand.WorldPosition = _rest;
			if ( !Application.IsDedicatedServer ) _glow = IWFx.Play( Scene, mount, About.Glow, Stand.WorldTransform.WithScale( 1 ), Stand );
		}
		Hum( ref _hum, "perks_machine_loop", WorldPosition, true );
	}
}

/// <summary>
/// Pack-a-Punch (vending_upgrade): it draws in the weapon a player holds, works on it, and holds out a better one for
/// fifteen seconds. Whoever leaves it there has lost it.
/// </summary>
[Title( "World at War Pack-a-Punch" ), Category( "Call of Duty" ), Icon( "upgrade" )]
public sealed class WawPackAPunch : WawMachine
{
	enum Stage { Idle, Taking, Working, Giving, Waiting }

	[Property] public GameObject Stand { get; set; }
	[Property] public GameObject Flag { get; set; }

	[Sync( SyncFlags.FromHost )] Stage Now { get; set; }
	[Sync( SyncFlags.FromHost )] PlayerController User { get; set; }
	[Sync( SyncFlags.FromHost )] string Before { get; set; }
	[Sync( SyncFlags.FromHost )] string After { get; set; }

	/// <summary>The script's times: the weapon is turned and drawn in, worked on, pushed out, and drawn slowly back.</summary>
	const float Turns = 0.35f, Holds = 0.5f, Draws = 0.35f, Works = 3, Pushes = 0.5f, Waits = 15, Flips = 0.25f;

	Stage _stage;
	TimeSince _since;
	GameObject _gun;
	Rotation _flag;
	bool? _woke;
	SoundHandle _rollers, _ticks;
	readonly WawJingle _jingle;

	/// <summary>Its song, and where in the level that is heard from.</summary>
	[Property] public string Song { get; set; }
	[Property] public Vector3 SongAt { get; set; }

	public WawPackAPunch() => _jingle = new WawJingle( this );

	Vector3 Inside => Stand.WorldPosition + Vector3.Up * 35;
	Rotation Facing => Rotation.FromYaw( Stand.WorldRotation.Yaw() + 90 );
	Vector3 Outside => Inside - Facing.Forward * 25;

	protected override void OnStart()
	{
		Cost = 5000;
		if ( Flag.IsValid() ) _flag = Flag.WorldRotation;
	}

	protected override void OnDisabled()
	{
		_gun?.Destroy();
		_rollers?.Stop( 0.1f );
		_ticks?.Stop( 0.1f );
	}

	/// <summary>What a weapon is made into, or null if it can't be bettered. Only zombies' own have a better version.</summary>
	static string Better( IWWeapon weapon )
	{
		if ( !weapon.IsValid() || weapon.GameIdent != WawMount.Name || Mount is not { } mount || weapon.WeaponName is not { Length: > 0 } name ) return null;
		if ( name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ) name = name[..^3];
		return ((string[])[name + "_upgraded", "zombie_" + name + "_upgraded"]).FirstOrDefault( n => mount.GetWeaponData( n ) is { } data && mount.IsUsable( data ) );
	}

	static IWWeapon Held( PlayerController who ) => who?.GetComponent<BaseInventoryComponent>()?.ActiveItem as IWWeapon;

	internal override (string Title, string Icon)? Offer( PlayerController who )
	{
		if ( Now == Stage.Waiting ) return who == User ? ($"Take the {TitleOf( After )}", "upgrade") : null;
		if ( Now != Stage.Idle || !WawPower.IsOn( Scene ) || WawPerks.Busy( who ) ) return null;
		return Better( Held( who ) ) is not null ? ($"Pack-a-Punch the {TitleOf( Held( who ).WeaponName )}", "upgrade") : null;
	}

	protected override void Used( PlayerController who )
	{
		if ( Now == Stage.Waiting )
		{
			Now = Stage.Idle;
			Give( who, After );
			return;
		}
		var weapon = Held( who );
		if ( Better( weapon ) is not { } better ) return;
		(User, Before, After, Now) = (who, weapon.WeaponName, better, Stage.Taking);
		Hear( "bottle_dispense3d", WorldPosition );
		if ( !IsSinging && !WawSecret.Singing ) Sing( "mx_packa_sting", WorldPosition );
		Show( "maps/zombie/fx_zombie_packapunch", Inside + new Vector3( 0, 1, -34 ), Facing.Forward );
		who.GetComponent<BaseInventoryComponent>().Remove( weapon );
		if ( weapon.IsValid() ) weapon.GameObject.Destroy();
		WawPerks.Drink( who, WawPerk.Knuckles );
	}

	protected override void OnUpdate()
	{
		if ( !Stand.IsValid() ) return;
		if ( Now != _stage ) (_stage, _since) = (Now, 0);
		if ( Networking.IsHost ) Work();
		ShowGun();
		bool on = WawPower.IsOn( Scene );
		if ( on && _woke is false ) Mount?.PlayAt( "perks_power_on", Map, WorldPosition );
		_woke = on;
		_jingle.Tick( on, Song, SongAt );
		Hum( ref _rollers, "packa_rollers_loop", WorldPosition, on );
		Hum( ref _ticks, "ticktock_loop", WorldPosition, _stage == Stage.Waiting );
		if ( !Flag.IsValid() ) return;
		float flipped = _stage switch
		{
			Stage.Taking => Along( _since - Holds, Flips ),
			Stage.Working => 1,
			Stage.Giving => 1 - Along( _since, Flips ),
			_ => 0,
		};
		Flag.WorldRotation = _flag * Rotation.FromPitch( 179 * flipped );
	}

	void Work()
	{
		switch ( Now )
		{
			case Stage.Taking when _since > Holds + Draws:
				Now = Stage.Working;
				Hear( "packa_weap_upgrade", WorldPosition );
				break;
			case Stage.Working when _since > Works:
				Now = Stage.Giving;
				Hear( "packa_weap_ready", WorldPosition );
				break;
			case Stage.Giving when _since > Pushes:
				Now = Stage.Waiting;
				break;
			case Stage.Waiting when _since > Waits || !User.IsValid():
				Now = Stage.Idle;
				Hear( "packa_deny", WorldPosition );
				break;
		}
	}

	void ShowGun()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( _stage is Stage.Idle or Stage.Working )
		{
			_gun?.Destroy();
			_gun = null;
			return;
		}
		if ( !_gun.IsValid() )
		{
			if ( Mount?.GetWeaponData( _stage == Stage.Taking ? Before : After ) is not { } data || Mount.LoadModel( data.WorldModel ?? data.HeldModel ) is not { } model ) return;
			_gun = Scene.CreateObject( true );
			_gun.Name = "weapon";
			_gun.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_gun.AddComponent<ModelRenderer>().Model = model;
		}
		var across = Facing * Rotation.FromYaw( 90 );
		_gun.WorldRotation = _stage == Stage.Taking ? Rotation.Slerp( Facing, across, Along( _since, Turns ) ) : across;
		_gun.WorldPosition = _stage switch
		{
			Stage.Taking => Vector3.Lerp( Outside, Inside, Along( _since - Holds, 0.5f ) ),
			Stage.Giving => Vector3.Lerp( Inside, Outside, Along( _since, Pushes ) ),
			_ => Vector3.Lerp( Outside, Inside, Along( _since, Waits ) ),
		};
	}
}
