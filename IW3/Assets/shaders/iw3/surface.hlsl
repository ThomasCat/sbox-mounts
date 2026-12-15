// What both of the game's surface shaders do the same way: generic.shader, for all that the engine lights, and level.shader,
// for what a level is made of. Only code for pixels is in here. Each shader declares the settings and textures this reads
// before including it, and has its own copy of the vertex shader: one that is included compiles, but the compiler then
// leaves out the forms of it the renderer draws many meshes at once with, and says nothing.
#ifndef IW3_SURFACE_HLSL
#define IW3_SURFACE_HLSL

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
		maps.NormalTs = normalize( float3( maps.Bump, 1 ) );
	}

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
