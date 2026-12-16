// HEADER: Description = "World at War sky: one layer of a sky that is a model";

#include "sbox/pass.slangh"

Feature( F_TRANSLUCENT, 0..1, "Transparency" );
Feature( F_ADDITIVE, 0..1, "Transparency" );

Mode( Forward );

#include "sbox/system.slangh"
#include "sbox/shading.slangh"
#include "sbox/math.slangh"

struct VertexInput
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	float3 vRay : TEXCOORD0;
	float2 vTexCoord : TEXCOORD1;
	float4 vColor : COLOR0;
	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

#if ( PROGRAM == VFX_PROGRAM_VS )

// how far it slides in a second, in its own widths and heights
float2 g_vSlide < Default2( 0, 0 ); >;

[shader( "vertex" )] PixelInput MainVs( const VertexInput v )
{
	PixelInput o;
	// the sky stays about the eye, and behind everything there is
	o.vRay = v.vPositionOs.xyz;
	o.vPositionPs = Position3WsToPs( g_vCameraPositionWs + v.vPositionOs.xyz );
	o.vPositionPs.z = 0;
	o.vTexCoord = v.vTexCoord + g_vSlide * g_flTime;
	o.vColor = v.vColor;
	return o;
}

#endif

#if ( PROGRAM == VFX_PROGRAM_PS )

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ADDITIVE, F_ADDITIVE, Sys( ALL ) );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

// the same fog as iw3/surface.hlsl, and its colour as it is stored
float4 g_vLowFog < Attribute( "IWLowFog" ); Default4( 0, 0, 0, 0 ); >;
float3 g_vLowFogColor < Attribute( "IWLowFogColor" ); Default3( 0, 0, 0 ); >;

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
#if S_ADDITIVE
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
#elif S_TRANSLUCENT
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif

float3 ToStored( float3 c ) { c = max( c, 0 ); return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( c, 1.0 / 2.4 ) - 0.055; }
float3 ToLinear( float3 c ) { c = max( c, 0 ); return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = g_tColor.Sample( g_sWrap, i.vTexCoord );
	color.rgb = ToStored( color.rgb ) * i.vColor.rgb;
	color.a *= i.vColor.a;

	// the game fogs its sky as it would a thing 7700 units off
	float left = 1;
	if ( g_vLowFog.y > 0 && g_vLowFog.x > 0 )
	{
		float3 ray = normalize( i.vRay ) * 7700;
		float way = 7700 * exp2( -( g_vCameraPositionWs.z - g_vLowFog.z ) * g_vLowFog.x );
		float climb = g_vLowFog.x * ray.z + 0.000001;
		if ( abs( ray.z ) > 0.01 ) way *= ( 1 - exp2( -climb ) ) / climb;
		left = min( exp2( ( g_vLowFog.w - way ) * g_vLowFog.y ), 1 );
	}

	#if S_ADDITIVE
		return float4( ToLinear( color.rgb * color.a * left ), 1 );
	#else
		return float4( ToLinear( lerp( g_vLowFogColor, color.rgb, left ) ), color.a );
	#endif
}

#endif
