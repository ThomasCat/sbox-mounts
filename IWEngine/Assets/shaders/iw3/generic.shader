// HEADER: Description = "Call of Duty 4 material: colour, normal and specular maps";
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
float3 g_vSunColor < Default3( 0, 0, 0 ); >;
float4 g_vEnvMapParms < Default4( 0, 0, 1, 0 ); >;
// whether the level's probes are World at War's own
float g_flQuarterProbes < Attribute( "IWQuarterProbes" ); Default( 0 ); >;

// whether it mirrors its surroundings, by g_vEnvMapParms: how much seen straight on and edge on, and the power the angle
// is raised to between them
float g_flMirror < Default( 0 ); >;

float g_flHasNormal < Default( 0 ); >;
float g_flHasSpecular < Default( 0 ); >;
float g_flBlendMode < Default( 0 ); >;
float g_flUnlit < Default( 0 ); >;
float g_flReflex < Default( 0 ); >;
float3 g_vTint < Default3( 1, 1, 1 ); >;
float g_flRoughness < Default( 0.9 ); >;

#endif

#include "surface.hlsl"

#if ( PROGRAM == VFX_PROGRAM_PS )

/// <summary>A surface's linear colour with what it mirrors, stored, added to it.</summary>
float3 Mirroring( float3 color, float3 mirrored, float opacity )
{
	#if S_TRANSLUCENT
		return color + ToLinear( mirrored ) / max( opacity, 0.02 );
	#else
		return ToLinear( ToStored( max( color, 0 ) ) + mirrored );
	#endif
}

/// <summary>
/// The surroundings as the game's probes show them, stored: looked up the way a mirror sends the line of sight, at one of
/// the probe's blurred levels. Whatever probes the scene has are used, the nearest first, as the engine's own lighting does.
/// </summary>
float3 Surroundings( float3 world, float4 screen, float3 R, float level )
{
	float3 found = float3( 0, 0, 0 );
	float covered = 0;
	ClusterRange range = Cluster::Query( ClusterItemType_EnvMap, screen );
	if ( range.Count == 0 ) return found;
	ClusterForEach( range )
	{
		const uint index = range.Item;
		const EnvMapBlend blend = EnvMapBlend::At( index, mul( float4( world, 1 ), EnvMapWorldToLocal( index ) ).xyz );
		if ( !blend.Reaches() ) continue;
		float3 way = normalize( mul( float4( R, 0 ), EnvMapWorldToLocal( index ) ).xyz );
		found = lerp( found, SampleEnvironmentMapLevel( way, level / 7, index, ClusterEnvMapTexture( index ) ), 1 - covered );
		if ( blend.Cover( covered ) ) break;
	}
	// another level's sky may be brighter than any picture of the game's
	found = ToStored( saturate( found ) );
	// World at War's pictures of its levels are kept at a quarter of how bright they are, and its materials make up for it
	return g_vEnvMapParms.z < 0 && g_flQuarterProbes < 0.5 ? found * 0.25 : found;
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
	bool drawing = !DrawingDepth() && !ToolsVis::WantsToolsVis() && !g_bWireframeMode;

	// What the game's models mirror, on top of their light and in stored colour as all its sums are (lp_sun_r0c0s0). Its
	// see-through ones mirror whole, however faint the glass, so there the blend over what is behind is undone first.
	float3 mirrored = float3( 0, 0, 0 );
	if ( g_flMirror > 0.5 && g_flUnlit < 0.5 && g_flBlendMode < 0.5 && drawing )
	{
		float3 V = normalize( i.vPositionWithOffsetWs.xyz );
		float VdotN = dot( V, m.Normal );
		float fresnel = MirrorAmount( g_vEnvMapParms, VdotN );
		mirrored = fresnel * specularStored.rgb * Surroundings( i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs, i.vPositionSs, V - 2 * VdotN * m.Normal, max( 6 - 8 * specularStored.a, 0 ) );
	}
	bool mixed = false;
	if ( g_bFogEnabled && !g_bVolumetricFogEnabled && Fog::GetWeight() > 0 && drawing )
	{
		// the engine has mixed its fog into linear colour, where a pale fog hides far more: it is taken back out and mixed
		// as the game does
		float3 world = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
		float4 fog = Fog::Calculate( world );
		float hidden = fog.a * Fog::GetWeight();
		if ( hidden > 0.0001 && hidden < 0.995 )
		{
			shaded.rgb = Fogged( world, i.vPositionSs.xy, Mirroring( max( ( shaded.rgb - fog.rgb * hidden ) / ( 1 - hidden ), 0 ), mirrored, m.Opacity ) );
			mixed = true;
		}
	}
	if ( !mixed && any( mirrored > 0 ) )
		shaded.rgb = lerp( shaded.rgb, Mirroring( shaded.rgb, mirrored, m.Opacity ), saturate( Fog::Transmittance( i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs, i.vPositionSs.xy ) ) );
	return shaded;
}

#endif
