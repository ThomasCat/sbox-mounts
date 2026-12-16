using Sandbox.Rendering;

namespace IWEngine.IW4;

/// <summary>
/// The tablet's map, on which the place an airstrike comes down is picked, and for some of them the way it comes in. The
/// mouse moves the mark, or turns it while the second trigger is held, and the first trigger picks. Use, or taking out
/// another weapon, puts it away.
/// </summary>
[Hide]
public sealed class Mw2TargetMap : Component, PlayerController.IEvents
{
	/// <summary>How far across the map the mark moves for each degree the view would have turned.</summary>
	const float MarkSpeed = 0.011f;

	static Mw2TargetMap _local;
	internal static Mw2TargetMap Local => _local.IsValid() ? _local : null;

	PlayerController _player;
	StreakInfo _streak;
	Action<Vector3, float> _picked;
	Overhead _map;
	Vector2 _at, _way = new( 0, -1 );
	bool Turning => _streak.Turns && Input.Down( "attack2" );
	TimeSince _opened;

	internal static void Open( PlayerController player, StreakInfo streak, Action<Vector3, float> picked )
	{
		Close();
		var go = new GameObject( player.GameObject, true, "MW2 target map" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var map = _local = go.AddComponent<Mw2TargetMap>();
		(map._player, map._streak, map._picked) = (player, streak, picked);
		map._map = Overhead.Take( player.Scene, player.WorldPosition );
		map._at = Inside( map._map.ToMap( player.WorldPosition ) );
		map._opened = 0;
	}

	internal static void Close() => Local?.GameObject.Destroy();

	static Vector2 Inside( Vector2 at ) => new( Math.Clamp( at.x, 0, 1 ), Math.Clamp( at.y, 0, 1 ) );

	void PlayerController.IEvents.OnEyeAngles( ref Angles input )
	{
		var moved = new Vector2( -input.yaw, input.pitch ) * MarkSpeed;
		input = default;
		if ( _map is null ) return;
		if ( !Turning )
		{
			_at = Inside( _at + new Vector2( moved.x * _map.Height / _map.Width, moved.y ) );
			return;
		}
		var way = _way + moved * 6;
		if ( way.Length > 0.05f ) _way = way.Normal;
	}

	readonly Mw2UnderHud _screen = new();

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || _map is null ) { GameObject.Destroy(); return; }
		Draw();
		// the press that opened it is not one that picks
		if ( _opened < 0.15f ) return;
		if ( Input.Pressed( "use" ) ) GameObject.Destroy();
		else if ( Input.Pressed( "attack1" ) )
		{
			var place = _map.ToWorld( _at ).WithZ( _player.WorldPosition.z );
			GameObject.Destroy();
			_picked( place, _streak.Turns ? _map.YawOf( _way ) : Game.Random.Float( 0, 360 ) );
		}
	}

	void Draw()
	{
		if ( !Scene.Camera.IsValid() || IWGameMount.Of( _streak.Game ) is not { } mount ) return;
		var screen = Scene.Camera.ScreenRect.Size;
		var hud = _screen.Begin( Scene.Camera );
		float unit = screen.y / 480f;
		hud.DrawRect( new Rect( 0, 0, screen.x, screen.y ), Color.Black );
		if ( mount.MaterialImage( "ac130_overlay_grain" ) is { } grain )
			for ( float y = 0; y < screen.y; y += 256 * unit )
				for ( float x = 0; x < screen.x; x += 256 * unit ) hud.DrawTexture( grain, new Rect( x, y, 256 * unit, 256 * unit ), Color.White.WithAlpha( 0.15f ) );

		float tall = 380 * unit, wide = tall * _map.Width / _map.Height;
		if ( wide > screen.x * 0.8f ) (tall, wide) = (tall * screen.x * 0.8f / wide, screen.x * 0.8f);
		var sheet = new Rect( (screen.x - wide) / 2, 48 * unit, wide, tall );
		hud.DrawRect( new Rect( sheet.Left - 2, sheet.Top - 2, sheet.Width + 4, sheet.Height + 4 ), Color.White.WithAlpha( 0.35f ) );
		hud.DrawRect( sheet, new Color( 0.06f, 0.08f, 0.07f ) );
		if ( _map.Picture is { } picture ) hud.DrawTexture( picture, sheet );

		Vector2 On( Vector2 at ) => new( sheet.Left + at.x * sheet.Width, sheet.Top + at.y * sheet.Height );
		void Dot( HudPainter hud, Vector3 world, Color color )
		{
			var at = On( Inside( _map.ToMap( world ) ) );
			hud.DrawCircle( at, new Vector2( 9 * unit ), Color.Black );
			hud.DrawCircle( at, new Vector2( 7 * unit ), color );
		}
		Dot( hud, _player.WorldPosition, new Color( 0.5f, 1, 0.4f ) );
		if ( Mw2Uav.Sweeps( Scene, _player.GameObject ) )
			foreach ( var enemy in StreakWorld.Enemies( Scene, _player.GameObject ) ) Dot( hud, enemy.WorldPosition, new Color( 1, 0.2f, 0.1f ) );

		// where it comes down
		var mark = On( _at );
		// the first game's mark is as wide on the ground as its script says is dangerous
		bool first = mount.Engine < 4;
		float size = first ? 2 * IW3.Cod4Airstrike.MarkRadius / _map.Width * sheet.Width : 68 * unit;
		if ( mount.MaterialImage( "map_artillery_selector" ) is { } selector ) hud.DrawTexture( selector, new Rect( mark.x - size / 2, mark.y - size / 2, size, size ) );
		else hud.DrawCircle( mark, new Vector2( size ), Color.Red.WithAlpha( 0.4f ) );
		if ( _streak.Turns && mount.MaterialImage( "map_location_selector_arrow" ) is { } arrow )
		{
			// the arrow's picture points up
			float length = size * 256 / 172, turned = MathF.Atan2( _way.x, -_way.y ).RadianToDegree();
			hud.SetMatrix( Matrix.CreateRotationZ( turned ) * Matrix.CreateTranslation( new Vector3( mark.x, mark.y, 0 ) ) );
			hud.DrawTexture( arrow, new Rect( -length / 2, -length / 2, length, length ) );
			hud.SetMatrix( Matrix.Identity );
		}

		Mw2Text.Draw( hud, _streak.Title, new Vector2( screen.x / 2, 12 * unit ), 24 * unit, Color.White, 0.5f, Mw2Text.Heading, first );
		float small = 0.4f * Mw2Text.MenuScale * unit;
		var how = _streak.Turns ? Mw2Text.Say( "PLATFORM_USE_BUTTONLOOK_TO_AIM", "Hold ^3[Right Mouse]^7 to aim" ) : Mw2Text.Say( "PLATFORM_USE_BUTTONMOVE_TO_POSITION", "Use the mouse to position" );
		Mw2Text.Draw( hud, how, new Vector2( screen.x / 2, sheet.Bottom + 4 * unit ), small, Color.White, 0.5f, plain: first );
		Mw2Text.Draw( hud, Mw2Text.Say( "PLATFORM_PRESS_BUTTON_TO_CONFIRM_TARGET", "Press ^3[Left Mouse]^7 to confirm target" ), new Vector2( screen.x / 2, sheet.Bottom + 24 * unit ), small, Color.White, 0.5f, plain: first );
	}

	protected override void OnDestroy()
	{
		if ( _local == this ) _local = null;
		_screen.End();
		base.OnDestroy();
	}
}
