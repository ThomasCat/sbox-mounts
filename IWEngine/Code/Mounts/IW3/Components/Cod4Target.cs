namespace IWEngine.IW3;

/// <summary>
/// A target of the game's training course, on a hinge at its foot: it springs up, and falls back when it is shot
/// (cargoship_targets and targetDummyThink in maps/killhouse_code.gsc).
/// </summary>
[Title( "Call of Duty 4 Target" ), Category( "Call of Duty 4" ), Icon( "adjust" )]
public sealed class Cod4Target : Component, Component.IDamageable
{
	/// <summary>Those on the lanes of the rifle range, those nothing raises, and the two boards at the front of the range.</summary>
	internal const int Range = 0, Unused = -1, BoardUp = -2, BoardDown = -3;

	[Property] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	/// <summary>Which part of the course it belongs to.</summary>
	[Property] public int Position { get; set; } = Unused;
	/// <summary>How it is turned when it is down. It is not turned at all when it stands.</summary>
	[Property] public Rotation Lowered { get; set; }
	/// <summary>Which of the level's pieces it is, by the name of its model.</summary>
	[Property] public string Piece { get; set; }
	/// <summary>Where there is a lamp that is lit while it is up.</summary>
	[Property] public Vector3? LampAt { get; set; }

	/// <summary>What is drawn of each piece and what it stops, which every machine builds from its own copy of the level.</summary>
	internal static readonly Dictionary<string, (Model Drawn, Model Solid)> Pieces = [];

	/// <summary>Whether it is up, or on its way there.</summary>
	[Sync( SyncFlags.FromHost )] public bool Raised { get; private set; }
	/// <summary>How many times it has been shot down. Only on the host.</summary>
	internal int Hits { get; private set; }

	// the script's times: a quarter of a second up, and down when hit
	const float SwingTime = 0.25f;
	float _up;
	TimeSince _raised;
	bool _dressed;
	GameObject _lamp;

	/// <summary>Someone who has joined has only the host's word for what is here, and finds the rest in their own level.</summary>
	void Dress()
	{
		if ( _dressed || Piece is null || !Pieces.TryGetValue( Piece, out var piece ) ) return;
		_dressed = true;
		if ( piece.Drawn is not null && GetComponent<ModelRenderer>() is { } renderer && renderer.Model != piece.Drawn ) renderer.Model = piece.Drawn;
		if ( piece.Solid is not null && GetComponent<ModelCollider>() is { } collider && collider.Model != piece.Solid ) collider.Model = piece.Solid;
		if ( LampAt is { } at ) _lamp = Scene.GetAllComponents<Light>().FirstOrDefault( l => l.WorldPosition.Distance( at ) < 2 )?.GameObject;
	}

	/// <summary>On the host: springs it up.</summary>
	internal void Raise()
	{
		if ( Raised ) return;
		Raised = true;
		_raised = 0;
		Play( "killhouse_target_up_metal" );
	}

	/// <summary>On the host: lets it fall, without its having been hit.</summary>
	internal void Lower()
	{
		if ( !Raised ) return;
		Raised = false;
		Play( "killhouse_target_up" );
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !Raised || _raised < SwingTime || damage.Damage <= 0 ) return;
		// something bumping into it is not a hit
		if ( damage.Tags.Has( "impact" ) || damage.Tags.Has( "physics" ) ) return;
		Raised = false;
		Hits++;
		Play( "killhouse_buzzer" );
		Play( "killhouse_target_up" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( string alias ) => IWGameMount.Of( GameIdent )?.PlaySound( alias, WorldPosition + Vector3.Up * 40 );

	protected override void OnUpdate()
	{
		Dress();
		float goal = Raised ? 1 : 0;
		if ( _lamp.IsValid() && _lamp.Enabled != Raised ) _lamp.Enabled = Raised;
		if ( _up == goal ) return;
		_up = _up.Approach( goal, Time.Delta / SwingTime );
		// it gets going and comes to rest over the first and last of it
		WorldRotation = Rotation.Slerp( Lowered, Rotation.Identity, _up * _up * (3 - 2 * _up) );
	}
}

/// <summary>
/// The rifle range at the start of the game's first mission, whose lessons follow one another for ever as each of their
/// targets is hit: the board overhead and then the one below, the three on the lanes at once, and then those one at a time
/// in any order (new_look_training_handler, rifle_hip_shooting and timedTargets in maps/killhouse.gsc).
/// </summary>
[Title( "Call of Duty 4 Rifle Range" ), Category( "Call of Duty 4" ), Icon( "adjust" )]
public sealed class Cod4Range : Component
{
	/// <summary>How many of the timed targets the game has the player hit before it moves on.</summary>
	const int Timed = 7;
	/// <summary>A moment between one lesson and the next. Between the timed targets the script waits a tenth of a second.</summary>
	const float Pause = 1, Next = 0.1f;

	readonly List<(Cod4Target Target, int Hits)> _up = [];
	Cod4Target[] _lanes, _boards;
	Cod4Target _last;
	int _step;
	TimeUntil _next = Pause;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		_lanes ??= [.. Scene.GetAllComponents<Cod4Target>().Where( t => t.Position == Cod4Target.Range )];
		_boards ??= [.. Scene.GetAllComponents<Cod4Target>().Where( t => t.Position is Cod4Target.BoardUp or Cod4Target.BoardDown ).OrderByDescending( t => t.Position )];
		if ( _lanes.Length == 0 ) return;

		if ( _up.Count > 0 )
		{
			_up.RemoveAll( u => !u.Target.IsValid() || u.Target.Hits != u.Hits );
			if ( _up.Count > 0 ) return;
			_step++;
			_next = _step <= _boards.Length + 1 || _step > _boards.Length + Timed ? Pause : Next;
		}
		if ( !_next ) return;

		if ( _step > _boards.Length + Timed ) _step = 0;
		if ( _step < _boards.Length ) Raise( _boards[_step] );
		else if ( _step == _boards.Length ) foreach ( var target in _lanes ) Raise( target );
		else Raise( _last = Game.Random.FromArray( _lanes.Where( t => t != _last || _lanes.Length == 1 ).ToArray() ) );
	}

	void Raise( Cod4Target target )
	{
		if ( !target.IsValid() ) return;
		_up.Add( (target, target.Hits) );
		target.Raise();
	}
}
