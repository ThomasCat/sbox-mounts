// HEADER: Description = "World at War level surface of two or three layers, one faded over another";
// World at War draws one ground or wall over another in one go, where the games before and after draw a surface of its own
// over the first. The vertex colour is no colour here: green and blue are how much there is of the second and third layers,
// red of the first. The second and third have coordinates of their own, and as these may be turned against the first's, how
// the lean of their normal maps is to be turned to match.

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
	// the second layer's coordinates and the third's
	float4 vLayers : TEXCOORD2 < Semantic( None ); >;
	// how each one's lean turns, two rows of two
	float4 vTurn1 : TEXCOORD3 < Semantic( None ); >;
	float4 vTurn2 : TEXCOORD4 < Semantic( None ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
	float4 vLayers : TEXCOORD8;
	float4 vTurn1 : TEXCOORD9;
	float4 vTurn2 : TEXCOORD10;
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
	i.vLayers = v.vLayers;
	i.vTurn1 = v.vTurn1;
	i.vTurn2 = v.vTurn2;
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

#endif

#include "levellight.hlsl"

#if ( PROGRAM == VFX_PROGRAM_PS )

CreateInputTexture2D( ColorMap1, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( NormalMap1, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 0.5 ) );
CreateInputTexture2D( SpecularMap1, Srgb, 8, "None", "_spec", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
CreateInputTexture2D( ColorMap2, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( NormalMap2, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 0.5 ) );
CreateInputTexture2D( SpecularMap2, Srgb, 8, "None", "_spec", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tColor1 < Channel( RGBA, Box( ColorMap1 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tNormal1 < Channel( RGBA, Box( NormalMap1 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tSpecular1 < Channel( RGBA, Box( SpecularMap1 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tColor2 < Channel( RGBA, Box( ColorMap2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tNormal2 < Channel( RGBA, Box( NormalMap2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tSpecular2 < Channel( RGBA, Box( SpecularMap2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

// Of each layer over the first: whether there is one, whether it is cut out by its alpha and not faded by it, and whether
// it has a normal map and a specular map
float4 g_vLayer1 < Default4( 1, 0, 0, 0 ); >;
float4 g_vLayer2 < Default4( 0, 0, 0, 0 ); >;
float3 g_vTint1 < Default3( 1, 1, 1 ); >;
float3 g_vTint2 < Default3( 1, 1, 1 ); >;
float4 g_vEnvMapParms1 < Default4( 0, 0, 1, 0 ); >;
float4 g_vEnvMapParms2 < Default4( 0, 0, 1, 0 ); >;

/// <summary>What has been laid down so far of a surface, its colours as stored and by how much of it there is.</summary>
struct Laid
{
	float3 Color;
	float Alpha;
	float2 Bump;
	float4 Specular;
	float4 Mirror;
};

/// <summary>
/// Lays one more layer over a surface, as the game's shaders for these do: the colour and the lean by the texture's alpha
/// and the vertex's weight, and the gloss and the mirroring by how much there is in its specular map.
/// </summary>
void LayOver( inout Laid laid, float4 kind, Texture2D colorMap, Texture2D normalMap, Texture2D specularMap, float2 uv, float4 turn, float amount, float3 tint, float4 mirror )
{
	if ( kind.x < 0.5 ) return;
	float4 texel = colorMap.Sample( g_sWrap, uv );
	float weight = texel.a * amount;
	bool cut = kind.y > 0.5;
	if ( cut ) weight = weight >= 0.5 ? 1 : 0;

	laid.Color = lerp( laid.Color, ToStored( texel.rgb ) * tint, weight );
	laid.Alpha = 1 - ( 1 - laid.Alpha ) * ( 1 - weight );

	float2 bump = 0;
	if ( kind.z > 0.5 )
	{
		float4 packed = normalMap.Sample( g_sWrap, uv );
		float2 lean = float2( packed.a * 4.08 - 2.08, packed.g * 4.0645 - 2.0645 );
		turn = turn * 2 - 1;
		bump = float2( dot( lean, turn.xy ), dot( lean, turn.zw ) );
	}
	laid.Bump = lerp( laid.Bump, bump, weight );

	if ( kind.w > 0.5 )
	{
		float4 specular = specularMap.Sample( g_sWrap, uv );
		specular.rgb = ToStored( specular.rgb );
		float shine = cut ? weight : saturate( dot( specular.rgb, 10 ) ) * amount;
		laid.Specular.rgb = laid.Specular.rgb * ( 1 - weight ) + specular.rgb * ( cut ? weight : amount );
		laid.Specular.a = lerp( laid.Specular.a, specular.a, shine );
		laid.Mirror = lerp( laid.Mirror, mirror, shine );
	}
	else laid.Specular.rgb *= 1 - weight;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 texel = g_tColor.Sample( g_sWrap, i.vTextureCoords.xy );
	SurfaceMaps maps = ReadMaps( i.vTextureCoords.xy );

	Laid laid;
	laid.Alpha = 1;
	#if S_TRANSLUCENT || S_ALPHA_TEST
		laid.Alpha = texel.a * i.vColor.r;
	#endif
	#if S_ALPHA_TEST
		laid.Alpha = laid.Alpha >= 0.5 ? 1 : 0;
	#endif
	// what isn't there has no colour to show through the layers over it
	laid.Color = ToStored( texel.rgb ) * g_vTint * laid.Alpha;
	laid.Bump = maps.Bump;
	laid.Specular = float4( maps.Specular.rgb * laid.Alpha, maps.Specular.a );
	laid.Mirror = g_vEnvMapParms;

	LayOver( laid, g_vLayer1, g_tColor1, g_tNormal1, g_tSpecular1, i.vLayers.xy, i.vTurn1, i.vColor.g, g_vTint1, g_vEnvMapParms1 );
	LayOver( laid, g_vLayer2, g_tColor2, g_tNormal2, g_tSpecular2, i.vLayers.zw, i.vTurn2, i.vColor.b, g_vTint2, g_vEnvMapParms2 );

	#if S_ALPHA_TEST
		clip( laid.Alpha - 0.5 );
	#endif
	#if S_TRANSLUCENT
		laid.Color /= max( laid.Alpha, 0.001 );
		laid.Specular.rgb /= max( laid.Alpha, 0.001 );
	#endif

	maps.Bump = laid.Bump;
	maps.NormalTs = normalize( float3( laid.Bump, 1 ) );
	maps.Specular = laid.Specular;
	maps.Roughness = sqrt( sqrt( 2 / ( exp2( laid.Specular.a * 9.3775 ) + 9 ) ) );
	return LevelPixel( i, float4( ToLinear( laid.Color ), laid.Alpha ), laid.Color, maps, laid.Mirror );
}

#endif
