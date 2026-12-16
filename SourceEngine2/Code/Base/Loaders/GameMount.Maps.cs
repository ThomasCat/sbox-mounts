using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2.Base;

abstract partial class GameMount
{
	// The scene loader owns the referenced world. Keep only its authored camera
	// and sky path here, so a cached SceneFile can be placed again.
	readonly Dictionary<Guid, (Vector3 Position, float Scale, string Sky)> skyCameras = new();

	protected virtual Vector3 SkyboxOrigin( MapLoader.ObjectEntry reference ) => reference.Position;

	protected virtual string ResolveMapEntity( string name ) => name;

	internal virtual Dictionary<string, List<SoundscapeLoader.Loop>> ReadSoundscapes( Content content, string map ) => [];

	protected virtual void ConfigureEnvironment( GameObject world, IReadOnlyList<MapLoader.ObjectEntry> entities ) { }

	internal void CreateMapEntities( GameObject world, IReadOnlyList<MapLoader.ObjectEntry> entities, List<MapLoader.ObjectEntry> starts, MapObjects objects )
	{
		Dictionary<string, Transform> targets = null;
		bool hasSun = false, hasGradient = false;
		var fogScale = CreateVolumetricFogController( world, entities );
		SkyBox2D sky = null;
		MapLoader.ObjectEntry? cubemapFog = null, camera = null;
		string skyboxMaterial = null;
		foreach ( var entity in entities )
		{
			var type = ResolveMapEntity( entity.TypeName );
			var disabled = entity.GetValue<bool>( "startdisabled" );
			if ( disabled && type != "func_brush" ) continue;

			switch ( type )
			{
				case "env_particle_glow" or "info_particle_system":
					if ( !entity.GetValue<bool>( "start_active" ) || entity.GetString( "effect_name" ) is not { } path ) break;
					if ( PrefabFile.Load( path ) is not { IsError: false } effect ) break;
					var instance = GameObject.Clone( effect, world.WorldTransform.ToWorld( entity.Transform ), world,
						name: string.IsNullOrEmpty( entity.TargetName ) ? null : entity.TargetName );
					if ( type == "env_particle_glow" ) ConfigureGlow( instance, entity );
					BindTargets( instance, entity );
					objects.Register( entity, instance );
					break;
				case "point_worldtext":
					if ( entity.GetValue( "enabled", true ) ) CreateWorldText( world, entity );
					break;
				case "info_player_start":
					starts.Add( entity );
					break;
				case "prop_animating_breakable":
				case "func_breakable_surf":
				case "func_rot_button":
				case "func_breakable":
				case "func_button":
				case "func_conveyor":
				case "func_door":
				case "func_door_rotating":
				case "func_monitor":
				case "func_movelinear":
				case "func_mover":
				case "func_physbox":
				case "func_rotating":
				case "func_shatterglass":
				case "func_tracktrain":
				case "momentary_rot_button":
				case "prop_door_rotating":
				case "prop_door_rotating_physics":
				case "prop_physics_override":
				case "prop_ragdoll":
				case "cable_dynamic":
				case "prop_dynamic":
				case "prop_dynamic_clientside":
				case "prop_dynamic_override":
				case "prop_animated":
				case "prop_physics":
				case "func_brush":
					CreateProp( world, entity, type, disabled, objects );
					break;
				case "env_cubemap":
				case "env_cubemap_box":
				case "env_light_probe_volume":
				case "env_combined_light_probe_volume":
					CreateProbes( world, entity );
					break;
				case "post_processing_entity":
				case "post_processing_volume":
					if ( entity.GetValue( "enabled", true ) ) CreatePostProcessVolume( world, entity );
					break;
				case "env_volumetric_fog_volume":
					CreateFogVolume( world, entity, fogScale );
					break;
				case "env_fog_controller":
					if ( entity.GetValue<bool>( "fogenable" ) && !hasGradient ) hasGradient = CreateGradientFog( world, entity );
					break;
				case "env_gradient_fog":
					hasGradient |= CreateGradientFog( world, entity );
					break;
				case "env_cubemap_fog":
					cubemapFog = entity;
					break;
				case "sky_camera":
					camera = entity;
					break;
				case "skybox_reference":
					skyboxMaterial = CreateSkybox( world, entity );
					break;
				case "env_sky":
					if ( sky is not null ) break;
					if ( entity.GetResource<Material>( "skyname" ) is not { IsError: false } material ) break;
					sky = Create( world, entity ).AddComponent<SkyBox2D>();
					sky.SkyMaterial = material;
					sky.Tint = entity.GetValue( "tint_color", Color.White );
					sky.SkyIndirectLighting = entity.GetValue( "ibl", true );
					break;
				case "env_global_light":
					if ( hasSun ) break;
					var global = Create( world, entity ).AddComponent<DirectionalLight>();
					global.LightColor = LinearColor( entity, "color" ).WithAlpha( 1 );
					global.Intensity = entity.GetValue( "lightscale", 1f );
					global.Shadows = entity.GetValue( "enableshadows", true );
					// A uniform ambient light represents the average of the two hemispheres.
					var upper = LinearColor( entity, "ambientcolor1" ) * entity.GetValue( "ambientscale1", 1f );
					var lower = LinearColor( entity, "ambientcolor2" ) * entity.GetValue( "ambientscale2", 1f );
					world.AddComponent<AmbientLight>().Color = ((upper + lower) * 0.5f).WithAlpha( 1 );
					hasSun = true;
					break;
				case "light_environment":
				case "light_directional":
					if ( !entity.GetValue( "enabled", true ) || hasSun ) break;
					var sun = Create( world, entity ).AddComponent<DirectionalLight>();
					sun.LightColor = LightColor( entity );
					sun.SkyColor = entity.GetValue( "skycolor", Color.White ) * entity.GetValue( "skyintensity", 1f );
					sun.Shadows = entity.GetValue( "castshadows", 1 ) == 1;
					sun.ShadowHardness = 0.5f;
					if ( world.Scene.Lightmap?.Textures is not null )
					{
						sun.BakeLightIndex = entity.GetValue( "bakelightindex", entity.GetValue( "bakedshadowindex", -1 ) );
						sun.MixedShadows = sun.BakeLightIndex >= 0;
						sun.IncludeStaticShadowCasters = entity.GetValue<int>( "directlight" ) == 3;
						sun.ContactShadows = !sun.IncludeStaticShadowCasters;
					}
					hasSun = true;
					break;
				case "light_rect":
				case "light_ortho":
				case "light_omni":
				case "light_omni2":
				case "light_spot":
					if ( entity.GetValue( "enabled", true ) && entity.GetValue( "directlight", 2 ) is 2 or 3 )
						CreateLocalLight( world, entity, objects );
					break;
			}
		}

		if ( camera is { } anchor )
			skyCameras[world.Scene.Id] = (anchor.Position, anchor.GetValue( "scale", 16f ), sky?.SkyMaterial?.ResourcePath);
		if ( cubemapFog is { } fog ) CreateCubemapFog( world, fog, entities, sky, skyboxMaterial, hasGradient );
		if ( !hasSun ) world.AddComponent<AmbientLight>().Color = Color.White;
		ConfigureEnvironment( world, entities );

		void BindTargets( GameObject instance, MapLoader.ObjectEntry owner )
		{
			foreach ( var point in instance.GetAllObjects( false ) )
			{
				if ( !point.Name.StartsWith( "cpoint", StringComparison.Ordinal ) || owner.GetString( point.Name ) is not { Length: > 0 } target ) continue;
				if ( targets is null )
				{
					targets = new( StringComparer.OrdinalIgnoreCase );
					foreach ( var entry in entities )
						if ( !string.IsNullOrEmpty( entry.TargetName ) ) targets.TryAdd( entry.TargetName, entry.Transform );
				}
				if ( targets.TryGetValue( target, out var transform ) ) point.WorldTransform = world.WorldTransform.ToWorld( transform );
			}
		}
	}

	static void ConfigureGlow( GameObject instance, MapLoader.ObjectEntry entity )
	{
		if ( instance.GetComponent<ParticleEffect>( true ) is not { } effect ) return;
		effect.Gradient = entity.GetValue( "colortint", Color.White );
		effect.Tint = effect.Tint.WithAlpha( entity.GetValue( "alphascale", 1f ) );
		effect.Brightness = 1 + entity.GetValue<float>( "selfillumscale" );
		foreach ( var sprite in instance.GetComponents<ParticleSpriteRenderer>( true ) )
			sprite.Scale = entity.GetValue( "scale", 1f );
	}

	string CreateSkybox( GameObject world, MapLoader.ObjectEntry reference )
	{
		var path = reference.GetString( "targetmapname" );
		if ( string.IsNullOrEmpty( path ) || SceneFile.Load( path ) is not { } scene ) return null;
		if ( !skyCameras.TryGetValue( scene.Id, out var camera ) || !float.IsFinite( camera.Scale ) || camera.Scale <= 0 ) return null;

		var go = Create( world, reference );
		go.LocalTransform = new Transform( SkyboxOrigin( reference ) - reference.Rotation * camera.Position * camera.Scale, reference.Rotation, camera.Scale );
		go.AddComponent<Skybox3D>().SkyboxScene = scene;
		return camera.Sky;
	}

	internal static void CreateSpawnPoints( GameObject world, List<MapLoader.ObjectEntry> starts )
	{
		// Some scripted starts depend on platforms that only exist in the original game.
		foreach ( var entity in starts )
		{
			var start = entity.Position;
			if ( world.Scene.Trace.Ray( start + Vector3.Up * 24, start + Vector3.Down * 16384 ).WithTag( "world" ).Run().Hit )
				Create( world, entity ).AddComponent<SpawnPoint>();
		}
	}

	static GameObject Create( GameObject world, MapLoader.ObjectEntry entity ) =>
		new( true, string.IsNullOrWhiteSpace( entity.TargetName ) ? entity.TypeName : entity.TargetName )
		{
			Parent = world,
			LocalTransform = entity.Transform
		};

	static void CreateWorldText( GameObject world, MapLoader.ObjectEntry entity )
	{
		if ( entity.GetString( "message" ) is not { Length: > 0 } message ) return;
		var go = Create( world, entity );
		go.LocalPosition += entity.Rotation.Up * entity.GetValue( "depth_render_offset", 0.125f );
		var text = go.AddComponent<TextRenderer>();
		text.Text = message;
		text.FontFamily = entity.GetString( "font_name", "Arial Black" );
		text.FontSize = Math.Clamp( entity.GetValue( "font_size", 20f ), 1, 256 );
		text.Scale = entity.GetValue( "world_units_per_pixel", 0.25f ) * 0.75f;
		text.Color = entity.GetValue( "color", Color.Black );
		text.HorizontalAlignment = entity.GetValue<int>( "justify_horizontal" ) switch
		{
			1 => TextRenderer.HAlignment.Center,
			2 => TextRenderer.HAlignment.Right,
			_ => TextRenderer.HAlignment.Left
		};
		text.VerticalAlignment = entity.GetValue<int>( "justify_vertical" ) switch
		{
			1 => TextRenderer.VAlignment.Center,
			2 => TextRenderer.VAlignment.Top,
			_ => TextRenderer.VAlignment.Bottom
		};
		if ( entity.GetValue<int>( "reorient_mode" ) == 1 ) text.Billboard = TextRenderer.BillboardMode.YOnly;
	}

	static void CreateProbes( GameObject world, MapLoader.ObjectEntry entity )
	{
		var cube = entity.GetResource<Texture>( "cubemaptexture" );
		var texture = entity.GetResource<Texture>( "lightprobetexture" );
		if ( cube is not { IsError: false } && texture is not { IsError: false } ) return;

		var go = Create( world, entity );
		var bounds = new BBox( entity.GetValue( "box_mins", new Vector3( -72 ) ), entity.GetValue( "box_maxs", new Vector3( 72 ) ) );
		var priority = entity.GetValue<int>( "indoor_outdoor_level" );
		if ( cube is { IsError: false } )
		{
			var probe = go.AddComponent<EnvmapProbe>( false );
			probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			probe.Texture = cube;
			probe.Bounds = bounds;
			probe.Projection = SceneCubemap.ProjectionMode.Box;
			probe.Priority = priority;
			probe.Feathering = entity.GetValue( "cubemap_feathering", 0.25f ) * 8;
			probe.Enabled = true;
		}

		if ( texture is not { IsError: false } ) return;
		var volume = go.AddComponent<LightProbeVolume>( false );
		volume.Bounds = bounds;
		volume.Priority = priority;
		volume.Handshake = entity.GetValue<int>( "handshake" );
		volume.Texture = texture;
		volume.IndicesTexture = entity.GetResource<Texture>( "lightprobetexture_dli" );
		volume.ScalarsTexture = entity.GetResource<Texture>( "lightprobetexture_dls" );
		var offset = ProbeCells( entity, "light_probe_atlas" );
		var size = ProbeCells( entity, "light_probe_size" );
		if ( size.x > 0 && size.y > 0 && size.z > 0 )
			volume.AtlasRegion = new BBox( offset, offset + size );
		volume.Enabled = true;
	}

	static Vector3 ProbeCells( MapLoader.ObjectEntry entity, string name ) => new(
		entity.GetValue<int>( $"{name}_x" ), entity.GetValue<int>( $"{name}_y" ), entity.GetValue<int>( $"{name}_z" ) );
}
