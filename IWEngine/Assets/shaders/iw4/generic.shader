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

// whether it is cloth on a pole that stirs in the wind: the game's flag shaders, whose sums these are
float g_flFlag < Default( 0 ); >;

// how far a point of a flag is blown along its normal, and how the normal tips along its tangents. The flag's vertex
// alpha says how freely a point moves: not at all at the pole.
float3 Blown( float2 uv, float loose )
{
	float a = 1 - uv.x, b = 1 - uv.y;
	float3 turn = g_flTime * float3( 5.6548667, 9.42477798, 7.53982258 )
		+ a * float3( 3.62305188, 8.25030613, 19.577713 ) + b * float3( 0.25334847, -1.45475161, 5.24583244 );
	float3 s, c;
	sincos( turn, s, c );
	return loose * float3( dot( s, float3( 7.5, 3, 1.7 ) ),
		0.025 * dot( c, float3( 27.1728897, 24.7509193, 33.2821121 ) ), 0.025 * dot( c, float3( 1.90011346, -4.36425447, 8.91791534 ) ) );
}

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	// the mesh's own colour: the engine's vertex colour is only the object's tint
	i.vColor = v.vColor;
	// the second set of coordinates places the surface in the level's baked light
	i.vTextureCoords.zw = v.vTexCoord2;
	if ( any( g_vScroll != 0 ) ) i.vTextureCoords.xy = Scrolled( i.vTextureCoords.xy );
	if ( g_flFlag > 0.5 )
	{
		float3 blown = Blown( v.vTexCoord, v.vColor.a );
		i.vPositionWs += i.vNormalWs * blown.x;
		i.vNormalWs = normalize( i.vNormalWs + i.vTangentUWs * blown.y + i.vTangentVWs * blown.z );
		i.vPositionPs = Position3WsToPs( i.vPositionWs );
		i.vColor.a = 1;
	}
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
// a second, finer normal map over the first, and how many times over it repeats
Texture2D g_tDetail < SrgbRead( false ); >;
float2 g_vDetailScale < Default2( 0, 0 ); >;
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

#endif

#include "surface.hlsl"

#if ( PROGRAM == VFX_PROGRAM_PS )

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

	Material m = Material::Init();
	m.Albedo = color.rgb * g_vTint;
	m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.Roughness = roughness;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	m.TintMask = 1;
	m.Opacity = 1;
	m.Emission = float3( 0, 0, 0 );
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
