namespace IWEngine.IW4;

public enum StreakKind
{
	Uav, CarePackage, CounterUav, Sentry, Predator, Precision, Harrier, Helicopter, Emergency, SentryDrop, PaveLow, Stealth, Gunner, Ac130, Emp, Nuke,
	// Call of Duty 4's
	Radar, Airstrike, Support,
}

/// <summary>How a killstreak is called in: by a button, by a place picked on the tablet's map, by looking through it, by throwing smoke, or by standing it on the ground.</summary>
enum StreakUse { Button, Map, Ride, Marker, Place }

/// <param name="Weapon">The weapon of the game that is in the hands while calling it in.</param>
/// <param name="Icon">The material of its picture.</param>
/// <param name="Turns">Whether the way it comes in is picked as well as the place.</param>
/// <param name="Chance">How likely it is in a care package, and in an emergency airdrop, against the rest.</param>
/// <param name="Game">Which of the games it is of.</param>
sealed record StreakInfo( StreakKind Kind, string Weapon, string Title, string Icon, StreakUse Use, bool Turns = false, int Chance = 0, int MegaChance = 0, string Game = Mw2Mount.GameIdent )
{
	public string Slug => Mw2Mount.AmmoIdent( Title );
}

/// <summary>The games' multiplayer killstreaks, each offered as the weapon the game puts in the hands to call it in.</summary>
static class Streaks
{
	/// <summary>The chances of ammunition turning up in a care package, and in an emergency airdrop.</summary>
	public const int AmmoChance = 17, AmmoMegaChance = 12;

	public static readonly StreakInfo[] All =
	[
		new( StreakKind.Uav, "killstreak_uav_mp", "UAV", "specialty_uav", StreakUse.Button, false, 17, 12 ),
		new( StreakKind.CarePackage, "airdrop_marker_mp", "Care Package", "specialty_carepackage", StreakUse.Marker ),
		new( StreakKind.CounterUav, "killstreak_counter_uav_mp", "Counter-UAV", "specialty_counter_uav", StreakUse.Button, false, 15, 16 ),
		new( StreakKind.Sentry, "killstreak_sentry_mp", "Sentry Gun", "specialty_airdrop_sentry_minigun", StreakUse.Place, false, 12, 16 ),
		new( StreakKind.Predator, "killstreak_predator_missile_mp", "Predator Missile", "specialty_predator_missile", StreakUse.Ride, false, 12, 14 ),
		new( StreakKind.Precision, "killstreak_precision_airstrike_mp", "Precision Airstrike", "specialty_precision_airstrike", StreakUse.Map, true, 11, 10 ),
		new( StreakKind.Harrier, "killstreak_harrier_airstrike_mp", "Harrier Strike", "specialty_harrier_strike", StreakUse.Map, false, 7, 5 ),
		new( StreakKind.Helicopter, "killstreak_helicopter_mp", "Attack Helicopter", "specialty_helicopter_support", StreakUse.Button, false, 7, 5 ),
		new( StreakKind.Emergency, "airdrop_mega_marker_mp", "Emergency Airdrop", "specialty_airdrop_emergency", StreakUse.Marker ),
		new( StreakKind.SentryDrop, "airdrop_sentry_marker_mp", "Sentry Airdrop", "specialty_airdrop_sentry_minigun", StreakUse.Marker ),
		new( StreakKind.PaveLow, "killstreak_helicopter_flares_mp", "Pave Low", "specialty_helicopter_flares", StreakUse.Button, false, 5, 3 ),
		new( StreakKind.Stealth, "killstreak_stealth_airstrike_mp", "Stealth Bomber", "specialty_stealth_bomber", StreakUse.Map, true, 5, 3 ),
		new( StreakKind.Gunner, "killstreak_helicopter_minigun_mp", "Chopper Gunner", "specialty_cobra_gunner", StreakUse.Ride, false, 3, 2 ),
		new( StreakKind.Ac130, "killstreak_ac130_mp", "AC130", "specialty_ac130", StreakUse.Ride, false, 3, 2 ),
		new( StreakKind.Emp, "killstreak_emp_mp", "EMP", "dpad_killstreak_emp", StreakUse.Button, false, 1 ),
		new( StreakKind.Nuke, "killstreak_nuke_mp", "Tactical Nuke", "specialty_nuke", StreakUse.Button ),

		new( StreakKind.Radar, "radar_mp", "UAV", "compass_objpoint_satallite", StreakUse.Button, Game: "cod4" ),
		new( StreakKind.Airstrike, "airstrike_mp", "Airstrike", "compass_objpoint_airstrike", StreakUse.Map, Game: "cod4" ),
		new( StreakKind.Support, "helicopter_mp", "Helicopter", "compass_objpoint_helicopter", StreakUse.Button, Game: "cod4" ),
	];

	static readonly Dictionary<string, StreakInfo> _byWeapon = All.ToDictionary( s => s.Weapon, StringComparer.OrdinalIgnoreCase );

	public static StreakInfo Of( string weapon ) => weapon is not null && _byWeapon.TryGetValue( weapon, out var streak ) ? streak : null;
	public static StreakInfo Of( StreakKind kind ) => All.First( s => s.Kind == kind );
}

/// <summary>
/// A killstreak's picture as a small flat card. The spawn menu makes a weapon's picture by looking at its prefab, so the
/// prefab carries this for it to look at.
/// </summary>
sealed class StreakCardLoader( StreakInfo streak ) : ResourceLoader<IWGameMount>
{
	/// <summary>How wide the card is.</summary>
	public const float Size = 4;

	public static string PathOf( StreakInfo streak ) => "killstreaks/" + streak.Slug;

	protected override object Load()
	{
		if ( Host.MaterialImage( streak.Icon ) is not { } picture ) return null;
		var material = Material.Create( Path + ".picture", Host.Shader );
		material.SetFeature( "F_ALPHA_TEST", 1 );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		material.Set( "g_flUnlit", 1f );
		material.Set( "g_tColor", picture );

		// lying flat, seen from below with its top ahead and its left to the left
		const float half = Size / 2;
		IwVertex Corner( float ahead, float left, float u, float v ) => new()
		{
			Position = new Vector3( ahead * half, left * half, 0 ),
			Normal = Vector3.Down,
			Tangent = new Vector4( 0, -1, 0, 1 ),
			TexCoord = new Vector2( u, v ),
			Color = Color32.White,
		};
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( 4, new List<IwVertex> { Corner( 1, 1, 0, 0 ), Corner( 1, -1, 1, 0 ), Corner( -1, -1, 1, 1 ), Corner( -1, 1, 0, 1 ) } );
		mesh.CreateIndexBuffer( 6, new List<int> { 0, 1, 2, 0, 2, 3 } );
		mesh.Bounds = new BBox( new Vector3( -half, -half, -0.1f ), new Vector3( half, half, 0.1f ) );
		return Model.Builder.WithName( Path ).AddMesh( mesh ).Create();
	}
}

/// <summary>The card in a killstreak's prefab, there for the spawn menu alone: it goes as soon as the weapon is in the world.</summary>
[Hide]
public sealed class Mw2StreakCard : Component
{
	protected override void OnAwake()
	{
		if ( Scene is { IsEditor: false } ) GameObject.Destroy();
	}
}
