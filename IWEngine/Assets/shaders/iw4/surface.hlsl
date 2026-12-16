// What both of the game's surface shaders do the same way: generic.shader, for all that the engine lights, and level.shader,
// for what a level is made of. Only code for pixels is in here. Each shader declares the settings and textures this reads
// before including it, and has its own copy of the vertex shader: one that is included compiles, but the compiler then
// leaves out the forms of it the renderer draws many meshes at once with, and says nothing.
#ifndef IW4_SURFACE_HLSL
#define IW4_SURFACE_HLSL

#if ( PROGRAM == VFX_PROGRAM_PS )

// The depth and normals pass wants the surface, not its colour: the game's own lighting stays out of it
bool DrawingDepth()
{
	#ifdef SBOX_PASS_SLANGH
		return DepthNormals::WantsDepthNormals();
	#else
		return false;
	#endif
}

// The game adds light up in true brightness, which it takes to be the square of a colour as it is stored
float3 ToStored( float3 c ) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( max( c, 0 ), 1.0 / 2.4 ) - 0.055; }

/// <summary>
/// How much of what lies around it a surface gives back, in linear light: the square of its stored specular colour, by the
/// share its material gives for the angle it is seen at.
/// </summary>
float3 Mirrored( float4 env, float3 specular, float VdotN )
{
	return specular * specular * lerp( env.x, env.y, pow( max( abs( 1 - abs( VdotN ) ), 0.00001 ), env.z ) );
}

/// <summary>
/// What a probe gives, to the power a material sets for it. Never quite black: black to the power of nothing, which is
/// what a material with no specular map sets, is not a number, and no surface times that is black again. Where a probe
/// had a black side (a dark room, a night sky) such surfaces came out full white for as far as they reflected that side,
/// and cyan where only its green and blue were black.
/// </summary>
float3 Raised( float3 probe, float power ) { return pow( max( probe, 0.00001 ), power ); }

/// <summary>What light that lies on top of a surface is scaled by for the blend by its opacity to leave it whole.</summary>
float OverBlend( float opacity ) { return opacity > 0.004 ? 1 / max( opacity, 0.02 ) : 0; }

/// <summary>What a material's normal and specular maps say of a point: the way its surface leans, and how it shines.</summary>
struct SurfaceMaps
{
	float3 NormalTs;
	// how far it leans each way, as the game's own lighting reads it
	float2 Bump;
	float Roughness;
	// the reflected colour, stored, with gloss in alpha
	float4 Specular;
};

SurfaceMaps ReadMaps( float2 uv )
{
	SurfaceMaps maps;
	// normal maps keep x in alpha and y in green
	// the game's normal maps hold how far the surface leans each way, as far as about two to one
	maps.NormalTs = float3( 0, 0, 1 );
	maps.Bump = float2( 0, 0 );
	if ( g_flHasNormal > 0.5 )
	{
		float4 packed = g_tNormal.Sample( g_sWrap, uv );
		maps.Bump = float2( packed.a * 4.08 - 2.08, packed.g * 4.0645 - 2.0645 );
	}
	if ( g_vDetailScale.x > 0 )
	{
		float4 packed = g_tDetail.Sample( g_sWrap, uv * g_vDetailScale );
		maps.Bump += float2( packed.a * 4.08 - 2.08, packed.g * 4.0645 - 2.0645 );
	}
	maps.NormalTs = normalize( float3( maps.Bump, 1 ) );

	// specular maps hold the reflected colour, with gloss in alpha
	// The game's highlight is sharp to the power 2^(9.4 gloss) + 7; nothing it draws is metal, its specular map only
	// sets how much it reflects.
	maps.Roughness = g_flRoughness;
	maps.Specular = float4( 0, 0, 0, 0 );
	if ( g_flHasSpecular > 0.5 )
	{
		float4 specular = g_tSpecular.Sample( g_sWrap, uv );
		maps.Specular = float4( ToStored( specular.rgb ), specular.a );
		float power = exp2( specular.a * 9.3775 ) + 7;
		maps.Roughness = sqrt( sqrt( 2 / ( power + 2 ) ) );
	}
	return maps;
}

#endif

#endif
