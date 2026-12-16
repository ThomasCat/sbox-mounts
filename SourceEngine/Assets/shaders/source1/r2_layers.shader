// HEADER: Description = "Titanfall 2 layered UnlitTwoTexture: two tinted, fresnel-weighted textures added, the second optionally a sky cubemap";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Feature( F_TRANSLUCENT, 0..1, "Rendering" );
Feature( F_ADDITIVE, 0..1, "Rendering" );
Feature( F_DOUBLE_SIDED, 0..1, "Rendering" );
Feature( F_TEXTURE2_CUBE, 0..1, "Rendering" );
FeatureRule( Requires1( F_ADDITIVE, F_TRANSLUCENT ), "Additive requires translucency" );

#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	return FinalizeVertex( ProcessVertex( v ) );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ADDITIVE, F_ADDITIVE, Sys( ALL ) );
DynamicComboRule( Requires1( S_ADDITIVE, S_TRANSLUCENT ) );
StaticCombo( S_TEXTURE2_CUBE, F_TEXTURE2_CUBE, Sys( ALL ) );

#if S_ADDITIVE
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
	RenderState( DepthWriteEnable, false );
#elif S_TRANSLUCENT
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#endif

RenderState( CullMode, F_DOUBLE_SIDED ? NONE : BACK );

SamplerState g_sTexture < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", "Layers", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( Texture2, Srgb, 8, "None", "_color", "Layers", Default4( 0, 0, 0, 1 ) );
CreateInputTextureCube( Texture2Cube, Srgb, 8, "None", "_cube", "Layers", Default4( 0, 0, 0, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tTexture2 < Channel( RGBA, Box( Texture2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
TextureCube g_tTexture2Cube < Channel( RGBA, Box( Texture2Cube ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

float3 g_vLayer1Color < Default3( 1, 1, 1 ); >;
float3 g_vLayer2Color < Default3( 1, 1, 1 ); >;
// Sharpness, strength facing the view, strength at grazing angles.
float3 g_vLayer1Fresnel < Default3( 1, 1, 1 ); >;
float3 g_vLayer2Fresnel < Default3( 1, 1, 1 ); >;

float Fresnel( float3 fresnel, float facing )
{
	return lerp( fresnel.y, fresnel.z, pow( facing, fresnel.x ) );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	#if S_MODE_DEPTH
		return float4( 0, 0, 0, 1 );
	#else
		float3 world = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
		// The game samples the sky along the camera-relative position (unlittwotexture_vs40's TEXCOORD7).
		float3 view = normalize( world - g_vCameraPositionWs );
		float facing = saturate( abs( dot( normalize( i.vNormalWs ), view ) ) );
		float2 uv = i.vTextureCoords.xy;
		#if S_TEXTURE2_CUBE
			float3 layer2 = g_tTexture2Cube.Sample( g_sTexture, view ).rgb;
		#else
			float3 layer2 = g_tTexture2.Sample( g_sTexture, uv ).rgb;
		#endif
		float3 color = g_tColor.Sample( g_sTexture, uv ).rgb * g_vLayer1Color * Fresnel( g_vLayer1Fresnel, facing )
			+ layer2 * g_vLayer2Color * Fresnel( g_vLayer2Fresnel, facing );
		if ( g_bFogEnabled )
		{
			#if S_ADDITIVE
				color *= Fog::Transmittance( world, i.vPositionSs.xy );
			#else
				color = Fog::Apply( world, i.vPositionSs.xy, color );
			#endif
		}
		// Translucent layers are added over what's behind them (premultiplied, nothing covered).
		return float4( color, S_TRANSLUCENT ? 0 : 1 );
	#endif
}
#endif
