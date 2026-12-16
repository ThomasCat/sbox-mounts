// HEADER: Description = "Infinity Ward engine film grading and glow: desaturation, contrast, brightness, a tint from dark through middle to light, and a soft glow around what is bright";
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
float g_flDesaturation < Attribute( "Desaturation" ); Default( 0 ); >;
float g_flDesaturationDark < Attribute( "DesaturationDark" ); Default( 0 ); >;
float g_flContrast < Attribute( "Contrast" ); Default( 1 ); >;
float g_flBrightness < Attribute( "Brightness" ); Default( 0 ); >;
float3 g_vDarkTint < Attribute( "DarkTint" ); Default3( 1, 1, 1 ); >;
float3 g_vMediumTint < Attribute( "MediumTint" ); Default3( 1, 1, 1 ); >;
float3 g_vLightTint < Attribute( "LightTint" ); Default3( 1, 1, 1 ); >;
float g_flFilm < Attribute( "Film" ); Default( 1 ); >;
float g_flGlowCutoff < Attribute( "GlowCutoff" ); Default( 0.5 ); >;
float g_flGlowIntensity < Attribute( "GlowIntensity" ); Default( 0 ); >;
float g_flGlowDesaturation < Attribute( "GlowDesaturation" ); Default( 0 ); >;
float g_flGlowRadius < Attribute( "GlowRadius" ); Default( 6 ); >;
// whether the glow is worked out in true brightness, as it is since Modern Warfare 2, or in stored colour, as before it
float g_flGlowTrue < Attribute( "GlowTrue" ); Default( 0 ); >;

float3 ToStored( float3 c ) { c = max( c, 0 ); return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( c, 1.0 / 2.4 ) - 0.055; }
float3 ToLinear( float3 c ) { c = max( c, 0 ); return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

// The game grades the finished picture in stored colour: by how bright each pixel is it washes out some colour (or, below
// nothing, deepens it) and tints it on a curve from dark to light that leans towards the middle tint, then it stretches the
// result about middle grey.
float3 Film( float3 c )
{
	if ( g_flFilm < 0.5 ) return c;
	float brightness = dot( c, float3( 0.299, 0.587, 0.114 ) );
	float3 washed = lerp( c, brightness.xxx, lerp( g_flDesaturationDark, g_flDesaturation, brightness ) );
	float3 tint = lerp( lerp( g_vDarkTint, g_vMediumTint, brightness ), lerp( g_vMediumTint, g_vLightTint, brightness ), brightness );
	return g_flContrast * washed * tint + 0.5 * ( 1 - g_flContrast ) + g_flBrightness;
}

// The game's glow. It takes the picture at 640 by 480 in blocks of two by two, keeps of each block only how far it is
// brighter than the cutoff, stretched back to a full range and graded as the picture is, softens that by the glow's
// radius (in pixels of the 640 by 480 screen) and adds it to the finished picture. Up to that adding, which is in stored
// colour, the later games read, grade and soften in true brightness. Here the blocks are read from the frame's own smaller copies, so
// a small bright point spreads into a soft spot and not into a pattern of copies.
float3 GlowBlock( float2 uv, float lod )
{
	// the game glows from its finished frame, which never passes white; a frame that does (the engine's emissive
	// surfaces, such as the physgun's) would otherwise glow many times over
	float3 c = g_tColorBuffer.SampleLevel( g_sBilinearClamp, uv, lod ).rgb;
	c = saturate( g_flGlowTrue > 0.5 ? c : ToStored( c ) );
	float brightness = dot( c, float3( 0.299, 0.587, 0.114 ) );
	float cutoff = g_flGlowTrue > 0.5 ? ToLinear( g_flGlowCutoff.xxx ).x : g_flGlowCutoff;
	// the game lets the grading pass white here and only cuts off the block as a whole; its night vision is made by that
	float3 graded = Film( c );
	graded = lerp( graded, dot( graded, float3( 0.299, 0.587, 0.114 ) ).xxx, g_flGlowDesaturation );
	return saturate( saturate( brightness - cutoff ) * graded / max( 1 - cutoff, 0.001 ) );
}

float3 Glow( float2 uv )
{
	if ( g_flGlowIntensity <= 0 ) return 0;
	float height = 1 / g_vInvViewportSize.y;
	// a block is two of the game's 480 lines; the blur's steps are half its radius apart
	float block = height / 240;
	float lod = max( log2( block ), 0 );
	float2 pixel = g_vInvViewportSize;
	float spacing = max( g_flGlowRadius * 0.5 * height / 480, 1 );
	float3 sum = 0;
	float weights = 0;

	// a wide glow, as night vision's, would leave gaps between the steps below and show a bright point as a grid of dots:
	// it is taken in finer steps over the same reach, each read from the copy of the frame as coarse as the step
	if ( g_flGlowRadius > 10 )
	{
		const int reach = 8;
		float fine = spacing * 2 / reach;
		float fineLod = max( log2( fine ), lod );
		[loop] for ( int v = -reach; v <= reach; v++ )
		[loop] for ( int u = -reach; u <= reach; u++ )
		{
			float2 off = float2( u, v ) * 2 / reach;
			float weight = exp( -0.5 * dot( off, off ) );
			sum += weight * GlowBlock( uv + float2( u, v ) * fine * pixel, fineLod );
			weights += weight;
		}
		sum /= weights;
		return ( g_flGlowTrue > 0.5 ? ToStored( sum ) : sum ) * g_flGlowIntensity;
	}

	[unroll] for ( int y = -2; y <= 2; y++ )
	[unroll] for ( int x = -2; x <= 2; x++ )
	{
		float weight = exp( -0.5 * ( x * x + y * y ) );
		float2 at = uv + float2( x, y ) * spacing * pixel;
		float2 quarter = spacing * 0.25 * pixel;
		float3 cell = GlowBlock( at + float2( -quarter.x, -quarter.y ), lod ) + GlowBlock( at + float2( quarter.x, -quarter.y ), lod )
			+ GlowBlock( at + float2( -quarter.x, quarter.y ), lod ) + GlowBlock( at + float2( quarter.x, quarter.y ), lod );
		sum += weight * cell * 0.25;
		weights += weight;
	}
	sum /= weights;
	return ( g_flGlowTrue > 0.5 ? ToStored( sum ) : sum ) * g_flGlowIntensity;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = ( i.vPositionSs.xy - g_vViewportOffset ) * g_vInvViewportSize;
	float4 frame = g_tColorBuffer.SampleLevel( g_sPointClamp, uv, 0 );
	// the game grades a frame that never passes white. Brighter than that, the tint would run on past its light end and
	// turn white-hot things, such as the physgun's beam, purple
	float3 graded = saturate( Film( saturate( ToStored( frame.rgb ) ) ) );
	return float4( ToLinear( saturate( graded + Glow( uv ) ) ), frame.a );
}
