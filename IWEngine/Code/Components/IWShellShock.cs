using IWEngine.Formats;
using Sandbox.Audio;
using Sandbox.Rendering;

namespace IWEngine;

enum ShockKind { Blast, Stun, Flash }

/// <summary>
/// The game's shell shock, for the player at this machine: blinded by a flashbang, stunned by a stun grenade, or shaken by
/// a blast. It is the screen, the view, the ears, and for the last two how fast they walk and look about.
/// </summary>
[Title( "Call of Duty Shell Shock" ), Category( "Post Processing" ), Hide]
[Alias( "IW3.Cod4ShellShock", "Cod4ShellShock" )]
public sealed class IWShellShock : BasePostProcess<IWShellShock>, ICameraModifier, PlayerController.IEvents
{
	/// <summary>One of the game's .shock files. Times in seconds.</summary>
	/// <param name="White">How long before its end the white begins to go.</param>
	/// <param name="Picture">The same of the picture of what was seen as it began.</param>
	/// <param name="Kick">How far the view wanders.</param>
	/// <param name="KickFade">How long before its end the view begins to steady.</param>
	/// <param name="Others">How loud everything else is.</param>
	/// <param name="RingPast">How long the ringing goes on after the rest is over.</param>
	/// <param name="Slow">Whether walking is slowed.</param>
	/// <param name="SlowLook">Whether looking about is.</param>
	sealed record Shock( float White, float Picture, float Kick, float KickFade, float Others, float RingPast, bool Slow, bool SlowLook );

	static readonly Dictionary<ShockKind, Shock> Shocks = new()
	{
		[ShockKind.Blast] = new( 0, 0, 0.05f, 3, 1, 0, true, false ),
		[ShockKind.Stun] = new( 7.5f, 15, 0.1f, 3, 0.5f, -1.5f, true, true ),
		[ShockKind.Flash] = new( 3.5f, 1, 0.05f, 3, 0.05f, 2, false, false ),
	};

	const float RingFade = 2, BlurTime = 0.4f, BlurFade = 1, KickPeriod = 0.75f;
	const float WalkScale = 0.4f, LookScale = 0.1f, LookFade = 2;

	/// <summary>The fastest a stunned player can look about, in degrees a second.</summary>
	float _lookFastest;

	static IWShellShock _local;

	PlayerController _player;
	ShockKind _kind;
	Shock _shock;
	TimeUntil _over = 0;
	bool _save;
	SoundHandle _ring;
	float _ringVolume;

	/// <summary>A setting scaled down for a while, so that it can be given back as it was, or as it has been set since.</summary>
	struct Borrowed
	{
		float _own, _mine;
		bool _have;

		public float Scale( float current, float scale )
		{
			if ( !_have || current != _mine ) _own = current;
			_have = true;
			return _mine = _own * scale;
		}

		public float GiveBack( float current )
		{
			bool mine = _have && current == _mine;
			_have = false;
			return mine ? _own : current;
		}
	}

	Borrowed _walk, _run, _duck, _volume;
	Mixer _others;

	/// <summary>Shell shocks the player. A blast does not cut short what a grenade made for it does.</summary>
	internal static void Begin( PlayerController player, IWGameMount mount, ShockKind kind, float time )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || time <= 0 ) return;
		var shock = _local;
		if ( !shock.IsValid() || shock._player != player )
		{
			if ( shock.IsValid() ) shock.GameObject.Destroy();
			var go = new GameObject( player.GameObject, true, "Call of Duty shell shock" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var volume = go.AddComponent<PostProcessVolume>();
			volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
			volume.Priority = 101;
			_local = shock = go.AddComponent<IWShellShock>();
			shock._player = player;
		}
		else if ( shock._over > 0 && shock._kind > kind && (kind == ShockKind.Blast || shock._over > time) ) return;

		shock._kind = kind;
		shock._shock = Shocks[kind];
		// the games after the first let go of the view sooner after a blast, and do not hold a stunned player as tightly
		bool later = mount?.Engine >= 4;
		if ( later && kind == ShockKind.Blast ) shock._shock = shock._shock with { KickFade = 1.5f };
		shock._lookFastest = later ? 75 : 35;
		shock._over = time;
		shock._save = true;
		if ( kind == ShockKind.Blast || shock._ring is not null || mount is null ) return;
		shock._ring = mount.PlayAlias( mount.PickAlias( "flashbang_tinnitus_loop", mount.StunSoundLevel ), 1 );
		if ( shock._ring is null ) return;
		shock._ring.SpacialBlend = 0;
		// out of reach of what turns everything else down
		shock._ring.TargetMixer = Mixer.Master;
		shock._ringVolume = shock._ring.Volume;
	}

	protected override void OnUpdate()
	{
		if ( _shock is null ) return;
		float left = _over;
		if ( _shock.Slow && left > 0 && _player.IsValid() )
		{
			_player.WalkSpeed = _walk.Scale( _player.WalkSpeed, WalkScale );
			_player.RunSpeed = _run.Scale( _player.RunSpeed, WalkScale );
			_player.DuckedSpeed = _duck.Scale( _player.DuckedSpeed, WalkScale );
		}
		else FreeFeet();

		// the ringing goes as everything else comes back
		float ring = _ring is null ? 0 : Math.Clamp( (left + _shock.RingPast) / RingFade + 1, 0, 1 );
		if ( _ring is not null )
		{
			_ring.Volume = _ringVolume * ring;
			if ( ring <= 0 )
			{
				_ring.Stop( 0 );
				_ring = null;
			}
		}
		_others ??= Mixer.FindMixerByName( "Game" );
		if ( _others is not null && ring > 0 ) _others.Volume = _volume.Scale( _others.Volume, MathX.Lerp( 1, _shock.Others, ring ) );
		else FreeEars();

		if ( left <= 0 && ring <= 0 ) GameObject.Destroy();
	}

	void FreeFeet()
	{
		if ( !_player.IsValid() ) return;
		_player.WalkSpeed = _walk.GiveBack( _player.WalkSpeed );
		_player.RunSpeed = _run.GiveBack( _player.RunSpeed );
		_player.DuckedSpeed = _duck.GiveBack( _player.DuckedSpeed );
	}

	void FreeEars()
	{
		if ( _others is not null ) _others.Volume = _volume.GiveBack( _others.Volume );
	}

	protected override void OnDestroy()
	{
		FreeFeet();
		FreeEars();
		_ring?.Stop( 0 );
		_ring = null;
		foreach ( var texture in _saved ) texture?.Dispose();
		if ( _local == this ) _local = null;
		base.OnDestroy();
	}

	/// <summary>A stun grenade holds the view back: a tenth of the speed and no faster than so much, let go over its last two seconds.</summary>
	void PlayerController.IEvents.OnEyeAngles( ref Angles input )
	{
		if ( _shock is not { SlowLook: true } || _over <= 0 ) return;
		float held = Math.Clamp( _over / LookFade, 0.01f, 1 );
		float scale = MathX.Lerp( 1, LookScale, held ), most = _lookFastest / held * Time.Delta;
		input.pitch = Math.Clamp( input.pitch * scale, -most, most );
		input.yaw = Math.Clamp( input.yaw * scale, -most, most );
	}

	int ICameraModifier.CameraOrder => 301;

	static readonly float[] Noise = Enumerable.Range( 0, 128 ).Select( _ => Random.Shared.NextSingle() * 2 - 1 ).ToArray();

	/// <summary>A value that wanders between random ones, one each step, along a smooth curve through them.</summary>
	static float Wander( float at )
	{
		int i = (int)MathF.Floor( at );
		float t = at - i;
		float N( int k ) => Noise[(i + k) & 127];
		float a = N( 0 ), b = N( 1 ), c = N( 2 ), d = N( 3 );
		return b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( _shock is null || _over <= 0 || camera != camera.Scene.Camera ) return;
		float share = MathF.Min( _over / _shock.KickFade, 1 );
		float radius = share * share * (3 - 2 * share) * _shock.Kick, at = Time.Now / KickPeriod;
		var look = view.Rotation;
		view.Rotation = Rotation.LookAt( look.Forward + look.Left * Wander( at ) * radius + look.Up * Wander( at + 64 ) * radius, look.Up );
	}

	// ---- the screen --------------------------------------------------------------------------

	static Material _shader;
	// what is kept of earlier frames: the one it began on, or in turn the last two shown
	readonly Texture[] _saved = new Texture[2];
	readonly CommandList _list = new();
	readonly RenderAttributes _keep = new(), _show = new();
	int _turn;
	float _lastDraw;

	static float Ease( float left, float over ) => 0.5f * (MathF.Sin( MathF.PI * (Math.Clamp( left / over, 0, 1 ) - 0.5f) ) + 1);

	public override void Render()
	{
		// only what the player sees with their own eyes
		if ( _shock is null || !Camera.IsValid() || Camera != Camera.Scene.Camera ) return;
		float left = _over;
		if ( left <= 0 ) return;
		_shader ??= Material.FromShader( "shaders/iw/shock.shader" );
		if ( _shader is null ) return;

		var size = Camera.ScreenRect.Size;
		int width = Math.Max( 1, (int)size.x ), height = Math.Max( 1, (int)size.y );
		for ( int i = 0; i < 2; i++ )
		{
			if ( _saved[i] is { } old && old.Width == width && old.Height == height ) continue;
			_saved[i]?.Dispose();
			_saved[i] = Texture.CreateRenderTarget().WithSize( width, height ).WithFormat( ImageFormat.RGBA16161616F ).Create( "cod4 shock" );
			_save = true;
		}

		_list.Reset();
		_list.DebugName = "Call of Duty Shell Shock";
		_list.Attributes.GrabFrameTexture( "ColorBuffer" );
		void Draw( RenderAttributes with, float frame, float kept, float white, Texture from )
		{
			with.Set( "Frame", frame );
			with.Set( "Kept", kept );
			with.Set( "White", white );
			with.Set( "KeptBuffer", from );
			_list.Blit( _shader, with );
		}

		if ( _kind == ShockKind.Blast )
		{
			// each frame takes on some of the one shown before it
			float dt = Math.Clamp( Time.Now - _lastDraw, 0, 0.1f );
			_lastDraw = Time.Now;
			float fade = BlurTime * Math.Clamp( left / BlurFade, 0.001f, 1 );
			float weight = _save ? 0 : MathF.Min( MathF.Pow( 0.01f, dt / fade ), 0.99f );
			var last = _saved[_turn];
			_turn = 1 - _turn;
			_list.SetRenderTarget( RenderTarget.From( _saved[_turn] ) );
			Draw( _keep, 1 - weight, weight, 0, last );
			_list.ClearRenderTarget();
			Draw( _show, 1 - weight, weight, 0, last );
		}
		else
		{
			if ( _save )
			{
				_list.SetRenderTarget( RenderTarget.From( _saved[0] ) );
				Draw( _keep, 1, 0, 0, _saved[1] );
				_list.ClearRenderTarget();
			}
			Draw( _show, 1, Ease( left, _shock.Picture ), Ease( left, _shock.White ), _saved[0] );
		}
		_save = false;
		InsertCommandList( _list, Stage.BeforePostProcess, 9002, "Call of Duty Shell Shock" );
	}
}
