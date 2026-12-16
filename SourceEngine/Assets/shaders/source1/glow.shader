// HEADER: Description = "Source 1 sprite glow";

#include "sbox/pass.slangh"
Mode( Forward );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	float4 Position : SV_Position;
	float2 UV : TEXCOORD0;
	float4 Color : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/instancing.slangh"

float2 g_vSize < Attribute( "GlowSize" ); >;
int g_nMode < Attribute( "GlowMode" ); >;
float4 g_vTint < Attribute( "GlowTint" ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	float3 center = mul( GetTransformMatrix( v.nInstanceTransformID ), float4( 0, 0, 0, 1 ) );
	float distance = max( length( center - g_vCameraPositionWs ), 1.0 );
	float radius = g_nMode == 9 ? 2400 : 1200;
	float fade = g_nMode == 0 ? g_vTint.a : saturate( radius * radius / (distance * distance) );
	float2 size = g_nMode == 3 ? g_vSize * (distance / 200) : g_vSize;

	PixelInput i;
	i.UV = v.vTexCoord;
	i.Position = Position3WsToPs( center );
	i.Position.xy += (i.UV - 0.5) * size * float2( g_matViewToProjection[0][0], -g_matViewToProjection[1][1] );
	// Test at the near edge of the halo so foreground objects mask it without slicing it at its source.
	float front = max( g_flNearPlane, i.Position.w - 0.5 * min( size.x, size.y ) );
	float4 depth = Position3VsToPs( float3( 0, 0, -front ) );
	i.Position.z = (depth.z / depth.w) * i.Position.w;
	i.Color = g_vTint;
	i.Color.rgb *= fade;
	return i;
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
BoolAttribute( translucent, true );
BoolAttribute( DoNotCastShadows, true );
RenderState( DepthEnable, true );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, ONE );
Texture2D g_tColor < Attribute( "GlowTexture" ); SrgbRead( true ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return g_tColor.Sample( g_sBilinearClamp, i.UV ) * i.Color;
}
#endif
