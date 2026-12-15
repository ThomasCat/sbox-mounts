namespace IWEngine;

/// <summary>The kinds of cover the game has nodes for that its soldiers have animations to use.</summary>
enum CoverKind { Crouch, Stand, Left, Right }

/// <summary>A place to hide behind something, as a node in one of the game's levels is.</summary>
sealed class CoverSpot
{
	public CoverKind Kind;
	public Vector3 Position;
	/// <summary>The way to the danger it is cover from: into the wall.</summary>
	public float Yaw;
	/// <summary>For the side of a wall, whether the wall only hides someone crouching.</summary>
	public bool Low;
	public IWNpc Owner;

	public Vector3 Forward => Rotation.FromYaw( Yaw ).Forward;
	public Vector3 LeftWay => Rotation.FromYaw( Yaw ).Left;
	public bool Corner => Kind is CoverKind.Left or CoverKind.Right;
	/// <summary>The way someone hiding there faces: along the wall to its edge, or at a wall to be shot over.</summary>
	public float HideYaw => Kind switch { CoverKind.Left => Yaw + 90, CoverKind.Right => Yaw - 90, _ => Yaw };
	/// <summary>Where he stands once he has stepped out of it, and where his eyes are then.</summary>
	public Vector3 StepOut => Kind switch { CoverKind.Left => Position + LeftWay * 34 + Forward * 7, CoverKind.Right => Position - LeftWay * 32 + Forward * 7, _ => Position - Forward * 16 };
	public Vector3 ShootFrom => StepOut + Vector3.Up * (Kind == CoverKind.Crouch || Low ? 48 : 60);

	/// <summary>How far off its yaw an enemy can be for it to be cover from him, as the game has it for each kind.</summary>
	public bool Faces( Vector3 enemy )
	{
		var to = enemy - Position;
		float yaw = MathX.DeltaDegrees( Yaw, Rotation.LookAt( to.WithZ( 0 ) ).Yaw() );
		return Kind switch { CoverKind.Left => yaw is > -14 and < 60, CoverKind.Right => yaw is > -60 and < 14, _ => MathF.Abs( yaw ) < 45 };
	}
}

/// <summary>
/// The cover there is in a scene. The game's levels have it marked by hand; a scene here can be anything, so it is found by
/// feeling about the walkable ground for walls, a bit each frame, around those who need it.
/// </summary>
sealed class CoverMap( Scene scene )
{
	const float CellSize = 128, CellHeight = 96;
	/// <summary>How long what was found somewhere is believed before it is looked at again.</summary>
	const float Stale = 45;
	/// <summary>How far the middle of someone in cover is from the wall.</summary>
	const float WallDistance = 17;
	/// <summary>How far the edge of a wall is from the middle of someone beside it.</summary>
	const float EdgeDistance = 17;

	sealed class Cell { public List<CoverSpot> Spots = []; public float Found = float.NegativeInfinity; public bool Queued; }

	readonly Dictionary<Vector3Int, Cell> _cells = [];
	readonly PriorityQueue<Vector3Int, float> _queue = new();

	static Vector3Int CellOf( Vector3 p ) => new( (int)MathF.Floor( p.x / CellSize ), (int)MathF.Floor( p.y / CellSize ), (int)MathF.Floor( (p.z + CellHeight / 4) / CellHeight ) );

	/// <summary>The cover known within a distance of a place. What has not been looked at yet is put on the list to be.</summary>
	public IEnumerable<CoverSpot> Near( Vector3 position, float radius )
	{
		var low = CellOf( position - new Vector3( radius, radius, MathF.Min( radius, 200 ) ) );
		var high = CellOf( position + new Vector3( radius, radius, MathF.Min( radius, 200 ) ) );
		for ( int x = low.x; x <= high.x; x++ )
			for ( int y = low.y; y <= high.y; y++ )
				for ( int z = low.z; z <= high.z; z++ )
				{
					var key = new Vector3Int( x, y, z );
					var centre = new Vector3( x + 0.5f, y + 0.5f, z + 0.25f ) * new Vector3( CellSize, CellSize, CellHeight );
					float off = centre.WithZ( 0 ).Distance( position.WithZ( 0 ) );
					if ( off > radius + CellSize ) continue;
					if ( !_cells.TryGetValue( key, out var cell ) ) _cells[key] = cell = new Cell();
					if ( !cell.Queued && Time.Now - cell.Found > Stale )
					{
						cell.Queued = true;
						_queue.Enqueue( key, off + MathF.Abs( centre.z - position.z ) );
					}
					foreach ( var spot in cell.Spots )
						if ( spot.Position.Distance( position ) <= radius ) yield return spot;
				}
	}

	/// <summary>Whether everything close to a place has been looked at.</summary>
	public bool Idle => _queue.Count == 0;

	internal void Work()
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		while ( clock.Elapsed.TotalMilliseconds < 1.0 && _queue.TryDequeue( out var key, out _ ) )
		{
			var cell = _cells[key];
			cell.Queued = false;
			cell.Found = Time.Now;
			Search( key, cell );
		}
	}

	SceneTraceResult Trace( Vector3 from, Vector3 to ) => scene.Trace.Ray( from, to ).WithoutTags( "trigger", "playerclip", "player", "playercontroller", "npc", "debris", "ragdoll", "water" ).Run();

	bool Blocked( Vector3 from, Vector3 way, float height, float length ) => Trace( from + Vector3.Up * height, from + Vector3.Up * height + way * length ).Hit;

	void Search( Vector3Int key, Cell cell )
	{
		var was = cell.Spots;
		cell.Spots = [];
		var corner = new Vector3( key.x * CellSize, key.y * CellSize, (key.z - 0.25f) * CellHeight );
		for ( int i = 0; i < 4; i++ )
		{
			var sample = corner + new Vector3( (i % 2 + 0.5f) * CellSize / 2, (i / 2 + 0.5f) * CellSize / 2, 0 );
			// the walkable ground in this quarter of it
			var box = new BBox( sample - new Vector3( CellSize / 4, CellSize / 4, 0 ), sample + new Vector3( CellSize / 4, CellSize / 4, CellHeight ) );
			if ( scene.NavMesh.GetClosestPoint( box ) is not { } ground ) continue;
			for ( int turn = 0; turn < 8; turn++ ) Feel( cell, ground, Rotation.FromYaw( turn * 45 ).Forward );
		}
		// whoever is in one that is still there keeps it
		foreach ( var old in was )
			if ( old.Owner.IsValid() && old.Owner.Spot == old )
			{
				cell.Spots.RemoveAll( s => s.Position.Distance( old.Position ) < 24 );
				cell.Spots.Add( old );
			}
	}

	/// <summary>Looks for something to hide behind one way from a place.</summary>
	void Feel( Cell cell, Vector3 ground, Vector3 way )
	{
		var hit = Trace( ground + Vector3.Up * 28, ground + Vector3.Up * 28 + way * 80 );
		if ( !hit.Hit || hit.StartedSolid || MathF.Abs( hit.Normal.z ) > 0.3f ) return;
		var into = -hit.Normal.WithZ( 0 ).Normal;
		var along = new Vector3( -into.y, into.x, 0 ); // to the left of someone facing it
		var place = hit.HitPosition.WithZ( ground.z ) - into * WallDistance;

		float reach = WallDistance + 14;
		bool waist = Blocked( place, into, 42, reach ), chest = Blocked( place, into, 52, reach ), head = Blocked( place, into, 68, reach );
		// wide enough to hide behind
		if ( !head && Blocked( place + along * 12, into, 28, reach ) && Blocked( place - along * 12, into, 28, reach ) )
		{
			// low enough to shoot over: kneeling behind it, or standing if it is too high for that
			Add( cell, new CoverSpot { Kind = waist && chest ? CoverKind.Stand : CoverKind.Crouch, Position = place, Yaw = Rotation.LookAt( into ).Yaw() } );
		}

		// its edges to either side, with room to step out past them and see along it
		foreach ( int side in (ReadOnlySpan<int>)[1, -1] )
		{
			var out_ = along * side;
			for ( float off = 6; off <= 72; off += 6 )
			{
				var at = place + out_ * off;
				if ( Blocked( at, into, 28, reach ) ) continue;
				// the wall ends somewhere in the last step; a doorway or a gap is as good, if it is wide enough to see through
				if ( off < 12 ) break;
				var beyond = place + out_ * (off + 14);
				if ( Blocked( beyond, into, 28, 72 ) || Blocked( beyond, into, 56, 72 ) ) break;
				if ( Trace( place + Vector3.Up * 40, beyond + Vector3.Up * 40 ).Hit ) break;
				var spot = new CoverSpot { Kind = side > 0 ? CoverKind.Left : CoverKind.Right, Position = place + out_ * (off - 3 - EdgeDistance), Yaw = Rotation.LookAt( into ).Yaw(), Low = !head };
				// all of him has to fit behind it
				if ( !Blocked( spot.Position - out_ * 16, into, 28, reach ) || !Blocked( spot.Position, into, 28, reach ) ) break;
				if ( scene.NavMesh.GetClosestPoint( spot.StepOut, 20 ) is not { } step || step.WithZ( 0 ).Distance( spot.StepOut.WithZ( 0 ) ) > 12 ) break;
				Add( cell, spot );
				break;
			}
		}
	}

	void Add( Cell cell, CoverSpot spot )
	{
		if ( scene.NavMesh.GetClosestPoint( spot.Position, 24 ) is not { } ground || ground.WithZ( 0 ).Distance( spot.Position.WithZ( 0 ) ) > 10 ) return;
		spot.Position = spot.Position.WithZ( ground.z );
		// there has to be floor there and room to stand
		var floor = Trace( spot.Position + Vector3.Up * 24, spot.Position - Vector3.Up * 24 );
		if ( !floor.Hit || floor.StartedSolid ) return;
		spot.Position = floor.HitPosition;
		if ( !spot.Low && spot.Kind != CoverKind.Crouch && Trace( spot.Position + Vector3.Up * 20, spot.Position + Vector3.Up * 72 ).Hit ) return;
		foreach ( var other in cell.Spots )
			if ( other.Kind == spot.Kind && other.Position.Distance( spot.Position ) < 40 && MathF.Abs( MathX.DeltaDegrees( other.Yaw, spot.Yaw ) ) < 40 ) return;
		cell.Spots.Add( spot );
	}

	/// <summary>Whether someone hiding in it cannot be seen from somewhere.</summary>
	internal bool Hides( CoverSpot spot, Vector3 eye ) => Trace( eye, spot.Position + Vector3.Up * 30 ).Hit;
	/// <summary>Whether someone shooting from it can see somewhere.</summary>
	internal bool Sees( CoverSpot spot, Vector3 at ) => !Trace( spot.ShootFrom, at ).Hit;
}
