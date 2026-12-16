using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>
/// The mystery box (treasure_chest_think): it opens, runs through what it has, and holds one up for twelve seconds. Where a
/// level has more than one place for it, it is only ever in one, and after it has been used a few times a bear comes up
/// instead and it flies off to the next.
/// </summary>
[Title( "World at War Mystery Box" ), Category( "Call of Duty" ), Icon( "inventory_2" )]
public sealed class WawBox : WawMachine
{
	enum Stage { Shut, Rolling, Offering, Closing, Bear, BearLeaves, BoxLeaves, Between, Arriving }

	[Property] public GameObject Lid { get; set; }
	[Property] public GameObject Body { get; set; }
	/// <summary>What lies about where the box is not.</summary>
	[Property] public List<GameObject> Rubble { get; set; } = [];
	/// <summary>Where what it gives comes up, and how that is turned.</summary>
	[Property] public Vector3 Spot { get; set; }
	[Property] public Angles SpotTurn { get; set; }
	/// <summary>The level's name for the place.</summary>
	[Property] public string Place { get; set; }
	[Property] public bool Moves { get; set; }
	/// <summary>The beam that shows from afar where the box is, in the levels that have one.</summary>
	[Property] public string Beam { get; set; }
	/// <summary>Whether the box is at this place now.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Here { get; set; }

	[Sync( SyncFlags.FromHost )] Stage Now { get; set; }
	[Sync( SyncFlags.FromHost )] string Pick { get; set; }
	[Sync( SyncFlags.FromHost )] PlayerController User { get; set; }
	[Sync( SyncFlags.FromHost )] bool Taken { get; set; }

	/// <summary>The script's numbers.</summary>
	const float LidOpen = 105, LidTime = 0.5f, Rise = 40, RiseTime = 3, OfferTime = 12, ShutTime = 3;
	const float BearTime = 1.5f, BearHeight = 500, BearFlies = 4, BoxRises = 50, BoxFlies = 5, AwayTime = 5, PoofTime = 1.5f;
	const string Poof = "misc/fx_zombie_couch_effect", Glow = "env/light/fx_ray_sun_sm_short", Bear = "zombie_teddybear";

	/// <summary>How long each weapon it runs through is shown: quick at first, and slower and slower.</summary>
	static readonly float[] Rolls = [.. Enumerable.Repeat( 0.05f, 20 ), .. Enumerable.Repeat( 0.1f, 10 ), .. Enumerable.Repeat( 0.2f, 5 ), .. Enumerable.Repeat( 0.3f, 3 )];
	static readonly float RollTime = Rolls.Sum();

	/// <summary>How often the box has been used where it is now, and whether it has moved yet. The host's.</summary>
	static int _uses;
	static bool _moved;

	Stage _stage = (Stage)(-1);
	TimeSince _since;
	int _rolled;
	GameObject _item;
	string _itemModel;
	Rotation _lidRest;
	Vector3 _lidAt, _bodyAt;
	IWFx.Instance _glow, _beam;
	bool? _here;

	protected override void OnStart()
	{
		if ( Lid.IsValid() ) (_lidRest, _lidAt) = (Lid.WorldRotation, Lid.WorldPosition);
		if ( Body.IsValid() ) _bodyAt = Body.WorldPosition;
		if ( Networking.IsHost && Here ) (_uses, _moved) = (0, false);
	}

	protected override void OnDisabled()
	{
		_glow?.Stop();
		_beam?.Stop();
		_item?.Destroy();
	}

	internal override (string Title, string Icon)? Offer( PlayerController who ) => !Here ? null : Now switch
	{
		Stage.Shut => ("Open the Mystery Box", "inventory_2"),
		Stage.Offering when who == User => ($"Take the {TitleOf( Pick )}", "swap_horiz"),
		_ => null,
	};

	protected override void Used( PlayerController who )
	{
		if ( Now == Stage.Offering )
		{
			Taken = true;
			Give( who, Pick );
			Hear( "cha_ching", WorldPosition );
			Shut();
			return;
		}
		if ( Choose( who ) is not { } pick ) return;
		(User, Pick, Taken, Now) = (who, pick, false, Stage.Rolling);
		Hear( "cha_ching", WorldPosition );
		Hear( "lid_open", _lidAt );
		Hear( "music_box", _lidAt );
	}

	/// <summary>
	/// What it comes up with: anything the level puts in it that the player has not got already, a monkey bomb three times as
	/// often as anything else. The script also keeps the ray gun back until the box has moved, which is for its rounds.
	/// </summary>
	string Choose( PlayerController who )
	{
		var all = Mount?.BoxOf( Map ) ?? [];
		var left = all.Where( w => !Carried( who, w ).IsValid() ).ToList();
		if ( left.Count == 0 ) left = [.. all];
		left.AddRange( left.Where( w => w == "zombie_cymbal_monkey" ).SelectMany( w => new[] { w, w } ).ToList() );
		return left.Count == 0 ? null : left[Game.Random.Int( 0, left.Count - 1 )];
	}

	/// <summary>Whether the bear comes up (treasure_chest_weapon_spawn): never in the first four uses, and always by the eighth the first time.</summary>
	bool BearComes()
	{
		_uses++;
		if ( !Moves || _uses <= 4 ) return false;
		int used = _uses - 1, random = Game.Random.Int( 0, 99 );
		if ( used < 8 ) return random < 15;
		return !_moved || random < (used < 13 ? 30 : 50);
	}

	void Shut()
	{
		Hear( "lid_close", _lidAt );
		Now = Stage.Closing;
	}

	protected override void OnUpdate()
	{
		if ( Now != _stage )
		{
			(_stage, _since, _rolled) = (Now, 0, -1);
			Began();
		}
		if ( Here != _here ) Appear();
		Move();
		if ( Networking.IsHost ) Work();
	}

	/// <summary>On the host: goes on to what comes next.</summary>
	void Work()
	{
		switch ( Now )
		{
			case Stage.Rolling when _since > RollTime:
				if ( BearComes() )
				{
					Now = Stage.Bear;
					Hear( "whoosh", Spot );
				}
				else Now = Stage.Offering;
				break;
			case Stage.Offering when _since > OfferTime || !User.IsValid():
				Shut();
				break;
			case Stage.Closing when _since > ShutTime:
				Now = Stage.Shut;
				break;
			case Stage.Bear when _since > BearTime + 2:
				Now = Stage.BearLeaves;
				break;
			case Stage.BearLeaves when _since > BearFlies:
				Now = Stage.BoxLeaves;
				Hear( "lid_close", _lidAt );
				Hear( "box_move", WorldPosition );
				Hear( "whoosh", WorldPosition );
				Hear( "ann_vox_magicbox", WorldPosition );
				Show( Poof, _bodyAt, Vector3.Up );
				break;
			case Stage.BoxLeaves when _since > BoxFlies:
				Show( Poof, _bodyAt + Vector3.Up * BoxRises, Vector3.Up );
				Hear( "box_poof", _bodyAt );
				Here = false;
				Now = Stage.Between;
				break;
			case Stage.Between when _since > AwayTime:
				Now = Stage.Shut;
				var others = Scene.GetAllComponents<WawBox>().Where( b => b != this && b.Moves ).ToList();
				var next = others.Count > 0 ? others[Game.Random.Int( 0, others.Count - 1 )] : this;
				(_uses, _moved) = (0, true);
				next.Now = Stage.Arriving;
				next.Arrive();
				break;
			case Stage.Arriving when _since > PoofTime:
				Here = true;
				Now = Stage.Shut;
				Hear( "box_poof_land", _bodyAt );
				Hear( "couch_slam", _bodyAt );
				break;
		}
	}

	void Arrive()
	{
		Show( Poof, _bodyAt, Vector3.Up );
		Hear( "box_poof", _bodyAt );
	}

	/// <summary>Shows the box where it is, and the litter where it is not.</summary>
	void Appear()
	{
		_here = Here;
		if ( Lid.IsValid() ) Lid.Enabled = Here;
		if ( Body.IsValid() ) Body.Enabled = Here;
		foreach ( var rubble in Rubble )
			if ( rubble.IsValid() ) rubble.Enabled = !Here;
		_beam?.Stop();
		_beam = Here && !string.IsNullOrEmpty( Beam ) ? ShowHere( Beam, Spot, Vector3.Up ) : null;
	}

	void Began()
	{
		if ( _stage is Stage.Rolling && _glow is null ) _glow = ShowHere( Glow, Spot, Vector3.Down );
		else if ( _stage is not (Stage.Rolling or Stage.Offering or Stage.Bear or Stage.BearLeaves) )
		{
			_glow?.Stop();
			_glow = null;
		}
	}

	void Move()
	{
		float shut = _since, open = _stage switch
		{
			Stage.Rolling => Along( shut, LidTime, LidTime / 2 ),
			Stage.Offering or Stage.Bear or Stage.BearLeaves => 1,
			Stage.Closing or Stage.BoxLeaves => 1 - Along( shut, LidTime, LidTime / 2 ),
			_ => 0,
		};
		// it rises shaking on its way out
		float up = _stage == Stage.BoxLeaves ? BoxRises * Along( _since, BoxFlies ) : 0;
		var shake = _stage == Stage.BoxLeaves ? SpotTurn.ToRotation().Forward * MathF.Sin( _since * 60 ) * 2.5f * MathF.Min( 1, _since ) : Vector3.Zero;
		if ( Lid.IsValid() )
		{
			Lid.WorldRotation = _lidRest * Rotation.FromRoll( LidOpen * open );
			Lid.WorldPosition = _lidAt + Vector3.Up * up + shake;
		}
		if ( Body.IsValid() ) Body.WorldPosition = _bodyAt + Vector3.Up * up + shake;
		ShowItem();
	}

	/// <summary>What is held up over the box: one weapon after another, the one that it is, or the bear.</summary>
	void ShowItem()
	{
		string model = null;
		float height = Rise;
		var turn = new Angles( SpotTurn.pitch, SpotTurn.yaw + 90, SpotTurn.roll );
		switch ( _stage )
		{
			case Stage.Rolling:
				height = Rise * Along( _since, RiseTime, 2, 0.9f );
				int roll = 0;
				for ( float passed = Rolls[0]; roll < Rolls.Length - 1 && passed < _since; passed += Rolls[++roll] ) { }
				if ( roll == _rolled ) model = _itemModel;
				else
				{
					_rolled = roll;
					var all = Mount?.BoxOf( Map ) ?? [];
					if ( all.Count > 0 ) model = ModelOf( roll == Rolls.Length - 1 ? Pick : all[Game.Random.Int( 0, all.Count - 1 )] );
				}
				break;
			case Stage.Offering:
				// it sinks back as its time runs out
				height = Rise * (1 - Along( _since, OfferTime, OfferTime / 2 ));
				model = ModelOf( Pick );
				break;
			case Stage.Closing when !Taken && _since < 0.2f:
				height = 0;
				model = ModelOf( Pick );
				break;
			case Stage.Bear:
				(model, turn) = (Bear, SpotTurn);
				break;
			case Stage.BearLeaves:
				(model, turn) = (Bear, SpotTurn);
				height = Rise + BearHeight * Along( _since, BearFlies, 3 );
				break;
		}

		if ( model is null )
		{
			_item?.Destroy();
			(_item, _itemModel) = (null, null);
			return;
		}
		if ( !_item.IsValid() )
		{
			_item = Scene.CreateObject( true );
			_item.Name = "what the box has";
			_item.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_item.AddComponent<ModelRenderer>();
		}
		if ( model != _itemModel )
		{
			_itemModel = model;
			if ( Mount?.LoadModel( model ) is { } loaded ) _item.GetComponent<ModelRenderer>().Model = loaded;
		}
		_item.WorldPosition = Spot + Vector3.Up * height;
		_item.WorldRotation = turn.ToRotation();
	}

	static string ModelOf( string weapon ) => Mount?.GetWeaponData( weapon ) is { } data ? data.WorldModel ?? data.HeldModel : null;
}
