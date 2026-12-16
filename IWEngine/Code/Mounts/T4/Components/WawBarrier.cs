using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>
/// A window the dead come in by (_zombiemode_blockers_new): they tear its boards off one at a time, and once the last is
/// gone they climb in. Anyone who stands at it can put the boards back.
/// </summary>
[Title( "World at War Barrier" ), Category( "Call of Duty" ), Icon( "fence" )]
public sealed class WawBarrier : WawMachine
{
	[Property] public List<GameObject> Boards { get; set; } = [];
	/// <summary>The number the level gives each board, which says how it is torn at, or 0.</summary>
	[Property] public List<int> Numbers { get; set; } = [];
	[Property] public GameObject Clip { get; set; }
	[Property] public bool Stone { get; set; }
	/// <summary>The way over the sill, from outside in.</summary>
	[Property] public bool HasWay { get; set; }
	[Property] public Vector3 WayFrom { get; set; }
	[Property] public Vector3 WayTo { get; set; }

	/// <summary>The boards that are off, a bit for each.</summary>
	[Sync( SyncFlags.FromHost )] int Off { get; set; }

	/// <summary>The script's numbers: a board goes back every second, a torn one flies this far at this speed, and the dead stand this far off.</summary>
	const float MendEvery = 1, FliesLeast = 100, FliesMost = 200, SpeedLeast = 200, SpeedMost = 300, StandOff = 36, StandApart = 28;

	static readonly List<WawBarrier> All = [];

	sealed class Board
	{
		public GameObject Part;
		public Vector3 Rest;
		public bool Off;
		public float Since = 1000;
		public Vector3 From, Velocity;
		public float Time, Pitch;
		public bool Slammed = true;
	}

	readonly List<Board> _boards = [];
	readonly IWNpc[] _stands = new IWNpc[3];
	NavMeshLink _way;

	/// <summary>The one that is climbing in by it.</summary>
	internal IWNpc Climber;

	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );

	protected override void OnStart()
	{
		foreach ( var part in Boards )
			_boards.Add( new Board { Part = part, Rest = part.IsValid() ? part.WorldPosition : default } );
		if ( !Networking.IsHost || !HasWay ) return;
		var go = new GameObject( GameObject, true, "way in" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_way = go.AddComponent<NavMeshLink>( false );
		(_way.WorldStartPosition, _way.WorldEndPosition) = (WayFrom, WayTo);
		_way.IsBiDirectional = false;
		_way.ConnectionRadius = 40;
	}

	int AllOff => (1 << _boards.Count) - 1;
	internal bool Open => _boards.Count > 0 && Off == AllOff;

	// ---- putting boards back -------------------------------------------------------------------------

	internal override float Again => MendEvery;

	internal override (string Title, string Icon)? Offer( PlayerController who ) => Off == 0 ? null : (Stone ? "Hold to rebuild the wall" : "Hold to rebuild the barrier", "fence");

	protected override void Used( PlayerController who )
	{
		var off = Enumerable.Range( 0, _boards.Count ).Where( i => (Off & 1 << i) != 0 ).ToList();
		if ( off.Count == 0 ) return;
		int board = off[Game.Random.Int( 0, off.Count - 1 )];
		Off &= ~(1 << board);
		Hear( "boards_float", _boards[board].Rest );
		Hear( "repair_boards", _boards[board].Rest );
	}

	// ---- tearing them off ----------------------------------------------------------------------------

	/// <summary>
	/// The barrier one of the dead has to get through to reach someone it can't walk to: of those it can walk to the outside
	/// of, the one the way through is shortest by.
	/// </summary>
	internal static WawBarrier Between( IWNpc who, Vector3 target )
	{
		WawBarrier best = null;
		float least = float.PositiveInfinity;
		foreach ( var barrier in All )
		{
			if ( !barrier.IsValid() || !barrier.HasWay || barrier.Scene != who.Scene ) continue;
			float far = who.WorldPosition.Distance( barrier.WorldPosition ) + barrier.WorldPosition.Distance( target );
			if ( far >= least || !barrier.Reaches( who ) ) continue;
			(best, least) = (barrier, far);
		}
		return best;
	}

	bool Reaches( IWNpc who )
	{
		if ( Scene.NavMesh.GetClosestPoint( WorldPosition, 64 ) is not { } outside ) return false;
		return who.WorldPosition.Distance( outside ) < 60 || Scene.NavMesh.GetSimplePath( who.WorldPosition, outside ) is { Count: > 1 } path && path[^1].Distance( outside ) < 40;
	}

	/// <summary>Takes one of the three places to stand and tear at it, the middle one first, or gives -1 if all are taken.</summary>
	internal int Claim( IWNpc who )
	{
		for ( int i = 0; i < _stands.Length; i++ )
		{
			if ( _stands[i].IsValid() && _stands[i] != who && _stands[i].Health > 0 ) continue;
			_stands[i] = who;
			return i;
		}
		return -1;
	}

	internal void Leave( IWNpc who )
	{
		for ( int i = 0; i < _stands.Length; i++ )
			if ( _stands[i] == who ) _stands[i] = null;
	}

	internal Vector3 StandAt( int place )
	{
		float dist = _boards.Count > 0 ? _boards.Min( b => b.Rest.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) ) - StandOff : 0;
		return WorldPosition + WorldRotation.Forward * dist + WorldRotation.Right * (place switch { 1 => StandApart, 2 => -StandApart, _ => 0 });
	}

	/// <summary>The nearest board still up: which it is, the number the level gives it, and where it is.</summary>
	internal (int Board, int Number, Vector3 At)? Nearest( Vector3 from )
	{
		(int, int, Vector3)? nearest = null;
		float least = float.PositiveInfinity;
		for ( int i = 0; i < _boards.Count; i++ )
		{
			if ( (Off & 1 << i) != 0 || _boards[i].Rest.Distance( from ) is var far && far >= least ) continue;
			least = far;
			nearest = (i, i < Numbers.Count ? Numbers[i] : 0, _boards[i].Rest);
		}
		return nearest;
	}

	/// <summary>On the host: a board comes off.</summary>
	internal void Tear( int board )
	{
		if ( board < 0 || board >= _boards.Count || (Off & 1 << board) != 0 ) return;
		Off |= 1 << board;
		var at = _boards[board].Rest;
		Hear( Stone ? "break_stone" : "break_boards", at );
		Show( "impacts/large_woodhit", at, -WorldRotation.Forward );
	}

	// ---- seeing it -----------------------------------------------------------------------------------

	protected override void OnUpdate()
	{
		for ( int i = 0; i < _boards.Count; i++ )
		{
			var board = _boards[i];
			if ( !board.Part.IsValid() ) continue;
			bool off = (Off & 1 << i) != 0;
			if ( off != board.Off ) Change( board, off );
			board.Since += Time.Delta;
			if ( board.Off ) Fly( board );
			else Return( board );
		}
		if ( Clip.IsValid() && Clip.Enabled == Open ) Clip.Enabled = !Open;
		if ( _way.IsValid() && _way.Enabled != Open ) _way.Enabled = Open;
	}

	void Change( Board board, bool off )
	{
		(board.Off, board.Since) = (off, 0);
		if ( board.Part.GetComponent<Collider>( true ) is { } solid ) solid.Enabled = !off;
		board.Part.Enabled = true;
		board.Slammed = off;
		if ( !off )
		{
			board.From = board.Part.WorldPosition;
			return;
		}
		// outwards, to the ground there, along an arc
		var from = board.Rest;
		var to = from - WorldRotation.Forward * Game.Random.Float( FliesLeast, FliesMost );
		var ground = Scene.Trace.Ray( to + Vector3.Up * 16, to - Vector3.Up * 200 ).WithoutTags( "player", "npc", "debris", "playerclip" ).Run();
		to = ground.Hit ? ground.HitPosition : to - Vector3.Up * 200;
		board.From = from;
		board.Time = MathF.Max( from.Distance( to ) / Game.Random.Float( SpeedLeast, SpeedMost ), 0.1f );
		board.Velocity = (to - from) / board.Time + Vector3.Up * 400 * board.Time;
		board.Pitch = Game.Random.Int( 0, 99 ) > 40 ? 180 : 90;
	}

	void Fly( Board board )
	{
		if ( board.Since > board.Time + 0.05f )
		{
			if ( board.Part.Enabled ) board.Part.Enabled = false;
			return;
		}
		float t = MathF.Min( board.Since, board.Time );
		board.Part.WorldPosition = board.From + board.Velocity * t - Vector3.Up * 400 * t * t;
		var axis = Rotation.FromYaw( WorldRotation.Yaw() + 180 );
		board.Part.WorldRotation = axis * Rotation.FromPitch( board.Pitch * t / board.Time ) * axis.Inverse;
	}

	/// <summary>It floats up to its height, turns straight, and slams home.</summary>
	void Return( Board board )
	{
		if ( board.Slammed ) return;
		const float lifts = 0.15f, turns = 0.3f, slams = 0.6f;
		var level = board.From.WithZ( board.Rest.z );
		float t = board.Since;
		board.Part.WorldRotation = Rotation.Slerp( board.Part.WorldRotation, Rotation.Identity, Math.Clamp( t / turns, 0, 1 ) );
		board.Part.WorldPosition = t < slams - 0.1f ? Vector3.Lerp( board.From, level, Math.Clamp( t / lifts, 0, 1 ) ) : Vector3.Lerp( level, board.Rest, Math.Clamp( (t - slams + 0.1f) / 0.1f, 0, 1 ) );
		if ( t < slams ) return;
		board.Slammed = true;
		board.Part.WorldPosition = board.Rest;
		board.Part.WorldRotation = Rotation.Identity;
		Mount?.PlayAt( "board_slam", Map, board.Rest );
		ShowHere( "impacts/large_woodhit", board.Rest, -WorldRotation.Forward );
	}
}

/// <summary>One of the pieces of a door, or of what is piled in the way, and what becomes of it.</summary>
[Title( "World at War Door Part" ), Category( "Call of Duty" ), Hide]
public sealed class WawDoorPart : Component
{
	/// <summary>It only stops things, and is gone once the way is open.</summary>
	[Property] public bool IsClip { get; set; }
	[Property] public float Time { get; set; } = 1;
	[Property] public float Delay { get; set; }
	[Property] public string Alias { get; set; }
	[Property] public Vector3 Slide { get; set; }
	[Property] public bool Turns { get; set; }
	[Property] public Angles TurnTo { get; set; }
	[Property] public bool Jiggles { get; set; }
	[Property] public string Dust { get; set; }
	/// <summary>Where it is whisked away to, if it is.</summary>
	[Property] public bool Leaves { get; set; }
	[Property] public Vector3 LeaveTo { get; set; }
	[Property] public Angles LeaveTurn { get; set; }
}

/// <summary>A door to be opened, or a pile to be cleared, once and for good (door_think, debris_think).</summary>
[Title( "World at War Door" ), Category( "Call of Duty" ), Icon( "door_front" )]
public sealed class WawDoor : WawMachine
{
	[Property] public bool Debris { get; set; }
	/// <summary>It opens with the power, and no other way.</summary>
	[Property] public bool Electric { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Open { get; set; }

	sealed class Moving
	{
		public WawDoorPart Part;
		public Vector3 Rest;
		public Rotation Turn;
		public float Jiggle, Wait;
		public bool Began, Done;
	}

	readonly List<Moving> _parts = [];
	readonly List<NavMeshArea> _blocks = [];
	TimeSince _since;
	bool _opening, _finished;

	protected override void OnStart()
	{
		foreach ( var part in GetComponentsInChildren<WawDoorPart>() )
		{
			_parts.Add( new Moving
			{
				Part = part, Rest = part.WorldPosition, Turn = part.WorldRotation,
				Jiggle = part.Jiggles ? Game.Random.Float( 0.6f, 1.2f ) : 0, Wait = part.Delay + (Debris ? 0 : Game.Random.Float( 0, 0.15f )),
			} );
			if ( Networking.IsHost && !Open ) Block( part );
		}
		// for who comes later it has been open all along
		if ( Open ) _since = 1000;
	}

	/// <summary>Keeps whatever finds its way about from going where it stands.</summary>
	void Block( WawDoorPart part )
	{
		if ( part.GetComponent<Collider>() is not { } solid ) return;
		var bounds = solid.GetWorldBounds();
		if ( bounds.Size.Length < 1 ) return;
		var go = new GameObject( GameObject, true, "blocks the way" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		(go.WorldPosition, go.WorldRotation) = (bounds.Center, Rotation.Identity);
		var area = go.AddComponent<NavMeshArea>( false );
		area.IsBlocker = true;
		area.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Box, Box = BBox.FromPositionAndSize( Vector3.Zero, bounds.Size + new Vector3( 8, 8, 32 ) ) };
		area.Enabled = true;
		_blocks.Add( area );
	}

	internal override (string Title, string Icon)? Offer( PlayerController who ) =>
		Open ? null : Electric ? ("Needs the power on", "power_off") : Debris ? ("Clear the debris", "delete_sweep") : ("Open the door", "door_front");

	protected override void Used( PlayerController who )
	{
		if ( Electric ) return;
		Hear( "cha_ching", WorldPosition );
		Open = true;
	}

	protected override void OnUpdate()
	{
		if ( Electric && !Open && Networking.IsHost && WawPower.IsOn( Scene ) ) Open = true;
		if ( !Open || _finished ) return;
		if ( !_opening )
		{
			_opening = true;
			if ( _since < 900 ) _since = 0;
			foreach ( var area in _blocks )
				if ( area.IsValid() ) area.GameObject.Destroy();
			_blocks.Clear();
		}
		_finished = true;
		foreach ( var moving in _parts )
		{
			if ( moving.Done || !moving.Part.IsValid() ) continue;
			if ( Debris ) Clear( moving );
			else Swing( moving );
			_finished &= moving.Done;
		}
	}

	void Swing( Moving moving )
	{
		var part = moving.Part;
		if ( part.IsClip ) { Away( moving ); return; }
		if ( !moving.Began ) Begin( moving, string.IsNullOrEmpty( part.Alias ) ? "door_slide_open" : part.Alias );
		float t = _since - moving.Wait;
		if ( part.Turns ) part.WorldRotation = Rotation.Slerp( moving.Turn, part.TurnTo.ToRotation(), Along( t, part.Time ) );
		else part.WorldPosition = moving.Rest + part.Slide * Along( t, part.Time, part.Time * 0.25f, part.Time * 0.25f );
		if ( t < part.Time ) return;
		moving.Done = true;
		// it stops things again where it has come to
		if ( part.GetComponent<Collider>( true ) is { } solid ) solid.Enabled = true;
	}

	/// <summary>What is piled up shakes, is whisked off and lands somewhere out of sight.</summary>
	void Clear( Moving moving )
	{
		var part = moving.Part;
		float leaves = _since - moving.Wait - moving.Jiggle;
		if ( part.IsClip )
		{
			if ( _since > _parts.Where( p => p.Part.IsValid() && p.Part.Leaves ).Select( p => p.Wait + p.Jiggle + p.Part.Time ).DefaultIfEmpty( 0 ).Max() ) Away( moving );
			return;
		}
		if ( !part.Leaves ) { Away( moving ); return; }
		if ( _since < moving.Wait ) return;
		if ( !moving.Began )
		{
			Begin( moving, "weap_wall" );
			if ( _since < 900 ) Mount?.PlayAt( "lightning_l", Map, moving.Rest );
			if ( _since < 900 ) ShowHere( "misc/fx_zombie_couch_effect", moving.Rest, Vector3.Up );
		}
		if ( leaves < 0 )
		{
			float shake = _since * 25;
			part.WorldRotation = moving.Turn * new Angles( MathF.Sin( shake ) * 5, MathF.Sin( shake * 1.3f ) * 5, MathF.Sin( shake * 0.7f ) * 5 ).ToRotation();
			return;
		}
		part.WorldPosition = Vector3.Lerp( moving.Rest, part.LeaveTo, Along( leaves, part.Time, part.Time * 0.5f ) );
		part.WorldRotation = Rotation.Slerp( moving.Turn, part.LeaveTurn.ToRotation(), Along( leaves, part.Time * 0.75f ) );
		if ( leaves < part.Time ) return;
		if ( _since < 900 )
		{
			Mount?.PlayAt( "couch_slam", Map, part.LeaveTo );
			if ( !string.IsNullOrEmpty( part.Dust ) ) ShowHere( "env/dirt/fx_dust_ceiling_impact_lg_mdbrown", part.LeaveTo, Vector3.Up );
		}
		Away( moving );
	}

	void Begin( Moving moving, string alias )
	{
		moving.Began = true;
		if ( moving.Part.GetComponent<Collider>() is { } solid ) solid.Enabled = false;
		if ( _since < 900 ) Mount?.PlayAt( alias, Map, moving.Rest );
	}

	static void Away( Moving moving )
	{
		moving.Done = true;
		moving.Part.GameObject.Enabled = false;
	}
}
