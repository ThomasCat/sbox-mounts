using Sandbox.Rendering;

namespace IWEngine.IW4;

/// <summary>
/// An electromagnetic pulse: a flash in the sky that brings down everything others have in the air, stops their sentry guns,
/// and leaves them unable to call anything in for a minute.
/// </summary>
[Title( "Modern Warfare 2 EMP" ), Hide]
public sealed class Mw2Emp : Mw2Streak
{
	const float JamTime = 60, FlashTime = 0.1f, FadeTime = 3;

	TimeSince _began;

	internal static void Call( Scene scene, GameObject caller ) => Make<Mw2Emp>( scene, caller, "EMP", global::Transform.Zero );

	/// <summary>Whether somebody else's EMP has a player's electronics.</summary>
	internal static bool Jams( Scene scene, GameObject player ) => scene.GetAllComponents<Mw2Emp>().Any( e => e.Caller != player );

	protected override void OnStart()
	{
		_began = 0;
		PlayInHead( "emp_activate" );
		if ( !Application.IsDedicatedServer && StreakWorld.LocalPlayer( Scene ) is { } player )
		{
			var at = player.WorldPosition + player.EyeAngles.WithPitch( 0 ).Forward * 20000 + Vector3.Up * 8000;
			IWFx.Play( Scene, Mw2Mount.Current, "explosions/emp_flash_mp", new Transform( at, new Angles( 270, 0, 0 ).ToRotation() ) );
			Mw2Glare.Show( Scene, "coup_sunblind", FlashTime, FadeTime );
			if ( !Mine )
			{
				Mw2TargetMap.Close();
				Mw2RideView.Local?.GameObject.Destroy();
			}
		}
		if ( !Networking.IsHost ) return;
		foreach ( var craft in Scene.GetAllComponents<Mw2Craft>().Where( c => c.Caller != Caller && c is not Mw2Flyby ).ToList() ) craft.BringDown();
		foreach ( var missile in Scene.GetAllComponents<Mw2Predator>().Where( m => m.Caller != Caller ).ToList() ) missile.BurnOut();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && _began > JamTime ) GameObject.Destroy();
	}
}

/// <summary>
/// A tactical nuke: ten seconds of warning, then time slows as it goes off, and the wave from it kills everyone.
/// </summary>
[Title( "Modern Warfare 2 Tactical Nuke" ), Hide]
public sealed class Mw2Nuke : Mw2Streak
{
	/// <summary>The warning, and from the flash: when the world changes colour, when the wave comes, and when it is all over.</summary>
	const float Countdown = 10, IncomingBefore = 3.3f, VisionAfter = 0.25f, WaveAfter = 1.5f, OverAfter = 12;
	/// <summary>How slow time gets, how long it takes to, and how long to come back.</summary>
	const float Slowest = 0.25f, SlowIn = 0.5f, SlowOut = 2;

	// by the clock on the wall, as the game's own time slows
	RealTimeSince _began;
	int _ticked = -1;
	bool _incoming, _flashed, _coloured, _waved;
	float _ownScale = 1;
	// the dust blows for good, as the game ends its match under it: here it has to be stopped
	IWFx.Instance _aftermath;

	internal static void Call( Scene scene, GameObject caller ) => Make<Mw2Nuke>( scene, caller, "Tactical Nuke", global::Transform.Zero );

	protected override void OnStart() => _began = 0;

	protected override void OnUpdate()
	{
		float left = Countdown - _began, since = -left;
		var player = StreakWorld.LocalPlayer( Scene );
		if ( left > 0 )
		{
			if ( (int)left != _ticked )
			{
				_ticked = (int)left;
				PlayInHead( "ui_mp_nukebomb_timer" );
			}
			DrawCountdown( left );
		}
		if ( !_incoming && left < IncomingBefore )
		{
			_incoming = true;
			PlayInHead( "nuke_incoming" );
		}
		if ( since < 0 ) return;

		if ( !_flashed )
		{
			_flashed = true;
			_ownScale = Scene.TimeScale;
			PlayInHead( "nuke_explosion" );
			PlayInHead( "nuke_wave" );
			if ( player is not null )
			{
				var ahead = player.EyeAngles.WithPitch( 0 ).Forward;
				IWFx.Play( Scene, Mw2Mount.Current, "explosions/player_death_nuke_flash", new Transform( player.WorldPosition + ahead * 5000, Rotation.LookAt( -ahead ) ) );
				IWShake.Add( Scene, player.WorldPosition, 0.6f, 5, 100000 );
			}
		}
		float slow = since < SlowIn ? since / SlowIn : since < WaveAfter + 1 ? 1 : 1 - Math.Clamp( (since - WaveAfter - 1) / SlowOut, 0, 1 );
		Scene.TimeScale = _ownScale * MathX.Lerp( 1, Slowest, slow );

		if ( !_coloured && since > VisionAfter )
		{
			_coloured = true;
			Mw2Glare.Show( Scene, "mpnuke", 3, 3 );
		}
		if ( !_waved && since > WaveAfter )
		{
			_waved = true;
			Mw2Glare.Show( Scene, "mpnuke_aftermath", 5, 4 );
			if ( player is not null ) _aftermath = IWFx.Play( Scene, Mw2Mount.Current, "dust/nuke_aftermath_mp", new Transform( player.WorldPosition + Vector3.Up * 100 ) );
			if ( Networking.IsHost ) Wave();
		}
		if ( Networking.IsHost && since > OverAfter ) GameObject.Destroy();
	}

	/// <summary>It spares nobody, and nothing that flies.</summary>
	void Wave()
	{
		foreach ( var craft in Scene.GetAllComponents<Mw2Craft>().ToList() ) craft.BringDown();
		var everyone = StreakWorld.Enemies( Scene, Caller ).ToList();
		if ( Caller.IsValid() ) everyone.Add( Caller );
		foreach ( var who in everyone )
		{
			if ( !who.IsValid() || who.GetComponent<IDamageable>() is not { } victim ) continue;
			var damage = new DamageInfo { Damage = 999999, Attacker = Caller, Weapon = GameObject, Origin = who.WorldPosition + Vector3.Up * 2000, Position = who.WorldPosition + Vector3.Up * 40, Impulse = Vector3.Random * 2000 };
			damage.Tags.Add( "explosion" );
			victim.OnDamage( damage );
		}
	}

	void DrawCountdown( float left )
	{
		if ( Application.IsDedicatedServer || !Scene.Camera.IsValid() ) return;
		var screen = Scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480f;
		var hud = Scene.Camera.Hud;
		var color = new Color( 1, 0.25f, 0.2f );
		Mw2Text.Draw( hud, Mw2Text.Say( "MP_TACTICAL_NUKE", "Tactical Nuke" ), new Vector2( screen.x / 2, 36 * unit ), 24 * unit, color, 0.5f, Mw2Text.Heading );
		Mw2Text.Draw( hud, $"{MathF.Max( left, 0 ):0.0}", new Vector2( screen.x / 2, 62 * unit ), 30 * unit, color, 0.5f, Mw2Text.Heading );
	}

	protected override void OnDestroy()
	{
		if ( _flashed ) Scene.TimeScale = _ownScale;
		_aftermath?.Stop();
		base.OnDestroy();
	}
}

/// <summary>The whole view seen through one of the game's vision files for a while, which then fades away.</summary>
[Title( "MW2 Glare" ), Category( "Post Processing" ), Hide]
public sealed class Mw2Glare : BasePostProcess<Mw2Glare>
{
	static Material _shader;
	VisionSettings _vision;
	float _hold, _fade;
	RealTimeSince _began;

	internal static void Show( Scene scene, string vision, float hold, float fade )
	{
		if ( Application.IsDedicatedServer || Mw2Mount.Current?.ReadVision( vision ) is not { } text ) return;
		foreach ( var old in scene.GetAllComponents<Mw2Glare>().ToList() ) old.GameObject.Destroy();
		var go = scene.CreateObject( true );
		go.Name = "MW2 glare";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 103;
		var glare = go.AddComponent<Mw2Glare>();
		(glare._vision, glare._hold, glare._fade, glare._began) = (VisionSettings.Read( text ), hold, fade, 0);
	}

	protected override void OnUpdate()
	{
		if ( _began > _hold + _fade ) GameObject.Destroy();
	}

	public override void Render()
	{
		if ( _vision is not { } vision || !Camera.IsValid() || Camera != Camera.Scene.Camera ) return;
		_shader ??= Material.FromShader( "shaders/iw/film.shader" );
		if ( _shader is null ) return;
		float share = 1 - Math.Clamp( (_began - _hold) / _fade, 0, 1 );
		Attributes.Set( "Desaturation", vision.Desaturation * share );
		Attributes.Set( "DesaturationDark", vision.DesaturationDark * share );
		Attributes.Set( "Contrast", MathX.Lerp( 1, vision.Contrast, share ) );
		Attributes.Set( "Brightness", vision.Brightness * share );
		Attributes.Set( "DarkTint", Vector3.Lerp( Vector3.One, vision.DarkTint, share ) );
		Attributes.Set( "MediumTint", Vector3.Lerp( Vector3.One, vision.MediumTint, share ) );
		Attributes.Set( "LightTint", Vector3.Lerp( Vector3.One, vision.LightTint, share ) );
		Attributes.Set( "Film", 1f );
		Attributes.Set( "GlowTrue", 1f );
		Attributes.Set( "GlowCutoff", MathX.Lerp( 1, vision.GlowCutoff, share ) );
		Attributes.Set( "GlowIntensity", vision.GlowIntensity * share );
		Attributes.Set( "GlowDesaturation", vision.GlowDesaturation * share );
		Attributes.Set( "GlowRadius", vision.GlowRadius );
		Blit( BlitMode.WithBackbuffer( _shader, Stage.BeforePostProcess, 9003, mip: vision.GlowIntensity * share > 0 ), "MW2 Glare" );
	}
}
