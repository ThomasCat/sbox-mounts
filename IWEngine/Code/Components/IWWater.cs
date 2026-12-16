using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// The water of a level, as its collision map has it. Nothing is stopped by it, so it is a trigger that traces leave alone
/// unless they ask for it. It is looked for to show where bullets and blasts meet it, with the games' own effects.
/// </summary>
public sealed class IWWater : Component
{
	internal const string Tag = "cod4water";

	/// <summary>The games' missileWaterMaxDepth: something that goes off further down than this is neither seen nor heard.</summary>
	const float MaxDepth = 60;

	/// <summary>The mount the level is from, whose effects guns that are not the games' have here.</summary>
	[Property] public string GameIdent { get; set; }

	/// <summary>Where the way from one place to another first goes into water, if it does.</summary>
	internal static bool Enters( Scene scene, Vector3 from, Vector3 to, out Vector3 at, out Vector3 normal )
	{
		(at, normal) = (default, Vector3.Up);
		if ( from.AlmostEqual( to ) ) return false;
		var tr = scene.Trace.Ray( from, to ).HitTriggersOnly().WithTag( Tag ).Run();
		// a bullet that is fired under water has no surface to break
		if ( !tr.Hit || tr.StartedSolid ) return false;
		(at, normal) = (tr.EndPosition, tr.Normal);
		return true;
	}

	/// <summary>Whether a place is under water, and where the surface over it is. Without one, it is too deep for a blast to show.</summary>
	internal static bool Covers( Scene scene, Vector3 place, out Vector3? surface )
	{
		surface = null;
		if ( !scene.Trace.Ray( place, place + Vector3.Up * 0.1f ).HitTriggersOnly().WithTag( Tag ).Run().StartedSolid ) return false;
		if ( Enters( scene, place + Vector3.Up * MaxDepth, place, out var at, out _ ) ) surface = at;
		return true;
	}

	/// <summary>What is seen and heard of a bullet going into water.</summary>
	internal static void Splash( Scene scene, IWGameMount mount, int row, string sound, Vector3 at, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || mount is null ) return;
		IWFx.Play( scene, mount, mount.ImpactEffect( row, IWSurface.Index( "water" ) ), new Transform( at, Rotation.LookAt( normal ) ) );
		if ( sound is not null ) mount.PlaySound( $"{sound}_water", at );
	}

	/// <summary>Reads the splashes ahead of the first one, so that it does not hold up the game.</summary>
	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || IWGameMount.Of( GameIdent ) is not { } mount ) return;
		for ( int row = 0; row < 9; row++ ) mount.GetEffect( mount.ImpactEffect( row, IWSurface.Index( "water" ) ) );
	}

	/// <summary>
	/// Where a shot meets water: on its way to where it ended, or there, as some levels have the surface of their water as
	/// something solid.
	/// </summary>
	internal static bool Meets( Scene scene, Vector3 from, Vector3 to, GameObject struck, Vector3 struckNormal, out Vector3 at, out Vector3 normal )
	{
		if ( Enters( scene, from, to, out at, out normal ) ) return true;
		if ( !struck.IsValid() || struck.GetComponent<IWSurface>() is not { } surface || surface.Type != IWSurface.Index( "water" ) ) return false;
		(at, normal) = (to, struckNormal);
		return true;
	}

	// ---- what is not the games' own ----------------------------------------------------------------

	readonly HashSet<RadiusDamage> _blasts = [];

	/// <summary>Looks out for weapons and blasts that are not the games', which know nothing of their water.</summary>
	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		foreach ( var weapon in Scene.GetAllComponents<BaseCombatWeapon>() )
		{
			if ( weapon is IWWeapon || weapon.GetComponent<IWWaterShots>() is not null ) continue;
			var shots = weapon.AddComponent<IWWaterShots>();
			shots.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
			shots.GameIdent = GameIdent;
		}

		_blasts.RemoveWhere( b => !b.IsValid() );
		foreach ( var blast in Scene.GetAllComponents<RadiusDamage>() )
			if ( _blasts.Add( blast ) && blast.DamageOnEnabled ) Blast( blast.WorldPosition );
	}

	/// <summary>A blast in water, or close over it.</summary>
	void Blast( Vector3 place )
	{
		const float near = 32;
		Vector3 at;
		if ( Covers( Scene, place, out var surface ) )
		{
			if ( surface is not { } top ) return;
			at = top;
		}
		else
		{
			var from = place + Vector3.Up * 8;
			var tr = Scene.Trace.Ray( from, place + Vector3.Down * near ).IgnoreDynamic().WithoutTags( "trigger", "playerclip" ).Run();
			if ( !Meets( Scene, from, tr.EndPosition, tr.GameObject, tr.Normal, out at, out _ ) ) return;
		}
		if ( IWGameMount.Of( GameIdent ) is not { } mount ) return;
		IWFx.Play( Scene, mount, mount.ImpactEffect( mount.GrenadeRow, IWSurface.Index( "water" ) ), new Transform( at, Rotation.LookAt( Vector3.Up ) ) );
		mount.PlaySound( "grenade_explode_water", at );
	}
}

/// <summary>
/// Goes on a weapon that is not the games' while it is in a level of theirs, to show its shots going into the water. All it
/// is told is that the weapon attacked, so it works out for itself where the bullets go, by the weapon's own numbers.
/// </summary>
public sealed class IWWaterShots : Component, BaseCombatWeapon.IEvents
{
	internal string GameIdent { get; set; }

	/// <summary>How far a swing of something in the hand reaches.</summary>
	const float Swing = 128;

	int _loaded;

	// what its other trigger launches is not a bullet, and comes out of its own magazine
	protected override void OnUpdate() => _loaded = GetComponent<BaseCombatWeapon>()?.Clip2 ?? 0;

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( Application.IsDedicatedServer || !string.Equals( name, WeaponEvents.Attack, StringComparison.OrdinalIgnoreCase ) ) return;
		if ( weapon.GameObject != GameObject || weapon.Clip2 < _loaded || IWGameMount.Of( GameIdent ) is not { } mount ) return;

		// launchers, tools and cameras have none of these
		var tags = weapon.AttackDamageTags;
		bool swing = tags?.Has( "melee" ) == true;
		if ( !swing && tags?.Has( "bullet" ) != true && tags?.Has( "buckshot" ) != true ) return;

		var config = weapon.Ballistics;
		int pellets = swing ? 1 : Math.Clamp( config.Pellets, 1, 16 );
		var aim = weapon.AimRay;
		for ( int i = 0; i < pellets; i++ )
		{
			var way = swing ? aim.Forward : aim.Forward.WithAimCone( config.SpreadBase.x, config.SpreadBase.y );
			var trace = Scene.Trace.Ray( aim.Position, aim.Position + way * (swing ? Swing : config.Range) )
				.WithoutTags( "trigger", "playerclip", "playercontroller" ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject );
			if ( weapon.IsHeld ) trace = trace.IgnoreGameObjectHierarchy( GameObject.Root );
			var tr = trace.Run();
			if ( IWWater.Meets( Scene, aim.Position, tr.EndPosition, tr.GameObject, tr.Normal, out var at, out var normal ) )
				IWWater.Splash( Scene, mount, 0, i == 0 ? "bullet_small" : null, at, normal );
		}
	}
}
