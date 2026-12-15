// HEADER: Description = "Call of Duty 4 material: colour, normal and specular maps";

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

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	// the mesh's own colour: the engine's vertex colour is only the object's tint
	i.vColor = v.vColor;
	// the second set of coordinates places the surface in the level's baked light
	i.vTextureCoords.zw = v.vTexCoord2;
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
float g_flHasLightmap < Default( 0 ); >;
float g_flHasProbe < Default( 0 ); >;
float g_flFalloff < Default( 0 ); >;
float3 g_vSunDirection < Default3( 0, 0, 1 ); >;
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

// The depth and normals pass wants the surface, not its colour: the game's own lighting stays out of it
bool DrawingDepth()
{
	#ifdef SBOX_PASS_SLANGH
		return DepthNormals::WantsDepthNormals();
	#else
		return false;
	#endif
}

// The game does its sums on colours as they are stored, not on true brightness
float3 ToStored( float3 c ) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( max( c, 0 ), 1.0 / 2.4 ) - 0.055; }
float3 ToLinear( float3 c ) { c = max( c, 0 ); return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

// The fog at a point: its colour, stored, and how much of what is behind it hides. The game mixes it in stored colour.
float4 LevelFog( float3 world )
{
	float4 fog = Fog::Calculate( world );
	return float4( ToStored( fog.rgb ), fog.a * Fog::GetWeight() );
}

/// <summary>A surface's linear colour with the fog over it, whichever fog the scene has.</summary>
float3 Fogged( float3 world, float2 screen, float3 color )
{
	if ( Fog::GetWeight() <= 0 ) return Fog::Apply( world, screen, color );
	float4 fog = LevelFog( world );
	return ApplyVolumetricFog( ToLinear( lerp( ToStored( color ), fog.rgb, fog.a ) ), world, screen );
}

/// <summary>
/// The game's own lighting of a level surface, as its world shader does it: the baked light (two halves of the sheet: the
/// light from all round, and the light from one way with that way in its alpha), its one main light (the sun or a lamp, if
/// it has any) where the baked shadow lets it, and the reflection probe and that light's glint scaled by the specular map.
/// All in stored colour, as the game works.
/// </summary>
float3 LevelLight( float3 albedo, float4 specular, float2 bump, float3 world, float3 N, float3 V, float2 lm, float shine = 0 )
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
		light = shadow * g_vLampColor * g_tLampFalloff.SampleLevel( g_sClamp, float2( saturate( away * g_vLamp.w ), 0.5 ), 0 ).rgb;
		if ( g_vLampCone.w > 0.5 )
		{
			float cone = saturate( dot( L, g_vLampDirection ) * g_vLampCone.x + g_vLampCone.y );
			light *= cone > 0 ? pow( cone, g_vLampCone.z ) : 0;
		}
	}

	float bumpScale = rsqrt( 1 + dot( bump, bump ) );
	float2 way = float2( around.a * 4.08 - 2.08, oneWay.a * 4.0645 - 2.0645 );
	float facing = saturate( ( dot( way, bump ) + 1 ) * bumpScale * rsqrt( 1 + dot( way, way ) ) );
	float3 diffuse = around.rgb * bumpScale + oneWay.rgb * facing + light * saturate( dot( L, N ) );

	float VdotN = dot( V, N );
	float3 R = V - 2 * VdotN * N;
	// where an engine decal has made the surface shine, it reflects as the game's metal does, whatever the surface did before
	float4 env = lerp( g_vEnvMapParms, float4( 0.2, 1, 5, 1 ), shine );
	float fresnel = lerp( env.x, env.y, pow( abs( 1 - abs( VdotN ) ), env.z ) );
	float glint = saturate( exp( ( dot( R, L ) - 0.99925 ) * ( exp2( specular.a * 9.3775 ) + 7 ) ) );
	float3 reflected = env.w * light * glint;
	if ( g_flHasProbe > 0.5 )
	{
		float4 probe = g_tProbe.SampleLevel( g_sCube, R, max( 6 - 8 * specular.a, 0 ) );
		reflected += probe.rgb * probe.a;
	}
	return albedo * diffuse + fresnel * specular.rgb * reflected;
}

// The lights of effects (a fire's flicker, a muzzle flash), two to each: where it is, with one over its radius, and its
// colour. They are in a buffer and not constants, since the renderer keeps a new record of every material for each value
// its constants take and never lets one go: lights that flicker filled its table until it could draw no more.
#define FX_LIGHTS 6
StructuredBuffer<float4> g_FxLights < Attribute( "Cod4FxLights" ); >;

/// <summary>
/// What one light of an effect adds to a surface's light, as the game's pass for a dynamic light does (l_omni): its
/// colour by how squarely the surface faces it and by the game's falloff image for these lights (falloff_linear: full
/// to about a seventh of the radius, then a straight line down to nothing just short of the radius). Stored colour.
/// </summary>
float3 FxLight( float4 light, float3 color, float3 world, float3 N )
{
	if ( light.w <= 0 ) return 0;
	float3 to = light.xyz - world;
	float distance = length( to );
	float falloff = saturate( ( 0.95 - saturate( distance * light.w ) ) / 0.81 );
	return color * ( falloff * saturate( dot( to / max( distance, 0.001 ), N ) ) );
}

float3 FxLights( float3 world, float3 N )
{
	float3 sum = 0;
	for ( uint i = 0; i < FX_LIGHTS; i++ ) sum += FxLight( g_FxLights[i * 2], g_FxLights[i * 2 + 1].rgb, world, N );
	return sum;
}

float g_flHasNormal < Default( 0 ); >;
float g_flHasSpecular < Default( 0 ); >;
float g_flBlendMode < Default( 0 ); >;
float g_flUnlit < Default( 0 ); >;
float g_flReflex < Default( 0 ); >;
float3 g_vTint < Default3( 1, 1, 1 ); >;
float g_flRoughness < Default( 0.9 ); >;

// water: x is on, y the wave height, z the wind's speed, w gravity; then the wind's direction, and how much of its
// surroundings it mirrors when seen straight on and edge on, with the power the angle is raised to between them
float4 g_vWater < Default4( 0, 0.06, 76, 800 ); >;
float2 g_vWaterWind < Default2( 1, 0 ); >;
float3 g_vWaterMirror < Default3( 0.5, 0.9, 1 ); >;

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

	// normal maps keep x in alpha and y in green
	// the game's normal maps hold how far the surface leans each way, as far as about two to one
	float3 normalTs = float3( 0, 0, 1 );
	float2 bump = float2( 0, 0 );
	if ( g_flHasNormal > 0.5 )
	{
		float4 packed = g_tNormal.Sample( g_sWrap, uv );
		bump = float2( packed.a * 4.08 - 2.08, packed.g * 4.0645 - 2.0645 );
		normalTs = normalize( float3( bump, 1 ) );
	}

	// specular maps hold the reflected colour, with gloss in alpha
	// The game's highlight is sharp to the power 2^(9.4 gloss) + 7; nothing it draws is metal, its specular map only
	// sets how much it reflects.
	float roughness = g_flRoughness;
	float metalness = 0;
	float4 specularStored = float4( 0, 0, 0, 0 );
	if ( g_flHasSpecular > 0.5 )
	{
		float4 specular = g_tSpecular.Sample( g_sWrap, uv );
		specularStored = float4( ToStored( specular.rgb ), specular.a );
		float power = exp2( specular.a * 9.3775 ) + 7;
		roughness = sqrt( sqrt( 2 / ( power + 2 ) ) );
	}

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
			// The game's water, in stored colour: its own colour, darker where the waves lean, giving way by a fresnel
			// term to the probe's reflection (made four times as bright) and a tight glint of the sun.
			float3 N = m.Normal;
			float3 V = -toEye;
			float VdotN = dot( V, N );
			float3 R = V - 2 * VdotN * N;
			float4 probe = g_tProbe.SampleLevel( g_sCube, float3( R.xy, abs( R.z ) ), 0 );
			float3 reflection = saturate( probe.rgb * probe.a * 4 );
			float fresnel = saturate( lerp( g_vWaterMirror.x, g_vWaterMirror.y, pow( abs( 1 - abs( VdotN ) ), g_vWaterMirror.z ) ) );
			float glint = pow( abs( fresnel * max( dot( R, g_vSunDirection ) + 0.0008, 0 ) ), 64 );
			float3 stored = lerp( g_vTint * N.z, reflection, fresnel ) + glint * g_vSunColor * g_vEnvMapParms.w;
			return float4( Fogged( position, i.vPositionSs.xy, ToLinear( stored ) ), 1 );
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
	if ( g_flHasLightmap > 0.5 && g_flUnlit < 0.5 && !DrawingDepth() )
	{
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
		float3 stored = LevelLight( albedo, specularStored, bump, world, N, V, i.vTextureCoords.zw, shine );
		stored += albedo * FxLights( world, N );
		return float4( Fogged( world, i.vPositionSs.xy, ToLinear( stored ) + max( m.Emission - emission, 0 ) ), opacity );
	}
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
	if ( g_bFogEnabled && !g_bVolumetricFogEnabled && Fog::GetWeight() > 0 && !DrawingDepth() && !ToolsVis::WantsToolsVis() && !g_bWireframeMode )
	{
		// the engine has mixed its fog into linear colour, where a pale fog hides far more: it is taken back out and mixed
		// as the game does
		float3 world = i.vPositionWithOffsetWs.xyz + g_vCameraPositionWs;
		float4 fog = Fog::Calculate( world );
		float hidden = fog.a * Fog::GetWeight();
		if ( hidden > 0.0001 && hidden < 0.995 )
			shaded.rgb = Fogged( world, i.vPositionSs.xy, max( ( shaded.rgb - fog.rgb * hidden ) / ( 1 - hidden ), 0 ) );
	}
	return shaded;
}

#endif
