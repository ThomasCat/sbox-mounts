// HEADER: Description = "Source 1 unlit two-texture model base pass";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Feature( F_RENDER_BACKFACES, 0..1, "Rendering" );
Feature( F_ADDITIVE_BLEND, 0..1, "Blending" );
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_SOURCE_ALPHA_BLEND, 0..1, "Source 1" );
Feature( F_SOURCE_ALPHA_WRITE, 0..1, "Source 1" );
Feature( F_SOURCE_SCREEN_OVERLAY, 0..1, "Source 1" );
Feature( F_SOURCE_IGNORE_Z, 0..1, "Source 1" );
Feature( F_SOURCE_TEXTURE_ANIMATION, 0..1, "Source 1" );
Feature( F_SOURCE_PROXIES, 0..1, "Source 1" );
FeatureRule( Requires1( F_ADDITIVE_BLEND, F_TRANSLUCENT ), "Additive requires blending" );
FeatureRule( Requires1( F_SOURCE_ALPHA_BLEND, F_TRANSLUCENT ), "Alpha blending requires translucency" );

#define CUSTOM_MATERIAL_INPUTS
StaticCombo( S_SOURCE_SCREEN_OVERLAY, F_SOURCE_SCREEN_OVERLAY, Sys( ALL ) );
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	nointerpolation float flSourceFrame : TEXCOORD16;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
#include "frames.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	#if S_SOURCE_SCREEN_OVERLAY
		PixelInput i = (PixelInput)0;
		i.vPositionPs = float4( v.vPositionOs.xy, 0, 1 );
		i.vTextureCoords.xy = v.vTexCoord;
		i.vVertexColor = 1;
		i.flSourceFrame = SourceFrame();
		return i;
	#endif
	PixelInput world = ProcessVertex( v );
	world.vVertexColor.rgb = world.vVertexColor.rgb > 1
		? world.vVertexColor.rgb : pow( max( world.vVertexColor.rgb, 0 ), 2.2 );
	world.flSourceFrame = SourceFrame();
	return FinalizeVertex( world );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
bool g_bSourceAlphaBlend < Default( 0 ); >;
bool g_bSourceAdditive < Default( 0 ); >;
#define BLEND_MODE_ALREADY_SET
#define DEPTH_STATE_ALREADY_SET
#define CULL_MODE_ALREADY_SET
#include "sbox/pixel.slangh"
#include "uv.hlsl"
#include "frames.hlsl"

RenderState( DepthEnable, !F_SOURCE_IGNORE_Z );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, !F_TRANSLUCENT && !F_SOURCE_IGNORE_Z );
RenderState( BlendEnable, F_TRANSLUCENT );
RenderState( CullMode, F_RENDER_BACKFACES ? NONE : BACK );
BoolAttribute( translucent, F_TRANSLUCENT != 0 );
RenderState( SrcBlend, F_SOURCE_ALPHA_BLEND ? SRC_ALPHA : ONE );
RenderState( DstBlend, F_ADDITIVE_BLEND ? ONE : F_SOURCE_ALPHA_BLEND ? INV_SRC_ALPHA : ZERO );
RenderState( SrcBlendAlpha, ONE );
RenderState( DstBlendAlpha, INV_SRC_ALPHA );
RenderState( ColorWriteEnable0, F_SOURCE_ALPHA_WRITE ? RGBA : RGB );
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

SamplerState g_sColor < Attribute( "g_tColorSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sTexture2 < Attribute( "g_tTexture2Sampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( SourceColor, Srgb, 8, "None", "_color", "Source 1", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( SourceTexture2, Srgb, 8, "None", "_color", "Source 1", Default4( 1, 1, 1, 1 ) );
#if S_SOURCE_TEXTURE_ANIMATION
	Texture2DArray g_tColor < Channel( RGBA, Box( SourceColor ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
#else
	Texture2D g_tColor < Channel( RGBA, Box( SourceColor ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
#endif
Texture2D g_tTexture2 < Channel( RGBA, Box( SourceTexture2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

float3 g_vSourceColorTint < Default3( 1, 1, 1 ); >;
float g_flSourceAlpha < Default( 1 ); >;
float3 g_vSourceBaseTransformU < Default3( 1, 0, 0 ); >;
float3 g_vSourceBaseTransformV < Default3( 0, 1, 0 ); >;
float3 g_vSourceTexture2TransformU < Default3( 1, 0, 0 ); >;
float3 g_vSourceTexture2TransformV < Default3( 0, 1, 0 ); >;
float3 g_vSourceBaseScroll < Default3( 0, 0, 1 ); >;
float3 g_vSourceTexture2Scroll < Default3( 0, 0, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	#if S_MODE_DEPTH
		return float4( 0, 0, 0, 1 );
	#else
		float2 uv = SourceUv( i.vTextureCoords.xy, g_vSourceBaseTransformU, g_vSourceBaseTransformV, g_vSourceBaseScroll, g_vSourceBaseProxyU, g_vSourceBaseProxyV );
		float2 uv2 = SourceUv( i.vTextureCoords.xy, g_vSourceTexture2TransformU, g_vSourceTexture2TransformV, g_vSourceTexture2Scroll, g_vSourceTexture2ProxyU, g_vSourceTexture2ProxyV );
		float4 color = g_tColor.Sample( g_sColor, SourceFrameUv( uv, i.flSourceFrame ) )
			* g_tTexture2.Sample( g_sTexture2, uv2 )
			* float4( SourceProxyVector( g_vSourceColorTint, g_vSourceColorTintProxy ), saturate( SourceProxyScalar( g_flSourceAlpha, g_flSourceAlphaProxy ) ) ) * i.vVertexColor;
		if ( !g_bSourceAlphaBlend ) color.a = 1;
		if ( !S_SOURCE_SCREEN_OVERLAY && g_bFogEnabled )
		{
			float3 world = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
			if ( g_bSourceAdditive )
				color.rgb *= Fog::Transmittance( world, i.vPositionSs.xy );
			else
				color.rgb = Fog::Apply( world, i.vPositionSs.xy, color.rgb );
		}
		return color;
	#endif
}
#endif
