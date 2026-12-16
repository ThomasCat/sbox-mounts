namespace IWEngine.IW4;

/// <summary>
/// A spy plane going round above the fighting. While it is up whoever sent it is told where everyone is (see
/// <see cref="Mw2Radar"/>); a counter-UAV keeps that from everyone else.
/// </summary>
[Title( "Modern Warfare 2 UAV" ), Hide]
public sealed class Mw2Uav : Mw2Craft
{
	/// <summary>How long one is up, and how long it takes to go round once.</summary>
	const float UpTime = 30, TurnTime = 60;

	[Property, Sync( SyncFlags.FromHost )] public bool Counter { get; set; }
	[Property] public Vector3 Centre { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Height { get; set; }

	TimeSince _up;
	float _angle;

	protected override float BulletShare => 1;

	internal static void Call( Scene scene, GameObject caller, Vector3 at, bool counter )
	{
		var centre = StreakWorld.Middle( scene, at );
		float height = MathF.Min( Game.Random.Float( 3000, 5000 ), StreakWorld.Ceiling( scene, centre ) - centre.z - 100 );
		Make<Mw2Uav>( scene, caller, counter ? "Counter-UAV" : "UAV", new Transform( centre + Vector3.Up * height ), u =>
		{
			u.ModelName = "vehicle_uav_static_mp";
			u.EngineSound = "uav_engine_loop";
			u.MaxHealth = 700;
			(u.Counter, u.Centre, u.Radius, u.Height) = (counter, centre, Game.Random.Float( 5000, 7000 ), height);
		} );
	}

	/// <summary>Whether a player has a UAV up that nobody is jamming.</summary>
	internal static bool Sweeps( Scene scene, GameObject player )
	{
		bool up = false;
		foreach ( var uav in scene.GetAllComponents<Mw2Uav>() )
		{
			if ( uav.Counter && uav.Caller != player ) return false;
			up |= !uav.Counter && uav.Caller == player;
		}
		up |= scene.GetAllComponents<IW3.Cod4Uav>().Any( u => u.Caller == player );
		return up && !Mw2Emp.Jams( scene, player );
	}

	protected override void OnStart()
	{
		base.OnStart();
		_up = 0;
		_angle = Game.Random.Float( 0, 360 );
		if ( Counter ) PlayInHead( "counter_uav_activate" );
		if ( !Application.IsDedicatedServer ) Mw2Radar.Ensure( Scene );
	}

	protected override void Work( float dt )
	{
		if ( Gone ) return;
		if ( _up > UpTime || !Caller.IsValid() ) { Retire(); return; }
		_angle -= 360 / TurnTime * dt;
		var out_ = Rotation.FromYaw( _angle ).Forward;
		WorldPosition = Centre + out_ * Radius + Vector3.Up * Height;
		// leaning into the turn
		WorldRotation = Rotation.LookAt( Vector3.Cross( out_, Vector3.Up ) ) * Rotation.FromRoll( 20 );
	}

	internal override void BringDown()
	{
		if ( Gone ) return;
		GoOff( "explosions/helicopter_explosion_cobra_low", "cobra_helicopter_secondary_exp", WorldPosition, Vector3.Up, 0, 0, 0, 0 );
		base.BringDown();
	}

	protected override void OnDestroy()
	{
		if ( Counter && !Application.IsDedicatedServer ) PlayInHead( "counter_uav_deactivate" );
		base.OnDestroy();
	}
}

/// <summary>
/// What the player at this machine has from a UAV of theirs: where everyone else was when it last swept over them. It is
/// in the scene while any UAV is up. Its own picture of that, a map in the corner of the view, is only drawn with
/// mw2.radar on, as the level may be none of the game's; anything with a map of its own can draw what is in
/// <see cref="Contacts"/> instead.
/// </summary>
[Title( "Modern Warfare 2 Radar" ), Hide]
public sealed class Mw2Radar : Component
{
	[ConVar( "mw2.radar", ConVarFlags.Saved, Help = "Draws Modern Warfare 2's radar in the corner while a UAV of yours is up: 0 or 1" )]
	public static bool Shown { get; set; } = false;

	[ConVar( "cod4.radar", ConVarFlags.Saved, Help = "Draws the radar in the corner while a Call of Duty 4 UAV of yours is up: 0 or 1" )]
	public static bool ShownForCod4 { get; set; } = true;

	[ConVar( "mw2.radar_size", ConVarFlags.Saved, Help = "How wide Modern Warfare 2's radar is, on a screen counted as 480 lines tall" )]
	public static float Wide { get; set; } = 100;

	[ConVar( "mw2.radar_range", ConVarFlags.Saved, Help = "How many units of the level Modern Warfare 2's radar shows from side to side" )]
	public static float Across { get; set; } = 3000;

	/// <summary>Seconds between sweeps.</summary>
	public const float Sweep = 3;

	/// <summary>Whether a UAV of the player's is up that nobody is jamming.</summary>
	public bool Sweeping { get; private set; }
	/// <summary>Whether somebody else's counter-UAV is up.</summary>
	public bool Jammed { get; private set; }
	/// <summary>Where everyone else was at the last sweep. Empty while there is none.</summary>
	public IReadOnlyList<Vector3> Contacts => _seen;
	/// <summary>Seconds since the last sweep.</summary>
	public float SinceSweep => _swept;

	Overhead _map;
	TimeSince _swept = 10, _taken;
	readonly List<Vector3> _seen = [];

	internal static void Ensure( Scene scene )
	{
		if ( scene.GetAllComponents<Mw2Radar>().Any() ) return;
		var go = scene.CreateObject( true );
		go.Name = "MW2 radar";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.AddComponent<Mw2Radar>();
	}

	protected override void OnUpdate()
	{
		// the first game has nothing in the sky for its UAV, so its radar is all there is of one
		bool first = Scene.GetAllComponents<IW3.Cod4Uav>().Any( u => u.Mine );
		if ( !first && !Scene.GetAllComponents<Mw2Uav>().Any() && !Scene.GetAllComponents<IW3.Cod4Uav>().Any() ) { GameObject.Destroy(); return; }
		if ( StreakWorld.LocalPlayer( Scene ) is not { } player ) return;
		Jammed = Scene.GetAllComponents<Mw2Uav>().Any( u => u.Counter && u.Caller != player.GameObject );
		Sweeping = Mw2Uav.Sweeps( Scene, player.GameObject );
		if ( !Sweeping )
		{
			_seen.Clear();
			_swept = Sweep;
		}
		else if ( _swept >= Sweep )
		{
			_swept = 0;
			_seen.Clear();
			_seen.AddRange( StreakWorld.Enemies( Scene, player.GameObject ).Select( e => e.WorldPosition ) );
		}

		if ( !Shown && !(first && ShownForCod4) || !Sweeping && !Jammed || !Scene.Camera.IsValid() || Mw2TargetMap.Local is not null || Mw2RideView.Local is not null ) return;
		if ( !Sweeping ) { Draw( player, true ); return; }
		// outside the game's levels the picture is of what was about the player, and they may have gone far from there
		if ( _map is null || _taken > 5 && Mw2MapInfo.Of( Scene ) is null && player.WorldPosition.Distance( _map.Middle ) > _map.Width * 0.3f )
		{
			_map = Overhead.Take( Scene, player.WorldPosition );
			_taken = 0;
		}
		Draw( player, false );
	}

	void Draw( PlayerController player, bool jammed )
	{
		var hud = Scene.Camera.Hud;
		float unit = Scene.Camera.ScreenRect.Size.y / 480f, wide = Math.Clamp( Wide, 20, 400 ) * unit;
		var box = new Rect( 6 * unit, 6 * unit, wide, wide );
		var middle = box.Center;
		hud.DrawRect( new Rect( box.Left - 1, box.Top - 1, wide + 2, wide + 2 ), Color.White.WithAlpha( 0.3f ) );
		hud.DrawRect( box, new Color( 0.05f, 0.08f, 0.06f, 0.85f ) );
		if ( jammed )
		{
			for ( int i = 0; i < 60; i++ )
			{
				float at = Game.Random.Float( 0, wide - 2 * unit );
				hud.DrawRect( new Rect( box.Left, box.Top + at, wide, Game.Random.Float( 0.5f, 2 ) * unit ), Color.White.WithAlpha( Game.Random.Float( 0, 0.5f ) ) );
			}
			return;
		}

		// the map lies still with its north up, as there is nothing here to cut its corners off with if it turned
		var here = _map.ToMap( player.WorldPosition );
		float scale = wide / Math.Clamp( Across, 200, 50000 );
		if ( _map.Picture is { } picture )
		{
			// as much of the map as the box shows, drawn where the two overlap
			float w = _map.Width * scale, h = _map.Height * scale;
			DrawInside( hud, picture, new Rect( middle.x - here.x * w, middle.y - here.y * h, w, h ), box );
		}
		Vector2 On( Vector3 world )
		{
			var off = _map.ToMap( world ) - here;
			return middle + new Vector2( off.x * _map.Width, off.y * _map.Height ) * scale;
		}

		float since = _swept, line = box.Left + wide * Math.Clamp( since, 0, 1 );
		if ( since < 1 ) hud.DrawRect( new Rect( line, box.Top, 1.5f * unit, wide ), new Color( 0.6f, 1, 0.6f, 0.6f ) );
		foreach ( var seen in _seen )
		{
			var at = On( seen );
			if ( at.x < box.Left || at.x > box.Right || at.y < box.Top || at.y > box.Bottom || at.x > line && since < 1 ) continue;
			hud.DrawCircle( at, new Vector2( 5 * unit ), new Color( 1, 0.15f, 0.1f, 1 - since / Sweep * 0.7f ) );
		}

		// the player, pointing the way they look
		var ahead = On( player.WorldPosition + player.EyeAngles.WithPitch( 0 ).Forward * 100 ) - middle;
		var way = ahead.Normal;
		hud.DrawLine( middle - way * 4 * unit, middle + way * 6 * unit, 2.5f * unit, Color.White );
		hud.DrawCircle( middle, new Vector2( 5 * unit ), new Color( 0.5f, 1, 0.4f ) );
	}

	static Texture _cutFrom, _cut;
	static Rect _cutAt;

	/// <summary>
	/// Draws the part of a picture that falls inside a box. The screen's painter draws only whole pictures, so it is laid
	/// down in strips no wider than need be, and what hangs over the edge is covered.
	/// </summary>
	static void DrawInside( Sandbox.Rendering.HudPainter hud, Texture picture, Rect full, Rect box )
	{
		const int size = 96;
		if ( _cutFrom != picture || _cut is null || !_cutAt.Position.AlmostEqual( full.Position, 1.5f ) || MathF.Abs( _cutAt.Width - full.Width ) > 1 )
		{
			var pixels = Pixels( picture );
			if ( pixels is null ) return;
			var data = new byte[size * size * 4];
			for ( int y = 0; y < size; y++ )
				for ( int x = 0; x < size; x++ )
				{
					float u = (box.Left + (x + 0.5f) / size * box.Width - full.Left) / full.Width, v = (box.Top + (y + 0.5f) / size * box.Height - full.Top) / full.Height;
					if ( u < 0 || v < 0 || u >= 1 || v >= 1 ) continue;
					var p = pixels[(int)(v * picture.Height) * picture.Width + (int)(u * picture.Width)];
					int o = (y * size + x) * 4;
					(data[o], data[o + 1], data[o + 2], data[o + 3]) = (p.r, p.g, p.b, p.a);
				}
			if ( _cut is null ) _cut = Texture.Create( size, size ).WithDynamicUsage().WithData( data ).Finish();
			else _cut.Update( data );
			(_cutFrom, _cutAt) = (picture, full);
		}
		hud.DrawTexture( _cut, box );
	}

	static Texture _readFrom;
	static Color32[] _read;

	static Color32[] Pixels( Texture picture )
	{
		if ( _readFrom == picture ) return _read;
		_readFrom = picture;
		_read = picture.GetPixels();
		return _read;
	}

	/// <summary>Lets go of the pictures kept from the last time, which go with the mount.</summary>
	internal static void Forget() => (_readFrom, _read, _cutFrom, _cut) = (null, null, null, null);
}
