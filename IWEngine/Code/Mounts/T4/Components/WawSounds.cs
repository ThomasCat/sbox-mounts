using IWEngine.Formats;
using System.Text.RegularExpressions;

namespace IWEngine.T4;

/// <summary>
/// What a level's sound script plays (the _amb.csc of each, with _ambientpackage and _audio, which they share): the wind
/// outside and what is heard about a player now and then, the fires and machines that sound where they are, what knocks
/// when someone walks into it, and all that comes to life with the power. Every player hears it for themselves.
/// </summary>
[Title( "World at War Level Sounds" ), Category( "Call of Duty" ), Icon( "graphic_eq" )]
public sealed class WawSounds : Component
{
	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }

	/// <summary>Something heard now and then about whoever is in a room.</summary>
	sealed class Element
	{
		public string Package, Alias;
		public float Least, Most, Near = -1, Far = -1, From, To = 359;
		public TimeUntil Next;
		public SoundHandle Heard;
	}

	sealed class Random
	{
		public string Alias;
		public Vector3 At;
		public float Least, Most;
		public TimeUntil Next;
	}

	WawMount _mount;
	IWAmbience _ambience;
	ILookup<string, Dictionary<string, string>> _named;
	readonly Dictionary<string, (string Alias, float In, float Out)> _tones = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Element> _elements = [];
	readonly List<Random> _randoms = [];
	readonly List<(float At, Action Do)> _waiting = [];
	string _outside, _outsidePackage, _room, _package;
	SoundHandle _tone;
	List<WawSoundArea> _areas = [];
	bool? _power;

	static Vector3 At( Dictionary<string, string> e ) => MapLoader.Floats( e.GetValueOrDefault( "origin" ), 3 ) is { } at ? new Vector3( at[0], at[1], at[2] ) : default;
	static float Number( Dictionary<string, string> e, string key, float otherwise ) => MapLoader.Floats( e.GetValueOrDefault( key ), 1 ) is [var number] ? number : otherwise;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( Map ) || WawMachine.Mount is not { } mount || mount.GetZone( Map ) is not { } loaded ) return;
		_mount = mount;
		_ambience = Scene.GetAllComponents<IWAmbience>().FirstOrDefault();
		_areas = [.. Scene.GetAllComponents<WawSoundArea>()];
		var entities = new List<Dictionary<string, string>>();
		foreach ( var (type, at) in loaded.Zone.Loaded )
		{
			if ( type == XAssetType.MapEnts ) entities.AddRange( MapLoader.ParseEntities( loaded.Zone.ReadMapEnts( at ) ) );
			else if ( type == XAssetType.RawFile && loaded.Zone.AssetName( type, at ) is { } name && name.EndsWith( "_amb.csc", StringComparison.OrdinalIgnoreCase ) ) ReadRooms( loaded.Zone.ReadRawFile( name ) );
		}
		_named = entities.ToLookup( e => e.GetValueOrDefault( "targetname" ) ?? "", StringComparer.OrdinalIgnoreCase );

		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "script_sound" ) is not { Length: > 0 } alias ) continue;
			switch ( e.GetValueOrDefault( "script_label" ) )
			{
				case "looper":
					_ambience?.Add( alias, At( e ) );
					break;
				// along a pipe or a wire, it is heard from where that is nearest
				case "line_emitter" when e.ContainsKey( "script_looping" ) && _named[e.GetValueOrDefault( "target" ) ?? ""].FirstOrDefault() is { } end:
					_ambience?.Add( alias, At( e ), At( end ) );
					break;
				case "random":
					float least = Number( e, "script_wait_min", 1 ), most = Number( e, "script_wait_max", 3 );
					_randoms.Add( new Random { Alias = alias, At = At( e ), Least = least, Most = most, Next = Game.Random.Float( least, most ) } );
					break;
			}
		}
		After( 2, Begin );
	}

	/// <summary>The rooms the script declares, what each has going on in it, and the one a player is in when in no other.</summary>
	void ReadRooms( string script )
	{
		const RegexOptions Any = RegexOptions.IgnoreCase;
		// in one go, as a line of stars after two strokes would otherwise begin a longer comment
		var text = Regex.Replace( script ?? "", @"//[^\n]*|/\*[\s\S]*?\*/", "" );
		static float Value( string s, float otherwise ) => float.TryParse( s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f ) ? f : otherwise;
		foreach ( Match m in Regex.Matches( text, @"setAmbientRoomTone\s*\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*(?:,\s*([\d.]+)\s*)?(?:,\s*([\d.]+)\s*)?\)", Any ) )
			_tones[m.Groups[1].Value] = (m.Groups[2].Value, Value( m.Groups[3].Value, 2 ), Value( m.Groups[4].Value, 2 ));
		foreach ( Match m in Regex.Matches( text, @"addAmbientElement\s*\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,([^)]*)\)", Any ) )
		{
			var numbers = m.Groups[3].Value.Split( ',' ).Select( n => Value( n.Trim(), -1 ) ).ToArray();
			if ( numbers.Length < 2 ) continue;
			var element = new Element { Package = m.Groups[1].Value, Alias = m.Groups[2].Value, Least = MathF.Max( numbers[0], 0 ), Most = numbers[1] };
			if ( element.Least >= element.Most ) element.Most = element.Least + 1;
			if ( numbers.Length >= 4 && numbers[2] >= 0 && numbers[2] < numbers[3] ) (element.Near, element.Far) = (numbers[2], numbers[3]);
			if ( numbers.Length >= 6 && numbers[4] >= 0 && numbers[4] < numbers[5] && numbers[5] <= 720 ) (element.From, element.To) = (numbers[4], numbers[5]);
			_elements.Add( element );
		}
		if ( Regex.Match( text, @"activateAmbientRoom\s*\(\s*\d+\s*,\s*""([^""]+)""", Any ) is { Success: true } room ) _outside = room.Groups[1].Value;
		if ( Regex.Match( text, @"activateAmbientPackage\s*\(\s*\d+\s*,\s*""([^""]+)""", Any ) is { Success: true } package ) _outsidePackage = package.Groups[1].Value;
	}

	protected override void OnDisabled()
	{
		_tone?.Stop( 0.2f );
		_tone = null;
		_room = null;
	}

	void After( float seconds, Action then ) => _waiting.Add( (Time.Now + seconds, then) );
	void Hear( string alias, Vector3 at ) => _mount.PlayAt( alias, Map, at );
	void HearAll( string alias ) => _mount.PlayAll( alias, Map );

	/// <summary>The loudspeakers (pa_system): a buzz, and then what there is to say.</summary>
	void Announce( string line )
	{
		foreach ( var e in _named["pa_system"] )
		{
			var at = At( e );
			Hear( "pa_buzz", at );
			After( 1.2f, () => Hear( line, at ) );
		}
	}

	/// <summary>A little after the level starts. Who comes to it with the power on hears only what goes on from then.</summary>
	void Begin()
	{
		_power = Scene.GetAllComponents<WawPower>().Any() && WawPower.IsOn( Scene );
		if ( _power is true ) Run( false );
		else if ( Scene.GetAllComponents<WawPower>().Any() )
		{
			HearAll( "power_down_2d" );
			Announce( "pa_level_start" );
		}
	}

	/// <summary>What comes with the power: lamps, the switches along the wires one after another, the breakers, the generator, and the voice.</summary>
	void Run( bool starts )
	{
		if ( starts )
		{
			HearAll( "power_up_2d" );
			Announce( "pa_power_on" );
			foreach ( var e in _named["switch_progress"] )
				if ( Number( e, "script_noteworthy", 0 ) is var which && e.ContainsKey( "script_noteworthy" ) ) After( which is >= 1 and <= 5 ? which * 0.5f : 0, () => Hear( "switch_progress", At( e ) ) );
		}
		void Start( string name, string first, string loop, float delay = 0 )
		{
			foreach ( var e in _named[name] )
			{
				var at = At( e );
				After( starts ? delay : 0, () =>
				{
					if ( starts && first is not null ) Hear( first, at );
					if ( starts && name == "dyn_generator" ) Hear( "switch_progress", at );
					_ambience?.Add( loop, at );
				} );
			}
		}
		Start( "dyn_light", "light_start", "light" );
		Start( "dyn_generator", "gen_start", "gen_loop", 3 );
		Start( "dyn_breakers", "break_start", "break_loop" );
		// these are for when all three teleporters are linked, which here is when the Pack-a-Punch's door opens
		Start( "homepad_power_looper", null, "homepad_power_loop" );
		Start( "homepad_breaker", null, "break_arc" );
	}

	protected override void OnUpdate()
	{
		if ( _mount is null ) return;
		for ( int i = _waiting.Count - 1; i >= 0; i-- )
		{
			if ( _waiting[i].At > Time.Now ) continue;
			var then = _waiting[i].Do;
			_waiting.RemoveAt( i );
			then();
		}
		if ( _power is false && Scene.GetAllComponents<WawPower>().Any( p => p.On ) )
		{
			_power = true;
			Run( true );
		}

		var ear = Sound.Listener.Position;
		foreach ( var random in _randoms )
		{
			if ( !random.Next ) continue;
			random.Next = Game.Random.Float( random.Least, random.Most );
			if ( _mount.PickAlias( random.Alias, Map ) is { } sound && sound.MaxDistance > random.At.Distance( ear ) ) Hear( random.Alias, random.At );
		}

		WawSoundArea inside = null;
		foreach ( var area in _areas )
		{
			if ( !area.IsValid() ) continue;
			area.Knock( _mount, Map );
			if ( area.IsRoom && area.Box.Contains( ear ) && (inside is null || area.Priority > inside.Priority) ) inside = area;
		}
		Enter( inside?.Room is { Length: > 0 } room ? room : _outside, inside?.Package is { Length: > 0 } package ? package : _outsidePackage );
		foreach ( var element in _elements )
		{
			if ( !element.Next || !element.Package.Equals( _package, StringComparison.OrdinalIgnoreCase ) ) continue;
			// the wait for the next is from the end of the last
			if ( element.Heard is { IsPlaying: true } ) { element.Next = 0.1f; continue; }
			element.Next = Game.Random.Float( element.Least, element.Most );
			if ( element.Near < 0 )
			{
				HearAll( element.Alias );
				continue;
			}
			float way = Sound.Listener.Rotation.Yaw() + Game.Random.Float( element.From, element.To );
			element.Heard = _mount.PlayAt( element.Alias, Map, ear + Rotation.FromYaw( way ).Forward * Game.Random.Float( element.Near, element.Far ) );
		}
	}

	void Enter( string room, string package )
	{
		if ( package != _package )
		{
			_package = package;
			foreach ( var element in _elements ) element.Next = Game.Random.Float( element.Least, element.Most );
		}
		if ( room == _room ) return;
		var left = _room is null ? default : _tones.GetValueOrDefault( _room );
		_room = room;
		var tone = room is null ? default : _tones.GetValueOrDefault( room );
		if ( left.Alias is not null && left.Alias == tone.Alias && _tone is { IsPlaying: true } ) return;
		_tone?.Stop( left.Alias is null ? 0.2f : left.Out );
		_tone = tone.Alias is null ? null : IWAmbience.InHead( _mount.PlayAlias( _mount.PickAlias( tone.Alias, Map ), 1, tone.In ) );
	}
}

/// <summary>A part of a level that sounds like a room of its own (ambient_package), or that knocks when someone gets into it (audio_bump_trigger).</summary>
[Title( "World at War Sound Area" ), Category( "Call of Duty" ), Hide]
public sealed class WawSoundArea : Component
{
	[Property] public BBox Box { get; set; }
	[Property] public string Room { get; set; }
	[Property] public string Package { get; set; }
	[Property] public float Priority { get; set; }
	[Property] public string Bump { get; set; }

	internal bool IsRoom => string.IsNullOrEmpty( Bump );
	bool _touched;

	internal void Knock( WawMount mount, string map )
	{
		if ( IsRoom ) return;
		bool touched = Scene.GetAllComponents<PlayerController>().Any( p => new BBox( p.WorldPosition + new Vector3( -16, -16, 0 ), p.WorldPosition + new Vector3( 16, 16, 64 ) ).Overlaps( Box ) );
		if ( touched && !_touched ) mount.PlayAt( Bump, map, Box.Center );
		_touched = touched;
	}
}

/// <summary>
/// What Der Riese has hidden for those who press on everything: the three telephones, the radios, each with a piece of the
/// story, and the three lumps of meteor that together bring on the song.
/// </summary>
[Title( "World at War Secret" ), Category( "Call of Duty" ), Hide]
public sealed class WawSecret : WawMachine
{
	public enum Sort { Telephone, Radio, Meteor }

	[Property] public Sort Kind { get; set; }
	[Property] public string Alias { get; set; }
	[Property] public Vector3 SoundAt { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Found { get; set; }

	/// <summary>How long the perk machines keep quiet for the song.</summary>
	const float SongTime = 270;
	static readonly string[] Telephones = ["phono_one", "phono_two", "phono_three"];
	static RealTimeUntil _song;
	SoundHandle _static;
	List<SoundHandle> _singing;

	/// <summary>Whether the song is on.</summary>
	internal static bool Singing => !_song;

	// the game says nothing of these
	internal override (string Title, string Icon)? Offer( PlayerController who ) => Found ? null : ("", "");

	protected override void OnStart() => _song = 0;
	protected override void OnDisabled()
	{
		_static?.Stop( 0.1f );
		// the song does not go along to the next level
		foreach ( var handle in _singing ?? [] ) handle?.Stop( 0.5f );
		_singing = null;
	}

	protected override void Used( PlayerController who )
	{
		Found = true;
		int found = Scene.GetAllComponents<WawSecret>().Count( s => s.Kind == Kind && s.Found );
		switch ( Kind )
		{
			// they tell their story in order, whichever is picked up first
			case Sort.Telephone:
				Hear( Telephones[Math.Clamp( found, 1, 3 ) - 1], SoundAt );
				break;
			case Sort.Radio:
				Hear( Alias, SoundAt );
				break;
			case Sort.Meteor:
				Hear( "meteor_affirm", who.WorldPosition + Vector3.Up * 40 );
				if ( found >= 3 ) Sing();
				break;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Sing()
	{
		_song = SongTime;
		_singing = Mount?.PlayAll( "mx_eggs", Map );
	}

	protected override void OnUpdate()
	{
		if ( Kind == Sort.Radio ) Hum( ref _static, "radio_static", SoundAt, !Found );
	}
}

/// <summary>
/// The tunes of a perk machine (perks_a_cola_jingle, play_vendor_stings): sparks every few seconds once it is on, its whole
/// song once in a long while, and the end of it when it sells something, but never two at a time. The host says when.
/// </summary>
sealed class WawJingle( WawMachine machine )
{
	const float Chance = 0.15f;
	// a song stops every machine's sparks, and only the one that sang takes them up again
	static int _sung;
	int _heard;
	bool _on;
	TimeUntil _spark, _song;

	internal void Tick( bool on, string song, Vector3 at )
	{
		if ( !Networking.IsHost || !on || string.IsNullOrEmpty( song ) ) return;
		if ( !_on )
		{
			_on = true;
			_heard = _sung;
			_spark = Game.Random.Float( 7, 18 );
			_song = Game.Random.Float( 31, 45 );
		}
		if ( _spark )
		{
			_spark = Game.Random.Float( 7, 18 );
			if ( _heard == _sung )
			{
				if ( song == "mx_revive_jingle" ) machine.Tell( "broken_random_jingle", at );
				machine.Tell( "electrical_surge", at );
			}
		}
		if ( !_song || machine.IsSinging ) return;
		_song = Game.Random.Float( 31, 45 );
		if ( Game.Random.Float() >= Chance || WawSecret.Singing ) return;
		_heard = ++_sung;
		machine.Tell( "electrical_surge", at );
		machine.Sing( song, at );
	}
}
