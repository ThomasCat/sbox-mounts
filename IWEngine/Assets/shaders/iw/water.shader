// HEADER: Description = "Call of Duty water: a simulated sea's reflections over what lies beneath";
// Both games' water (wc_water), which their shaders draw the same way but for how light is kept: Call of Duty 4 works in
// stored colour, Modern Warfare 2 in true brightness. The height of the waves comes from Waves.cs, which runs the games'
// own simulation ahead of time. How far the water can be seen into is in the level's vertices: their alpha thins it out to nothing
// along a shore. World at War's has no simulated waves: a picture of ripples slides over it three ways at once.

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Feature( F_TRANSLUCENT, 0..1, "Transparency" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#define CUSTOM_MATERIAL_INPUTS
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )

#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	// the mesh's own colour: the engine's vertex colour is only the object's tint
	i.vColor = v.vColor;
	return FinalizeVertex( i );
}

#endif

#if ( PROGRAM == VFX_PROGRAM_PS )

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

#include "sbox/pixel.slangh"

BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

// the height of the waves, a picture of them after another
Texture2DArray g_tWaves < SrgbRead( false ); >;
SamplerState g_sWaves < Filter( MIN_MAG_MIP_LINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;
// how many points across the waves are, how many levels of detail they have, and how many pictures, all and in a second
float4 g_vWavesShape < Default4( 1, 1, 1, 0 ); >;

SamplerState g_sCube < Filter( MIN_MAG_MIP_LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
TextureCube g_tProbe < SrgbRead( false ); >;
float g_flHasProbe < Default( 0 ); >;
// whether the game's light is in stored colour
float g_flStored < Default( 0 ); >;
float3 g_vSunDirection < Default3( 0, 0, 1 ); >;
float3 g_vSunColor < Default3( 0, 0, 0 ); >;
float3 g_vWaterColor < Default3( 0.1, 0.1, 0.1 ); >;
// how much it mirrors seen straight on and edge on, the power the angle is raised to between them, and the sun's glint
float4 g_vEnvMapParms < Default4( 0.5, 0.9, 1, 1 ); >;

// World at War's ripples: whether there are any, how strong they are, and how many units a picture of them covers, or
// none where the surface says itself how it lies; then the three ways it slides, and how bright and how wide the sun's glint is
Texture2D g_tRipples < SrgbRead( false ); >;
SamplerState g_sRipples < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( WRAP ); >;
float3 g_vRipples < Default3( 0, 0, 0 ); >;
float4 g_vRippleSlides < Default4( 0, 0, 0, 0 ); >;
float2 g_vRippleSlide3 < Default2( 0, 0 ); >;
float2 g_vRippleSun < Default2( 0, 1 ); >;
// what they mirror of the sky and of the ground, where there is no more to go by; the open sea mirrors its sky alone
float3 g_vRippleSky < Default3( 0.5, 0.5, 0.5 ); >;
float3 g_vRippleGround < Default3( 0.5, 0.5, 0.5 ); >;

bool DrawingDepth()
{
	#ifdef SBOX_PASS_SLANGH
		return DepthNormals::WantsDepthNormals();
	#else
		return false;
	#endif
}

float3 ToStored( float3 c ) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( max( c, 0 ), 1.0 / 2.4 ) - 0.055; }
float3 ToLinear( float3 c ) { c = max( c, 0 ); return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

/// <summary>A linear colour with the fog over it, which Call of Duty 4 mixes in stored colour.</summary>
float3 Fogged( float3 world, float2 screen, float3 color )
{
	if ( g_flStored < 0.5 || Fog::GetWeight() <= 0 ) return Fog::Apply( world, screen, color );
	float4 fog = Fog::Calculate( world );
	return ApplyVolumetricFog( ToLinear( lerp( ToStored( color ), ToStored( fog.rgb ), fog.a * Fog::GetWeight() ) ), world, screen );
}

/// <summary>The height of the waves now, between the two pictures of them either side of it.</summary>
float Height( float2 uv, float level )
{
	float now = fmod( g_flTime * g_vWavesShape.w, g_vWavesShape.z ), picture = floor( now );
	float next = picture + 1 < g_vWavesShape.z ? picture + 1 : 0;
	level = clamp( level, 0, g_vWavesShape.y - 1 );
	return lerp( g_tWaves.SampleLevel( g_sWaves, float3( uv, picture ), level ).r, g_tWaves.SampleLevel( g_sWaves, float3( uv, next ), level ).r, now - picture );
}

/// <summary>
/// The waves at a point: the same sea three times over, each 3.7 times as fine as the last and six tenths as high.
/// </summary>
float Sea( float2 uv, float level )
{
	float height = 0, share = 1;
	for ( int n = 0; n < 3; n++ )
	{
		height += Height( uv, level ) * share;
		uv *= 3.7;
		level += 1.8875;
		share *= 0.6;
	}
	return height;
}

/// <summary>The way the ripples lean the water at a point. Out at sea the three get coarser in turn the further off they are.</summary>
float3 Ripples( float2 uv, float3 world, float away )
{
	float3 size = 1, share = 1;
	if ( g_vRipples.z > 0 )
	{
		uv = world.xy / g_vRipples.z;
		float3 octave = max( log2( away / 1500 ), 0 ) + float3( 0, 0.333, 0.666 );
		share = frac( octave );
		size = exp2( share - octave );
		// each is gone by the time it changes size
		share = share - share * share;
	}
	float2 lean = ( g_tRipples.Sample( g_sRipples, ( uv + g_vRippleSlides.xy * g_flTime ) * size.x ).ag - 0.5 ) * share.x
		+ ( g_tRipples.Sample( g_sRipples, ( uv + g_vRippleSlides.zw * g_flTime ) * size.y ).ag - 0.5 ) * share.y
		+ ( g_tRipples.Sample( g_sRipples, ( uv + g_vRippleSlide3 * g_flTime ) * size.z ).ag - 0.5 ) * share.z;
	return normalize( float3( lean * g_vRipples.y, 1 ) );
}

/// <summary>Says the water takes none of the engine's screen-space reflections: see level.shader.</summary>
void KeepNoReflections()
{
	#ifdef FORWARD_NORMALS_KEEP
		s_ForwardNormalsKept = kForwardNormalsOutput ? 0 : 1;
	#endif
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float opacity = 1;
	#if S_TRANSLUCENT
		opacity = i.vColor.a;
	#endif

	if ( DrawingDepth() )
	{
		// the surface alone, by the engine's own shading: it writes nothing but that in this pass
		Material m = Material::Init();
		m.Albedo = g_vWaterColor;
		m.Normal = normalize( i.vNormalWs );
		m.Roughness = 0.1;
		m.Metalness = 0;
		m.AmbientOcclusion = 1;
		m.TintMask = 1;
		m.Opacity = opacity;
		m.Emission = float3( 0, 0, 0 );
		m.Transmission = 0;
		m.WorldTangentU = i.vTangentUWs;
		m.WorldTangentV = i.vTangentVWs;
		m.TextureCoords = i.vTextureCoords.xy;
		return ShadingModelStandard::Shade( i, m );
	}

	float3 V = normalize( i.vPositionWithOffsetWs.xyz );
	float3 world = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;

	// How many of the waves' points a pixel covers says how fine a level to read. Seen along its surface a pixel covers
	// far more of them one way than the other; this goes between the two, and leans towards fine.
	float2 uv = i.vTextureCoords.xy;
	float2 across = ddx( uv ) * g_vWavesShape.x, down = ddy( uv ) * g_vWavesShape.x;
	float level = 0.5 * log2( max( length( across ) * length( down ), 0.00000001 ) ) - 0.5;

	// a tall wave stands in front of what is behind it
	uv += V.xy * ( 0.5 - Height( uv * 0.5, level - 1 ) ) * 0.0234375;
	float here = Sea( uv, level );
	float3 N = normalize( float3( Sea( uv + float2( 0.00390625, 0 ), level ) - here, Sea( uv + float2( 0, 0.00390625 ), level ) - here, 1 ) );
	bool ripples = g_vRipples.x > 0.5;
	if ( ripples ) N = Ripples( i.vTextureCoords.xy, world, length( i.vPositionWithOffsetWs.xyz ) );

	// its own colour, darker where the waves lean, giving way to what it mirrors the lower it is looked along
	float VdotN = dot( V, N );
	float3 R = V - 2 * VdotN * N;
	R.z = abs( R.z );
	float mirror = saturate( lerp( g_vEnvMapParms.x, g_vEnvMapParms.y, pow( max( 1 - abs( VdotN ), 0.00001 ), g_vEnvMapParms.z ) ) );
	if ( ripples ) mirror = saturate( exp2( abs( VdotN ) * g_vEnvMapParms.z ) * g_vEnvMapParms.y + g_vEnvMapParms.x );

	float3 around;
	if ( ripples && g_vRipples.z > 0 ) around = g_vRippleSky;
	else if ( ripples && g_flHasProbe < 0.5 ) around = R.z > 0.2 ? g_vRippleSky : g_vRippleGround;
	else if ( g_flHasProbe > 0.5 )
	{
		float4 probe = g_tProbe.Sample( g_sCube, R );
		around = g_flStored > 0.5 ? saturate( probe.rgb * probe.a * 4 ) : probe.rgb * probe.rgb;
	}
	else
	{
		// away from a level of the game's, whichever probes the scene has: they go by a surface, here the one that would
		// send the line of sight the same way
		around = saturate( EnvMap::From( world, i.vPositionSs, normalize( R - V ), 0 ) );
		if ( g_flStored > 0.5 ) around = ToStored( around );
	}

	float glint = pow( max( mirror * ( dot( R, g_vSunDirection ) + 0.00075 ), 0.00001 ), 64 );
	float3 light = lerp( g_vWaterColor * N.z, around, mirror );
	if ( ripples ) light += mirror * g_vSunColor * g_vRippleSun.x * exp2( ( dot( R, g_vSunDirection ) - 1 ) / g_vRippleSun.y );
	else light += glint * g_vSunColor * ( g_flStored > 0.5 ? g_vEnvMapParms.w : 1 );

	KeepNoReflections();
	return float4( Fogged( world, i.vPositionSs.xy, g_flStored > 0.5 ? ToLinear( light ) : light ), opacity );
}

#endif
