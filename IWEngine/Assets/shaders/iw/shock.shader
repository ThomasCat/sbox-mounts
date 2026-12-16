// HEADER: Description = "Infinity Ward engine shell shock: the frame with one kept from before laid over it, and white";
// HEADER: DevShader = true;

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float2 vTexCoord : TEXCOORD0;
	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xy, 0.0f, 1.0f );
	o.vTexCoord = i.vTexCoord;
	return o;
}

#include "sbox/post/common.slangh"
#include "sbox/post/functions.slangh"

Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;
Texture2D g_tKept < Attribute( "KeptBuffer" ); SrgbRead( false ); >;
float g_flFrame < Attribute( "Frame" ); Default( 1 ); >;
float g_flKept < Attribute( "Kept" ); Default( 0 ); >;
float g_flWhite < Attribute( "White" ); Default( 0 ); >;

float3 ToStored( float3 c ) { c = max( c, 0 ); return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( c, 1.0 / 2.4 ) - 0.055; }
float3 ToLinear( float3 c ) { c = max( c, 0 ); return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

// The game adds the two up in stored colour, and the white with them.
[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = ( i.vPositionSs.xy - g_vViewportOffset ) * g_vInvViewportSize;
	float4 frame = g_tColorBuffer.SampleLevel( g_sPointClamp, uv, 0 );
	float3 kept = saturate( ToStored( g_tKept.SampleLevel( g_sBilinearClamp, uv, 0 ).rgb ) );
	return float4( ToLinear( saturate( saturate( ToStored( frame.rgb ) ) * g_flFrame + kept * g_flKept + g_flWhite ) ), frame.a );
}
