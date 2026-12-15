using IW3.Formats;
using Sandbox.Rendering;

namespace IW3;

/// <summary>
/// The game's night vision goggles, worn by the player at this machine: the view goes black as they come down over the
/// eyes, then comes up graded and glowing by the game's night vision file, behind the goggles' picture. They stay on from
/// one weapon to the next.
/// </summary>
[Title( "CoD4 Night Vision" ), Category( "Post Processing" ), Hide]
public sealed class Cod4NightVision : BasePostProcess<Cod4NightVision>
{
	/// <summary>The game's nightVisionFadeInOutTime and nightVisionPowerOnTime, in seconds.</summary>
	const float FadeTime = 0.1f, PowerOnTime = 0.3f;

	static Cod4NightVision _local;
	/// <summary>The goggles being worn, put on or taken off, or null.</summary>
	internal static Cod4NightVision Local => _local.IsValid() ? _local : null;
	internal static bool Worn => Local is { _on: true };

	PlayerController _wearer;
	WeaponData _times;
	bool _on;
	TimeSince _changed, _weaponOut;

	VisionSettings _night;
	Texture _overlay;
	Cod4Fx.Instance _glow;
	static Material _shader;

	/// <summary>Whether the goggles are over the eyes and running.</summary>
	internal bool Looking => _times is not null && (_on ? _changed >= _times.GogglesOnPower : _changed <= _times.GogglesOffPower);

	/// <summary>How much of the picture is left by the fade to black and back as the goggles go on and off.</summary>
	float Light
	{
		get
		{
			if ( _times is null ) return 1;
			float now = _changed;
			if ( _on )
			{
				if ( now <= _times.GogglesOnBlack ) return Math.Clamp( (_times.GogglesOnBlack - now) / FadeTime, 0, 1 );
				return Math.Clamp( (now - _times.GogglesOnPower) / PowerOnTime, 0, 1 );
			}
			return now <= _times.GogglesOffPower ? 1 : Math.Clamp( (now - _times.GogglesOffBlack) / FadeTime, 0, 1 );
		}
	}

	internal static void PutOn( PlayerController wearer, WeaponData times )
	{
		if ( Cod4Weapon.ContentMount is not { } mount ) return;
		Local?.GameObject.Destroy();

		var go = wearer.Scene.CreateObject( true );
		go.Name = "CoD4 night vision";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 100;

		_local = go.AddComponent<Cod4NightVision>();
		_local._wearer = wearer;
		_local._times = times;
		_local._on = true;
		_local._changed = 0;
		_local._weaponOut = 0;
		_local._night = VisionSettings.Read( mount.ReadVision( "default_night" ) );
		_local._overlay = mount.MaterialImage( Cod4Mount.GogglesOverlay );
	}

	internal void TakeOff( WeaponData times )
	{
		_times = times;
		_on = false;
		_changed = 0;
	}

	/// <summary>Told each frame by a weapon of the game that is out, which then works the goggles itself.</summary>
	internal void WeaponOut() => _weaponOut = 0;

	protected override void OnUpdate()
	{
		// they go with the body
		if ( !_wearer.IsValid() || (!_on && _changed > _times.GogglesOffBlack + FadeTime) )
		{
			GameObject.Destroy();
			return;
		}
		// with no weapon of the game's out, they can still be taken off
		if ( _on && Looking && _weaponOut > 0.25f && Cod4Weapon.KeyPressed( Cod4Weapon.NightVisionKey ) ) TakeOff( _times );

		// the campaign has them light up what is near, for the wearer alone
		WorldPosition = _wearer.EyePosition;
		if ( !Looking )
		{
			_glow?.End();
			_glow = null;
			return;
		}
		_glow ??= Cod4Fx.Play( Scene, "misc/NV_dlight", WorldTransform, GameObject );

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
		float light = Light, dark = 1 - light;
		bool looking = Looking;
		if ( !looking && dark <= 0 ) return;
		_shader ??= Material.FromShader( "shaders/iw3/film.shader" );
		if ( _shader is null ) return;

		// black is the game's: the grading's settings run toward a picture with all of its brightness taken off
		var vision = looking && _night is not null ? _night : new VisionSettings();
		Attributes.Set( "Desaturation", vision.Desaturation * light );
		Attributes.Set( "Contrast", vision.Contrast * light + dark );
		Attributes.Set( "Brightness", vision.Brightness * light - dark );
		Attributes.Set( "DarkTint", vision.DarkTint * light );
		Attributes.Set( "LightTint", vision.LightTint * light );
		Attributes.Set( "Film", 1f );
		Attributes.Set( "GlowCutoff", vision.GlowCutoff * light + dark );
		Attributes.Set( "GlowIntensity", vision.GlowIntensity * light );
		Attributes.Set( "GlowDesaturation", vision.GlowDesaturation * light );
		Attributes.Set( "GlowRadius", vision.GlowRadius );
		Blit( BlitMode.WithBackbuffer( _shader, Stage.BeforePostProcess, 9001, mip: vision.GlowIntensity > 0 ), "CoD4 Night Vision" );
	}
}
