using Sandbox.Rendering;

namespace IWEngine.T4;

/// <summary>
/// A sky that is a model, as World at War's are: a dome, and the clouds that slide over it. It is drawn about the eye,
/// behind everything that is solid and before anything that is seen through.
/// </summary>
[Title( "World at War Sky" ), Category( "Rendering" ), Hide]
public sealed class WawSky : Component, Component.ExecuteInEditor
{
	[Property] public string ModelName { get; set; }

	CommandList _list;
	CameraComponent _camera;
	Model _model;

	protected override void OnUpdate()
	{
		var camera = Scene.Camera;
		if ( _camera == camera ) return;
		Leave();
		if ( !camera.IsValid() || IWGameMount.Of( WawMount.Name )?.LoadModel( ModelName ) is not { } model ) return;
		_model = model;
		_list = new CommandList( "World at War sky" );
		_list.DrawModel( _model, global::Transform.Zero );
		_camera = camera;
		camera.AddCommandList( _list, Stage.AfterSkybox );
	}

	void Leave()
	{
		if ( _camera.IsValid() && _list is not null ) _camera.RemoveCommandList( _list, Stage.AfterSkybox );
		(_camera, _list) = (null, null);
	}

	protected override void OnDisabled() => Leave();
}

/// <summary>
/// World at War's fog, which lies low: the shaders that draw its levels and models work it out for themselves from this.
/// What the engine draws is given its own fog, as thick as this is where the level is walked.
/// </summary>
[Title( "World at War Fog" ), Category( "Rendering" ), Hide]
public sealed class WawFog : Component, Component.ExecuteInEditor
{
	/// <summary>Where it starts, and how far past its start half of what is behind it is hidden.</summary>
	[Property] public float Start { get; set; }
	[Property] public float Halfway { get; set; }
	/// <summary>How far up it is half as thick, and the height it is measured from.</summary>
	[Property] public float HalfHeight { get; set; }
	[Property] public float Base { get; set; }
	/// <summary>Its colour, as it is stored.</summary>
	[Property] public Vector3 StoredColor { get; set; }

	protected override void OnEnabled() => Set();
	protected override void OnUpdate() => Set();

	void Set()
	{
		if ( Halfway <= 0 || HalfHeight <= 0 ) return;
		Scene.RenderAttributes.Set( "IWLowFog", new Vector4( 1 / HalfHeight, 1 / Halfway, Base, Start ) );
		Scene.RenderAttributes.Set( "IWLowFogColor", StoredColor );
	}

	protected override void OnDisabled() => Scene?.RenderAttributes?.Set( "IWLowFog", Vector4.Zero );
}

/// <summary>
/// Says that the level's probes are World at War's, which are kept darker than others: what its materials mirror of any
/// other level is dimmed to match.
/// </summary>
[Title( "World at War Probes" ), Category( "Rendering" ), Hide]
public sealed class WawProbes : Component, Component.ExecuteInEditor
{
	protected override void OnEnabled() => Set( 1 );
	protected override void OnUpdate() => Set( 1 );
	protected override void OnDisabled() => Set( 0 );
	void Set( float own ) => Scene?.RenderAttributes?.Set( "IWQuarterProbes", own );
}
