// HEADER: Description = "Modern Warfare 2 material: colour, normal and specular maps";
// Level surfaces are not drawn by this: level.shader does those, with the game's own lighting and none of the engine's.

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

SamplerState g_sCube < Filter( MIN_MAG_MIP_LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
TextureCube g_tProbe < SrgbRead( false ); >;
float g_flHasProbe < Default( 0 ); >;
float g_flFalloff < Default( 0 ); >;
float3 g_vSunDirection < Default3( 0, 0, 1 ); >;
// the colours of lights are in true brightness
float3 g_vSunColor < Default3( 0, 0, 0 ); >;
float4 g_vEnvMapParms < Default4( 0, 0, 1, 0 ); >;

float g_flHasNormal < Default( 0 ); >;
float g_flHasSpecular < Default( 0 ); >;
// whether a thing that is not part of the level mirrors what is around it, as g_vEnvMapParms says
float g_flMirror < Default( 0 ); >;
float g_flBlendMode < Default( 0 ); >;
float g_flUnlit < Default( 0 ); >;
float g_flReflex < Default( 0 ); >;
float3 g_vTint < Default3( 1, 1, 1 ); >;
float g_flRoughness < Default( 0.9 ); >;
// what a thing that is being placed glows in, seen face on and edge on
float3 g_vGlowFace < Default3( 0, 0, 0 ); >;
float3 g_vGlowEdge < Default3( 0, 0, 0 ); >;

// water: x is on, y the wave height, z the wind's speed, w gravity; then the wind's direction, and how much of its
// surroundings it mirrors when seen straight on and edge on, with the power the angle is raised to between them
float4 g_vWater < Default4( 0, 0.06, 76, 800 ); >;
float2 g_vWaterWind < Default2( 1, 0 ); >;
float3 g_vWaterMirror < Default3( 0.5, 0.9, 1 ); >;

#endif

#include "surface.hlsl"

#if ( PROGRAM == VFX_PROGRAM_PS )

// The slope of a sea built out of waves of doubling length that fan out around the wind, each moving at the speed deep
// water gives its length.
float2 WaterSlope( float2 position, float time )
{
	float2 slope = float2( 0, 0 );
	float wavelength = 28;
	float angle = 0;
	for ( int n = 0; n < 7; n++ )
	{
		float turn = angle + atan2( g_vWaterWind.y, g_vWaterWind.x );
		float2 direction = float2( cos( turn ), sin( turn ) );
		float k = 6.2831853 / wavelength;
		float speed = sqrt( g_vWater.w * k );
		// longer waves stand taller, and a stronger wind raises all of them
		float height = g_vWater.y * wavelength * 0.11;
		slope += direction * k * height * cos( dot( direction, position ) * k - time * speed + n * 1.7 );
		wavelength *= 1.83;
		angle = sin( ( n + 1 ) * 2.4 ) * 1.2;
	}
	return slope;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	// the vertex colour tints a surface, and its alpha fades blended layers such as one terrain texture over another
	float4 texel = g_tColor.Sample( g_sWrap, uv );
	float4 color = texel * i.vColor;

	if ( g_flReflex > 0.5 )
	{
		// A reflex sight's dot sits at infinity along the sight: where it shows on the glass depends only on the angle
		// between the line of sight and the sight's axis, so it stays on the target as the eye moves behind it.
		float3 ray = normalize( i.vPositionWithOffsetWs.xyz );
		float3 axis = normalize( i.vNormalWs );
		if ( dot( axis, ray ) < 0 ) axis = -axis;
		float3 across = normalize( i.vTangentUWs - axis * dot( i.vTangentUWs, axis ) );
		float3 up = cross( axis, across );
		float2 angle = float2( dot( ray, across ), dot( ray, up ) ) / max( dot( ray, axis ), 0.001 );

		// the picture spans about a degree and a half
		float2 at = angle / 0.026 + 0.5;
		float inside = step( 0, at.x ) * step( at.x, 1 ) * step( 0, at.y ) * step( at.y, 1 );
		float4 dot = g_tColor.Sample( g_sWrap, saturate( at ) ) * inside;
		float glow = max( dot.r, max( dot.g, dot.b ) ) * dot.a;
		color = float4( glow, glow, glow, 1 ) * 6;
	}

	#if S_ALPHA_TEST
		clip( color.a - 0.5 );
	#endif

	SurfaceMaps maps = ReadMaps( uv );
	float3 normalTs = maps.NormalTs;
	float2 bump = maps.Bump;
	float roughness = maps.Roughness;
	float4 specularStored = maps.Specular;

	float metalness = 0;
	float3 water = float3( 0, 0, 0 );
	Material m = Material::Init();
	m.Albedo = color.rgb * g_vTint;
	m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	if ( g_vWater.x > 0.5 )
	{
		float3 toEye = normalize( -i.vPositionWithOffsetWs.xyz );
		float3 position = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
		float2 slope = WaterSlope( position.xy, g_flTime );

		// waves too far off to tell apart flatten out and blur rather than shimmer
		float near = saturate( 900 / max( length( i.vPositionWithOffsetWs.xyz ), 1 ) );
		slope *= near;
		m.Normal = normalize( float3( -slope, 1 ) );

		if ( g_flHasProbe > 0.5 && !DrawingDepth() )
		{
			// The game's water, in linear light: its own colour, darker where the waves lean, giving way by a fresnel
			// term to the probe's reflection and a tight glint of the sun.
			float3 N = m.Normal;
			float3 V = -toEye;
			float VdotN = dot( V, N );
			float3 R = V - 2 * VdotN * N;
			float3 probe = g_tProbe.SampleLevel( g_sCube, float3( R.xy, abs( R.z ) ), 0 ).rgb;
			float fresnel = saturate( lerp( g_vWaterMirror.x, g_vWaterMirror.y, pow( abs( 1 - abs( VdotN ) ), g_vWaterMirror.z ) ) );
			float glint = pow( abs( fresnel * max( dot( R, g_vSunDirection ) + 0.0008, 0 ) ), 64 );
			float3 light = lerp( g_vTint * N.z, probe * probe, fresnel ) + glint * g_vSunColor;
			return float4( Fog::Apply( position, i.vPositionSs.xy, light ), 1 );
		}

		// water is a mirror of the strength its material gives, over a little of its own colour
		float facing = saturate( dot( m.Normal, toEye ) );
		float mirror = lerp( g_vWaterMirror.x, g_vWaterMirror.y, pow( 1 - facing, max( g_vWaterMirror.z, 0.01 ) ) );
		// the game's strength is in stored colour, like its lights
		mirror = pow( saturate( mirror ), 2.2 );
		// a third of that again: the engine's glint off a mirror is far stronger than the game's
		mirror *= 0.35;
		m.Albedo = float3( mirror, mirror, mirror );
		water = pow( g_vTint, 2.2 ) * 0.04 * ( 1 - mirror );
		roughness = lerp( 0.16, 0.08, near );
		metalness = 1;
	}
	m.Roughness = roughness;
	m.Metalness = metalness;
	m.AmbientOcclusion = 1;
	m.TintMask = 1;
	m.Opacity = 1;
	m.Emission = water;
	#if S_TRANSLUCENT
		// The game's unlit decals blend straight onto what is behind them, with no light of their own: a multiplying one
		// darkens it by its colour, an adding one brightens it. Drawn through the engine's lighting they caught its
		// highlights and glowed.
		if ( g_flUnlit > 0.5 && g_flBlendMode > 0.5 && g_flReflex < 0.5 )
		{
			float3 worldPos = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
			// how much of a colour the fog leaves
			float fogKeep = Fog::Transmittance( worldPos, i.vPositionSs.xy );
			if ( g_flBlendMode > 1.5 )
			{
				// near enough to adding c to what is behind: a blend of c over it by c's brightness
				float lift = saturate( dot( color.rgb, float3( 0.299, 0.587, 0.114 ) ) ) * i.vColor.a;
				// a light shaft is a flat sheet: it fades away as it turns edge on
				if ( g_flFalloff > 0.5 ) lift *= pow( abs( dot( normalize( i.vNormalWs ), normalize( i.vPositionWithOffsetWs.xyz ) ) ), 2 );
				return float4( color.rgb, lift * saturate( fogKeep ) );
			}
			// d times c, as a blend of black over d by 1 - c
			float shade = 1 - saturate( dot( color.rgb, float3( 0.299, 0.587, 0.114 ) ) );
			return float4( 0, 0, 0, shade * i.vColor.a * saturate( fogKeep ) );
		}
	#endif
	if ( g_flUnlit > 0.5 )
	{
		// shown at its own brightness, whatever lights it
		m.Albedo = float3( 0, 0, 0 );
		m.Emission = color.rgb * g_vTint;
		if ( dot( g_vGlowEdge, 1 ) > 0 )
		{
			float facing = abs( dot( normalize( i.vNormalWs ), normalize( i.vPositionWithOffsetWs.xyz ) ) );
			// its own picture stays to be made out through the glow
			m.Emission = pow( lerp( g_vGlowEdge, g_vGlowFace, facing * facing * 0.45 ), 2.2 ) * 1.5 * ( 0.6 + 4 * dot( color.rgb, float3( 0.299, 0.587, 0.114 ) ) );
		}
		m.Roughness = 1;
		m.Metalness = 0;
	}
	#if S_TRANSLUCENT
		m.Opacity = color.a;
		// what glows is added whole, so a faint lens has to be made faint here
		if ( g_flUnlit > 0.5 ) m.Emission *= color.a;
		float brightness = dot( color.rgb, float3( 0.299, 0.587, 0.114 ) );
		if ( g_flBlendMode > 1.5 )
		{
			// the game adds these to what's behind them
			m.Albedo = float3( 0, 0, 0 );
			m.Emission = color.rgb * ( g_flReflex > 0.5 ? g_vTint : float3( 1, 1, 1 ) );
			m.Opacity = saturate( brightness ) * i.vColor.a;
		}
		else if ( g_flBlendMode > 0.5 )
		{
			// the game multiplies what's behind these by their colour
			m.Albedo = float3( 0, 0, 0 );
			m.Opacity = saturate( 1 - brightness ) * i.vColor.a;
		}
	#endif
	m.Transmission = 0;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = uv;

	float4 shaded = ShadingModelStandard::Shade( i, m );
	if ( g_flMirror > 0.5 && g_flUnlit < 0.5 && g_flBlendMode < 0.5 && !DrawingDepth() && !ToolsVis::WantsToolsVis() && !g_bWireframeMode )
	{
		// The game's guns and glass get most of their look from the reflection probe around them: a polished gun's own
		// colour is close to black. The engine's lighting reflects next to nothing off what is not metal, so the game's
		// reflection goes on top, taken from whichever probes the scene has.
		float3 world = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
		// the game's blurred level of the probe's seven, as the roughness the engine finds that level by
		float blur = max( 6 - 8 * specularStored.a, 0 ) / 7;
		float3 around = saturate( EnvMap::From( world, i.vPositionSs, m.Normal, blur * blur ) );
		float VdotN = dot( normalize( i.vPositionWithOffsetWs.xyz ), m.Normal );
		// the probe is in linear light already, the square of what the game raises to the material's power
		float3 mirrored = Mirrored( g_vEnvMapParms, specularStored.rgb, VdotN ) * Raised( around, g_vEnvMapParms.w * 0.5 );
		shaded.rgb += mirrored * OverBlend( m.Opacity ) * saturate( Fog::Transmittance( world, i.vPositionSs.xy ) );
	}
	return shaded;
}

#endif
