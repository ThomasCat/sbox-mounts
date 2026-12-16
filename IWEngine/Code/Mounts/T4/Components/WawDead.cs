using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>What shows that someone is dead and up again: the glow of their eyes, and the fire or ash that trails from a hellhound.</summary>
[Title( "World at War Dead" ), Category( "Call of Duty" ), Hide]
public sealed class WawDead : Component
{
	/// <summary>Set once the glow is to go out.</summary>
	[Sync( SyncFlags.FromHost )] public bool Eyeless { get; set; }
	/// <summary>Whether this hound burns. Half of them do, and blow up as they die.</summary>
	[Sync( SyncFlags.FromHost )] public bool Burns { get; set; }

	IWNpcBody _body;
	WawOnBone _eyes, _trail;
	SoundHandle _breath;
	TimeSince _began = 0;

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Burns = Game.Random.Float() < 0.5f;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || _began < 0.2f ) return;
		if ( !_body.IsValid() ) _body = GetComponent<IWNpcBody>();
		if ( !_body.IsValid() || _body.Rig is null ) return;
		if ( Eyeless )
		{
			PutOut();
			Enabled = false;
			return;
		}
		bool hound = _body.Character?.Contains( "dog", StringComparison.OrdinalIgnoreCase ) == true;
		if ( !_eyes.IsValid() ) _eyes = WawOnBone.Play( _body, hound ? "maps/zombie/fx_zombie_dog_eyes" : "misc/fx_zombie_eye_single", "j_eyeball_le", 0 );
		if ( !hound ) return;
		if ( !_trail.IsValid() ) _trail = WawOnBone.Play( _body, Burns ? "maps/zombie/fx_zombie_dog_fire_trail" : "maps/zombie/fx_zombie_dog_ash_trail", "j_spinelower", 0 );
		if ( _breath is not { IsPlaying: true } && IWGameMount.Of( WawMount.Name ) is { } mount )
			_breath = mount.PlaySound( Burns ? "dog_trail_fire" : "dog_trail_fire_breath", WorldPosition );
		if ( _breath is not null ) _breath.Position = WorldPosition + Vector3.Up * 24;
	}

	void PutOut()
	{
		_eyes?.End();
		_trail?.End();
		_breath?.Stop( 0.2f );
	}

	protected override void OnDestroy() => PutOut();
}

/// <summary>Keeps an effect on a bone of someone's.</summary>
[Hide]
public sealed class WawOnBone : Component
{
	IWNpcBody _body;
	SkinnedModelRenderer _renderer;
	string _bone, _effect;
	float _time, _delay;
	bool _playing;
	IWFx.Instance _instance;
	TimeSince _began = 0;

	/// <summary>Plays an effect on a bone for a time, or with none until it is ended.</summary>
	internal static WawOnBone Play( IWNpcBody body, string effect, string bone, float time, float delay = 0 )
	{
		if ( Application.IsDedicatedServer || !body.IsValid() ) return null;
		var go = body.Scene.CreateObject( true );
		go.Name = effect;
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var on = go.AddComponent<WawOnBone>();
		(on._body, on._renderer, on._bone, on._effect, on._time, on._delay) = (body, body.Renderer, bone, effect, time, delay);
		return on;
	}

	internal void End()
	{
		_instance?.Stop();
		if ( this.IsValid() ) GameObject.Destroy();
	}

	// once someone has fallen his bones are where his body lies, and no longer where his animation has them
	bool Place()
	{
		if ( !(_body.IsValid() && _body.Enabled ? _body.TryGetBone( _bone, out var at ) : _renderer.TryGetBoneTransform( _bone, out at )) ) return false;
		WorldTransform = at.WithScale( 1 );
		return true;
	}

	protected override void OnUpdate()
	{
		if ( !_renderer.IsValid() || _time > 0 && _began > _time + _delay ) { End(); return; }
		// an effect that leaves a trail would draw one from wherever this was before it had a place
		if ( !Place() || _playing || _began < _delay ) return;
		_playing = true;
		_instance = IWFx.Play( Scene, IWGameMount.Of( WawMount.Name ), _effect, WorldTransform, GameObject );
	}

	protected override void OnDestroy() => _instance?.Stop();
}

/// <summary>A limb that has come off, trailing blood.</summary>
[Hide]
public sealed class WawLimb : Component
{
	internal static void Throw( Scene scene, string model, Transform at, Vector3 velocity )
	{
		if ( Application.IsDedicatedServer || model is null || IWGameMount.Of( WawMount.Name ) is not { } mount || mount.LoadModel( model ) is not { } loaded ) return;
		at = at.WithScale( 1 );
		var go = scene.CreateObject( true );
		go.Name = "limb";
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "debris" );
		go.WorldTransform = at;
		go.AddComponent<WawLimb>();
		go.AddComponent<ModelRenderer>().Model = loaded;
		var box = go.AddComponent<BoxCollider>();
		(box.Center, box.Scale) = (loaded.Bounds.Center, loaded.Bounds.Size * 0.7f);
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = velocity;
		body.AngularVelocity = Vector3.Random * 10;
		IWFx.Play( scene, mount, "weapon/bullet/fx_flesh_gib_fatal_01", at );
		IWFx.Play( scene, mount, "trail/fx_trail_blood_streak", at, go );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 12;
	}
}
