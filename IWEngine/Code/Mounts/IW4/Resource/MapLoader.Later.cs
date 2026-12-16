using IWEngine.Formats;
using IWEngine.IW4;

namespace IWEngine;

// What levels have only since Modern Warfare 2: glass that breaks, things to mend, and what the shared script works.
sealed partial class MapLoader
{
	List<(float[] Min, float[] Max)> _triggers = [];

	/// <summary>Builds what the level's entities are to the later games' shared script, and the map killstreaks go by.</summary>
	void BuildLater( Zone zone, List<Dictionary<string, string>> entities, Dictionary<string, string> worldspawn )
	{
		Mw2MapInfo.Build( Host.Ident, zone.Name, entities, worldspawn );
		if ( Host.Engine < 4 )
		{
			IW3.Cod4MapInfo.Build( zone, entities );
			return;
		}
		BuildVendingMachines( entities );
		BuildTriggers( entities );
	}

	/// <summary>Swaps what the level places already broken for the destructible it was, whole, and has its televisions break.</summary>
	void Mend( WorldData world, List<Dictionary<string, string>> entities )
	{
		// a type can start as more than one model (a screen that is on or off): the one this level has most of
		var starts = entities.Where( e => e.GetValueOrDefault( "destructible_type" ) is { Length: > 0 } && e.GetValueOrDefault( "model" ) is { Length: > 0 } )
			.GroupBy( e => e["destructible_type"], StringComparer.OrdinalIgnoreCase )
			.ToDictionary( t => t.Key, t => t.GroupBy( e => e["model"], StringComparer.OrdinalIgnoreCase ).OrderByDescending( m => m.Count() ).First().Key, StringComparer.OrdinalIgnoreCase );

		foreach ( var inst in world.StaticModels )
		{
			if ( Host.GetScreen( inst.Model ) is { } screen ) _mended[inst] = screen;
			if ( Host.GetMended( inst.Model ) is not { } whole ) continue;
			inst.Model = starts.GetValueOrDefault( whole.Type, whole.Model );
			_mended[inst] = whole.Type;
		}
		// those the level's scripts have no name for are scenery as well
		foreach ( var e in entities )
		{
			if ( e.GetValueOrDefault( "classname" ) != "script_model" || e.ContainsKey( "targetname" ) || e.ContainsKey( "destructible_type" ) ) continue;
			if ( Host.GetMended( e.GetValueOrDefault( "model" ) ) is not { } whole ) continue;
			e["model"] = starts.GetValueOrDefault( whole.Type, whole.Model );
			e["destructible_type"] = whole.Type;
		}
	}

	/// <summary>The level's panes of glass, each a thing of its own that can be broken. Returns how many there are.</summary>
	static int BuildGlass( Zone zone )
	{
		foreach ( var (type, address) in zone.Loaded )
		{
			if ( type != XAssetType.FxWorld ) continue;
			var panes = zone.ReadGlass( address );
			foreach ( var pane in panes )
			{
				var go = new GameObject( true, "glass" ) { NetworkMode = NetworkMode.Object };
				go.WorldPosition = ModelBuild.ToVector( pane.Origin );
				go.WorldRotation = ModelBuild.ToRotation( pane.Rotation );
				var glass = go.AddComponent<Mw2Glass>();
				glass.PaneMaterial = pane.Material;
				glass.CrackedMaterial = pane.Cracked;
				glass.HalfThickness = pane.HalfThickness;
				glass.Corners = pane.Corners.Select( c => new Vector2( c.X, c.Y ) ).ToList();
				glass.TexCoords = pane.TexCoords.Select( c => new Vector2( c.X, c.Y ) ).ToList();
			}
			return panes.Count;
		}
		return 0;
	}

	static Dictionary<string, string> Target( List<Dictionary<string, string>> entities, Dictionary<string, string> of ) =>
		of?.GetValueOrDefault( "target" ) is { Length: > 0 } target ? entities.FirstOrDefault( e => e.GetValueOrDefault( "targetname" ) == target ) : null;

	static Vector3 Origin( Dictionary<string, string> e ) => Floats( e.GetValueOrDefault( "origin" ), 3 ) is { } at ? ModelBuild.ToVector( at ) : Vector3.Zero;

	/// <summary>
	/// The things the game's shared script (common_scripts/_dynamic_world.gsc) has sound as a player walks into them: metal
	/// detectors, photocopiers, lights that come on for whoever moves under them, and a creaking board.
	/// </summary>
	void BuildTriggers( List<Dictionary<string, string>> entities )
	{
		GameObject parent = null;
		foreach ( var e in entities )
		{
			TriggerKind? kind = e.GetValueOrDefault( "classname" ) switch
			{
				"trigger_multiple_dyn_metal_detector" => TriggerKind.MetalDetector,
				"trigger_multiple_dyn_photo_copier" or "trigger_multiple_dyn_copier_no_light" => TriggerKind.Copier,
				"trigger_multiple_dyn_motion_light" => TriggerKind.MotionLight,
				"trigger_multiple_dyn_creaky_board" => TriggerKind.CreakyBoard,
				_ => null,
			};
			if ( kind is null || e.GetValueOrDefault( "model" ) is not { Length: > 1 } model || model[0] != '?' || !int.TryParse( model[1..], out int index ) || index < 0 || index >= _triggers.Count ) continue;
			var (min, max) = (ModelBuild.ToVector( _triggers[index].Min ), ModelBuild.ToVector( _triggers[index].Max ));

			parent ??= new GameObject( true, "sound triggers" );
			var go = new GameObject( parent, true, kind.ToString() );
			go.WorldPosition = Origin( e ) + (min + max) / 2;
			var trigger = go.AddComponent<Mw2SoundTrigger>();
			trigger.Kind = kind.Value;
			trigger.Map = zoneName;
			trigger.Size = max - min;
			trigger.SoundAt = Origin( e );

			if ( kind == TriggerKind.MotionLight && Target( entities, e ) is { } lamp ) trigger.SoundAt = Origin( lamp );
			if ( kind != TriggerKind.MetalDetector ) continue;
			// a detector points at the trigger for what is thrown through it, then two corners, then its two posts, over each of
			// which a light comes on at the height of the upper corner
			var corner = Target( entities, Target( entities, e ) );
			var opposite = Target( entities, corner );
			var post = Target( entities, opposite );
			if ( Target( entities, post ) is not { } other ) continue;
			float top = MathF.Max( Origin( corner ).z, Origin( opposite ).z );
			(trigger.HasLights, trigger.FirstLight, trigger.SecondLight) = (true, Origin( post ).WithZ( top ), Origin( other ).WithZ( top ));
		}
	}

	/// <summary>
	/// The drinks machines that work (vending_machine in the same script): a trigger to use points at the machine, that at
	/// where a can starts, that at where it stops, then at where it is thrown from and towards, and last at where the machine
	/// sparks. The machine names the model it is broken as.
	/// </summary>
	void BuildVendingMachines( List<Dictionary<string, string>> entities )
	{
		foreach ( var use in entities.Where( e => e.GetValueOrDefault( "targetname" ) == "vending_machine" ).ToList() )
		{
			var machine = Target( entities, use );
			var start = Target( entities, machine );
			var stop = Target( entities, start );
			var from = Target( entities, stop );
			if ( Target( entities, from ) is not { } to || machine.GetValueOrDefault( "model" ) is not { } modelName || Host.LoadModel( modelName ) is null ) continue;

			static Rotation Turn( Dictionary<string, string> e ) => Floats( e.GetValueOrDefault( "angles" ), 3 ) is { } a ? new Angles( a[0], a[1], a[2] ).ToRotation() : Rotation.Identity;
			var go = new GameObject( true, modelName );
			go.WorldPosition = Origin( machine );
			go.WorldRotation = Turn( machine );
			go.Tags.Add( IWMapCollision.ModelTag );
			go.NetworkMode = NetworkMode.Object;
			var vending = go.AddComponent<Mw2VendingMachine>();
			vending.Map = zoneName;
			vending.ModelName = modelName;
			vending.BrokenModel = machine.GetValueOrDefault( "script_noteworthy" );
			vending.CanModel = start.GetValueOrDefault( "model" );
			(vending.CanStart, vending.CanStop, vending.CanTurn) = (Origin( start ), Origin( stop ), Turn( stop ));
			(vending.LaunchFrom, vending.LaunchTo) = (Origin( from ), Origin( to ));
			vending.SparkAt = Target( entities, to ) is { } spark ? Origin( spark ) : Origin( machine ) + new Vector3( 37, -31, 52 );

			// the script takes away the two cans it took its places from, and the machine is built
			entities.RemoveAll( e => e == machine || e == start || e == stop );
		}
	}
}
