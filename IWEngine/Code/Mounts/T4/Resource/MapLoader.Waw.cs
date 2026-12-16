using IWEngine.Formats;
using IWEngine.T4;

namespace IWEngine;

// What only World at War's levels have: a sky that is a model, fog that lies low, and what its zombies levels work.
sealed partial class MapLoader
{
	/// <summary>The sky the level names in its worldspawn, where that is a model. Whether there is one.</summary>
	bool BuildSkyModel( Dictionary<string, string> worldspawn )
	{
		if ( Host is not WawMount || worldspawn.GetValueOrDefault( "skyboxmodel" ) is not { Length: > 0 } name || !Host.Has( XAssetType.XModel, name ) ) return false;
		new GameObject( true, "sky" ).AddComponent<WawSky>().ModelName = name;
		return true;
	}

	/// <summary>Fog that thins out with height: for the game's own surfaces as it is, and for the engine's as it is about where players start.</summary>
	void BuildLowFog( FogData level, Fog fog )
	{
		var low = fog.GameObject.AddComponent<WawFog>();
		(low.Start, low.Halfway, low.HalfHeight, low.Base) = (level.Start, level.Halfway, level.HalfHeight, level.Base);
		low.StoredColor = ModelBuild.ToVector( level.Color );
		fog.AttenuationDistance = Math.Clamp( level.Halfway / MathF.Pow( 2, (level.Base - _walked) / level.HalfHeight ), 1, 10000000 ) / MathF.Log( 2 );
		// the shaders take the engine's fog back out to put their own in, which they couldn't from behind a whole one
		fog.MaximumOpacity = 0.99f;
	}

	/// <summary>How high up the level's players start, at the eye.</summary>
	float _walked;

	void NoteWalked( List<Dictionary<string, string>> entities )
	{
		var starts = entities.Where( e => e.GetValueOrDefault( "classname" ) is { } c && (c == "info_player_start" || c.StartsWith( "mp_" ) && c.Contains( "spawn" )) ).Select( e => Origin( e ).z ).ToList();
		_walked = starts.Count > 0 ? starts.Average() + 60 : 0;
	}

	// ---- what zombies works ---------------------------------------------------------------------------

	/// <summary>A brush of the level's that moves or goes: what is seen of it and what stops things, about its own origin.</summary>
	sealed class Piece
	{
		public Model Shown;
		public CollisionKind Kind;
		public int Surface;
		public readonly List<List<Vector3>> Hulls = [];

		public void Add( CollisionKind kind, BrushData brush )
		{
			// one that stops everything does so whatever else is in it
			if ( Kind != CollisionKind.None && Kind != CollisionKind.Solid && kind == CollisionKind.Solid ) Hulls.Clear();
			else if ( Kind == CollisionKind.Solid && kind != CollisionKind.Solid ) return;
			(Kind, Surface) = (kind, brush.Surface);
			Hulls.Add( [.. ModelBuild.Points( brush.Points )] );
		}
	}

	/// <summary>The level's brushes that are no part of its one model, by their number.</summary>
	readonly Dictionary<int, Piece> _pieces = [];
	/// <summary>The level's entities by the name others point at them with.</summary>
	ILookup<string, Dictionary<string, string>> _named;
	readonly HashSet<Dictionary<string, string>> _built = [];

	static string Value( Dictionary<string, string> e, string key ) => e?.GetValueOrDefault( key ) ?? "";
	static bool IsNamed( Dictionary<string, string> e, string name ) => Value( e, "targetname" ) == name;
	static int BrushOf( Dictionary<string, string> e ) => Value( e, "model" ) is { Length: > 1 } m && m[0] == '*' && int.TryParse( m[1..], out int index ) ? index : 0;
	static Angles Turned( Dictionary<string, string> e ) => Floats( Value( e, "angles" ), 3 ) is { } a ? new Angles( a[0], a[1], a[2] ) : Angles.Zero;
	static float Number( Dictionary<string, string> e, string key, float otherwise ) => Floats( Value( e, key ), 1 ) is [var number] ? number : otherwise;
	IEnumerable<Dictionary<string, string>> Targets( Dictionary<string, string> e ) => Value( e, "target" ) is { Length: > 0 } target ? _named[target] : [];

	/// <summary>
	/// What the levels' scripts put out of the way as they start and bring back with the power: how it is turned and moved
	/// while it is off, what is fixed to it, and what keeps players from where it goes until it is there. Der Riese's bridge
	/// (bridge_init), and the door of its Pack-a-Punch (init_pack_door).
	/// </summary>
	static readonly (string Part, string Fixed, string Clip, Angles Off, Vector3 Slide)[] Raised =
	[
		("wnuen_bridge", "wnuen_bridge_coils", "wnuen_bridge_clip", new Angles( 90, 0, 0 ), default),
		("warehouse_bridge", "warehouse_bridge_coils", "warehouse_bridge_clip", new Angles( -90, 0, 0 ), default),
		// the script lowers it in three goes, one for each teleporter that is linked
		("pack_door", null, "pack_door_clip", default, new Vector3( 0, 0, -120 )),
	];

	/// <summary>What the scripts hide as a level starts: the toys of Der Riese's hide and seek, and the guns in Verrückt's fountain.</summary>
	static readonly string[] Hidden = ["ee_exp_monkey", "ee_bowie_bear", "ee_perk_bear", "fountain_mg"];

	/// <summary>Finds the brushes that the zombies script moves: boards, doors, what blocks a stair, and what lies about where the box was.</summary>
	void NotePieces( List<Dictionary<string, string>> entities )
	{
		_pieces.Clear();
		_built.Clear();
		if ( Host is not WawMount ) return;
		_named = entities.ToLookup( e => Value( e, "targetname" ) );
		var moving = entities.Where( e => Value( e, "targetname" ) is "exterior_goal" or "zombie_door" or "zombie_debris" ).SelectMany( Targets )
			.Concat( entities.Where( e => Value( e, "script_noteworthy" ).EndsWith( "_rubble" ) || Raised.Any( b => IsNamed( e, b.Part ) || IsNamed( e, b.Clip ) ) ) );
		foreach ( var e in moving )
			if ( Value( e, "classname" ) == "script_brushmodel" && BrushOf( e ) is > 0 and var index ) _pieces.TryAdd( index, new Piece() );
	}

	/// <summary>Makes the models of those brushes, lit by the level's baked light as the rest of it is.</summary>
	void BuildPieces( WorldData world, Func<string, int, Material> baked )
	{
		if ( _pieces.Count == 0 ) return;
		foreach ( var set in world.Surfaces.Where( s => _pieces.ContainsKey( s.BrushModel ) ).GroupBy( s => s.BrushModel ) )
		{
			var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_piece_{set.Key}" );
			if ( ModelBuild.AddMeshes( Host, builder, set, baked: baked ) > 0 ) _pieces[set.Key].Shown = Keep( builder.Create() );
		}
		world.Surfaces.RemoveAll( s => _pieces.ContainsKey( s.BrushModel ) );
	}

	/// <summary>
	/// An object for one of the level's entities that a script moves, be it a model or a brush. What the dead and the
	/// soldiers walk on is made without it: what it stops, it says itself.
	/// </summary>
	GameObject MakePart( GameObject parent, Dictionary<string, string> e, bool solid = true )
	{
		_built.Add( e );
		var go = new GameObject( parent, true, Value( e, "model" ) );
		go.WorldPosition = Origin( e );
		go.WorldRotation = Turned( e ).ToRotation();
		go.Tags.Add( "nonav" );
		if ( BrushOf( e ) is > 0 and var index )
		{
			if ( !_pieces.TryGetValue( index, out var piece ) ) return go;
			if ( piece.Shown is not null ) go.AddComponent<ModelRenderer>().Model = piece.Shown;
			if ( piece.Hulls.Count == 0 || !solid ) return go;
			var builder = Model.Builder.WithName( $"{Host.Ident}map/{IWGameMount.SafeName( worldName )}_piece_{index}_solid" ).WithSurface( ModelBuild.SurfaceName( piece.Surface ) );
			foreach ( var hull in piece.Hulls ) builder.AddCollisionHull( hull );
			if ( piece.Kind == CollisionKind.PlayerClip )
			{
				go.Tags.Add( "playerclip" );
				go.AddComponent<IWPlayerClip>();
			}
			else go.AddComponent<IWSurface>().Type = piece.Surface;
			if ( piece.Kind == CollisionKind.ShotClip ) go.Tags.Add( "bulletclip", IWMapCollision.ModelTag );
			go.AddComponent<ModelCollider>().Model = Keep( builder.Create() );
			MadeSolid();
		}
		else if ( Host.LoadModel( Value( e, "model" ) ) is { } model )
		{
			go.AddComponent<ModelRenderer>().Model = model;
			go.Tags.Add( IWMapCollision.ModelTag );
			if ( !solid ) return go;
			go.AddComponent<ModelCollider>().Model = model;
			MadeSolid();
		}
		return go;

		// the trigger is behind it for whoever looks at it, so it is pressed itself too
		void MadeSolid()
		{
			if ( parent?.GetComponent<WawMachine>() is not null ) go.AddComponent<WawUse>();
		}
	}

	/// <summary>The box a trigger of the level's fills, in the world.</summary>
	static BBox? Volume( ClipMapData clip, Dictionary<string, string> e )
	{
		if ( clip is null || BrushOf( e ) is not (> 0 and var index) ) return null;
		BBox? box = null;
		foreach ( var brush in clip.Brushes.Where( b => b.Model == index ) )
			foreach ( var point in ModelBuild.Points( brush.Points ) )
				box = box is { } known ? known.AddPoint( point + Origin( e ) ) : new BBox( point + Origin( e ), point + Origin( e ) );
		return box;
	}

	/// <summary>Where a player presses to use a machine: the trigger the level has for it.</summary>
	static void AddUse( GameObject machine, BBox box )
	{
		var go = new GameObject( machine, true, "use" );
		go.WorldPosition = box.Center;
		go.WorldRotation = Rotation.Identity;
		go.Tags.Add( "nonav" );
		var collider = go.AddComponent<BoxCollider>();
		collider.IsTrigger = true;
		collider.Scale = box.Size;
		go.AddComponent<WawUse>();
	}

	T Machine<T>( ClipMapData clip, Dictionary<string, string> use, string name, Vector3? at = null ) where T : WawMachine, new()
	{
		_built.Add( use );
		var go = new GameObject( true, name );
		go.NetworkMode = NetworkMode.Object;
		go.WorldPosition = at ?? Origin( use );
		var machine = go.AddComponent<T>();
		machine.Map = zoneName;
		machine.Cost = (int)Number( use, "zombie_cost", 0 );
		AddUse( go, Volume( clip, use ) ?? BBox.FromPositionAndSize( Origin( use ), 48 ) );
		return machine;
	}

	/// <summary>Builds what the level's entities are to the zombies script.</summary>
	void BuildWaw( Zone zone, ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		if ( Host is not WawMount ) return;
		new GameObject( true, "probes" ).AddComponent<WawProbes>();
		_named = entities.ToLookup( e => Value( e, "targetname" ) );

		BuildPower( clip, entities );
		BuildRaised();
		foreach ( var e in entities.Where( e => Hidden.Contains( Value( e, "targetname" ) ) ) ) _built.Add( e );
		BuildBoxes( clip, entities );
		BuildWallWeapons( clip, entities );
		BuildPerks( clip, entities );
		BuildBarriers( entities );
		BuildDoors( clip, entities );
		BuildSounds( clip, entities );
		entities.RemoveAll( _built.Contains );
	}

	/// <summary>The switch that turns the level's machines on, and the lamps that come on with it.</summary>
	void BuildPower( ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		foreach ( var use in entities.Where( e => Value( e, "targetname" ) is "use_master_switch" or "use_power_switch" ) )
		{
			bool master = IsNamed( use, "use_master_switch" );
			if ( _named[master ? "master_switch" : "power_switch"].FirstOrDefault() is not { } lever ) continue;
			var power = Machine<WawPower>( clip, use, "power switch" );
			power.Lever = MakePart( power.GameObject, lever, false );
			power.SparkAt = _named[master ? "switch_fx" : "power_switch_fx"].FirstOrDefault() is { } spark ? Origin( spark ) : Origin( lever );
		}
		foreach ( var e in entities )
		{
			(string Off, string On)? lamp = Value( e, "targetname" ) switch
			{
				"elect_light_model" => Value( e, "model" ).Contains( "tinhat" ) ? ("lights_tinhatlamp_off", "lights_tinhatlamp_on") : ("lights_indlight", "lights_indlight_on"),
				"smodel_light_electric" => (Value( e, "model" ), "lights_indlight_on"),
				"smodel_light_electric_milit" => (Value( e, "model" ), "lights_milit_lamp_single_int_on"),
				"smodel_light_electric_tinhatlamp" => (Value( e, "model" ), "lights_tinhatlamp_on"),
				_ => null,
			};
			if ( lamp is null ) continue;
			var powered = MakePart( null, e ).AddComponent<WawPowered>();
			(powered.Off, powered.On) = lamp.Value;
		}
	}

	void BuildRaised()
	{
		var sound = _named["bridge_audio"].FirstOrDefault();
		foreach ( var (name, with, clip, off, slide) in Raised )
		{
			if ( _named[name].FirstOrDefault() is not { } e ) continue;
			var part = MakePart( null, e );
			var raised = part.AddComponent<WawRaised>();
			(raised.Map, raised.Off, raised.Slide) = (zoneName, off, slide);
			if ( with is not null )
				foreach ( var f in _named[with] ) MakePart( null, f ).SetParent( part, true );
			foreach ( var c in _named[clip] ) raised.Clips.Add( MakePart( null, c ) );
			if ( slide != default ) continue;
			raised.Exploder = 500;
			raised.SoundAt = sound is null ? Origin( e ) : Origin( sound );
			// the two halves are heard as one
			if ( sound is not null && name == "wnuen_bridge" ) (raised.MoveSound, raised.EndSound) = ("bridge_lower", "bridge_hit");
			if ( name != "wnuen_bridge" ) raised.Exploder = 0;
		}
	}

	void BuildBoxes( ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		var uses = entities.Where( e => IsNamed( e, "treasure_chest_use" ) ).ToList();
		var first = uses.FirstOrDefault( e => Value( e, "script_noteworthy" ) == "start_chest" ) ?? uses.FirstOrDefault();
		foreach ( var use in uses )
		{
			if ( Target( entities, use ) is not { } lid || Target( entities, lid ) is not { } spot ) continue;
			var box = Machine<WawBox>( clip, use, "mystery box" );
			box.Lid = MakePart( box.GameObject, lid );
			if ( Target( entities, spot ) is { } body ) box.Body = MakePart( box.GameObject, body );
			(box.Spot, box.SpotTurn) = (Origin( spot ), Turned( spot ));
			_built.Add( spot );
			box.Moves = uses.Count > 1;
			box.Beam = zoneName.ToLowerInvariant() switch { "nazi_zombie_factory" => "maps/zombie/fx_zombie_factory_marker", "nazi_zombie_sumpf" => "maps/zombie/fx_zombie_lght_marker", _ => null };
			box.Here = use == first;
			box.Place = Value( use, "script_noteworthy" );
			foreach ( var e in entities.Where( e => box.Place.Length > 0 && Value( e, "script_noteworthy" ) == box.Place + "_rubble" ).ToList() )
				box.Rubble.Add( MakePart( box.GameObject, e ) );
		}
	}

	void BuildWallWeapons( ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		foreach ( var use in entities )
		{
			var kind = Value( use, "targetname" );
			if ( kind is not ("weapon_upgrade" or "betty_purchase" or "bowie_upgrade" or "weapon_cabinet_use") ) continue;
			var weapon = kind switch { "betty_purchase" => WawWallWeapon.Betty, "bowie_upgrade" => WawWallWeapon.Bowie, _ => Value( use, "zombie_weapon_upgrade" ) };
			if ( weapon.Length == 0 ) continue;
			var sold = Machine<WawWallWeapon>( clip, use, "wall weapon " + weapon );
			sold.Weapon = weapon;
			// what the script charges, where it does not go by the level
			sold.Cost = kind switch { "betty_purchase" => 1000, "bowie_upgrade" => 3000, "weapon_cabinet_use" => sold.Cost, _ => ((WawMount)Host).PriceOf( weapon ).Weapon is > 0 and var price ? price : sold.Cost };
			foreach ( var part in Targets( use ).ToList() )
			{
				if ( Value( part, "classname" ) != "script_model" ) continue;
				var go = MakePart( sold.GameObject, part, false );
				if ( kind != "weapon_cabinet_use" ) sold.Shown = go;
				else if ( Value( part, "model" ).Contains( "_ldoor" ) ) sold.LeftDoor = go;
				else if ( Value( part, "model" ).Contains( "_rdoor" ) ) sold.RightDoor = go;
			}
		}
	}

	void BuildPerks( ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		foreach ( var use in entities.Where( e => Value( e, "targetname" ) is "zombie_vending" or "zombie_vending_upgrade" ) )
		{
			if ( Target( entities, use ) is not { } stand ) continue;
			if ( IsNamed( use, "zombie_vending_upgrade" ) )
			{
				var punch = Machine<WawPackAPunch>( clip, use, "Pack-a-Punch" );
				punch.Stand = MakePart( punch.GameObject, stand );
				if ( Target( entities, stand ) is { } flag ) punch.Flag = MakePart( punch.GameObject, flag, false );
				(punch.Song, punch.SongAt) = SongOf( "mx_packa_jingle" );
				continue;
			}
			var machine = Machine<WawPerkMachine>( clip, use, Value( stand, "model" ) );
			machine.Perk = Value( use, "script_noteworthy" );
			machine.ModelName = Value( stand, "model" );
			machine.Stand = MakePart( machine.GameObject, stand );
			(machine.Song, machine.SongAt) = SongOf( machine.Perk switch
			{
				"specialty_quickrevive" => "mx_revive_jingle",
				"specialty_fastreload" => "mx_speed_jingle",
				"specialty_rof" => "mx_doubletap_jingle",
				_ => "mx_jugger_jingle",
			} );
		}
	}

	/// <summary>
	/// The windows the dead come in by (blocker_init): boards, what keeps players in as long as any is up, where the dead
	/// stand to tear at them, and the way over the sill that opens once they are all down.
	/// </summary>
	void BuildBarriers( List<Dictionary<string, string>> entities )
	{
		var ways = entities.Where( e => Value( e, "classname" ) == "node_negotiation_begin" && Value( e, "animscript" ).StartsWith( "wall_hop" ) ).ToList();
		foreach ( var goal in entities.Where( e => IsNamed( e, "exterior_goal" ) ).ToList() )
		{
			var parts = Targets( goal ).ToList();
			var boards = parts.Where( e => Value( e, "classname" ) == "script_brushmodel" && Value( e, "script_noteworthy" ) != "clip" ).ToList();
			if ( boards.Count == 0 ) continue;
			var go = new GameObject( true, "barrier" );
			go.NetworkMode = NetworkMode.Object;
			go.WorldPosition = Origin( goal );
			go.WorldRotation = Rotation.FromYaw( Turned( goal ).yaw );
			var barrier = go.AddComponent<WawBarrier>();
			barrier.Map = zoneName;
			barrier.Cost = 10;
			foreach ( var e in boards )
			{
				barrier.Boards.Add( MakePart( go, e ) );
				barrier.Numbers.Add( int.TryParse( Value( e, "script_noteworthy" ), out int number ) ? number : 0 );
			}
			barrier.Stone = boards.Any( e => Value( e, "script_sound" ) == "break_stone" );
			if ( parts.FirstOrDefault( e => Value( e, "script_noteworthy" ) == "clip" ) is { } clip ) barrier.Clip = MakePart( go, clip );
			if ( parts.FirstOrDefault( e => Value( e, "classname" ) == "script_struct" ) is { } spot )
			{
				// the script's trigger is a cylinder on the floor to stand in; here it is looked at, from where one would stand in it
				float radius = Number( spot, "radius", 96 ), height = MathF.Max( Number( spot, "height", 96 ), 96 );
				AddUse( go, new BBox( Origin( spot ) + new Vector3( -radius, -radius, 0 ), Origin( spot ) + new Vector3( radius, radius, height ) ) );
			}
			var middle = Origin( boards[0] );
			var way = ways.Where( e => Origin( e ).Distance( middle ) < 160 && Target( entities, e ) is not null ).MinBy( e => Origin( e ).Distance( middle ) );
			if ( way is null ) continue;
			(barrier.HasWay, barrier.WayFrom, barrier.WayTo) = (true, Origin( way ), Origin( Target( entities, way ) ));
		}
	}

	/// <summary>A perk machine's song, and the place the level has for it. Without one there is no song.</summary>
	(string Song, Vector3 At) SongOf( string song ) =>
		_named["perksacola"].FirstOrDefault( e => Value( e, "script_sound" ) == song ) is { } place ? (song, Origin( place )) : default;

	/// <summary>What the level's sound script goes by, and what is hidden in it to be listened to.</summary>
	void BuildSounds( ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		var sounds = new GameObject( true, "level sounds" );
		sounds.AddComponent<WawSounds>().Map = zoneName;
		foreach ( var e in entities.Where( e => Value( e, "targetname" ) is "ambient_package" or "audio_bump_trigger" ).ToList() )
		{
			if ( Volume( clip, e ) is not { } box ) continue;
			_built.Add( e );
			var area = new GameObject( sounds, true, Value( e, "targetname" ) ).AddComponent<WawSoundArea>();
			(area.WorldPosition, area.Box) = (box.Center, box);
			if ( IsNamed( e, "audio_bump_trigger" ) ) area.Bump = Value( e, "script_sound" );
			else (area.Room, area.Package, area.Priority) = (Value( e, "script_ambientroom" ), Value( e, "script_ambientpackage" ), Number( e, "script_ambientpriority", 1 ));
		}
		foreach ( var e in entities.Where( e => Value( e, "classname" ) == "trigger_use" ).ToList() )
		{
			var name = Value( e, "targetname" );
			WawSecret.Sort? kind = name.StartsWith( "phono_" ) ? WawSecret.Sort.Telephone : name.StartsWith( "radio_" ) ? WawSecret.Sort.Radio : name.StartsWith( "meteor_" ) ? WawSecret.Sort.Meteor : null;
			if ( kind is not { } sort || sort != WawSecret.Sort.Meteor && !_named[name + "_origin"].Any() ) continue;
			var secret = Machine<WawSecret>( clip, e, name );
			(secret.Kind, secret.Alias) = (sort, name);
			secret.SoundAt = _named[name + "_origin"].FirstOrDefault() is { } from ? Origin( from ) : Origin( e );
		}
	}

	/// <summary>Doors and what is piled in the way (door_init, debris_init), one of each whatever number of sides it can be bought from.</summary>
	void BuildDoors( ClipMapData clip, List<Dictionary<string, string>> entities )
	{
		foreach ( var set in entities.Where( e => Value( e, "targetname" ) is "zombie_door" or "zombie_debris" && Value( e, "target" ).Length > 0 ).GroupBy( e => Value( e, "target" ) ).ToList() )
		{
			var use = set.First();
			bool debris = IsNamed( use, "zombie_debris" );
			var door = Machine<WawDoor>( clip, use, debris ? "debris" : "door" );
			door.Debris = debris;
			door.Electric = set.Any( e => Value( e, "script_noteworthy" ) == "electric_door" );
			foreach ( var other in set.Skip( 1 ) )
			{
				_built.Add( other );
				AddUse( door.GameObject, Volume( clip, other ) ?? BBox.FromPositionAndSize( Origin( other ), 48 ) );
			}
			foreach ( var e in _named[set.Key].ToList() )
			{
				if ( Value( e, "classname" ) is not ("script_brushmodel" or "script_model") ) continue;
				var part = MakePart( door.GameObject, e ).AddComponent<WawDoorPart>();
				part.IsClip = Value( e, "script_noteworthy" ) == "clip" || Value( e, "script_string" ) == "clip";
				part.Time = Number( e, "script_transition_time", debris ? 0.5f : 1 );
				part.Alias = Value( e, "script_sound" );
				if ( Floats( Value( e, "script_vector" ), 3 ) is { } slide ) part.Slide = ModelBuild.ToVector( slide );
				if ( Floats( Value( e, "script_angles" ), 3 ) is { } turn ) (part.Turns, part.TurnTo) = (true, new Angles( turn[0], turn[1], turn[2] ));
				part.Jiggles = Value( e, "script_noteworthy" ) == "jiggle";
				part.Dust = Value( e, "script_fxid" );
				part.Delay = Number( e, "script_delay", 0 );
				if ( Value( e, "script_linkto" ) is { Length: > 0 } link && entities.FirstOrDefault( s => Value( s, "script_linkname" ) == link ) is { } goes )
					(part.Leaves, part.LeaveTo, part.LeaveTurn) = (true, Origin( goes ), Turned( goes ));
			}
		}
	}
}
