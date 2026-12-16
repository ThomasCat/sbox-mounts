// HEADER: Description = "Call of Duty 4 level surface: the game's baked light, its one main light and its probe";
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

#endif

#include "levellight.hlsl"

#if ( PROGRAM == VFX_PROGRAM_PS )

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	// the vertex colour tints a surface, and its alpha fades blended layers such as one terrain texture over another
	float4 texel = g_tColor.Sample( g_sWrap, uv );
	float4 color = texel * i.vColor;

	#if S_ALPHA_TEST
		clip( color.a - 0.5 );
	#endif

	color.rgb *= g_vTint;
	return LevelPixel( i, color, ToStored( texel.rgb ) * i.vColor.rgb * g_vTint, ReadMaps( uv ), g_vEnvMapParms );
}

#endif
