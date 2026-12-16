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

	readonly Dictionary<BaseCombatWeapon, int> _rounds = [];

	/// <summary>Guns that are not the games' do not say when they are fired: a player's is watched for rounds going out of it.</summary>
	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInChildren<BaseCombatWeapon>() is not { } weapon || weapon is IWWeapon ) continue;
			int rounds = weapon.Clip1;
			if ( _rounds.TryGetValue( weapon, out int was ) && rounds < was )
			{
				var eye = player.EyeTransform;
				var end = eye.Position + eye.Rotation.Forward * weapon.Ballistics.Range;
				var tr = Scene.Trace.Ray( eye.Position, end ).WithoutTags( "trigger", "playerclip", "playercontroller" ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
				if ( Enters( Scene, eye.Position, tr.EndPosition, out var at, out var normal ) )
					Splash( Scene, IWGameMount.Of( GameIdent ), 0, "bullet_small", at, normal );
			}
			_rounds[weapon] = rounds;
		}
	}
}
