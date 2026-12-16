namespace IW4;

/// <summary>
/// What the game's soldiers in a scene have in common: what there is to be heard, who throws a grenade next, how many are
/// after one target, and the cover that has been found.
/// </summary>
public sealed class Mw2Battle : GameObjectSystem<Mw2Battle>
{
	internal readonly List<Mw2Npc> Soldiers = [];
	internal CoverMap Cover { get; }

	public Mw2Battle( Scene scene ) : base( scene )
	{
		Cover = new CoverMap( scene );
		Listen( Stage.StartUpdate, 0, Tick, "Mw2Battle" );
	}

	void Tick()
	{
		if ( Soldiers.Count == 0 || !Networking.IsHost ) return;
		Soldiers.RemoveAll( s => !s.IsValid() );
		Cover.Work();
		HearOtherGuns();
	}

	// ---- what is heard -----------------------------------------------------------------------------

	/// <summary>How far off the game has its soldiers hear things.</summary>
	const float GunshotRange = 2048, QuietRange = 128, BulletRange = 96, BlastRange = 1024;
	internal const float FootstepRange = 512, PainRange = 512, DeathRange = 1024, NewEnemyRange = 1024;

	/// <summary>A shot: those in earshot know of who fired it, and those it passes close to keep their heads down.</summary>
	internal void HearBullet( GameObject shooter, Vector3 from, Vector3 to, bool loud, bool quiet )
	{
		if ( !shooter.IsValid() ) return;
		shooter = shooter.Root;
		foreach ( var soldier in Soldiers )
		{
			if ( !soldier.IsValid() || soldier.GameObject == shooter ) continue;
			if ( loud && soldier.WorldPosition.Distance( from ) < (quiet ? QuietRange : GunshotRange) ) soldier.Heard( shooter, from );
			var head = soldier.Eye;
			var line = to - from;
			float t = line.LengthSquared > 1 ? Math.Clamp( (head - from).Dot( line ) / line.LengthSquared, 0, 1 ) : 0;
			if ( t > 0 && head.Distance( from + line * t ) < BulletRange ) soldier.Whizzed( shooter, from );
		}
	}

	internal void HearBlast( GameObject by, Vector3 at )
	{
		foreach ( var soldier in Soldiers )
			if ( soldier.IsValid() && soldier.WorldPosition.Distance( at ) < BlastRange ) soldier.Startled( by, at );
	}

	internal void HearCry( Mw2Npc crier, GameObject attacker, float range )
	{
		if ( !attacker.IsValid() ) return;
		foreach ( var soldier in Soldiers )
			if ( soldier.IsValid() && soldier != crier && soldier.SameSide( crier ) && soldier.WorldPosition.Distance( crier.WorldPosition ) < range )
				soldier.Heard( attacker, attacker.WorldPosition );
	}

	readonly Dictionary<BaseCombatWeapon, int> _rounds = [];

	/// <summary>Guns that are not the game's do not say when they are fired: a player's is watched for rounds going out of it.</summary>
	void HearOtherGuns()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInChildren<BaseCombatWeapon>() is not { } weapon || weapon is Mw2Weapon ) continue;
			int rounds = weapon.Clip1;
			if ( _rounds.TryGetValue( weapon, out int was ) && rounds < was )
			{
				var eye = player.EyeTransform;
				HearBullet( player.GameObject, eye.Position, eye.Position + eye.Rotation.Forward * 4096, true, false );
			}
			_rounds[weapon] = rounds;
		}
	}

	// ---- grenades ----------------------------------------------------------------------------------

	readonly Dictionary<(string Side, bool AtPlayer), float> _nextGrenade = [];

	/// <summary>The game keeps one clock for each side and kind of target, so that a squad does not throw all at once.</summary>
	internal bool MayThrow( string side, bool atPlayer )
	{
		if ( _nextGrenade.TryGetValue( (side, atPlayer), out float next ) ) return Time.Now >= next;
		_nextGrenade[(side, atPlayer)] = Time.Now + Game.Random.Float( 0, 10 );
		return false;
	}

	internal void Threw( string side, bool atPlayer ) => _nextGrenade[(side, atPlayer)] = Time.Now + (atPlayer ? Game.Random.Float( 15, 30 ) : Game.Random.Float( 40, 100 ));

	// ---- what is said --------------------------------------------------------------------------------

	readonly Dictionary<string, float> _quietUntil = [];

	/// <summary>One of a side speaks at a time, and not all the time.</summary>
	internal bool MaySpeak( string side, float pause )
	{
		if ( _quietUntil.TryGetValue( side, out float until ) && Time.Now < until ) return false;
		_quietUntil[side] = Time.Now + pause;
		return true;
	}

	// ---- dying slowly ---------------------------------------------------------------------------------

	int _deathsUntilCrawl = Game.Random.Int( 5, 12 );
	float _nextCrawl;

	/// <summary>Whether someone badly hurt gets to crawl off rather than die at once: the game lets one in several.</summary>
	internal bool TakeCrawl( bool legs )
	{
		if ( Time.Now < _nextCrawl || --_deathsUntilCrawl > 0 && !legs ) return false;
		_deathsUntilCrawl = Game.Random.Int( 10, 30 );
		_nextCrawl = Time.Now + Game.Random.Float( 7, 13 );
		return true;
	}

	// ---- who is after whom ----------------------------------------------------------------------------

	internal int Attackers( GameObject target, Mw2Npc but )
	{
		int count = 0;
		foreach ( var soldier in Soldiers )
			if ( soldier != but && soldier.IsValid() && soldier.Enemy == target ) count++;
		return count;
	}

	// ---- sparing players -------------------------------------------------------------------------------

	readonly Dictionary<GameObject, float> _spared = [];

	/// <summary>For a moment after a player is badly hit every bullet misses them, so that a squad cannot kill them all at once.</summary>
	internal void Spare( GameObject player, float seconds ) => _spared[player] = Time.Now + seconds;

	internal bool Spared( GameObject player ) => _spared.TryGetValue( player, out float until ) && Time.Now < until;
}
