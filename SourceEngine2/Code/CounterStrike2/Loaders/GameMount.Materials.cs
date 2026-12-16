using Sandbox;
using Sandbox.Mounting;
using System;
using System.Threading.Tasks;

namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount
{
	Lazy<Texture> environmentBrdf;

	protected override Task Mount( MountContext context )
	{
		environmentBrdf = new( LoadEnvironmentBrdf );
		return base.Mount( context );
	}

	protected override void Shutdown()
	{
		environmentBrdf = null;
		base.Shutdown();
	}

	Texture LoadEnvironmentBrdf()
	{
		// CS2 stores the environment integration table in the second RGBA16F layer.
		if ( ReadDependency( "textures/dev/brdf_lut.vtex" ) is not { } bytes ) return null;
		var file = CompiledTexture.Read( bytes );
		if ( file.Format != ImageFormat.RGBA16161616F ) return null;
		var size = checked(file.Width * file.Height * 8);
		var data = file.Mip( 0 );
		if ( size > data.Length / 2 ) return null;

		return Texture.Create( file.Width, file.Height, file.Format.Value )
			.WithData( data.Slice( size, size ) ).Finish();
	}

	internal override void ConfigureMaterial( Material material, string shader )
	{
		if ( shader == "csgo_complex.vfx" && material.GetFeature( "F_UNLIT" ) == 0
			|| shader == "csgo_lightmappedgeneric.vfx" && material.GetFeature( "F_SPECULAR_INDIRECT" ) != 0 )
		{
			if ( environmentBrdf?.Value is { } lookup )
			{
				material.Set( "EnvironmentBrdf", lookup );
				material.SetFeature( "F_ENVIRONMENT_BRDF_LOOKUP", 1 );
			}
			return;
		}

		// Effects always blend, including additive materials with no F_TRANSLUCENT flag.
		if ( shader == "csgo_effects.vfx" )
		{
			material.Attributes.Set( "translucent", 1 );
			return;
		}

		if ( shader is "csgo_water.vfx" or "csgo_water_fancy.vfx" )
		{
			material.Attributes.Set( "WaterSurface", 1 );
			material.Attributes.Set( "bWantsFBCopyTexture", 1 );
			return;
		}

		// CS2 adjusts contrast around the average stored in each color texture.
		void BindAverage( string texture, string parameter )
		{
			if ( material.GetTexture( texture )?.AverageColor is { } average )
				material.Set( parameter, average );
		}

		if ( shader is "csgo_foliage.vfx" or "csgo_static_overlay.vfx" )
		{
			BindAverage( "g_tColor", "AverageColor" );
			if ( shader == "csgo_foliage.vfx" && material.GetVector4( "g_bApplyColorCorrectionToTransmissiveColor" ).x != 0 )
				BindAverage( "g_tTransmissiveColor", "AverageTransmissiveColor" );
			return;
		}

		if ( shader is "csgo_environment.vfx" or "csgo_environment_blend.vfx" )
		{
			BindAverage( "g_tColor1", "AverageColor1" );
			if ( material.GetFeature( "F_WETNESS" ) != 0 && FindResource( "materials/dev/rain_ripples.vtex" ) is { } ripples )
				material.Set( "RainRipples", Texture.Load( ripples.Path, false ) );

			if ( shader == "csgo_environment_blend.vfx" )
			{
				BindAverage( "g_tColor2", "AverageColor2" );
				if ( material.GetFeature( "F_ENABLE_LAYER_3" ) != 0 )
					BindAverage( "g_tColor3", "AverageColor3" );

				// Older materials use unsuffixed names for the second layer's border.
				CopyFeature( "F_BLEND_EFFECTS", "F_BLEND_EFFECTS_2" );
				CopyFeature( "F_BORDER_BLEND_MODE", "F_BORDER_BLEND_MODE_2" );
				CopyFeature( "F_BORDER_ROUGHNESS", "F_BORDER_ROUGHNESS_2" );
			}
		}

		void CopyFeature( string alias, string name )
		{
			var value = material.GetFeature( alias );
			if ( value != 0 && material.GetFeature( name ) == 0 ) material.SetFeature( name, value );
		}

		if ( shader != "csgo_vertexlitgeneric.vfx" ) return;

		var mode = material.GetFeature( "F_DETAIL_TEXTURE" );
		if ( mode == 0 ) return;

		// Mode 4 combines overlay color (2) and detail normals (3).
		if ( mode is 1 or 2 or 4 && material.GetTexture( "g_tDetail" ) is null )
			mode = mode == 4 ? 3 : 0;
		if ( mode is 3 or 4 && material.GetTexture( "g_tNormalDetail" ) is null )
			mode = mode == 4 ? 2 : 0;
		material.SetFeature( "F_DETAIL_TEXTURE", mode );
	}

	internal override string ResolveShader( string shader ) => shader switch
	{
		"cables.vfx" => "shaders/cs2/cable.shader",
		"csgo_decalmodulate.vfx" => "shaders/cs2/decal_modulate.shader",
		"csgo_water.vfx" => "shaders/cs2/water_surface_animated.shader",
		"csgo_water_fancy.vfx" => "shaders/cs2/water_fancy.shader",
		"csgo_black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		"csgo_unlitgeneric.vfx" => "shaders/cs2/unlit_generic.shader",
		"csgo_character.vfx" => "shaders/cs2/character.shader",
		"csgo_weapon.vfx" => "shaders/cs2/weapon.shader",
		"csgo_weapon_sticker.vfx" => "shaders/cs2/weapon_sticker.shader",
		"csgo_simple_liquid.vfx" => "shaders/cs2/simple_liquid.shader",
		"csgo_simple.vfx" => "shaders/cs2/simple_surface.shader",
		"csgo_complex.vfx" => "shaders/cs2/complex_surface.shader",
		"csgo_environment.vfx" => "shaders/cs2/environment.shader",
		"csgo_environment_blend.vfx" => "shaders/cs2/environment_blend.shader",
		"csgo_effects.vfx" => "shaders/cs2/effects.shader",
		"csgo_foliage.vfx" => "shaders/cs2/foliage.shader",
		"csgo_glass.vfx" => "shaders/cs2/glass.shader",
		"csgo_static_overlay.vfx" => "shaders/cs2/static_overlay.shader",
		"csgo_simple_3layer_parallax.vfx" => "shaders/cs2/simple_3layer_parallax.shader",
		"csgo_simple_2way_blend.vfx" => "shaders/cs2/simple_2way_blend.shader",
		"csgo_vertexlitgeneric.vfx" => "shaders/cs2/vertexlit_generic.shader",
		"csgo_lightmappedgeneric.vfx" => "shaders/cs2/lightmapped_generic.shader",
		_ => base.ResolveShader( shader )
	};
}
