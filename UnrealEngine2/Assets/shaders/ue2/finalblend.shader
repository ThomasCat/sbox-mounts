#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

Feature( F_RENDER_BACKFACES, 0..1, "Rendering" );
Feature( F_UE2_BLEND, 0..7( 0="Overwrite", 1="Modulate", 2="Alpha", 3="Alpha Modulate", 4="Translucent", 5="Darken", 6="Brighten", 7="Invisible" ), "Blending" );
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_UE2_LAYERS, 0..2( 0="Bitmap", 1="Two layers", 2="Texture stages" ), "Material Inputs" );
Feature( F_UE2_WRITE_DEPTH, 0..1, "Depth" );

#define MATERIAL_CONTROLLED_BACKFACES 1
#define ENABLE_NORMAL_MAPS
#define S_SPECULAR 1
#define S_SPECULAR_CUBE_MAP 1
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#define S_ALPHA_TEST 0
#define S_UV2_DEFAULT_FOR_AO 0
#if !S_MODE_DEPTH
#define S_UV2 1
#endif
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT {
	#include "sbox/standard_vertex_input.slangh"
	float4 vMeshColor : COLOR0 < Semantic( Color ); >;
};
struct PS_INPUT {
	float2 vIlluminationUV : TEXCOORD19;
	#include "sbox/standard_pixel_input.slangh"
	float4 vCombinerColor : TEXCOORD14;
	float2 vSecondLayerUV : TEXCOORD16;
	float2 vOpacityUV : TEXCOORD15;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"

#include "opacity.slangh"

#include "uv_motion.slangh"

bool g_bMoveSecondLayer < Default( 0 ); >;
bool g_bSecondRotation < Default( 0 ); >;
float4 g_vSecondRotation < Default4( 0, 0, 0, 0 ); >;
float2 g_vSecondPivot < Default2( 0, 0 ); >;
float4 g_vSecondInput < Default4( 1, 1, 0, 0 ); >;
float2 g_vSecondScroll < Default2( 0, 0 ); >;

float4 g_vOuterRotation < Default4( 0, 0, 0, 0 ); >;
float2 g_vOuterPivot < Default2( 0, 0 ); >;
bool g_bVertexLighting < Default( 0 ); >;

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	float2 opacityUV;
	float2 uv = i.vTexCoord;
	if ( any( g_vOuterRotation.xyz != 0 ) )
		uv = RotateUV( uv, g_vOuterRotation, g_vOuterPivot );
	MaterialUVs( uv, i.vTexCoord, opacityUV );
	float2 secondUV = uv;
	if ( g_bMoveSecondLayer )
	{
		secondUV = i.vTexCoord;
		i.vTexCoord = uv;
	}
	if ( g_bSecondRotation )
		secondUV = RotateUV( uv * g_vSecondInput.xy + g_vSecondInput.zw + g_flTime * g_vSecondScroll, g_vSecondRotation, g_vSecondPivot );
	float2 lightUV = i.vTexCoord;
	if ( g_bMoveIllumination ) i.vTexCoord = uv;
	PS_INPUT o = VS_SharedStandardProcessing( i );
	if ( g_bVertexLighting ) o.vVertexColor.rgb *= SrgbGammaToLinear( i.vMeshColor.rgb );
	o.vIlluminationUV = o.vTextureCoords.xy;
	if ( g_bMoveIllumination ) o.vIlluminationUV = lightUV;
	o.vCombinerColor = i.vMeshColor;
	o.vSecondLayerUV = secondUV;
	o.vOpacityUV = OpacityUV( opacityUV );
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_UE2_LAYERS, F_UE2_LAYERS, Sys( ALL ) );
#include "blendstate.slangh"

#define COLOR_SAMPLER_DEFINED
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#include "sbox/samplers.slangh"
SamplerState g_sBitmap < Attribute( "UE2BitmapSampler" ); Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;
#include "sbox/standard_pixel_processing.slangh"

#include "illumination.slangh"
#include "lightmap.slangh"
int g_nCombiner < Default( 0 ); >;
int g_nAnimatedLayer < Default( 0 ); >;
#include "frames.slangh"
#if S_UE2_LAYERS
	#include "layer_mask.slangh"
	#include "combine_stage.slangh"
	#include "combiner.slangh"
#else
	#include "detail.slangh"
#endif
#include "opacity.slangh"
bool g_bVertexOpacity < Default( 0 ); >;
float g_flAlphaRef < Default( -1.0 ); >;

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	#if S_UE2_LAYERS
		float2 secondUV = g_nCombiner == 5 || g_nCombiner == 7 ? i.vSecondLayerUV : i.vTextureCoords.xy;
		float4 combined = CombineLayers( i.vTextureCoords.xy, secondUV, i.vCombinerColor, g_nCombiner );
	#else
		float4 combined;
		if ( g_nCombiner == 6 )
			combined = ApplyDetail( Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy ), i.vTextureCoords.xy );
		else if ( g_nAnimatedLayer != 0 )
			combined = SampleFrame( g_sBitmap, i.vTextureCoords.xy );
		else
			combined = Tex2DS( g_tColor, g_sBitmap, i.vTextureCoords.xy );
	#endif
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	#if S_TRANSLUCENT
		surface.flOpacity *= g_flOpacityScale;
	#endif
	surface = CalculateDiffuseAndSpecularFromAlbedoAndMetalness( surface, combined.rgb * i.vVertexColor.rgb, 0 );
	surface.flOpacity *= SampleOpacity( i.vOpacityUV, g_bVertexOpacity ? i.vCombinerColor.a : combined.a );
	ApplyIllumination( surface, combined, i.vIlluminationUV, i.vTextureCoords.xy );
	#if !S_MODE_DEPTH
		ApplyBspLightmap( surface, i.vTextureCoords.zw );
	#endif
	if ( surface.flOpacity <= g_flAlphaRef ) discard;
	return PS_FinalCombiner( surface );
}

#endif // PS
