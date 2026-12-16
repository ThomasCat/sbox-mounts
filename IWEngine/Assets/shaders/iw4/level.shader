// HEADER: Description = "Modern Warfare 2 level surface: the game's baked light, its one main light and its probe";
// What a level is made of. The engine's lights never fall on these, so none of the engine's lighting is in here. They were
// drawn by generic.shader before, with all of it: most of that shader, and of the seconds a graphics driver takes to make
// it ready the first time it draws.

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Feature( F_ALPHA_TEST, 0..1, "Transparency" );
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

// how far the surface is drawn in front of where it lies, for stickers and stains laid on another surface: the game's
// polygon offset, by its level
float g_flDepthOffset < Default( 0 ); >;

// how fast the pictures slide across the surface, in their own widths and heights a second, and turn about their middle, in
// radians a second: running water, drifting cloud
float3 g_vScroll < Default3( 0, 0, 0 ); >;

float2 Scrolled( float2 uv )
{
	float turnSin, turnCos;
	sincos( g_vScroll.z * g_flTime, turnSin, turnCos );
	float2 middle = uv - 0.5;
	uv = float2( middle.x * turnCos - middle.y * turnSin, middle.y * turnCos + middle.x * turnSin ) + 0.5;
	// only the part of a whole picture counts, and the rest would cost the coordinates their precision
	return uv + frac( g_vScroll.xy * g_flTime );
}

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	// the mesh's own colour: the engine's vertex colour is only the object's tint
	i.vColor = v.vColor;
	// the second set of coordinates places the surface in the level's baked light
	i.vTextureCoords.zw = v.vTexCoord2;
	if ( any( g_vScroll != 0 ) ) i.vTextureCoords.xy = Scrolled( i.vTextureCoords.xy );
	i = FinalizeVertex( i );
	// nearer is the larger depth here
	i.vPositionPs.z *= 1 + g_flDepthOffset * 0.002;
	return i;
}

#endif

#if ( PROGRAM == VFX_PROGRAM_PS )

StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

#include "sbox/pixel.slangh"

BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

SamplerState g_sWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( ColorMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( NormalMap, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 0.5 ) );
CreateInputTexture2D( SpecularMap, Srgb, 8, "None", "_spec", ",0/,0/0", Default4( 0, 0, 0, 0 ) );

Texture2D g_tColor < Channel( RGBA, Box( ColorMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tNormal < Channel( RGBA, Box( NormalMap ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tSpecular < Channel( RGBA, Box( SpecularMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

SamplerState g_sClamp < Filter( LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
SamplerState g_sCube < Filter( MIN_MAG_MIP_LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
CreateInputTexture2D( LightMap, Linear, 8, "None", "_light", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tLightmap < Channel( RGBA, Box( LightMap ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
CreateInputTexture2D( LightMapPrimary, Linear, 8, "None", "_shadow", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tLightmapPrimary < Channel( RGBA, Box( LightMapPrimary ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
TextureCube g_tProbe < SrgbRead( false ); >;
float g_flHasProbe < Default( 0 ); >;
float3 g_vSunDirection < Default3( 0, 0, 1 ); >;
// the colours of lights are in true brightness
float3 g_vSunColor < Default3( 0, 0, 0 ); >;
// The lamp a surface's baked shadow is of, where that is not the sun: where it is, with one over its radius, and its colour;
// for a spot, the way back to it, and the scale, offset and power of its cone, with one in w.
float4 g_vLamp < Default4( 0, 0, 0, 0 ); >;
float3 g_vLampColor < Default3( 0, 0, 0 ); >;
float3 g_vLampDirection < Default3( 0, 0, 1 ); >;
float4 g_vLampCone < Default4( 0, 0, 1, 0 ); >;
// how it fades from its middle to its radius
Texture2D g_tLampFalloff < SrgbRead( false ); >;
float4 g_vEnvMapParms < Default4( 0, 0, 1, 0 ); >;
float g_flHasNormal < Default( 0 ); >;
// a second, finer normal map over the first, and how many times over it repeats
Texture2D g_tDetail < SrgbRead( false ); >;
float2 g_vDetailScale < Default2( 0, 0 ); >;
float g_flHasSpecular < Default( 0 ); >;
float g_flBlendMode < Default( 0 ); >;
// foam, which keeps some light of its own where little falls on it
float g_flWhiteWater < Default( 0 ); >;
float3 g_vTint < Default3( 1, 1, 1 ); >;
float g_flRoughness < Default( 0.9 ); >;

// The lights of effects (a fire's flicker, a muzzle flash), two to each: where it is, with one over its radius, and its
// colour. They are in a buffer and not constants, since the renderer keeps a new record of every material for each value
// its constants take and never lets one go: lights that flicker filled its table until it could draw no more.
#define FX_LIGHTS 6
StructuredBuffer<float4> g_FxLights < Attribute( "IWFxLights" ); >;

#endif

#include "surface.hlsl"

#if ( PROGRAM == VFX_PROGRAM_PS )

/// <summary>
/// The game's own lighting of a level surface, as its world shader does it: the baked light (two halves of the sheet: the
/// light from all round, and the light from one way with that way in its alpha), its one main light (the sun or a lamp, if
/// it has any) where the baked shadow lets it, and the reflection probe and that light's glint scaled by the specular map.
/// The colours of the surface, the sheet and a lamp's fade come as they are stored and are squared, and all of it is added
/// in true brightness. What is mirrored lies on top of the surface however clear it is, so it is made up for the surface's
/// opacity, which the blend takes off again.
/// </summary>
float3 LevelLight( float3 albedo, float4 specular, float2 bump, float3 world, float3 N, float3 V, float2 lm, float shine = 0, float opacity = 1, float shown = 1 )
{
	float4 around = g_tLightmap.Sample( g_sClamp, float2( lm.x, lm.y * 0.5 ) );
	float4 oneWay = g_tLightmap.Sample( g_sClamp, float2( lm.x, lm.y * 0.5 + 0.5 ) );
	float shadow = g_tLightmapPrimary.Sample( g_sClamp, lm ).r;

	float3 L = g_vSunDirection;
	float3 light = shadow * g_vSunColor;
	if ( g_vLamp.w > 0 )
	{
		float3 to = g_vLamp.xyz - world;
		float away = length( to );
		L = to / max( away, 0.001 );
		float3 fade = g_tLampFalloff.SampleLevel( g_sClamp, float2( saturate( away * g_vLamp.w ), 0.5 ), 0 ).rgb;
		light = shadow * g_vLampColor * fade * fade;
		if ( g_vLampCone.w > 0.5 )
		{
			float cone = saturate( dot( L, g_vLampDirection ) * g_vLampCone.x + g_vLampCone.y );
			light *= cone > 0 ? pow( cone, g_vLampCone.z ) : 0;
		}
	}

	float bumpScale = rsqrt( 1 + dot( bump, bump ) );
	float2 way = float2( around.a * 4.08 - 2.08, oneWay.a * 4.0645 - 2.0645 );
	float facing = saturate( ( dot( way, bump ) + 1 ) * bumpScale * rsqrt( 1 + dot( way, way ) ) );
	float3 baked = around.rgb * bumpScale + oneWay.rgb * facing;
	float3 diffuse = baked * baked + light * saturate( dot( L, N ) );

	float VdotN = dot( V, N );
	float3 R = V - 2 * VdotN * N;
	// where an engine decal has made the surface shine, it reflects as the game's metal does, whatever the surface did before
	float4 env = lerp( g_vEnvMapParms, float4( 0.2, 1, 5, 2 ), shine );
	float glint = saturate( exp( ( dot( R, L ) - 0.99925 ) * ( exp2( specular.a * 9.3775 ) + 7 ) ) );
	float3 reflected = light * glint;
	if ( g_flHasProbe > 0.5 )
	{
		float3 probe = g_tProbe.SampleLevel( g_sCube, R, max( 6 - 8 * specular.a, 0 ) ).rgb;
		reflected += Raised( probe, env.w );
	}
	return albedo * albedo * diffuse + Mirrored( env, specular.rgb, VdotN ) * reflected * shown * OverBlend( opacity );
}

/// <summary>
/// What one light of an effect adds to a surface's light, as the game's pass for a dynamic light does (l_omni): its
/// colour by how squarely the surface faces it and by the game's falloff image for these lights (falloff_linear: full
/// to about a seventh of the radius, then a straight line down to nothing just short of the radius), squared as the rest
/// of its stored colours are. True brightness.
/// </summary>
float3 FxLight( float4 light, float3 color, float3 world, float3 N )
{
	if ( light.w <= 0 ) return 0;
	float3 to = light.xyz - world;
	float distance = length( to );
	float falloff = saturate( ( 0.95 - saturate( distance * light.w ) ) / 0.81 );
	return color * ( falloff * falloff * saturate( dot( to / max( distance, 0.001 ), N ) ) );
}

float3 FxLights( float3 world, float3 N )
{
	float3 sum = 0;
	for ( uint i = 0; i < FX_LIGHTS; i++ ) sum += FxLight( g_FxLights[i * 2], g_FxLights[i * 2 + 1].rgb, world, N );
	return sum;
}

/// <summary>
/// Says a level surface takes none of the engine's screen-space reflections, in the target the engine's lit surfaces keep
/// their normals in for those. It has to be said: left alone, the target would still hold whatever was drawn at that pixel
/// before, and this surface would reflect as that did. The renderer writes the target only for a shader whose code reads
/// kForwardNormalsOutput, and where that is off what is kept goes nowhere: it differs there only so that the read stays
/// in the compiled shader.
/// </summary>
void KeepNoReflections()
{
	// defined where the compiler has given the shader that target, which it does for one that calls the engine's shading
	#ifdef FORWARD_NORMALS_KEEP
		s_ForwardNormalsKept = kForwardNormalsOutput ? 0 : 1;
	#endif
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	// the vertex colour tints a surface, and its alpha fades blended layers such as one terrain texture over another
	float4 texel = g_tColor.Sample( g_sWrap, uv );
	float4 color = texel * i.vColor;

	#if S_ALPHA_TEST
		clip( color.a - 0.5 );
	#endif

	SurfaceMaps maps = ReadMaps( uv );
	float3 normalTs = maps.NormalTs;
	float2 bump = maps.Bump;
	float roughness = maps.Roughness;
	float4 specularStored = maps.Specular;

	// A blended surface shines and ripples only as far as it is there: the game takes its reflection down by the vertex
	// alpha, and by that again in how much the material mirrors, less still where the specular map is all but black. Left
	// whole, the reflection hid that the sea can be seen into.
	float shown = 1;
	#if S_TRANSLUCENT
		if ( g_flBlendMode < 0.5 )
		{
			float3 mirrors = specularStored.rgb * specularStored.rgb;
			shown = i.vColor.a * i.vColor.a * saturate( dot( mirrors, 10 ) );
			bump *= color.a;
			normalTs = normalize( float3( bump, 1 ) );
		}
	#endif

	Material m = Material::Init();
	m.Albedo = color.rgb * g_vTint;
	m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.Roughness = roughness;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	m.TintMask = 1;
	m.Opacity = 1;
	m.Emission = float3( 0, 0, 0 );

	if ( DrawingDepth() )
	{
		// the surface alone, by the engine's own shading: it writes nothing but that in this pass
		#if S_TRANSLUCENT
			m.Opacity = color.a;
			float brightness = dot( color.rgb, float3( 0.299, 0.587, 0.114 ) );
			if ( g_flBlendMode > 1.5 ) m.Opacity = saturate( brightness ) * i.vColor.a;
			else if ( g_flBlendMode > 0.5 ) m.Opacity = saturate( 1 - brightness ) * i.vColor.a;
		#endif
		m.Transmission = 0;
		m.WorldTangentU = i.vTangentUWs;
		m.WorldTangentV = i.vTangentVWs;
		m.TextureCoords = uv;
		return ShadingModelStandard::Shade( i, m );
	}

	// A level surface is lit as the game lit it, and the engine's lights are kept off it. The engine's decals (bullet
	// holes, the decal tool's) go on first, and are lit the same way.
	m.WorldPositionWithOffset = i.vPositionWithOffsetWs;
	m.WorldPosition = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	m.ScreenPosition = i.vPositionSs;
	m.GeometricNormal = i.vNormalWs.xyz;
	float3 before = m.Albedo;
	float3 emission = m.Emission;
	float3 normalBefore = m.Normal;
	float roughBefore = m.Roughness;
	Decals::Apply( m.WorldPosition, m );

	// What the decals did to how the surface shines, as the game's own specular colour and gloss: its colour off the
	// surface (pale for dielectric, the albedo for metal) and the gloss that makes the same highlight as the roughness.
	float shine = saturate( ( abs( m.Roughness - roughBefore ) + m.Metalness ) * 4 );
	if ( shine > 0 )
	{
		float3 reflectColour = lerp( 0.04, m.Albedo, m.Metalness );
		float r4 = pow( max( m.Roughness, 0.05 ), 4 );
		float gloss = saturate( log2( max( 2 / r4 - 2 - 7, 1 ) ) / 9.3775 );
		specularStored = lerp( specularStored, float4( ToStored( reflectColour ), gloss ), shine );
	}
	// and how it changed the surface's bumps, as the lean each way the game's lighting reads
	if ( any( abs( m.Normal - normalBefore ) > 0.001 ) )
	{
		float3 n = normalize( m.Normal );
		float3 lean = float3( dot( n, i.vTangentUWs.xyz ), dot( n, i.vTangentVWs.xyz ), dot( n, normalize( i.vNormalWs.xyz ) ) );
		bump = lean.xy / max( lean.z, 0.25 );
	}

	// the surface's colour as the game stores it, changed as much as the decals changed it, lighter as well as darker
	// (a white decal on a dark wall)
	float3 albedo = ToStored( texel.rgb ) * i.vColor.rgb * g_vTint;
	albedo = saturate( albedo * ToStored( m.Albedo ) / max( ToStored( before ), 0.0001 ) );
	albedo = lerp( albedo, ToStored( m.Albedo ), step( dot( before, 1 ), 0.0001 ) );
	// The engine's metal decals (the bright rim of a bullet hole in metal) keep their colour here. Engine lighting
	// shows metal by what it reflects, but a level is lit by the game's baked light and its probes, which give back far
	// less, so a rim with no colour of its own came out black.

	float3 N = normalize( m.Normal );
	float3 V = normalize( i.vPositionWithOffsetWs.xyz );
	float opacity = 1;
	#if S_TRANSLUCENT
		opacity = color.a;
	#endif
	float3 world = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
	float3 lit = LevelLight( albedo, specularStored, bump, world, N, V, i.vTextureCoords.zw, shine, opacity, max( shown, shine ) );
	lit += albedo * albedo * FxLights( world, N );
	if ( g_flWhiteWater > 0.5 )
	{
		float lightness = saturate( dot( lit * opacity, float3( 0.299, 0.587, 0.114 ) ) );
		lit += ( 1 - lightness ) * albedo * albedo * float3( 0.32, 0.32, 0.4 );
	}
	KeepNoReflections();
	return float4( Fog::Apply( world, i.vPositionSs.xy, lit + max( m.Emission - emission, 0 ) ), opacity );
}

#endif
