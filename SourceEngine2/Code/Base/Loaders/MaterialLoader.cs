using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace SourceEngine2.Base;

sealed class MaterialLoader( Content content, string file ) : ResourceLoader<GameMount>, ITextureSource
{
	Texture ITextureSource.ResolveTexture( string path ) => content.FindDependency( path, ResourceType.Texture ) is { } uri ? Texture.Load( uri, false ) : null;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		return name == "projected.decal" ? new ProjectedDecalLoader() : null;
	}

	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var data = CompiledMaterial.Read( bytes );
		var material = data.Create( Path, Host.ResolveShader( data.Shader ), this );
		if ( material is null ) return null;

		// A runtime material has no compiled shader flags. Lit draws use the map's
		// probes unless the material opts out or the draw has its own baked lighting.
		if ( material.GetFeature( "F_UNLIT" ) == 0 && material.Attributes.GetInt( "NeedsLightProbe", 1 ) != 0 )
			material.Attributes.Set( "NeedsLightProbe", 1 );

		// A sky occluder is a visibility mask, never an opaque world surface.
		if ( data.Shader == "sky_occluder.vfx" ) material.Attributes.Set( "SkyOccluder", 1 );
		if ( data.Shader == "csgo_lightmappedgeneric.vfx" && material.GetFeature( "F_TEXTURETRANSFORMS" ) != 0 )
			ApplyTextureScroll( material, bytes );

		Host.ConfigureMaterial( material, data.Shader );
		return material;
	}

	static void ApplyTextureScroll( Material material, byte[] bytes )
	{
		foreach ( var parameter in CompiledResource.Read( bytes ).ReadData().Items( "m_dynamicParams" ) )
		{
			if ( parameter is not Dictionary<string, object> data || data.GetValueOrDefault( "m_value" ) is not byte[] code ) continue;
			var target = data.GetValueOrDefault( "m_name" ) switch
			{
				"g_vLayer1TexCoordOffset" => "Layer1TexCoordScrollSpeed",
				"g_vLayer1NormalTexCoordOffset" => "Layer1NormalTexCoordScrollSpeed",
				_ => null
			};
			if ( target is null ) continue;

			// VFX bytecode for frac( float2( u, v ) * time() ). Only fold this
			// complete expression into a scroll rate. Other expressions keep their static values.
			const byte literal = 7, call = 6, multiply = 0x15, end = 0;
			const byte float2 = 26, time = 27, frac = 3;
			if ( code is not [literal, _, _, _, _, literal, _, _, _, _, call, float2, 0, call, time, 0, multiply, call, frac, 0, end] ) continue;
			var u = BinaryPrimitives.ReadSingleLittleEndian( code.AsSpan( 1 ) );
			var v = BinaryPrimitives.ReadSingleLittleEndian( code.AsSpan( 6 ) );
			material.Set( target, new Vector2( u, v ) );
		}
	}
}

file sealed class ProjectedDecalLoader : ResourceLoader
{
	protected override object Load()
	{
		if ( Material.Load( Parent.Path ) is not { IsError: false } material ) return null;
		if ( material.GetTexture( "g_tColor" ) is not { } color ) return null;
		return new DecalDefinition
		{
			ColorTexture = color,
			NormalTexture = material.GetTexture( "g_tNormal" ),
			Width = 1,
			Height = 1
		};
	}
}
