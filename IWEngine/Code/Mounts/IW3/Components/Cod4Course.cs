using Sandbox.Rendering;
using System.Collections;

namespace IWEngine.IW3;

/// <summary>
/// The mock cargo ship of the game's first mission, run as its script runs it (cargoship_training in maps/killhouse.gsc): the
/// rope down to the bridge starts the clock, each position's targets spring up as the player gets to it, and the next
/// position waits for them to be shot. Two rooms want a flashbang first; without one, going in will do. It can be run over
/// and over by taking the rope again.
/// </summary>
[Title( "Call of Duty 4 Training Course" ), Category( "Call of Duty 4" ), Icon( "timer" )]
public sealed class Cod4Course : Component, Component.IPressable
{
	[Property] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	/// <summary>Where a player's feet are at the top of the rope and at its foot.</summary>
	[Property] public Vector3 Top { get; set; }
	[Property] public Vector3 Bottom { get; set; }
	/// <summary>Where each position is gone to, in order.</summary>
	[Property] public List<BBox> Triggers { get; set; } = [];
	[Property] public BBox RoomThree { get; set; }
	[Property] public BBox RoomSix { get; set; }
	[Property] public BBox Sprint { get; set; }
	[Property] public BBox Finish { get; set; }
	/// <summary>Where the rope hangs that glows while it can be taken, if there is one.</summary>
	[Property] public Vector3? GlowAt { get; set; }
	/// <summary>What the game writes on the screen, in the order of their names below.</summary>
	[Property] public List<string> Words { get; set; } = [];

	internal static readonly string[] WordNames = ["KILLHOUSE_YOUR_TIME", "KILLHOUSE_YOUR_FINAL_TIME", "KILLHOUSE_ACCURACY_BONUS", "KILLHOUSE_ACCURACY_BONUS_ZERO", "KILLHOUSE_IW_BEST_TIME", "KILLHOUSE_SHIP_TOO_SLOW"];

	/// <summary>The script's numbers: how long the slide takes and how it speeds up and slows, how long there is for the course,
	/// and again for someone who was too slow, the rounds it allows, what each one under that is worth, and the time to beat.</summary>
	const float RopeTime = 1.5f, RopeUp = 1, RopeDown = 0.2f, Limit = 60, SecondLimit = 120, RoundWorth = 0.2f, BestTime = 15.1f;
	const int RoundsAllowed = 20, RoundsOver = 15;
	/// <summary>How long the result is left on the screen, which the game does until the next go.</summary>
	const float ResultTime = 15;

	enum Stage { Waiting, Running, Done, TooSlow }

	[Sync( SyncFlags.FromHost )] Stage Now { get; set; }
	[Sync( SyncFlags.FromHost )] GameObject Runner { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince Since { get; set; }
	[Sync( SyncFlags.FromHost )] float Final { get; set; }
	[Sync( SyncFlags.FromHost )] float Bonus { get; set; }

	// ---- the rope ----------------------------------------------------------------------------------

	PlayerController _rider;
	float _ride;

	/// <summary>A player already sliding cannot take it again.</summary>
	public bool CanPress( Component.IPressable.Event e ) => !_rider.IsValid();

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e ) =>
		new Component.IPressable.Tooltip( "Slide down the rope", "south", "" );

	public bool Press( Component.IPressable.Event e )
	{
		if ( !CanPress( e ) || e.Source?.GetComponentInParent<PlayerController>() is not { } player ) return false;
		(_rider, _ride) = (player, 0);
		Begin( player.GameObject );
		return true;
	}

	/// <summary>How far down the rope he is at a time: getting faster, going on, and slowing.</summary>
	static float Slid( float time )
	{
		// the top speed that covers the rope in the time
		const float top = 1 / (RopeTime - RopeUp / 2 - RopeDown / 2);
		if ( time <= RopeUp ) return top * time * time / (2 * RopeUp);
		if ( time <= RopeTime - RopeDown ) return top * (RopeUp / 2 + time - RopeUp);
		float left = MathF.Max( RopeTime - time, 0 );
		return 1 - top * left * left / (2 * RopeDown);
	}

	protected override void OnFixedUpdate()
	{
		if ( !_rider.IsValid() ) return;
		float was = Slid( _ride );
		_ride += Time.Delta;
		float now = Slid( _ride );
		_rider.PreventGrounding( 0.1f );
		_rider.WorldPosition = Vector3.Lerp( Top, Bottom, now );
		if ( _rider.Body.IsValid() ) _rider.Body.Velocity = _ride >= RopeTime ? Vector3.Zero : (Bottom - Top) * (now - was) / MathF.Max( Time.Delta, 0.001f );
		if ( _ride >= RopeTime ) _rider = null;
	}

	// ---- the run -----------------------------------------------------------------------------------

	readonly Stack<IEnumerator> _doing = [];
	float _wakes, _previous;
	bool _wasSlow;
	int _rounds;
	string _said;
	readonly Dictionary<BaseCombatWeapon, int> _loaded = [];
	Cod4Target[] _targets;
	readonly List<(Vector3 At, float Time)> _flashes = [];

	/// <summary>Tells the courses of a scene that a flashbang has gone off.</summary>
	internal static void Flashed( Scene scene, Vector3 at )
	{
		foreach ( var course in scene.GetAllComponents<Cod4Course>() ) course._flashes.Add( (at, Time.Now) );
	}

	[Rpc.Host]
	void Begin( GameObject player )
	{
		if ( !player.IsValid() ) return;
		Clear();
		Runner = player;
		Now = Stage.Running;
		Since = 0;
		_rounds = 0;
		_loaded.Clear();
		_flashes.Clear();
		_doing.Push( Run() );
	}

	/// <summary>Puts down whatever is up and gives up the run.</summary>
	void Clear()
	{
		_doing.Clear();
		_wakes = 0;
		_targets ??= [.. Scene.GetAllComponents<Cod4Target>().Where( t => t.Position > 0 )];
		foreach ( var target in _targets ) if ( target.IsValid() ) target.Lower();
	}

	protected override void OnUpdate()
	{
		// the level's own rope, which each machine has
		if ( !_glow.IsValid() && GlowAt is { } at ) _glow = Scene.GetAllComponents<ModelRenderer>().FirstOrDefault( r => r.WorldPosition.Distance( at ) < 2 )?.GameObject;
		if ( _glow.IsValid() ) _glow.Enabled = Now != Stage.Running;
		if ( Networking.IsHost ) Direct();
		Draw();
	}

	void Direct()
	{
		if ( Now is Stage.Done or Stage.TooSlow && Since > ResultTime && _doing.Count == 0 ) Now = Stage.Waiting;
		if ( Now == Stage.Running )
		{
			// gone, or dead
			if ( !Runner.IsValid() || !Runner.Active ) { Clear(); Now = Stage.Waiting; return; }
			CountRounds();
			if ( Since > (_wasSlow ? SecondLimit : Limit) )
			{
				Clear();
				_wasSlow = true;
				(Now, Since) = (Stage.TooSlow, 0);
				Say( Game.Random.FromArray( (string[])["startover", "doitagain", "tooslow"] ) );
				return;
			}
		}

		if ( Time.Now < _wakes ) return;
		for ( int i = 0; i < 16 && _doing.TryPeek( out var step ); i++ )
		{
			if ( !step.MoveNext() ) { if ( _doing.TryPeek( out var top ) && top == step ) _doing.Pop(); continue; }
			if ( step.Current is IEnumerator inner ) { _doing.Push( inner ); continue; }
			if ( step.Current is float wait ) _wakes = Time.Now + wait;
			return;
		}
	}

	IEnumerator Run()
	{
		Say( "gogogo" );
		yield return Position( 1 );
		Say( "position2" );
		yield return Position( 2 );
		yield return Flash( Triggers[2], RoomThree, "position3" );
		Say( "position4" );
		yield return Position( 4 );
		Say( "5go" );
		yield return Position( 5 );
		Say( "6go" );
		yield return Flash( Triggers[5], RoomSix, "6go" );
		yield return Position( 6, here: true );
		Say( "finalgo" );
		while ( !In( Sprint ) && !In( Finish ) ) yield return null;
		Say( "sprint" );
		float told = Time.Now;
		while ( !In( Finish ) )
		{
			if ( Time.Now - told > 8 ) { Say( "sprint" ); told = Time.Now; }
			yield return null;
		}

		float took = Since;
		Bonus = MathF.Max( (RoundsOver - Math.Max( _rounds - RoundsAllowed, 0 )) * RoundWorth, 0 );
		Final = took - Bonus;
		(Now, Since, _wasSlow) = (Stage.Done, 0, false);
		_said = Judge();
		_previous = Final;
		yield return 1f;
		Say( _said );
		yield return 5f;
		Say( "anothergo" );
	}

	/// <summary>Waits for the player to get to a position, raises its targets and waits for them all to be shot.</summary>
	IEnumerator Position( int number, bool here = false )
	{
		var place = Triggers[number - 1];
		while ( !here && !In( place ) ) yield return null;
		var targets = _targets.Where( t => t.IsValid() && t.Position == number ).ToArray();
		var before = targets.Select( t => t.Hits ).ToArray();
		// each is a moment later or sooner than the others
		foreach ( var target in targets.OrderBy( _ => Game.Random.Float() ) )
		{
			target.Raise();
			yield return Game.Random.Float( 0, 0.2f / targets.Length );
		}
		Say( "hittargets" );
		float told = Time.Now;
		while ( true )
		{
			int hit = targets.Where( ( t, i ) => !t.IsValid() || t.Hits > before[i] ).Count();
			if ( hit == targets.Length ) yield break;
			if ( Time.Now - told > 5 )
			{
				told = Time.Now;
				Say( !In( place ) ? Game.Random.FromArray( (string[])["missgoback", "passgoback", "goback"] )
					: hit > 0 ? Game.Random.FromArray( (string[])["shoottarget", "remainingtarg", "hitother"] ) : "hittargets" );
			}
			yield return null;
		}
	}

	/// <summary>Waits for a room to be flashed from its door, or just gone into.</summary>
	IEnumerator Flash( BBox door, BBox room, string again )
	{
		float from = Time.Now, told = float.NegativeInfinity;
		bool came = false;
		while ( !In( room ) && !_flashes.Any( f => f.Time >= from && room.Contains( f.At ) ) )
		{
			bool at = In( door );
			came |= at;
			if ( came && Time.Now - told > 5 )
			{
				told = Time.Now;
				Say( at ? "flashthrudoor" : again );
			}
			yield return null;
		}
	}

	/// <summary>Whether the player is touching a place.</summary>
	bool In( BBox place )
	{
		if ( !Runner.IsValid() ) return false;
		var at = Runner.WorldPosition;
		return place.Overlaps( new BBox( at + new Vector3( -15, -15, 0 ), at + new Vector3( 15, 15, 70 ) ) );
	}

	/// <summary>Counts what he fires: how much less there is in what he holds than there was.</summary>
	void CountRounds()
	{
		foreach ( var weapon in Runner.GetComponentsInChildren<BaseCombatWeapon>() )
		{
			int now = weapon.Clip1;
			if ( _loaded.TryGetValue( weapon, out int was ) && now < was ) _rounds += was - now;
			_loaded[weapon] = now;
		}
	}

	/// <summary>What is said of a run, by how it went against the one before.</summary>
	string Judge()
	{
		if ( _previous > 0 )
		{
			if ( _previous + 2 < Final ) return Game.Random.Int( 0, 1 ) > 0 ? "lesstime" : "letyouskip";
			if ( _previous > Final + 3 ) return Game.Random.Int( 0, 1 ) > 0 ? "tryitagain" : "notgreat";
			if ( Bonus < 1.8f && _said != "sloppy" ) return "sloppy";
		}
		return Game.Random.Int( 0, 1 ) > 0 ? "youlldo" : "seenbetter";
	}

	GameObject _glow;
	SoundHandle _voice;

	/// <summary>The captain's voice, which the player hears wherever he is on the course.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Say( string what )
	{
		if ( Application.IsDedicatedServer || !Mine || IWGameMount.Of( GameIdent )?.PickSound( $"killhouse_pri_{what}" ) is not { } file ) return;
		_voice?.Stop( 0.05f );
		_voice = Sound.PlayFile( file );
		if ( _voice is not null ) _voice.SpacialBlend = 0;
	}

	/// <summary>Whether the run is the player's at this machine.</summary>
	bool Mine => Runner.IsValid() && !Runner.IsProxy;

	// ---- the screen --------------------------------------------------------------------------------

	string Word( int index ) => Words is not null && index < Words.Count ? Words[index] : null;

	void Draw()
	{
		if ( Application.IsDedicatedServer || Now == Stage.Waiting || !Mine || Scene.Camera is not { } camera || !camera.IsValid() ) return;
		var (mount, screen) = (IWGameMount.Of( GameIdent ), camera.ScreenRect.Size);
		float unit = screen.y / 480;
		// where and how the game writes it (get_countdown_hud in _hud_util.gsc)
		float tall = 1.6f * 0.25f * IW4.Mw2Text.MenuScale * unit;
		void Line( HudPainter hud, float y, string words ) =>
			IW4.Mw2Text.Draw( hud, words, new Vector2( screen.x - 250 * unit, y * unit - tall / 2 ), tall, new Color( 0.8f, 1, 0.8f ), 0, "objectiveFont", mount );

		switch ( Now )
		{
			case Stage.Running: Line( camera.Hud, 100, $"{Word( 0 )}{(float)Since:0.0}" ); break;
			case Stage.Done:
				Line( camera.Hud, 85, Bonus > 0 ? $"{Word( 2 )}{Bonus:0.0}" : Word( 3 ) );
				Line( camera.Hud, 100, $"{Word( 1 )}{Final:0.0}" );
				Line( camera.Hud, 115, $"{Word( 4 )}{BestTime:0.0}" );
				break;
			case Stage.TooSlow:
				IW4.Mw2Text.Draw( camera.Hud, Word( 5 ), new Vector2( screen.x / 2, screen.y / 2 - 60 * unit ), tall, Color.White, 0.5f, mount: mount );
				break;
		}
	}
}
