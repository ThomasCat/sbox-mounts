#ifndef SOURCE1_ALPHA_HLSL
#define SOURCE1_ALPHA_HLSL
#include "proxies.hlsl"

float g_flSourceAlpha < Default( 1 ); >;
float4 g_vSourceAlphaSine < Default4( 0, 0, 0, 0 ); >;

float SourceAlpha()
{
	if ( g_vSourceAlphaSine.x != 0 )
	{
		float phase = fmod( g_flTime - g_vSourceAlphaSine.y, g_vSourceAlphaSine.x ) / g_vSourceAlphaSine.x;
		float wave = sin( phase * 6.283185307179586 ) * 0.5 + 0.5;
		return saturate( lerp( g_vSourceAlphaSine.z, g_vSourceAlphaSine.w, wave ) );
	}
	return saturate( SourceProxyScalar( g_flSourceAlpha, g_flSourceAlphaProxy ) );
}

#endif
