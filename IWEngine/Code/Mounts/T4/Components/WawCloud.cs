using IWEngine.Formats;
using Sandbox.Rendering;

namespace IWEngine.T4;

/// <summary>
/// What tabun gas and signal flares do for as long as they last. Gas fills out to its whole size over its first seconds and
/// stuns who walks into it, and for a while after they leave. A flare glares the more the nearer it is to whoever can see it.
/// Each machine looks after its own player, and the host after soldiers.
/// </summary>
[Title( "World at War Gas and Flares" ), Category( "Call of Duty" ), Hide]
public sealed class WawCloud : Component
{
	/// <summary>The scripts' numbers: the flare's (_flare), and the gas's, which are the game's own settings.</summary>
	const float FlareRadius = 400, FlareTime = 8, FlareFade = 0.65f;
	const float GasRadius = 170, GasHeight = 128, GasFills = 7, GasTime = 23, GasLingers = 3, GasShock = 4;

	[Property, Hide] public bool Flare { get; set; }

	TimeSince _began = 0, _looked = 1;
	bool _inSight;

	internal static void Begin( Scene scene, Vector3 origin, bool flare )
	{
		var go = scene.CreateObject( true );
		go.Name = flare ? "signal flare" : "tabun gas";
		go.NetworkMode = NetworkMode.Object;
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = origin;
		go.AddComponent<WawCloud>().Flare = flare;
		go.NetworkSpawn();
	}

	/// <summary>Whether somewhere is in the gas as far as it has filled.</summary>
	bool Reaches( Vector3 feet )
	{
		float filled = Math.Clamp( _began / GasFills, 0, 1 );
		var off = feet - WorldPosition;
		return off.WithZ( 0 ).Length <= GasRadius * filled && off.z <= GasHeight * filled && off.z > -GasHeight;
	}

	bool Sees( Vector3 eye ) => eye.Distance( WorldPosition ) < FlareRadius
		&& !Scene.Trace.Ray( WorldPosition + Vector3.Up * 4, eye ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", IWGrenade.ThrownTag ).Run().Hit;

	protected override void OnUpdate()
	{
		if ( _began > (Flare ? FlareTime : GasTime) )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		bool look = _looked > 0.3f;
		if ( look ) _looked = 0;

		if ( look && Networking.IsHost )
			foreach ( var soldier in Scene.GetSystem<IWBattle>()?.Soldiers.ToList() ?? [] )
				if ( soldier.IsValid() && (Flare ? Sees( soldier.Eye ) : Reaches( soldier.WorldPosition )) ) soldier.Flash( Flare ? 1 : GasLingers );

		if ( Application.IsDedicatedServer || Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy ) is not { } player ) return;
		if ( !Flare )
		{
			if ( look && Reaches( player.WorldPosition ) ) IWShellShock.Begin( player, IWGameMount.Of( WawMount.Name ), ShockKind.Stun, GasShock + GasLingers );
			return;
		}
		if ( look ) _inSight = Sees( player.EyePosition );
		if ( _inSight ) WawGlare.Show( Scene, 1 - player.WorldPosition.Distance( WorldPosition ) / FlareRadius, FlareFade );
	}
}

/// <summary>The view through the flare's vision file, by as much as it glares.</summary>
[Title( "World at War Glare" ), Category( "Post Processing" ), Hide]
public sealed class WawGlare : BasePostProcess<WawGlare>
{
	static Material _shader;
	static WawGlare _local;
	VisionSettings _vision;
	float _share, _fade;
	TimeSince _shown;

	internal static void Show( Scene scene, float share, float fade )
	{
		if ( share <= 0 ) return;
		if ( !_local.IsValid() || _local.Scene != scene )
		{
			if ( IWGameMount.Of( WawMount.Name )?.ReadVision( "flare" ) is not { } text ) return;
			var go = scene.CreateObject( true );
			go.Name = "flare glare";
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var volume = go.AddComponent<PostProcessVolume>();
			volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
			volume.Priority = 103;
			_local = go.AddComponent<WawGlare>();
			_local._vision = VisionSettings.Read( text );
		}
		(_local._share, _local._fade, _local._shown) = (MathX.Lerp( _local._share, MathF.Min( share, 1 ), Math.Clamp( Time.Delta * 8, 0, 1 ) ), fade, 0);
	}

	protected override void OnUpdate()
	{
		if ( _shown > _fade ) GameObject.Destroy();
	}

	public override void Render()
	{
		if ( _vision is null || !Camera.IsValid() || Camera != Camera.Scene.Camera ) return;
		_shader ??= Material.FromShader( "shaders/iw/film.shader" );
		if ( _shader is null ) return;
		var vision = VisionSettings.Between( new VisionSettings { GlowCutoff = 1 }, _vision, _share * (1 - Math.Clamp( _shown / _fade, 0, 1 )) );
		Attributes.Set( "Desaturation", vision.Desaturation );
		Attributes.Set( "DesaturationDark", vision.DesaturationDark );
		Attributes.Set( "Contrast", vision.Contrast );
		Attributes.Set( "Brightness", vision.Brightness );
		Attributes.Set( "DarkTint", vision.DarkTint );
		Attributes.Set( "MediumTint", vision.MediumTint );
		Attributes.Set( "LightTint", vision.LightTint );
		Attributes.Set( "Film", 1f );
		Attributes.Set( "GlowTrue", 1f );
		Attributes.Set( "GlowCutoff", vision.GlowCutoff );
		Attributes.Set( "GlowIntensity", vision.GlowIntensity );
		Attributes.Set( "GlowDesaturation", vision.GlowDesaturation );
		Attributes.Set( "GlowRadius", vision.GlowRadius );
		Blit( BlitMode.WithBackbuffer( _shader, Stage.BeforePostProcess, 9003, mip: vision.GlowIntensity > 0 ), "World at War Glare" );
	}
}
