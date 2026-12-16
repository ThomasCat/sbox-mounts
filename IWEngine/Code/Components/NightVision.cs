using IWEngine.Formats;
using Sandbox.Rendering;

namespace IWEngine;

/// <summary>
/// The game's night vision goggles, worn by the player at this machine: the view goes black as they come down over the
/// eyes, then comes up graded and glowing by the game's night vision file, behind the goggles' picture. They stay on from
/// one weapon to the next.
/// </summary>
[Title( "Call of Duty Night Vision" ), Category( "Post Processing" ), Hide]
[Alias( "IW3.Cod4NightVision", "Cod4NightVision" )]
public sealed class IWNightVision : BasePostProcess<IWNightVision>
{
	/// <summary>The game's nightVisionFadeInOutTime and nightVisionPowerOnTime, in seconds.</summary>
	const float FadeTime = 0.1f, PowerOnTime = 0.3f;

	static IWNightVision _local;
	/// <summary>The goggles being worn, put on or taken off, or null.</summary>
	internal static IWNightVision Local => _local.IsValid() ? _local : null;
	/// <summary>Whether a camera is the one the player at this machine sees through.</summary>
	static bool IsOwnView( CameraComponent camera ) => camera.IsValid() && camera == camera.Scene.Camera;
	/// <summary>Whether a camera shows the world through the goggles.</summary>
	internal static bool Shows( CameraComponent camera ) => Local is { Looking: true } && IsOwnView( camera );
	internal static bool Worn => Local is { _on: true };

	PlayerController _wearer;
	/// <summary>The game whose goggles they are.</summary>
	IWGameMount _mount;
	/// <summary>
	/// When the view has gone black and when the goggles come on, going on; when they go off and when the view starts to
	/// come back, coming off. In seconds.
	/// </summary>
	float _onBlack, _onPower, _offPower, _offBlack;
	bool _on;
	TimeSince _changed, _weaponOut;

	VisionSettings _night;
	Texture _overlay;
	IWFx.Instance _glow;
	static Material _shader;

	/// <summary>Whether the goggles are over the eyes and running.</summary>
	internal bool Looking => _on ? _changed >= _onPower : _changed <= _offPower;

	/// <summary>How much of the picture is left by the fade to black and back as the goggles go on and off.</summary>
	float Light
	{
		get
		{
			float now = _changed;
			if ( _on )
			{
				if ( now <= _onBlack ) return Math.Clamp( (_onBlack - now) / FadeTime, 0, 1 );
				return Math.Clamp( (now - _onPower) / PowerOnTime, 0, 1 );
			}
			return now <= _offPower ? 1 : Math.Clamp( (now - _offBlack) / FadeTime, 0, 1 );
		}
	}

	/// <summary>Puts them on, in time with the animation of the weapon given, or at once if there is none.</summary>
	internal static void PutOn( PlayerController wearer, IWGameMount mount, WeaponData animated )
	{
		if ( mount is null ) return;
		Local?.GameObject.Destroy();

		var go = wearer.Scene.CreateObject( true );
		go.Name = "Call of Duty night vision";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 100;

		_local = go.AddComponent<IWNightVision>();
		_local._wearer = wearer;
		_local._mount = mount;
		(_local._onBlack, _local._onPower) = animated is null ? (FadeTime, FadeTime) : (animated.GogglesOnBlack, animated.GogglesOnPower);
		_local._on = true;
		_local._changed = 0;
		_local._weaponOut = 0;
		_local._night = VisionSettings.Read( mount.ReadVision( "default_night" ) );
		_local._overlay = mount.MaterialImage( IWGameMount.GogglesOverlay );
	}

	internal void TakeOff( WeaponData animated )
	{
		(_offPower, _offBlack) = animated is null ? (0, FadeTime) : (animated.GogglesOffPower, animated.GogglesOffBlack);
		_on = false;
		_changed = 0;
	}

	/// <summary>Told each frame by a weapon of the game that is out, which then works the goggles itself.</summary>
	internal void WeaponOut() => _weaponOut = 0;

	protected override void OnUpdate()
	{
		// they go with the body
		if ( !_wearer.IsValid() || (!_on && _changed > _offBlack + FadeTime) )
		{
			GameObject.Destroy();
			return;
		}
		// with no weapon of the game's out, they can still be taken off
		if ( _on && Looking && _weaponOut > 0.25f && IWWeapon.KeyPressed( IWWeapon.NightVisionKey ) ) TakeOff( null );

		// the campaign has them light up what is near, for the wearer alone
		WorldPosition = _wearer.EyePosition;
		if ( !Looking )
		{
			_glow?.End();
			_glow = null;
			return;
		}
		_glow ??= IWFx.Play( Scene, _mount, "misc/NV_dlight", WorldTransform, GameObject );

		if ( _overlay is not null && Scene.Camera.IsValid() )
		{
			var screen = Scene.Camera.ScreenRect.Size;
			Scene.Camera.Hud.DrawTexture( _overlay, new Rect( 0, 0, screen.x, screen.y ) );
		}
	}

	protected override void OnDestroy()
	{
		_glow?.End();
		if ( _local == this ) _local = null;
		base.OnDestroy();
	}

	public override void Render()
	{
		// only what the wearer sees with their own eyes, not what any other camera in the scene shows them
		if ( !IsOwnView( Camera ) ) return;
		float light = Light, dark = 1 - light;
		bool looking = Looking;
		if ( !looking && dark <= 0 ) return;
		_shader ??= Material.FromShader( "shaders/iw/film.shader" );
		if ( _shader is null ) return;

		// black is the game's: the grading runs toward nothing with all of its brightness taken off, and the glow's cutoff
		// toward one, which nothing passes
		var vision = looking && _night is not null ? _night : new VisionSettings();
		Attributes.Set( "Desaturation", vision.Desaturation * light );
		Attributes.Set( "DesaturationDark", vision.DesaturationDark * light );
		Attributes.Set( "GlowTrue", _mount?.LightsTruly == true ? 1f : 0f );
		Attributes.Set( "Contrast", vision.Contrast * light );
		Attributes.Set( "Brightness", vision.Brightness * light - dark );
		Attributes.Set( "DarkTint", vision.DarkTint * light );
		Attributes.Set( "MediumTint", vision.MediumTint * light );
		Attributes.Set( "LightTint", vision.LightTint * light );
		Attributes.Set( "Film", 1f );
		Attributes.Set( "GlowCutoff", vision.GlowCutoff * light + dark );
		Attributes.Set( "GlowIntensity", vision.GlowIntensity );
		Attributes.Set( "GlowDesaturation", vision.GlowDesaturation * light );
		Attributes.Set( "GlowRadius", vision.GlowRadius );
		Blit( BlitMode.WithBackbuffer( _shader, Stage.BeforePostProcess, 9001, mip: vision.GlowIntensity > 0 ), "Call of Duty Night Vision" );
	}
}
