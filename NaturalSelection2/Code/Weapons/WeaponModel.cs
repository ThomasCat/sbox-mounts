namespace NS2;

internal sealed class ModelPrefab( WeaponKind kind, string modelPath, bool view ) : ResourceLoader<GameMount>
{
	PrefabFile prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, kind.ToString() ) { NetworkMode = NetworkMode.Never };
			var renderer = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( modelPath );
			renderer.CreateAttachments = true;
			renderer.UseAnimGraph = view;
			if ( view )
			{
				renderer.Animation.Graph = Sandbox.Animation.Graph.Load( $"{Parent.Path}/view.ag" );
				renderer.RenderOptions.Game = false;
				renderer.RenderOptions.Overlay = true;
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
			else
			{
				// Spark's hand socket points along the model's Y axis.
				renderer.LocalRotation = kind == WeaponKind.Hmg ? Rotation.FromYaw( -90 ) : Rotation.LookAt( Vector3.Up, Vector3.Left );
			}

			var model = root.AddComponent<MarineWeaponModel>();
			model.Renderer = renderer;
			if ( view )
			{
				model.DeploySound = MarineWeapon.SoundFor( kind switch
				{
					WeaponKind.Rifle => "rifle/draw",
					WeaponKind.Pistol => "pistol/draw",
					WeaponKind.Axe => "axe/draw",
					WeaponKind.Shotgun => "shotgun/deploy",
					WeaponKind.Flamethrower => "flamethrower/draw",
					WeaponKind.Welder => "welder/deploy",
					WeaponKind.Cluster or WeaponKind.Gas or WeaponKind.Pulse => "grenades/draw",
					_ => null
				} );
			}
			if ( kind is not (WeaponKind.Cluster or WeaponKind.Gas or WeaponKind.Pulse or WeaponKind.Axe or WeaponKind.Mine) )
				model.Muzzle = kind == WeaponKind.GrenadeLauncher ? "gl" : kind.ToString().ToLowerInvariant();
			model.EjectBrass = null;
			if ( kind is not (WeaponKind.Rifle or WeaponKind.Pistol or WeaponKind.Hmg or WeaponKind.Shotgun) )
				model.TracerEffect = null;
			model.MuzzleEffect = null;
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		base.Shutdown();
	}
}

public sealed class MarineWeaponModel : BaseWeaponModel
{
	[Property] public string Muzzle { get; set; }

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		base.OnAttack( hitPoint, origin );
		if ( !MuzzleGameObject.IsValid() || Muzzle is "flamethrower" or "welder" ) return;
		CinematicLoader.Play( $"cinematics/marine/{Muzzle}/muzzle_flash.cinematic", MuzzleGameObject.WorldPosition, MuzzleGameObject.WorldRotation, MuzzleGameObject );
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( Muzzle is not null )
			MuzzleGameObject = Renderer.GetAttachmentObject( $"fxnode_{Muzzle}muzzle" );
	}
}
