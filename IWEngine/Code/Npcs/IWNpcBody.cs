using IWEngine.Formats;
using Sandbox.Npcs;

namespace IWEngine;

/// <summary>The ways a soldier moves, each with animations of its own.</summary>
public enum Gait : byte { None, Walk, CqbWalk, Run, RunAndGun, Sprint, CrouchRun, Dog, Own }

/// <summary>How a soldier's aim bends the pose he stands in: the animations that turn the gun down, left, right and up by 45 degrees.</summary>
public enum AimSet : byte { None, Stand, Crouch, CoverCrouch, LeanLeft, LeanRight, Pistol, Run, Back }

/// <summary>
/// Plays a character's animations the way the game does: one animation for the whole body, or a blend of them by the way he
/// moves, with aiming, breathing and firing laid over it. The host says what plays, and every machine works the pose out.
/// </summary>
[Hide]
public sealed class IWNpcBody : Component
{
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	internal IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	/// <summary>Whose looks it has.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string Character { get; set; }

	[Sync( SyncFlags.FromHost )] string Action { get; set; }
	[Sync( SyncFlags.FromHost )] int ActionNumber { get; set; }
	[Sync( SyncFlags.FromHost )] float ActionRate { get; set; } = 1;
	[Sync( SyncFlags.FromHost )] float ActionBlend { get; set; } = 0.2f;
	[Sync( SyncFlags.FromHost )] bool ActionLoops { get; set; }
	[Sync( SyncFlags.FromHost )] public Gait Gait { get; set; }
	/// <summary>The animation of someone who moves in a way of his own, and not at an even pace.</summary>
	[Sync( SyncFlags.FromHost )] public string OwnGait { get; set; }
	[Sync( SyncFlags.FromHost )] public AimSet Aim { get; set; }
	[Sync( SyncFlags.FromHost )] public float AimPitch { get; set; }
	[Sync( SyncFlags.FromHost )] public float AimYaw { get; set; }
	/// <summary>Whether he breathes and shifts about, for the poses that are still.</summary>
	[Sync( SyncFlags.FromHost )] public bool Breathes { get; set; }
	[Sync( SyncFlags.FromHost )] string Kick { get; set; }
	[Sync( SyncFlags.FromHost )] int KickNumber { get; set; }
	[Sync( SyncFlags.FromHost )] float KickRate { get; set; } = 1;
	[Sync( SyncFlags.FromHost )] bool KickLoops { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HatGone { get; set; }

	/// <summary>What an action's animation calls for, as it gets there. Only on the host.</summary>
	internal event Action<string> Noted;

	sealed class Track
	{
		public bool Begun;
		public RigClip Clip;
		public float Time, Rate, Weight, Goal, Blend;
		public bool Loops;
		/// <summary>Which way of moving it belongs to: -1 for one that is an action.</summary>
		public int Way = -1;
		public Gait Gait;
	}

	readonly List<Track> _tracks = [];
	Rig _rig;
	RigPose _pose;
	string _shown;
	Track _action;
	int _actionSeen = -1, _kickSeen;
	float _gaitPhase, _shownPitch, _shownYaw;
	RigClip _kick, _breath;
	float _kickTime, _kickWeight, _breathTime, _breathWeight;
	readonly float[] _aimWeights = new float[Enum.GetValues<AimSet>().Length];
	Vector3 _lastPosition, _velocity;

	internal Rig Rig
	{
		get
		{
			if ( _shown == Character && _rig is not null ) return _rig;
			Show();
			return _rig;
		}
	}

	internal RigClip Clip( string name ) => Rig?.Clip( name );

	/// <summary>Puts the character's model on.</summary>
	void Show()
	{
		if ( Character is null || ContentMount is not { } mount || !Renderer.IsValid() ) return;
		_rig = mount.GetRig( Character );
		_shown = Character;
		if ( _rig is null ) return;
		_pose = new RigPose( _rig );
		// losing a part of him does not stop what he is doing
		_tracks.RemoveAll( t => (t.Clip = _rig.Clip( t.Clip.Name )) is null );
		(_kick, _breath) = (null, null);
		if ( _action is null || !_tracks.Contains( _action ) )
		{
			_action = null;
			_actionSeen = -1;
		}
		var model = Model.Load( mount.ResourcePath( IWGameMount.CharacterPath( Character ), ".vmdl" ) );
		if ( model.IsValid() && !model.IsError && Renderer.Model != model ) Renderer.Model = model;
	}

	protected override async System.Threading.Tasks.Task OnLoad()
	{
		if ( ContentMount is not { IsMounted: true } ) await Sandbox.Mounting.Directory.Mount( GameIdent );
	}

	protected override void OnStart()
	{
		_lastPosition = WorldPosition;
		_gaitPhase = Game.Random.Float();
		_breathTime = Game.Random.Float( 0, 3 );
		Show();
	}

	// ---- what the host asks for ----------------------------------------------------------------

	/// <summary>Plays an animation over the whole body. One that loops and is already playing goes on as it was.</summary>
	internal RigClip Play( string name, float blend = 0.2f, float rate = 1, bool loops = false, bool again = false )
	{
		if ( Clip( name ) is not { } clip ) return null;
		Gait = Gait.None;
		if ( loops && !again && ActionLoops && Action == name ) return clip;
		(Action, ActionBlend, ActionRate, ActionLoops) = (name, blend, rate, loops);
		ActionNumber++;
		StartAction();
		return clip;
	}

	internal string Playing => Gait == Gait.None ? Action : null;
	/// <summary>How long the action has been going, in its animation's own seconds.</summary>
	internal float ActionTime => _action?.Time ?? 0;
	internal bool ActionDone => _action is null || !_action.Loops && _action.Time >= _action.Clip.Length - 0.001f;
	internal void SetActionRate( float rate ) { ActionRate = rate; if ( _action is not null ) _action.Rate = rate; }

	/// <summary>Plays the kick of a shot, or of one after another, over whatever the body does.</summary>
	internal void Fire( string name, float rate = 1, bool loops = false )
	{
		if ( loops && KickLoops && Kick == name ) return;
		(Kick, KickRate, KickLoops) = (name, rate, loops);
		KickNumber++;
	}

	internal void StopFiring() { if ( KickLoops ) { Kick = null; KickLoops = false; KickNumber++; } }

	Vector3 _moved;
	float _turned;

	/// <summary>Takes how far the action's animation has carried him since this was last asked, the way he faces, and turned him.</summary>
	internal (Vector3 Move, float Yaw) TakeMotion()
	{
		var took = (_moved, _turned);
		(_moved, _turned) = (default, 0);
		return took;
	}

	void StartAction()
	{
		_actionSeen = ActionNumber;
		(_moved, _turned) = (default, 0);
		if ( Clip( Action ) is not { } clip ) { _action = null; return; }
		_action = new Track { Clip = clip, Rate = ActionRate, Loops = ActionLoops, Blend = MathF.Max( ActionBlend, 0.001f ) };
		_tracks.Add( _action );
	}

	// ---- every machine -----------------------------------------------------------------------------

	ModelPhysics _ragdoll;

	/// <summary>Whether he has gone limp, and his body is no longer his to move.</summary>
	internal bool Limp
	{
		get
		{
			if ( !_ragdoll.IsValid() ) _ragdoll = Renderer.GetComponent<ModelPhysics>( true );
			return _ragdoll.IsValid() && _ragdoll.Enabled;
		}
	}

	/// <summary>
	/// The engine gives him the body he will fall as when he spawns, from the model he has then. He can be given another
	/// look after that, whose bones may be in another order: the arms would be drawn away from where they really lie.
	/// </summary>
	internal void FitRagdoll()
	{
		if ( Renderer.IsValid() && !Limp && _ragdoll.IsValid() && _ragdoll.Model != Renderer.Model ) _ragdoll.Model = Renderer.Model;
	}

	// where each bone was in its parent as he last lay, and how far he has come from that to what he does now
	Vector3[] _lyingAt;
	Rotation[] _lyingTurn;
	float _risen = 1;
	const float RiseTime = 0.6f;

	/// <summary>Whether he lay on his front when he last went limp.</summary>
	internal bool OnFront { get; private set; }

	/// <summary>
	/// The engine knocks him over by letting his body go limp, and stands him up again where it comes to rest: from how he lay
	/// then, he moves on into whatever he does next.
	/// </summary>
	void Lie( Transform[] bones )
	{
		if ( bones is null || bones.Length < _rig.Bones.Count ) return;
		_lyingAt ??= new Vector3[_rig.Bones.Count];
		_lyingTurn ??= new Rotation[_rig.Bones.Count];
		if ( _lyingAt.Length != _rig.Bones.Count ) (_lyingAt, _lyingTurn) = (new Vector3[_rig.Bones.Count], new Rotation[_rig.Bones.Count]);
		for ( int i = 0; i < _rig.Bones.Count; i++ )
		{
			int parent = _rig.Bones[i].Parent;
			var local = parent >= 0 ? bones[parent].ToLocal( bones[i] ) : bones[i];
			(_lyingAt[i], _lyingTurn[i]) = (local.Position, local.Rotation);
			// what he holds goes where his hands are
			_pose.Model[i] = Renderer.WorldTransform.ToLocal( bones[i] );
		}
		int hips = _rig.Find( "j_mainroot" );
		// the way he faces is the way the skeleton's hips would face if he stood
		if ( hips >= 0 ) OnFront = (bones[hips].Rotation * _rig.Bones[hips].Bind.Rotation.Inverse).Forward.z < 0;
		_risen = 0;
	}

	/// <summary>
	/// Moves him on, after the engine has done what it does to his body this frame: it has its own way of easing one up off
	/// the ground, for bodies that it animates.
	/// </summary>
	internal void Advance()
	{
		if ( !Renderer.IsValid() || Rig is null || _pose is null ) return;
		if ( Limp )
		{
			DropHeld();
			Lie( Renderer.GetBoneTransforms( true ) );
			PlaceHeld();
			_lastPosition = WorldPosition;
			_velocity = default;
			return;
		}
		if ( _risen == 0 && _lyingAt is not null )
		{
			// the engine has stood what he is hung from upright, away from where he lay
			var root = Renderer.WorldTransform.ToLocal( new Transform( _lyingAt[0], _lyingTurn[0] ) );
			(_lyingAt[0], _lyingTurn[0]) = (root.Position, root.Rotation);
		}
		if ( _risen < 1 ) _risen = MathF.Min( 1, _risen + MathF.Max( Time.Delta, 0.0001f ) / RiseTime );
		FitRagdoll();

		BarkAsItRuns();
		float dt = Time.Delta;
		if ( dt > 0 )
		{
			var moved = (WorldPosition - _lastPosition).WithZ( 0 );
			_lastPosition = WorldPosition;
			// a jump is someone having put him elsewhere
			if ( moved.Length < 100 ) _velocity = Vector3.Lerp( _velocity, moved / dt, MathF.Min( 1, dt * 12 ) );
		}
		if ( _actionSeen != ActionNumber ) StartAction();
		Advance( dt );
		Evaluate();
		PlaceHeld();
	}

	/// <summary>The animations of a way of moving: forward, back, left and right.</summary>
	string[] Ways( Gait gait )
	{
		if ( gait == Gait.Own || gait == Gait.Dog && OwnGait is not null ) return _own[0] == OwnGait ? _own : _own = [OwnGait];
		if ( _ways.TryGetValue( gait, out var known ) ) return known;
		if ( ContentMount is not { IsMounted: true } mount ) return [];
		return _ways[gait] = [.. WaysOf( gait ).Select( names => mount.FirstAnim( names ) ?? names[0] )];
	}

	readonly Dictionary<Gait, string[]> _ways = [];
	string[] _own = [null];

	/// <summary>How fast someone who moves in a way of his own is carried by it at this moment: he lurches.</summary>
	internal float OwnPace
	{
		get
		{
			if ( Clip( OwnGait ) is not { } clip ) return 0;
			const float About = 0.1f;
			float at = _gaitPhase * clip.Length, from = MathF.Max( 0, at - About ), to = MathF.Min( clip.Length, at + About );
			return to - from < 0.01f ? clip.Speed : (clip.Motion( to ).Move - clip.Motion( from ).Move).WithZ( 0 ).Length / (to - from);
		}
	}

	/// <summary>Whether a way of moving is the one now.</summary>
	bool IsNow( Track t ) => t.Gait == Gait && (Gait != Gait.Own || t.Clip.Name.Equals( OwnGait, StringComparison.OrdinalIgnoreCase ));

	// where the games have other names for one, all of them
	static string[][] WaysOf( Gait gait ) => gait switch
	{
		Gait.Walk => [["walk_lowready_F", "walk_forward"], ["walk_lowready_B", "walk_backward"], ["walk_lowready_L", "walk_left"], ["walk_lowready_R", "walk_right"]],
		Gait.CqbWalk => [["walk_CQB_F"], ["walk_lowready_B", "walk_backward"], ["walk_lowready_L", "walk_left"], ["walk_lowready_R", "walk_right"]],
		Gait.Run => [["run_lowready_F"], ["run_lowready_B", "run_n_gun_B"], ["run_lowready_L", "run_n_gun_L"], ["run_lowready_R", "run_n_gun_R"]],
		Gait.RunAndGun => [["run_n_gun_F"], ["run_n_gun_B"], ["run_n_gun_L"], ["run_n_gun_R"]],
		Gait.Sprint => [["sprint1_loop"]],
		Gait.CrouchRun => [["crouch_fastwalk_F"], ["crouch_fastwalk_B"], ["crouch_fastwalk_L"], ["crouch_fastwalk_R"]],
		Gait.Dog => [["german_shepherd_run"]],
		_ => [],
	};

	/// <summary>How fast a way of moving goes forward, in units a second.</summary>
	internal float GaitSpeed( Gait gait ) => Ways( gait ) is [var forward, ..] && Clip( forward ) is { } clip ? clip.Speed : 0;

	/// <summary>How far his gun is turned from the way he runs when he shoots on the run: the sideways animations fire straight to the side.</summary>
	[Sync( SyncFlags.FromHost )] public float GunYaw { get; set; }

	void Advance( float dt )
	{
		Span<float> ways = stackalloc float[4];
		if ( Gait != Gait.None )
		{
			var names = Ways( Gait );
			float angle;
			if ( Gait == Gait.RunAndGun ) angle = GunYaw;
			else
			{
				var local = WorldRotation.Inverse * _velocity;
				angle = local.Length < 5 ? 0 : MathF.Atan2( local.y, local.x ).RadianToDegree();
			}
			// the share of each way: forward to the side by the quarter it is in
			float a = MathF.Abs( angle ), side = Gait == Gait.RunAndGun ? MathF.Min( a / 60, 1 ) : a <= 90 ? a / 90 : (180 - a) / 90;
			ways[angle > 0 ? 2 : 3] = side;
			ways[a <= 90 || Gait == Gait.RunAndGun && a < 120 ? 0 : 1] = 1 - side;
			if ( names.Length == 1 ) { ways.Clear(); ways[0] = 1; }

			for ( int i = 0; i < names.Length; i++ )
			{
				var track = _tracks.Find( t => t.Way == i && IsNow( t ) );
				if ( track is null && ways[i] > 0.01f && Clip( names[i] ) is { } clip ) _tracks.Add( track = new Track { Clip = clip, Way = i, Gait = Gait, Loops = true } );
				if ( track is not null ) (track.Goal, track.Blend) = (ways[i], 0.2f);
			}
		}

		// feet keep to the ground: the steps go as fast as he is really moving
		float length = 0, pace = 0, total = 0;
		foreach ( var t in _tracks )
			if ( t.Way >= 0 && IsNow( t ) ) { length += t.Clip.Length * t.Goal; pace += t.Clip.Speed * t.Goal; total += t.Goal; }
		if ( total > 0 && length > 0 )
		{
			float rate = pace > 1 && Gait != Gait.Own ? Math.Clamp( _velocity.Length / pace, 0.5f, 1.6f ) : 1;
			float was = _gaitPhase;
			_gaitPhase += dt * rate / (length / total);
			Steps( was, _gaitPhase );
			_gaitPhase %= 1;
		}

		for ( int i = _tracks.Count - 1; i >= 0; i-- )
		{
			var t = _tracks[i];
			if ( t.Way >= 0 ) { if ( !IsNow( t ) ) t.Goal = 0; t.Time = _gaitPhase * t.Clip.Length; }
			else
			{
				t.Goal = t == _action && Gait == Gait.None ? 1 : 0;
				AdvanceAction( t, dt );
			}
			float step = dt / MathF.Max( t.Goal > 0 ? t.Blend : _action is not null && Gait == Gait.None ? _action.Blend : 0.2f, 0.001f );
			t.Weight = t.Weight.Approach( t.Goal, step );
			if ( t.Weight <= 0 && t.Goal <= 0 && t != _action ) _tracks.RemoveAt( i );
		}
		// the first thing he does needs nothing to blend from
		if ( _tracks.Count > 0 && _tracks.Sum( t => t.Weight ) < 0.02f ) foreach ( var t in _tracks ) t.Weight = t.Goal;

		_shownPitch = _shownPitch.LerpTo( AimPitch, MathF.Min( 1, dt * 15 ) );
		_shownYaw = _shownYaw.LerpTo( AimYaw, MathF.Min( 1, dt * 15 ) );
		for ( int i = 0; i < _aimWeights.Length; i++ ) _aimWeights[i] = _aimWeights[i].Approach( i == (int)Aim && Aim != AimSet.None ? 1 : 0, dt / 0.25f );

		if ( _kickSeen != KickNumber )
		{
			_kickSeen = KickNumber;
			if ( Clip( Kick ) is { } kick ) (_kick, _kickTime, _kickWeight) = (kick, 0, 1);
		}
		_kickTime += dt * KickRate;
		if ( _kick is not null )
		{
			if ( KickLoops && Kick is not null ) _kickTime %= _kick.Length;
			else if ( _kickTime >= _kick.Length || Kick is null ) _kickWeight -= dt / 0.1f;
			if ( _kickWeight <= 0 ) _kick = null;
		}

		_breathWeight = _breathWeight.Approach( Breathes ? 1 : 0, dt / 0.3f );
		_breathTime += dt;
		if ( _breath is null || _breathTime >= _breath.Length )
		{
			bool low = Aim is AimSet.Crouch or AimSet.CoverCrouch;
			_breath = Clip( (low ? "exposed_crouch_idle_alert_v" : "exposed_idle_alert_v") + Game.Random.Int( 1, 3 ) );
			_breathTime = 0;
		}
	}

	void AdvanceAction( Track t, float dt )
	{
		float was = t.Time, now = was + dt * t.Rate, length = t.Clip.Length;
		bool ours = t == _action;
		if ( t.Loops && now >= length )
		{
			if ( ours ) { Carry( t.Clip, was, length ); Notes( t.Clip, was, length + 1 ); }
			now %= length;
			was = 0;
			if ( ours ) Notes( t.Clip, -1, 0 );
		}
		now = MathF.Min( now, length );
		t.Time = now;
		if ( !ours || now <= was ) return;
		Carry( t.Clip, was, now );
		// what is marked at the very start is met on the first step of it
		Notes( t.Clip, t.Begun ? was : -1, now >= length ? length + 1 : now );
		t.Begun = true;
	}

	void Carry( RigClip clip, float from, float to )
	{
		if ( clip.Data.Motion is null ) return;
		var (start, startYaw) = clip.Motion( from );
		var (end, endYaw) = clip.Motion( to );
		// the animation's path is laid out from where it began
		_moved += Rotation.FromYaw( _turned - startYaw ) * (end - start);
		_turned += MathX.DeltaDegrees( startYaw, endYaw );
	}

	void Notes( RigClip clip, float from, float to )
	{
		foreach ( var (name, at) in clip.Data.Notifies )
		{
			float time = at * clip.Length;
			if ( time <= from || time > to ) continue;
			if ( Networking.IsHost ) Noted?.Invoke( name );
			Hear( name );
		}
		if ( to > clip.Length && Networking.IsHost ) Noted?.Invoke( "end" );
	}

	/// <summary>The footsteps of moving about: each animation has its own notes for them, and the one that moves him most is heard.</summary>
	void Steps( float from, float to )
	{
		Track most = null;
		foreach ( var t in _tracks )
			if ( t.Way >= 0 && IsNow( t ) && (most is null || t.Goal > most.Goal) ) most = t;
		if ( most is null ) return;
		foreach ( var (name, at) in most.Clip.Data.Notifies )
			if ( at > from && at <= to || at + 1 > from && at + 1 <= to ) Hear( name );
	}

	// ---- the pose ------------------------------------------------------------------------------------

	static (string Down, string Left, string Right, string Up) AimAnims( AimSet set ) => set switch
	{
		AimSet.Stand => ("exposed_aim_2", "exposed_aim_4", "exposed_aim_6", "exposed_aim_8"),
		AimSet.Crouch => ("exposed_crouch_aim_2", "exposed_crouch_aim_4", "exposed_crouch_aim_6", "exposed_crouch_aim_8"),
		AimSet.CoverCrouch => ("covercrouch_aim2_add", "covercrouch_aim4_add", "covercrouch_aim6_add", "covercrouch_aim8_add"),
		AimSet.LeanLeft => ("CornerStndL_lean_aim_2", "CornerStndL_lean_aim_4", "CornerStndL_lean_aim_6", "CornerStndL_lean_aim_8"),
		AimSet.LeanRight => ("CornerStndR_lean_aim_2", "CornerStndR_lean_aim_4", "CornerStndR_lean_aim_6", "CornerStndR_lean_aim_8"),
		AimSet.Pistol => ("pistol_stand_aim_2_add", "pistol_stand_aim_4_add", "pistol_stand_aim_6_add", "pistol_stand_aim_8_add"),
		AimSet.Run => ("walk_aim_2", "walk_aim_4", "walk_aim_6", "walk_aim_8"),
		AimSet.Back => (null, "dying_back_aim_4", "dying_back_aim_6", null),
		_ => default,
	};

	void Evaluate()
	{
		_pose.Clear();
		foreach ( var t in _tracks ) _pose.Blend( t.Clip, t.Time, t.Weight );
		_pose.Settle();

		float up = Math.Clamp( -_shownPitch / 45, -1.3f, 1.3f ), left = Math.Clamp( _shownYaw / 45, -1.3f, 1.3f );
		for ( int i = 1; i < _aimWeights.Length; i++ )
		{
			if ( _aimWeights[i] <= 0 ) continue;
			var (down, toLeft, toRight, toUp) = AimAnims( (AimSet)i );
			float share = Smooth( _aimWeights[i] );
			_pose.Add( Clip( up > 0 ? toUp : down ), 0, MathF.Abs( up ) * share );
			_pose.Add( Clip( left > 0 ? toLeft : toRight ), 0, MathF.Abs( left ) * share );
		}
		if ( _breathWeight > 0 ) _pose.Add( _breath, _breathTime, _breathWeight );
		if ( _kick is not null ) _pose.Add( _kick, _kickTime, MathF.Min( _kickWeight, 1 ) );
		if ( _risen < 1 && _lyingAt is not null && _lyingAt.Length == _pose.Positions.Length ) _pose.Toward( _lyingAt, _lyingTurn, 1 - Smooth( _risen ) );
		_pose.Finish();

		if ( Renderer.SceneModel is not { } model || !model.IsValid() ) return;
		int hat = HatGone ? _rig.Find( "j_helmet" ) : -1;
		int bones = Math.Min( _pose.Model.Length, Renderer.Model.BoneCount );
		for ( int i = 0; i < bones; i++ ) model.SetBoneOverride( i, i == hat ? _pose.Model[i].WithScale( 0.001f ) : _pose.Model[i] );
	}

	static float Smooth( float t ) => t * t * (3 - 2 * t);

	/// <summary>Where a bone is now, in the world.</summary>
	internal bool TryGetBone( string name, out Transform transform )
	{
		transform = WorldTransform;
		if ( Rig is null || _pose is null || _rig.Find( name ) is not (>= 0 and var bone) ) return false;
		transform = Renderer.WorldTransform.ToWorld( _pose.Model[bone] );
		return _pose.Model[bone].Rotation.w != 0 || _pose.Model[bone].Rotation.x != 0 || _pose.Model[bone].Rotation.y != 0 || _pose.Model[bone].Rotation.z != 0;
	}

	// ---- what he holds -------------------------------------------------------------------------------

	GameObject _inHand;
	bool _gunClipGone;

	/// <summary>Puts a model in his left hand, such as a magazine or a grenade, until it is gone.</summary>
	void Hold( string model )
	{
		DropHeld();
		if ( string.IsNullOrEmpty( model ) || ContentMount is not { } mount ) return;
		var loaded = Model.Load( mount.ResourcePath( mount.ModelPath( model ), ".vmdl" ) );
		if ( !loaded.IsValid() || loaded.IsError ) return;
		_inHand = new GameObject( GameObject, true, "in hand" );
		_inHand.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_inHand.AddComponent<SkinnedModelRenderer>().Model = loaded;
	}

	void DropHeld() { _inHand?.Destroy(); _inHand = null; }

	protected override void OnDisabled() => DropHeld();

	/// <summary>The gun goes where the right hand has it, as the game hangs it from a bone there.</summary>
	void PlaceHeld()
	{
		if ( _inHand.IsValid() && TryGetBone( "tag_inhand", out var hand ) ) _inHand.WorldTransform = hand;
		if ( GetComponent<BaseCombatNpc>() is not { Weapon: IWWeapon weapon } || !weapon.IsValid() || !weapon.WorldModel.IsValid() ) return;
		if ( TryGetBone( "tag_weapon_right", out var grip ) ) weapon.WorldModel.WorldTransform = grip;
		weapon.HideClip( _gunClipGone );
	}

	// ---- what is heard -------------------------------------------------------------------------------

	/// <summary>What an animation's note does for anyone looking on: steps, falls, and a magazine changing hands.</summary>
	void Hear( string note )
	{
		note = note.ToLowerInvariant();
		// World at War names sounds outright
		if ( note.StartsWith( "sndnt#" ) ) { PlaySound( note["sndnt#".Length..], note.EndsWith( "_vocals" ) || note.Contains( "_vocals_" ) || note.EndsWith( "_vox" ) ); return; }
		if ( note.StartsWith( "dogstep_" ) ) { PlaySound( "dogstep_run_default" ); return; }
		if ( note.StartsWith( "footstep" ) ) { Footstep( note.Contains( "small" ) ); return; }
		if ( note.StartsWith( "bodyfall" ) ) { PlaySound( (note.Contains( "large" ) ? "bodyfall_" : "bodyfall_") + Ground() + (note.Contains( "small" ) ? "_small" : "_large") ); return; }
		// the game puts this before the name of every sound a dog makes but its steps
		if ( note.StartsWith( "sound_dog_" ) ) { PlaySound( "anml" + note["sound".Length..], true ); return; }
		if ( note.StartsWith( "sound_" ) ) { PlaySound( note["sound_".Length..] ); return; }
		var weapon = (GetComponent<BaseCombatNpc>()?.Weapon as IWWeapon)?.Info?.Data;
		switch ( note )
		{
			case "attach clip left" or "attach clip right": _gunClipGone = true; Hold( weapon?.ClipModel ?? ContentMount?.SoldierNumbers( weapon?.Name )?.ClipModel ); break;
			case "detach clip left" or "detach clip right": _gunClipGone = false; DropHeld(); break;
			case "drop clip": _gunClipGone = true; break;
			case "grenade_left" or "grenade_right": Hold( ContentMount?.GetWeaponData( "frag_grenade_mp" )?.HeldModel ); break;
			case "grenade_throw" or "grenade throw" or "end": _gunClipGone = false; DropHeld(); break;
		}
	}

	float _nextBark;

	/// <summary>A dog barks all the while it runs, with a moment between one bark and the next.</summary>
	void BarkAsItRuns()
	{
		if ( Gait != Gait.Dog ) { _nextBark = 0; return; }
		if ( _voice is { IsPlaying: true, Finished: false } ) { _nextBark = Time.Now + Game.Random.Float( 0.1f, 0.3f ); return; }
		if ( Time.Now < _nextBark ) return;
		_nextBark = Time.Now + 0.3f;
		PlaySound( OwnGait is null ? "anml_dog_bark" : "hellhound_stalk", true );
	}

	/// <summary>The game's name for what he stands on.</summary>
	string Ground()
	{
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition - Vector3.Up * 16 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		int type = tr.Hit ? IWSurface.Of( tr ) : 0;
		return type > 0 && type < Contents.SurfaceTypes.Length ? Contents.SurfaceTypes[type] : "concrete";
	}

	void Footstep( bool light )
	{
		string way = Gait is Gait.Sprint ? "sprint" : Gait is Gait.Walk or Gait.CqbWalk || light ? "walk" : "run";
		var ground = Ground();
		if ( !PlaySound( $"step_{way}_{ground}" ) ) PlaySound( $"step_run_{ground}" );
	}

	internal bool PlaySound( string alias, bool voice = false )
	{
		if ( Application.IsDedicatedServer || ContentMount?.PickSound( alias ) is not { } file || Sound.PlayFile( file, ContentMount.Level( alias ) ) is not { } handle ) return false;
		handle.Position = WorldPosition + Vector3.Up * (!voice ? 2 : Gait == Gait.Dog || alias.StartsWith( "anml_" ) ? 28 : 60);
		if ( !voice ) return true;
		handle.Parent = GameObject;
		handle.FollowParent = true;
		_voice?.Stop( 0.05f );
		_voice = handle;
		return true;
	}

	SoundHandle _voice;

	/// <summary>Says something, or cries out, on every machine.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Say( string alias ) => PlaySound( alias, true );

	protected override void OnDestroy() => DropHeld();
}
