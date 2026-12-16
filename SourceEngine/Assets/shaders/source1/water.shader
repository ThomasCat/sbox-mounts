// HEADER: Description = "Source 1 refraction and water";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Feature( F_RENDER_BACKFACES, 0..1, "Rendering" );
Feature( F_SOURCE_PROXIES, 0..1, "Source 1" );
Feature( F_SOURCE_TEXTURE_ANIMATION, 0..1, "Source 1" );

#define S_TRANSLUCENT 1
#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	nointerpolation float flSourceAlpha : TEXCOORD15;
	nointerpolation float flSourceFrame : TEXCOORD16;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
#include "alpha.hlsl"
#include "frames.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.flSourceAlpha = SourceAlpha();
	i.flSourceFrame = SourceFrame();
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
DynamicCombo( D_SKYBOX, 0..1, Sys( PC ) );
#define DEPTH_STATE_ALREADY_SET 1
#define BLEND_MODE_ALREADY_SET 1
#include "sbox/pixel.slangh"
#include "uv.hlsl"
#include "frames.hlsl"
#include "sbox/classes/depth.slangh"
#include "sbox/forward_normals.slangh"

BoolAttribute( bWantsFBCopyTexture, true );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
// The expensive water pass (or unblended cheap pass) writes the surface depth in GMod.
RenderState( DepthWriteEnable, true );
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, ZERO );

SamplerState g_sNormal < Attribute( "g_tNormalSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sNormal2 < Attribute( "g_tNormal2Sampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sSourceTint < Attribute( "g_tSourceTintSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sSourceCube < Attribute( "g_tSourceEnvCubeSampler" ); Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
SamplerState g_sSourceClamp < Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;
Texture2D g_tSourceScene < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
int g_nSourceWaterReflection < Attribute( "SourceWaterReflectionIndex" ); Default( 0 ); >;
int g_nSourceWaterRefraction < Attribute( "SourceWaterRefractionIndex" ); Default( 0 ); >;
bool g_bSourceWaterSSR < Attribute( "SourceWaterSSR" ); Default( 0 ); >;
bool g_bSourceWaterHasReflection < Attribute( "SourceWaterHasReflection" ); Default( 0 ); >;
bool g_bSourceWaterHasRefraction < Attribute( "SourceWaterHasRefraction" ); Default( 0 ); >;
float4 g_vSourceWaterReflectionViewport < Attribute( "SourceWaterReflectionViewport" ); Default4( 0, 0, 1, 1 ); >;
float4 g_vSourceWaterRefractionViewport < Attribute( "SourceWaterRefractionViewport" ); Default4( 0, 0, 1, 1 ); >;

CreateInputTexture2D( SourceNormal, Linear, 8, "None", "_normal", "Source 1", Default4( 0.5, 0.5, 1.0, 1.0 ) );
CreateInputTexture2D( SourceNormal2, Linear, 8, "None", "_normal", "Source 1", Default4( 0.5, 0.5, 1.0, 1.0 ) );
CreateInputTexture2D( SourceTint, Srgb, 8, "None", "_color", "Source 1", Default4( 1.0, 1.0, 1.0, 1.0 ) );
CreateInputTextureCube( SourceEnvCube, Srgb, 8, "None", "_cube", "Source 1", Default4( 0, 0, 0, 1 ) );
#if S_SOURCE_TEXTURE_ANIMATION
	Texture2DArray g_tNormal < Channel( RGBA, Box( SourceNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#else
	Texture2D g_tNormal < Channel( RGBA, Box( SourceNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif
Texture2D g_tNormal2 < Channel( RGBA, Box( SourceNormal2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tSourceTint < Channel( RGBA, Box( SourceTint ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
// GMod's water shaders sample envmaps without an sRGB read, including cheap water.
CreateTextureCube( g_tSourceEnvCube ) < Channel( RGBA, Box( SourceEnvCube ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;

float3 g_vSourceNormalTransformU < Default3( 1, 0, 0 ); >;
float3 g_vSourceNormalTransformV < Default3( 0, 1, 0 ); >;
float3 g_vSourceNormalScroll < Default3( 0, 0, 1 ); >;
float4 g_vSourceNormalLayerScroll < Default4( 0, 0, 0, 0 ); >;
float3 g_vSourceRefractTint < Default3( 1, 1, 1 ); >;
float3 g_vSourceReflectTint < Default3( 1, 1, 1 ); >;
float3 g_vSourceCheapReflectTint < Default3( 1, 1, 1 ); >;
float2 g_vSourceCheapWaterDistances < Default2( 500, 1000 ); >;
float3 g_vSourceFogColor < Default3( 0, 0, 0 ); >;
float g_flSourceRefractAmount < Default( 0.02 ); >;
float g_flSourceReflectAmount < Default( 1 ); >;
float g_flSourceFogStart < Default( 0 ); >;
float g_flSourceFogEnd < Default( 1000 ); >;
float g_flSourceBlur < Default( 0 ); >;
float g_flSourceHasNormal2 < Default( 0 ); >;
float g_flSourceHasTint < Default( 0 ); >;
float g_flSourceHasEnvCube < Default( 0 ); >;
float g_flSourceSceneReflection < Default( 0 ); >;
float g_flSourceFresnel < Default( 1 ); >;
float g_flSourceAboveWater < Default( 1 ); >;
float g_flSourceCheapWater < Default( 0 ); >;
float g_flSourceWaterBlend < Default( 1 ); >;
float g_flSourceBlurRefract < Default( 0 ); >;
float g_flSourceWaterMultiTexture < Default( 0 ); >;

bool SourceCheapWater()
{
	#if D_SKYBOX
		return true;
	#else
		return g_flSourceCheapWater > 0.5 || (!g_bSourceWaterHasReflection && !g_bSourceWaterHasRefraction);
	#endif
}

float SourceCheapWaterFade( float distanceToEye )
{
	// A zero fade range keeps the Fresnel term without forcing full reflection.
	float range = g_vSourceCheapWaterDistances.y - g_vSourceCheapWaterDistances.x;
	if ( range == 0 ) return 0;
	return saturate( (distanceToEye - g_vSourceCheapWaterDistances.x) / range );
}

float SourceCheapWaterFresnel( float3 eye, float3 normal )
{
	if ( g_flSourceFresnel < 0.5 ) return g_flSourceWaterBlend;
	// The cheap shader uses the unnormalized normal and multiplies x^5.
	// pow() is undefined for negative x when a decoded normal exceeds unit length.
	float value = 1 - max( 0, dot( eye, normal ) );
	float square = value * value;
	return square * square * value;
}

float4 SourceWaterNormal( float2 uv, float2 rawUv, float frame )
{
	float4 normal = g_tNormal.Sample( g_sNormal, SourceFrameUv( uv, frame ) );
	if ( g_flSourceWaterMultiTexture > 0.5 )
	{
		float2 rotatedUv = float2( rawUv.x + rawUv.y, rawUv.y - rawUv.x ) * 0.1;
		float2 swappedUv = rawUv.yx * 0.45;
		normal = 0.33 * (normal
			+ g_tNormal.Sample( g_sNormal, SourceFrameUv( rotatedUv + g_vSourceNormalLayerScroll.xy * g_flTime, frame ) )
			+ g_tNormal.Sample( g_sNormal, SourceFrameUv( swappedUv + g_vSourceNormalLayerScroll.zw * g_flTime, frame ) ));
	}
	return normal;
}

float4 SourceSampleScene( float2 position )
{
	if ( g_bSourceWaterHasRefraction )
	{
		float2 captureUv = g_vSourceWaterRefractionViewport.xy + saturate( CalculateViewportUv( position ) ) * g_vSourceWaterRefractionViewport.zw;
		return Bindless::GetTexture2D( g_nSourceWaterRefraction ).SampleLevel( g_sSourceClamp, captureUv, 0 );
	}
	float2 uv = saturate( CalculateViewportUv( position ) ) * g_vFrameBufferCopyInvSizeAndUvScale.zw;
	return float4( g_tSourceScene.SampleLevel( g_sSourceClamp, uv, 0 ).rgb, 1 );
}

float SourceSceneDepth( float2 position )
{
	position = clamp( position, 0, 1 / g_vInvViewportSize - 1 );
	#if D_SKYBOX
		return Depth::Linearize( 0, position );
	#else
		return Depth::Linearize( Depth::GetNormalized( position ), position );
	#endif
}

float SourceWaterDepth( float2 position, float waterHeight, float capturedAlpha )
{
	if ( g_flSourceAboveWater < 0.5 ) return 1;
	if ( g_bSourceWaterHasRefraction ) return capturedAlpha;
	#if D_SKYBOX
		return 1;
	#else
		position = clamp( position, 0, 1 / g_vInvViewportSize - 1 );
		if ( Depth::GetNormalized( position ) <= 0 ) return 1;
		float3 receiver = Depth::GetWorldPosition( position );
		float height = g_vCameraPositionWs.z - receiver.z;
		if ( abs( height ) < 0.0001 ) return 0;
		float fraction = saturate( (waterHeight - receiver.z) / height );
		return saturate( fraction * SourceSceneDepth( position ) / max( g_flSourceFogEnd - g_flSourceFogStart, 0.001 ) );
	#endif
}

float3 SampleSurfaceNormal( PixelInput i, float2 uv, out float4 normalSample )
{
	normalSample = SourceWaterNormal( uv, i.vTextureCoords.xy, i.flSourceFrame );
	float3 normalTs = normalSample.xyz * 2 - 1;
	if ( g_flSourceHasNormal2 > 0.5 )
	{
		float3 second = g_tNormal2.Sample( g_sNormal2, uv + g_vSourceNormalLayerScroll.zw * g_flTime ).xyz * 2 - 1;
		normalTs = normalize( float3( normalTs.xy + second.xy, normalTs.z * second.z ) );
	}
	return normalTs;
}

float3 CheapWaterColor( PixelInput i )
{
	float4 sampleValue;
	float3 normalTs = SampleSurfaceNormal( i, i.vTextureCoords.xy, sampleValue );
	float3 position = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 eye = normalize( g_vCameraPositionWs.xyz - position );
	float3 normal = normalTs.x * i.vTangentUWs + normalTs.y * i.vTangentVWs + normalTs.z * i.vNormalWs;
	float fresnel = SourceCheapWaterFresnel( eye, normal );
	float3 direction = 2 * dot( normal, eye ) * normal - dot( normal, normal ) * eye;
	float3 reflection = 0;
	if ( g_flSourceHasEnvCube > 0.5 )
		reflection = g_tSourceEnvCube.Sample( g_sSourceCube, direction ).rgb;
	else if ( g_flSourceSceneReflection > 0.5 )
		reflection = EnvMap::From( position, i.vPositionSs, normalize( normal ), float2( 0.02, 0.02 ) );
	float3 color = lerp( g_vSourceFogColor, reflection * g_vSourceCheapReflectTint, fresnel );
	if ( g_bFogEnabled && g_flSourceAboveWater > 0.5 ) color = Fog::Apply( position, i.vPositionSs.xy, color );
	return color;
}

[shader( "pixel" )] ForwardOutput MainPs( PixelInput i )
{
	#if !S_MODE_DEPTH
		if ( SourceCheapWater() )
			return ForwardOut( float4( CheapWaterColor( i ), 1 ), 0 );
	#endif
	float2 uv = SourceUv( i.vTextureCoords.xy, g_vSourceNormalTransformU, g_vSourceNormalTransformV, g_vSourceNormalScroll, i.flSourceFrame );
	float4 normalSample;
	float3 normalTs = SampleSurfaceNormal( i, uv, normalSample );
	float3 normalWs = Vec3TsToWsNormalized( normalTs, normalize( i.vNormalWs ), normalize( i.vTangentUWs ), normalize( i.vTangentVWs ) );
	const float waterRoughness = 0.02;
	#if S_MODE_DEPTH
		return ForwardOut( DepthNormals::Output( normalWs, waterRoughness, 1 ), 0 );
	#else
	float alpha = saturate( i.flSourceAlpha );
	float3 positionWs = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float capturedAlpha = g_bSourceWaterHasRefraction ? SourceSampleScene( i.vPositionSs.xy ).a : 1;
	float unwarpedWaterDepth = SourceWaterDepth( i.vPositionSs.xy, positionWs.z, capturedAlpha );
	float2 offset = normalTs.xy * normalSample.a * g_flSourceRefractAmount * alpha;
	if ( g_flSourceBlurRefract < 0.5 )
		offset *= unwarpedWaterDepth;
	alpha *= saturate( g_flSourceWaterBlend );
	float2 distortedPosition = i.vPositionSs.xy + offset / g_vInvViewportSize;
	float surfaceDepth = Depth::Linearize( Depth::Normalize( i.vPositionSs.z ), i.vPositionSs.xy );
	if ( !g_bSourceWaterHasRefraction )
	{
		if ( SourceSceneDepth( distortedPosition ) < surfaceDepth )
			distortedPosition = i.vPositionSs.xy;
	}

	float4 receiver = SourceSampleScene( distortedPosition );
	float3 scene = receiver.rgb;
	float3 tint = 1;
	float waterDepth = SourceWaterDepth( distortedPosition, positionWs.z, receiver.a );
	if ( g_flSourceBlurRefract > 0.5 )
	{
		scene = 0;
		waterDepth = 0;
		for ( int x = -2; x <= 2; x++ )
			for ( int y = -2; y <= 2; y++ )
			{
				float2 samplePosition = distortedPosition + float2( x, y ) * 0.005 / g_vInvViewportSize;
				float4 sampleColor = SourceSampleScene( samplePosition );
				scene += sampleColor.rgb;
				waterDepth += SourceWaterDepth( samplePosition, positionWs.z, sampleColor.a );
			}
		tint = g_vSourceRefractTint;
		scene /= 25;
		waterDepth /= 25;
	}
	if ( g_flSourceBlur > 0 )
	{
		float blur = min( g_flSourceBlur, 8 );
		scene = (scene * 2
			+ SourceSampleScene( distortedPosition + float2( blur, 0 ) ).rgb
			+ SourceSampleScene( distortedPosition - float2( blur, 0 ) ).rgb
			+ SourceSampleScene( distortedPosition + float2( 0, blur ) ).rgb
			+ SourceSampleScene( distortedPosition - float2( 0, blur ) ).rgb ) / 6;
	}
	if ( g_flSourceHasTint > 0.5 )
		tint *= g_tSourceTint.Sample( g_sSourceTint, uv ).rgb;
	float3 color = scene * tint;

	float fog = g_flSourceAboveWater > 0.5 ? saturate( waterDepth - 0.05 )
		: saturate( (surfaceDepth - g_flSourceFogStart) / max( g_flSourceFogEnd - g_flSourceFogStart, 0.001 ) );
	color = lerp( color, g_vSourceFogColor, fog );

	bool planarReflection = g_bSourceWaterHasReflection;
	if ( planarReflection || g_flSourceHasEnvCube > 0.5 || g_flSourceSceneReflection > 0.5 )
	{
		float3 view = normalize( g_vCameraPositionWs.xyz - positionWs );
		// The cheap overlay samples the normal without the bump transform.
		float3 cheapNormalWs = normalWs;
		if ( !planarReflection )
		{
			float3 cheapNormalTs = SourceWaterNormal( i.vTextureCoords.xy, i.vTextureCoords.xy, i.flSourceFrame ).xyz * 2 - 1;
			cheapNormalWs = cheapNormalTs.x * i.vTangentUWs + cheapNormalTs.y * i.vTangentVWs + cheapNormalTs.z * i.vNormalWs;
		}
		float3 viewTs = float3( dot( view, i.vTangentUWs ), dot( view, i.vTangentVWs ), dot( view, i.vNormalWs ) );
		float fresnel = pow( 1 - saturate( dot( viewTs, normalTs ) ), 5 );
		fresnel *= saturate( (waterDepth - 0.05) * 20 );
		float3 reflection;
		if ( planarReflection )
		{
			float2 reflectedOffset = normalTs.xy * normalSample.a * g_flSourceReflectAmount;
			if ( g_flSourceBlurRefract < 0.5 )
				reflectedOffset *= unwarpedWaterDepth;
			float2 reflectionUv = saturate( CalculateViewportUv( i.vPositionSs.xy ) + reflectedOffset );
			reflectionUv = g_vSourceWaterReflectionViewport.xy + reflectionUv * g_vSourceWaterReflectionViewport.zw;
			reflection = Bindless::GetTexture2D( g_nSourceWaterReflection ).SampleLevel( g_sSourceClamp, reflectionUv, 0 ).rgb;
		}
		else if ( g_flSourceHasEnvCube > 0.5 )
		{
			float3 direction = 2 * dot( cheapNormalWs, view ) * cheapNormalWs - dot( cheapNormalWs, cheapNormalWs ) * view;
			reflection = g_tSourceEnvCube.Sample( g_sSourceCube, direction ).rgb;
		}
		else
		{
			reflection = EnvMap::From( positionWs, i.vPositionSs, normalize( cheapNormalWs ), float2( 0.02, 0.02 ) );
		}
		if ( !planarReflection )
		{
			// GMod overlays cheap reflections on refract-only water. Its distance
			// alpha is additive with Fresnel, then faded at the shoreline.
			float distanceToEye = length( g_vCameraPositionWs.xyz - positionWs );
			float transition = SourceCheapWaterFade( distanceToEye );
			float cheapFresnel = SourceCheapWaterFresnel( view, cheapNormalWs );
			fresnel = saturate( cheapFresnel + transition ) * saturate( (unwarpedWaterDepth - 0.05) * 20 );
			reflection *= g_vSourceCheapReflectTint;
			if ( g_bSourceWaterSSR && g_bSourceWaterHasRefraction )
			{
				float4 screen = DynamicReflections::Sample( i.vPositionSs.xy - g_vViewportOffset, sqrt( waterRoughness ) );
				reflection = lerp( reflection, screen.rgb * g_vSourceReflectTint, saturate( screen.a ) );
			}
		}
		else
			reflection *= g_vSourceReflectTint;
		color = lerp( color, reflection, saturate( fresnel ) );
	}

	// The underside already applies eye-to-surface water fog above. GMod's
	// water shader doesn't apply the camera's height fog a second time.
	if ( g_bFogEnabled && g_flSourceAboveWater > 0.5 )
		color = Fog::Apply( positionWs, i.vPositionSs.xy, color );

	float2 screenUv = saturate( CalculateViewportUv( i.vPositionSs.xy ) ) * g_vFrameBufferCopyInvSizeAndUvScale.zw;
	float3 background = g_tSourceScene.SampleLevel( g_sSourceClamp, screenUv, 0 ).rgb;
	return ForwardOut( float4( lerp( background, color, alpha ), 1 ), ForwardNormalsPack( normalWs, waterRoughness ) );
	#endif
}
#endif
