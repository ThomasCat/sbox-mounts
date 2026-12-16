using Sandbox.Rendering;

namespace IWEngine.IW4;

/// <summary>Something that whoever called it in looks through and steers.</summary>
interface IRidden
{
	/// <summary>Whether it is still there and theirs to look through.</summary>
	bool Riding { get; }
	/// <summary>The vision file it is seen through.</summary>
	string Vision { get; }
	/// <summary>Takes in how far the view has been turned this frame, and the buttons.</summary>
	void Steer( Angles look );
	/// <summary>Where it is looked from, and how wide, across a screen four by three.</summary>
	void Place( ref Vector3 position, ref Rotation rotation, ref float fov );
	void Draw( HudPainter hud, Vector2 screen, float unit );
	/// <summary>How long its picture takes to come up from black.</summary>
	float ComesUp { get; }
	/// <summary>Whether there is only static for a moment once the picture is lost.</summary>
	bool EndsInStatic => false;
}

/// <summary>A screen drawn beneath all of what s&box's own games show, such as who has killed whom.</summary>
sealed class Mw2UnderHud
{
	CommandList _list;
	CameraComponent _camera;

	/// <summary>Starts this frame's picture.</summary>
	internal HudPainter Begin( CameraComponent camera )
	{
		if ( _camera != camera )
		{
			End();
			_list = new CommandList( "MW2 screen" );
			_camera = camera;
			camera.AddCommandList( _list, Stage.EarlyUI );
		}
		_list.Reset();
		return new HudPainter( _list );
	}

	internal void End()
	{
		if ( _camera.IsValid() ) _camera.RemoveCommandList( _list, Stage.EarlyUI );
		(_list, _camera) = (null, null);
	}
}

/// <summary>
/// The view of the player at this machine from what they have called in: the missile's, the gunship's or the helicopter's.
/// The player stands where they are meanwhile, and putting the tablet away ends it.
/// </summary>
[Title( "MW2 Remote View" ), Category( "Post Processing" ), Hide]
public sealed class Mw2RideView : BasePostProcess<Mw2RideView>, ICameraModifier, PlayerController.IEvents
{
	/// <summary>How long there is only static once the picture is lost.</summary>
	const float StaticTime = 0.5f;

	/// <summary>The game's vision files for what is flown from afar: with warm things white, and with them black.</summary>
	internal const string WhiteHot = "thermal_mp", BlackHot = "missilecam";

	readonly Mw2UnderHud _screen = new();
	static Mw2RideView _local;
	internal static Mw2RideView Local => _local.IsValid() ? _local : null;
	internal static bool Shows( CameraComponent camera ) => Local is not null && camera.IsValid() && camera == camera.Scene.Camera;

	PlayerController _player;
	IRidden _ridden;
	// the vision it is seen through now, on its way from one of the game's to another
	VisionSettings _vision, _visionFrom, _visionTo;
	string _visionName;
	TimeSince _visionSince;
	float _visionOver;
	static Material _shader;
	TimeSince? _lost;
	(Vector3 Position, Rotation Rotation, float Fov) _last;

	internal static void Begin( PlayerController player, IRidden ridden )
	{
		Local?.GameObject.Destroy();
		var go = new GameObject( player.GameObject, true, "MW2 remote view" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 102;
		_local = go.AddComponent<Mw2RideView>();
		_local._player = player;
		_local._ridden = ridden;
	}

	bool Live => _lost is null && _ridden is { Riding: true };

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() ) { GameObject.Destroy(); return; }
		if ( _lost is null && !Live ) _lost = 0;
		if ( _lost is { } lost && (lost > StaticTime || _ridden is not { EndsInStatic: true }) ) { GameObject.Destroy(); return; }
		TurnVision();
		if ( !Scene.Camera.IsValid() ) return;

		var screen = Scene.Camera.ScreenRect.Size;
		var hud = _screen.Begin( Scene.Camera );
		float unit = screen.y / 480f;
		if ( Live ) _ridden.Draw( hud, screen, unit );
		if ( _lost is null ) return;
		hud.DrawRect( new Rect( 0, 0, screen.x, screen.y ), Color.White );
		if ( Mw2Mount.Current?.MaterialImage( "ac130_overlay_grain" ) is not { } grain ) return;
		float size = 256 * unit;
		for ( float y = Game.Random.Float( -size, 0 ); y < screen.y; y += size )
			for ( float x = Game.Random.Float( -size, 0 ); x < screen.x; x += size )
				hud.DrawTexture( grain, new Rect( x, y, size, size ) );
	}

	/// <summary>Goes from one vision to the next over the time the game's scripts give it, out of black at first.</summary>
	void TurnVision()
	{
		if ( Live && _visionName != _ridden.Vision )
		{
			VisionSettings Read( string name ) => VisionSettings.Read( Mw2Mount.Current?.ReadVision( name ) );
			_visionOver = _visionName is null ? _ridden.ComesUp : _ridden.Vision == BlackHot ? 0.62f : 0.51f;
			_visionFrom = _vision ?? Read( "black_bw" );
			_visionName = _ridden.Vision;
			_visionTo = Read( _visionName );
			_visionSince = 0;
		}
		if ( _visionTo is not null ) _vision = VisionSettings.Between( _visionFrom, _visionTo, Math.Clamp( _visionSince / _visionOver, 0, 1 ) );
	}

	protected override void OnDestroy()
	{
		if ( _local == this ) _local = null;
		_screen.End();
		base.OnDestroy();
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles input )
	{
		if ( Live ) _ridden.Steer( input );
		input = default;
	}

	// after the player's own view and the hands, and before what shakes it
	int ICameraModifier.CameraOrder => 250;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( camera != camera.Scene.Camera ) return;
		if ( Live )
		{
			var (position, rotation, fov) = (view.Position, view.Rotation, 65f);
			_ridden.Place( ref position, ref rotation, ref fov );
			_last = (position, rotation, fov);
		}
		if ( _last.Fov <= 0 ) return;
		(view.Position, view.Rotation) = (_last.Position, _last.Rotation);
		view.FieldOfView = StreakWorld.UprightFov( _last.Fov );
		view.ZFar = MathF.Max( view.ZFar, 60000 );
		camera.FovAxis = CameraComponent.Axis.Vertical;
		// the hands stay behind, and the player can be seen where they stand
		camera.RenderExcludeTags.Add( "firstperson" );
		camera.RenderExcludeTags.Remove( "viewer" );
	}

	public override void Render()
	{
		if ( !Shows( Camera ) || _ridden is null ) return;
		_shader ??= Material.FromShader( "shaders/iw/film.shader" );
		if ( _shader is null || _vision is not { } vision ) return;
		Attributes.Set( "Desaturation", vision.Desaturation );
		Attributes.Set( "DesaturationDark", vision.DesaturationDark );
		Attributes.Set( "Contrast", vision.Contrast );
		Attributes.Set( "Brightness", vision.Brightness );
		Attributes.Set( "DarkTint", vision.DarkTint );
		Attributes.Set( "MediumTint", vision.MediumTint );
		Attributes.Set( "LightTint", vision.LightTint );
		Attributes.Set( "Film", vision.Film ? 1f : 0f );
		Attributes.Set( "GlowTrue", 1f );
		Attributes.Set( "GlowCutoff", vision.GlowCutoff );
		Attributes.Set( "GlowIntensity", vision.GlowIntensity );
		Attributes.Set( "GlowDesaturation", vision.GlowDesaturation );
		Attributes.Set( "GlowRadius", vision.GlowRadius );
		Blit( BlitMode.WithBackbuffer( _shader, Stage.BeforePostProcess, 9001, mip: vision.GlowIntensity > 0 ), "MW2 Remote View" );
	}

	// ---- what the views have in common -------------------------------------------------------

	/// <summary>A material's picture about a point of the screen.</summary>
	internal static bool DrawMiddle( HudPainter hud, string material, Vector2 at, float width, float height )
	{
		if ( Mw2Mount.Current?.MaterialImage( material ) is not { } picture ) return false;
		hud.DrawTexture( picture, new Rect( at.x - width / 2, at.y - height / 2, width, height ) );
		return true;
	}

	/// <summary>
	/// The game's own red square about everyone there is to fire at, and its green cross on the player themself. It makes each
	/// as wide as a piece of 60 units of them is tall, and a bit, but never less than 30 of its 480 lines, and adds the
	/// picture to what is behind it.
	/// </summary>
	internal static void DrawTargets( HudPainter hud, Scene scene, GameObject caller, Vector2 screen, float unit )
	{
		if ( !scene.Camera.IsValid() ) return;
		hud.SetBlendMode( BlendMode.Lighten );
		if ( caller.IsValid() ) Mark( hud, caller, "hud_fofbox_self" );
		foreach ( var enemy in StreakWorld.Enemies( scene, caller ) ) Mark( hud, enemy, "hud_fofbox_hostile" );
		hud.SetBlendMode( BlendMode.Normal );

		void Mark( HudPainter hud, GameObject who, string material )
		{
			var foot = scene.Camera.PointToScreenPixels( who.WorldPosition, out bool behind );
			var head = scene.Camera.PointToScreenPixels( who.WorldPosition + Vector3.Up * 60, out bool above );
			if ( behind || above ) return;
			float size = Math.Clamp( foot.Distance( head ) * 1.3f, 30 * unit, 640 * unit );
			var at = (foot + head) / 2;
			if ( at.x < -size || at.y < -size || at.x > screen.x + size || at.y > screen.y + size ) return;
			DrawMiddle( hud, material, at, size, size );
		}
	}

	/// <summary>How far from the sides of the screen the game keeps its words, of its 480 lines.</summary>
	internal const float Edge = 14;

	/// <summary>What the buttons do, to the right of the middle and below it, where the game has that.</summary>
	internal static void DrawKeys( HudPainter hud, Vector2 screen, float unit, params string[] keys )
	{
		for ( int i = 0; i < keys.Length; i++ )
			Mw2Text.Draw( hud, keys[i], screen / 2 + new Vector2( 180, 105 + i * 25 ) * unit, 0.375f * Mw2Text.MenuScale * unit, Color.White );
	}

	static byte[] _strip;
	static Texture _stripShown;
	static int _stripAt = -1, _stripWide, _stripTall;

	/// <summary>The gunner's strip of headings: the part of it about the way looked, in degrees round from north.</summary>
	internal static void DrawHeading( HudPainter hud, Rect at, float heading )
	{
		if ( _strip is null )
		{
			const string file = "images/viper_heading_mp.iwi";
			if ( Mw2Mount.Current is not { } mount || !mount.FileExists( file ) || mount.ReadImageFile( file ) is not { } image ) return;
			(_strip, _stripWide, _stripTall) = (image.ToRgba(), image.Width, image.Height);
		}
		// the picture goes round twice, and once round is shown
		int round = _stripWide / 2;
		int start = (int)MathF.Round( (heading / 360 - 0.5f) * round ) % round;
		if ( start < 0 ) start += round;
		if ( start != _stripAt || _stripShown is null )
		{
			var part = new byte[round * _stripTall * 4];
			for ( int y = 0; y < _stripTall; y++ ) Buffer.BlockCopy( _strip, (y * _stripWide + start) * 4, part, y * round * 4, round * 4 );
			if ( _stripShown is null ) _stripShown = Texture.Create( round, _stripTall ).WithDynamicUsage().WithData( part ).Finish();
			else _stripShown.Update( part );
			_stripAt = start;
		}
		hud.DrawTexture( _stripShown, at );
	}

	/// <summary>Lets go of what was read from the game, which goes with the mount.</summary>
	internal static void Forget() => (_strip, _stripShown, _stripAt) = (null, null, -1);
}
