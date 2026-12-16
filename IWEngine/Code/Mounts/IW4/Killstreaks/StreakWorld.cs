using IWEngine.Formats;

namespace IWEngine.IW4;

/// <summary>What killstreaks ask of the world: who there is to fire at, where the ground is, and doing damage.</summary>
static class StreakWorld
{
	/// <summary>On everything a killstreak has in the air or on the ground, which other killstreaks see and shoot past.</summary>
	internal const string Tag = "mw2streak";
	/// <summary>The game's miles an hour, in units a second.</summary>
	internal const float Mph = 17.6f;
	/// <summary>How far up to look for open sky in a level that is not the game's.</summary>
	const float SkyReach = 8000;

	internal static PlayerController LocalPlayer( Scene scene ) => scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );

	/// <summary>
	/// Whether somebody is still there to be fired at. One who has died may leave the object they were behind as what falls
	/// down, so that it is there says nothing.
	/// </summary>
	internal static bool IsUp( GameObject go )
	{
		if ( !go.IsValid() || !go.Active ) return false;
		if ( go.GetComponent<Sandbox.Npcs.BaseNpc>() is { } npc ) return npc.IsValid() && npc.Health >= 1;
		return go.GetComponent<PlayerController>().IsValid();
	}

	internal static bool IsPerson( GameObject go ) =>
		go.IsValid() && (go.GetComponentInParent<PlayerController>().IsValid() || go.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid());

	/// <summary>
	/// Everyone a killstreak is against: all players but whoever called it in, and all characters but the game's own
	/// soldiers who are on the players' side.
	/// </summary>
	internal static IEnumerable<GameObject> Enemies( Scene scene, GameObject caller )
	{
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
			if ( player.GameObject != caller ) yield return player.GameObject;
		foreach ( var npc in scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
			if ( IsUp( npc.GameObject ) && npc is not IWNpc { Faction: Sandbox.Npcs.Factions.Ally } ) yield return npc.GameObject;
	}

	internal static Vector3 MiddleOf( GameObject person ) =>
		person.WorldPosition + Vector3.Up * (person.GetComponent<PlayerController>() is { } player ? player.CurrentHeight * 0.6f : 40);

	static SceneTrace Line( Scene scene, Vector3 from, Vector3 to ) =>
		scene.Trace.Ray( from, to ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", Tag );

	/// <summary>Whether nothing but people and killstreaks is between two points.</summary>
	internal static bool Clear( Scene scene, Vector3 from, Vector3 to, GameObject target = null )
	{
		var trace = Line( scene, from, to );
		if ( target.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( target );
		return !trace.Run().Hit;
	}

	internal static bool IsSky( in SceneTraceResult tr ) =>
		tr.HasTag( "sky" ) || tr.HasTag( "skybox" ) || tr.Surface?.ResourceName?.Contains( "sky", StringComparison.OrdinalIgnoreCase ) == true;

	/// <summary>How high it is open above a place: up to the sky's own roof where a level has one.</summary>
	internal static float Ceiling( Scene scene, Vector3 at )
	{
		float best = at.z + 1500;
		if ( Mw2MapInfo.Of( scene ) is not null ) return at.z + SkyReach;
		// what is overhead may be only a house: the highest found from about the place
		for ( int i = 0; i < 9; i++ )
		{
			var from = at + Vector3.Up * 64 + (i == 0 ? Vector3.Zero : Rotation.FromYaw( i * 45 ).Forward * 700);
			var tr = Line( scene, from, from + Vector3.Up * SkyReach ).Run();
			if ( tr.StartedSolid ) continue;
			if ( !tr.Hit ) return at.z + SkyReach;
			if ( IsSky( tr ) ) return tr.EndPosition.z - 16;
			best = MathF.Max( best, tr.EndPosition.z - 16 );
		}
		return best;
	}

	/// <summary>What is struck first coming straight down on a place.</summary>
	internal static Vector3 Ground( Scene scene, Vector3 at, out Vector3 normal )
	{
		var from = at.WithZ( Ceiling( scene, at ) );
		for ( int i = 0; i < 4; i++ )
		{
			var tr = Line( scene, from, at.WithZ( at.z - SkyReach ) ).Run();
			if ( !tr.Hit ) break;
			if ( !tr.StartedSolid && !IsSky( tr ) )
			{
				normal = tr.Normal;
				return tr.EndPosition;
			}
			from = (tr.StartedSolid ? from : tr.EndPosition) + Vector3.Down * 64;
		}
		normal = Vector3.Up;
		return at;
	}

	/// <summary>
	/// How high what brings a crate flies over a place: as high as the level says, as the game has it, and elsewhere so much
	/// above the place. Where the level would be in the way within so far of the place, it is raised until it is not.
	/// </summary>
	internal static float DropHeight( Scene scene, Vector3 at, Vector3 way, float about, float room )
	{
		float height = Mw2MapInfo.Of( scene ) is { JetHeight: not 0 } info ? MathF.Max( info.JetHeight, at.z + 400 ) : at.z + 850;
		float most = Ceiling( scene, at ) - 120;
		height = MathF.Min( height, most );
		for ( float up = height; up <= MathF.Min( height + 3000, most ); up += 200 )
		{
			var over = at.WithZ( up );
			var tr = scene.Trace.Sphere( room, over - way * about, over + way * about ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", Tag ).Run();
			if ( !tr.Hit || IsSky( tr ) ) return up;
		}
		return height;
	}

	/// <summary>The middle of the fighting, which what circles goes round: the level's, or where it was called in.</summary>
	internal static Vector3 Middle( Scene scene, Vector3 called )
	{
		if ( Mw2MapInfo.Of( scene ) is not { } info ) return called;
		return ((info.CornerA + info.CornerB) / 2).WithZ( called.z );
	}

	/// <summary>How high jets pass, which some levels set and is otherwise so much above the place.</summary>
	internal static float JetHeight( Scene scene, Vector3 at, float above = 850 )
	{
		float height = Mw2MapInfo.Of( scene ) is { JetHeight: not 0 } info ? MathF.Max( info.JetHeight, at.z + 400 ) : at.z + above + 400;
		return MathF.Min( height, Ceiling( scene, at ) - 50 );
	}

	/// <summary>
	/// The game's radius damage: the most in the middle, falling off evenly to the least at the edge, for whatever the blast
	/// has a clear line to. The host does it.
	/// </summary>
	internal static void Blast( Component from, GameObject caller, Vector3 origin, float radius, float inner, float outer, GameObject spare = null )
	{
		if ( !Networking.IsHost ) return;
		var scene = from.Scene;
		var victims = new HashSet<Component.IDamageable>();
		var bodies = new HashSet<Rigidbody>();
		foreach ( var go in scene.FindInPhysics( new Sphere( origin, radius ) ).ToList() )
		{
			if ( !go.IsValid() || go.Root == from.GameObject || spare.IsValid() && go.Root == spare ) continue;
			foreach ( var victim in go.Components.GetAll<Component.IDamageable>( FindMode.InSelf | FindMode.InAncestors | FindMode.Enabled ) ) victims.Add( victim );
			if ( go.GetComponent<Rigidbody>() is { IsProxy: false, MotionEnabled: true } body ) bodies.Add( body );
		}

		var shares = new Dictionary<GameObject, (float Damage, Vector3 At, Vector3 Push)>();
		(float Damage, Vector3 At, Vector3 Push) Share( GameObject go )
		{
			if ( shares.TryGetValue( go, out var known ) ) return known;
			var bounds = IWGrenade.BoundsOf( go );
			var at = bounds.ClosestPoint( origin );
			float off = at.Distance( origin ), damage = 0;
			if ( off < radius && (Clear( scene, origin, bounds.Center, go ) || Clear( scene, origin + Vector3.Up * 24, bounds.Center + Vector3.Up * bounds.Size.z * 0.4f, go )) )
				damage = outer + (1 - off / radius) * (inner - outer);
			return shares[go] = (damage, at, (bounds.Center - origin + Vector3.Up * 24).Normal * 75 * MathF.Min( damage * 4, 400 ));
		}

		foreach ( var body in bodies )
		{
			if ( IsPerson( body.GameObject ) ) continue;
			var (damage, at, push) = Share( body.GameObject );
			if ( damage > 0 && !IWGrenade.ThrowRagdoll( body, push, damage ) ) body.ApplyImpulseAt( at, push );
		}
		foreach ( var victim in victims )
		{
			if ( victim is not Component { IsValid: true } part || part is IWPlayerClip ) continue;
			var (damage, at, push) = Share( part.GameObject );
			if ( damage <= 0 ) continue;
			var info = new DamageInfo { Damage = damage, Attacker = caller, Weapon = from.GameObject, Origin = origin, Position = at, Impulse = IWGrenade.Ragdolled( part.GameObject ) ? default : push };
			info.Tags.Add( "explosion" );
			victim.OnDamage( info );
		}
		scene.GetSystem<IWBattle>()?.HearBlast( caller, origin );
	}

	/// <summary>One bullet, which does its damage to what it strikes. The host fires it.</summary>
	internal static SceneTraceResult Bullet( Component from, GameObject caller, Vector3 start, Vector3 way, float damage, float range = 20000, bool harmsCaller = false )
	{
		var trace = from.Scene.Trace.Ray( start, start + way * range ).WithoutTags( "trigger", "playerclip", "debris", Tag ).UseHitboxes().IgnoreGameObjectHierarchy( from.GameObject );
		// whoever called it in is not in danger from what aims by itself
		if ( !harmsCaller && caller.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( caller );
		var tr = trace.Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() || damage <= 0 ) return tr;
		if ( tr.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			var info = new DamageInfo { Damage = damage, Attacker = caller, Weapon = from.GameObject, Origin = start, Position = tr.EndPosition, Impulse = way * damage * 40 };
			info.Tags.Add( "bullet" );
			victim.OnDamage( info );
		}
		else if ( tr.Body is { } body && tr.GameObject.GetComponentInParent<Rigidbody>() is { IsProxy: false } ) body.ApplyImpulseAt( tr.EndPosition, way * damage * 40 );
		return tr;
	}

	/// <summary>A way that strays at random by up to so many degrees.</summary>
	internal static Vector3 Stray( Vector3 way, float degrees ) =>
		Rotation.LookAt( way ) * new Angles( Game.Random.Float( -degrees, degrees ), Game.Random.Float( -degrees, degrees ), 0 ).ToRotation() * Vector3.Forward;

	/// <summary>The upright field of view of one the game gives, which is across a screen four wide and three high.</summary>
	internal static float UprightFov( float fov ) => 2 * MathF.Atan( MathF.Tan( fov.DegreeToRadian() / 2 ) * 0.75f ).RadianToDegree();
}

/// <summary>
/// Something a killstreak has put into the world. The host works it, and tells everyone what there is to see and hear.
/// </summary>
[Hide]
public abstract class Mw2Streak : Component
{
	/// <summary>Whoever called it in.</summary>
	[Property, Sync( SyncFlags.FromHost )] public GameObject Caller { get; set; }

	/// <summary>Which game it is of.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string GameIdent { get; set; } = Mw2Mount.GameIdent;
	internal IWGameMount Content => IWGameMount.Of( GameIdent );

	internal static Mw2Mount Mount => Mw2Mount.Current;
	/// <summary>The zone its sounds are looked for in.</summary>
	internal static string SoundZone => Mount?.MultiplayerSoundZone;
	internal string GameSounds => Content?.MultiplayerSoundZone;

	/// <summary>Whether the player at this machine called it in.</summary>
	internal bool Mine => Caller.IsValid() && Caller.GetComponent<PlayerController>() is { IsProxy: false };

	/// <summary>Puts one into the world for everyone. On the host.</summary>
	internal static T Make<T>( Scene scene, GameObject caller, string name, Transform at, Action<T> setup = null ) where T : Mw2Streak, new()
	{
		var go = scene.CreateObject( true );
		go.Name = name;
		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( StreakWorld.Tag );
		go.Tags.Add( "removable" );
		go.WorldTransform = at;
		var streak = go.AddComponent<T>( false );
		streak.Caller = caller;
		setup?.Invoke( streak );
		streak.Enabled = true;
		go.NetworkSpawn();
		return streak;
	}

	protected override async Task OnLoad()
	{
		if ( Content is null ) await Sandbox.Mounting.Directory.Mount( GameIdent );
	}

	/// <summary>An effect at a place, facing a way.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void Show( string effect, Vector3 at, Vector3 ahead ) => IWFx.Play( Scene, Content, effect, new Transform( at, Facing( ahead ) ) );

	/// <summary>A sound heard from a place.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void Hear( string alias, Vector3 at ) => Content?.PlayAt( alias, GameSounds, at );

	/// <summary>Something going off: what is seen of it, what is heard, and what it does to whoever is near.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void GoOff( string effect, string sound, Vector3 at, Vector3 normal, float quake, float time, float reach, float shock )
	{
		if ( Application.IsDedicatedServer ) return;
		IWFx.Play( Scene, Content, effect, new Transform( at, Facing( normal ) ) );
		Content?.PlayAt( sound, GameSounds, at );
		if ( quake > 0 ) IWShake.Add( Scene, at, quake, time, reach );
		if ( shock <= 0 || StreakWorld.LocalPlayer( Scene ) is not { } player || Mw2RideView.Local is not null ) return;
		float away = player.WorldPosition.Distance( at );
		if ( away < shock ) IWShellShock.Begin( player, Content, ShockKind.Blast, MathX.Lerp( 3, 1, away / shock ) );
	}

	/// <summary>What a bullet strikes, which is the water if it goes into any on its way.</summary>
	protected void Struck( int row, in SceneTraceResult tr )
	{
		if ( IWWater.Enters( Scene, tr.StartPosition, tr.EndPosition, out var at, out var normal ) ) Struck( row, at, normal, IWSurface.Index( "water" ) );
		else if ( tr.Hit ) Struck( row, tr.EndPosition, tr.Normal, IWSurface.Of( tr ) );
	}

	/// <summary>A bullet striking something.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	protected void Struck( int row, Vector3 at, Vector3 normal, int surface )
	{
		if ( Application.IsDedicatedServer || Content is not { } mount ) return;
		IWFx.Play( Scene, mount, mount.ImpactEffect( row, surface ) ?? mount.ImpactEffect( row, 0 ), new Transform( at, Facing( normal ) ) );
	}

	static Rotation Facing( Vector3 way ) => way.IsNearZeroLength ? Rotation.Identity : Rotation.LookAt( way );

	/// <summary>What Modern Warfare 2's own file says of one of its weapons.</summary>
	internal static WeaponData Gun( string weapon ) => Mount?.GetWeaponData( weapon );

	/// <summary>What a bullet of a weapon does so far off: the most up to one distance, the least from another on.</summary>
	internal static float DamageAt( WeaponData gun, float distance, float otherwise )
	{
		if ( gun is null ) return otherwise;
		float share = Math.Clamp( (distance - gun.MaxDamageRange) / MathF.Max( gun.MinDamageRange - gun.MaxDamageRange, 1 ), 0, 1 );
		return MathX.Lerp( gun.Damage, gun.MinDamage, share );
	}

	int _traced;

	/// <summary>A bullet's way through the air, which the game shows of every so many of a gun's shots. On the host.</summary>
	protected void Traced( string weapon, Vector3 from, Vector3 to )
	{
		if ( Gun( weapon )?.Tracer is { } tracer && ++_traced % tracer.Every == 0 ) ShowTracer( weapon, from, to );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowTracer( string weapon, Vector3 from, Vector3 to ) => Mw2Tracers.Add( Scene, Gun( weapon )?.Tracer, from, to );

	List<SoundHandle> _lastShot = [];

	/// <summary>
	/// One shot of a gun, heard in the head or from a place. The game plays a gun's shots on a channel that holds one sound
	/// at a time, so each cuts off the one before it.
	/// </summary>
	protected void PlayShot( string alias, Vector3? at = null )
	{
		foreach ( var sound in _lastShot ) sound?.Stop( 0.02f );
		_lastShot = Content?.PlayAll( alias, GameSounds, at ) ?? [];
	}

	internal static SoundHandle PlayInHead( string alias ) => Mount?.PlayAll( alias, SoundZone ).FirstOrDefault();
}
