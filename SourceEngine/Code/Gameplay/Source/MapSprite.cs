using System;

namespace Source1;

public sealed class MapSprite : Component, IMapInput
{
	[Property] public string Mount { get; set; }
	[Property] public string MaterialPath { get; set; }
	[Property] public string ContentRoot { get; set; }
	[Property] public int RenderMode { get; set; }
	[Property] public float GlowProxySize { get; set; } = 2;
	[Property] public bool NoDissipation { get; set; }
	[Property] public bool StartOn { get; set; }
	[Property] public float Scale { get; set; } = 1;
	[Property] public Color Tint { get; set; } = Color.White;

	Renderer renderer;
	float visibility;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( Mount ) is not SourceGameMount mount ) return;
		try
		{
			var material = mount.GetSourceMaterial( MaterialPath );
			if ( string.IsNullOrWhiteSpace( material.BaseTexturePath ) ) return;
			var source = mount.GetSourceTexture( material.BaseTexturePath, ContentRoot );
			var texture = material.SamplesLinear ? source.GetLinearSprite() : source.GetFrame( 0 );
			if ( texture is null || texture.IsError ) return;
			var size = new Vector2( texture.Width, texture.Height ) * (Scale == 0 ? 1 : Scale);
			if ( RenderMode is 3 or 9 )
			{
				var glow = GameObject.AddComponent<ModelRenderer>();
				glow.Model = Model.Plane;
				glow.RenderType = ModelRenderer.ShadowRenderType.Off;
				var glowMaterial = Material.FromShader( "shaders/source1/glow.shader" );
				glowMaterial.Attributes.Set( "translucent", 1 );
				glow.MaterialOverride = glowMaterial;
				glow.Attributes.Set( "GlowTexture", texture );
				glow.Attributes.Set( "GlowSize", size );
				glow.Attributes.Set( "GlowMode", NoDissipation ? 0 : RenderMode );
				renderer = glow;
			}
			else
			{
				var sprite = GameObject.AddComponent<SpriteRenderer>();
				sprite.Sprite = material.GetSprite( texture );
				sprite.Additive = RenderMode == 5;
				sprite.Lighting = false;
				sprite.Shadows = false;
				sprite.IsSorted = true;
				sprite.AlphaCutoff = 0;
				sprite.Size = size;
				sprite.DepthFeather = material.DepthFeather;
				sprite.Color = Tint;
				renderer = sprite;
			}
			renderer.Enabled = StartOn && renderer is SpriteRenderer;
		}
		catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"Map sprite '{MaterialPath}' could not load: {e.Message}" );
		}
	}

	protected override void OnUpdate()
	{
		if ( !StartOn || renderer is not ModelRenderer glow || !glow.IsValid() || Scene.Camera is not { } camera ) return;

		var visible = camera.GetFrustum().IsInside( WorldPosition, GlowProxySize, true ) && HasLineOfSight( camera );
		var next = visibility.Approach( visible ? 1 : 0, Time.Delta / 0.0625f );
		if ( next == visibility ) return;
		visibility = next;
		glow.Enabled = visibility > 0;
		if ( glow.Enabled ) glow.Attributes.Set( "GlowTint", (Tint * visibility).WithAlpha( Tint.a ) );
	}

	bool HasLineOfSight( CameraComponent camera )
	{
		// Stop just short of the source so a recessed fixture doesn't obscure its own glow.
		var start = camera.WorldPosition;
		var end = WorldPosition;
		if ( start.Distance( end ) > 4 ) end -= camera.WorldRotation.Forward * 4;
		return !Scene.Trace.Ray( start, end ).WithoutTags( "trigger", "player" ).Run().Hit;
	}

	public void TurnOn() { StartOn = true; if ( renderer is SpriteRenderer sprite && sprite.IsValid() ) sprite.Enabled = true; }
	public void TurnOff() { StartOn = false; visibility = 0; if ( renderer.IsValid() ) renderer.Enabled = false; }
	public void Toggle() { if ( StartOn ) TurnOff(); else TurnOn(); }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"showsprite" or "turnon" => this.Call( nameof( TurnOn ) ),
		"hidesprite" or "turnoff" => this.Call( nameof( TurnOff ) ),
		"toggle" => this.Call( nameof( Toggle ) ),
		_ => null
	};
}
