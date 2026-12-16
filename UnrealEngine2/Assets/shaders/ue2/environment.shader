#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

Feature( F_RENDER_BACKFACES, 0..1, "Rendering" );
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_UE2_BLEND, 0..7( 0="Overwrite", 1="Modulate", 2="Alpha", 3="Alpha Modulate", 4="Translucent", 5="Darken", 6="Brighten", 7="Invisible" ), "Blending" );
Feature( F_UE2_WRITE_DEPTH, 0..1, "Depth" );
Feature( F_UE2_CUBE, 0..1, "Environment Map" );

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
int g_nDiffuseInput < Default( 0 ); >;
#define MATERIAL_CONTROLLED_BACKFACES 1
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
	float2 vOpacityUV : TEXCOORD16;
	float3 vReflection : TEXCOORD15;
	float2 vOverlayUV : TEXCOORD20;
	float2 vMaskUV : TEXCOORD18;
	float vMaskAlpha : TEXCOORD17;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"
#include "opacity.slangh"
#include "uv_motion.slangh"
bool g_bBitmapCoordinates < Default( 0 ); >;
float4 g_vSpecularUV < Default4( 1, 1, 0, 0 ); >;
float2 g_vSpecularScroll < Default2( 0, 0 ); >;
bool g_bUseDiffuseMaskUV < Default( 0 ); >;
bool g_bCameraSpace < Default( 1 ); >;

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	float2 opacityUV;
	float2 uv = i.vTexCoord;
	MaterialUVs( uv, i.vTexCoord, opacityUV );
	float2 lightUV = i.vTexCoord;
	if ( g_bMoveIllumination ) i.vTexCoord = uv;
	float2 overlayUV = i.vTexCoord;
	if ( g_nDiffuseInput == 3 ) i.vTexCoord = uv;
	PS_INPUT o = VS_SharedStandardProcessing( i );
	o.vOverlayUV = overlayUV;
	o.vIlluminationUV = o.vTextureCoords.xy;
	if ( g_bMoveIllumination ) o.vIlluminationUV = lightUV;
	o.vOpacityUV = OpacityUV( opacityUV );
	o.vMaskUV = g_bUseDiffuseMaskUV ? o.vTextureCoords.xy : uv;
	if ( g_bBitmapCoordinates )
	{
		o.vReflection = float3( uv * g_vSpecularUV.xy + g_vSpecularUV.zw + g_flTime * g_vSpecularScroll, 0 );
	}
	else
	{
		float3 direction = reflect( normalize( o.vPositionWs - g_vCameraPositionWs ), normalize( o.vNormalWs ) );
		// The fixed-function texture stage generates a reflection vector at each vertex.
		if ( g_bCameraSpace )
		{
			float3 right = cross( g_vCameraDirWs, g_vCameraUpDirWs );
			o.vReflection = float3( dot( direction, right ), dot( direction, g_vCameraUpDirWs ), dot( direction, g_vCameraDirWs ) );
		}
		else
		{
			o.vReflection = direction * float3( 1, -1, 1 );
		}
	}
	o.vMaskAlpha = i.vMeshColor.a;
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
int g_nEnvironmentMode < Default( 0 ); >;
#include "blendstate.slangh"
#define COLOR_SAMPLER_DEFINED
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#include "sbox/standard_pixel_processing.slangh"
#include "frames.slangh"
#include "detail.slangh"
bool g_bUseDetail < Default( 0 ); >;
#include "opacity.slangh"
StaticCombo( S_UE2_CUBE, F_UE2_CUBE, Sys( ALL ) );
#if S_UE2_CUBE
	CreateInputTextureCube( EnvironmentCube, Srgb, 8, "", "_cube", "Environment Map", Default4( 1, 1, 1, 1 ) );
	TextureCube g_tEnvironmentCube < Channel( RGBA, Box( EnvironmentCube ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	SamplerState g_sCube < Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
#else
	CreateInputTexture2D( Environment, Srgb, 8, "", "_env", "Environment Map", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tEnvironment < Channel( RGBA, Box( Environment ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#endif
#include "layer_mask.slangh"
#include "combine_stage.slangh"
#include "combiner.slangh"
#include "lightmap.slangh"
#include "illumination.slangh"
float3 g_vEnvironmentTint < Default3( 1, 1, 1 ); >;
bool g_bVertexSpecular < Default( 0 ); >;
bool g_bReflectSecond < Default( 0 ); >;
CreateInputTexture2D( BaseColor, Srgb, 8, "", "_base", "Diffuse", Default4( 1, 1, 1, 1 ) );
Texture2D g_tBaseColor < Channel( RGBA, Box( BaseColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
CreateInputTexture2D( SpecularityMask, Linear, 8, "", "_specmask", "Specular", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSpecularityMask < Channel( RGBA, Box( SpecularityMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
float g_flAlphaRef < Default( -1.0 ); >;

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	int mode = g_nEnvironmentMode;
	bool specular = mode >= 1 && mode <= 3;
	#if S_UE2_CUBE
		float4 env = g_tEnvironmentCube.Sample( g_sCube, i.vReflection );
	#else
		float4 env = specular && g_bVertexSpecular ? i.vVertexColor : Tex2DS( g_tEnvironment, g_sAniso, i.vReflection.xy );
	#endif
	if ( specular && any( g_vEnvironmentTint != 1 ) )
		env.rgb = SrgbGammaToLinear( saturate( SrgbLinearToGamma( env.rgb ) * g_vEnvironmentTint ) );
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	#if S_TRANSLUCENT
		surface.flOpacity *= g_flOpacityScale;
	#endif
	if ( mode != 0 )
	{
		float4 diffuse;
		if ( g_nDiffuseInput == 1 )
			diffuse = SampleFrame( g_sAniso, i.vTextureCoords.xy );
		else if ( g_nDiffuseInput >= 2 && specular )
		{
			bool overlay = g_nDiffuseInput == 3;
			float2 secondUV = overlay ? i.vOverlayUV : i.vTextureCoords.xy;
			diffuse = CombineLayers( i.vTextureCoords.xy, secondUV, i.vMaskAlpha.xxxx, overlay ? 7 : 1 );
		}
		else
			diffuse = Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy );
		if ( mode != 6 && g_bUseDetail ) diffuse = ApplyDetail( diffuse, i.vTextureCoords.xy );

		if ( mode >= 4 )
		{
			diffuse.rgb = SrgbLinearToGamma( diffuse.rgb );
			env.rgb = SrgbLinearToGamma( env.rgb );
			float4 a = g_bReflectSecond ? diffuse : env;
			float4 b = g_bReflectSecond ? env : diffuse;
			float mask = g_flMaskSource == 1 ? b.a : a.a;
			if ( mode == 5 || (mode == 6 && g_flColorOperation == 5 && g_flMaskSource == 3) )
				mask = LayerMask( i.vMaskUV );
			diffuse = CombineStage( a, b, g_bInvertMask ? 1 - mask : mask, g_flColorOperation, g_flAlphaOperation, g_flModulate );
			diffuse.rgb = SrgbGammaToLinear( diffuse.rgb );
			if ( mode == 6 )
			{
				env.rgb = diffuse.rgb * Tex2DS( g_tSpecularityMask, g_sAniso, i.vMaskUV ).a;
				diffuse = Tex2DS( g_tBaseColor, g_sAniso, i.vMaskUV );
				if ( g_bUseDetail ) diffuse = ApplyDetail( diffuse, i.vMaskUV );
			}
		}
		else if ( mode == 2 )
			env.rgb *= diffuse.a;
		else if ( mode == 3 )
			env.rgb *= Tex2DS( g_tSpecularityMask, g_sAniso, i.vMaskUV ).a;

		surface = CalculateDiffuseAndSpecularFromAlbedoAndMetalness( surface, diffuse.rgb * i.vVertexColor.rgb, 0 );
		if ( specular || mode == 6 ) surface.vEmissive = env.rgb;
		if ( specular ) ApplyIllumination( surface, diffuse, i.vIlluminationUV, i.vTextureCoords.xy );
		surface.flOpacity *= SampleOpacity( i.vOpacityUV, diffuse.a );
		if ( surface.flOpacity <= g_flAlphaRef ) discard;
	}
	else
	{
		surface = CalculateDiffuseAndSpecularFromAlbedoAndMetalness( surface, env.rgb * i.vVertexColor.rgb, 0 );
	}
	#if !S_MODE_DEPTH
		ApplyBspLightmap( surface, i.vTextureCoords.zw );
	#endif
	return PS_FinalCombiner( surface );
}

#endif // PS
