import sbox.surface.v1;
#include "specular.slangh"
#include "environment_brdf.slangh"
#include "blend.slangh"
#include "texture_coordinates.slangh"

public struct BlendPaint
{
	public float4 Weights : TEXCOORD4;
}

[VertexLayout( VertexLayout.Common ), StreamWhen( Stream.VertexPaintBlend, Layers ), DepthBias( 250, 0.5 ), ShaderFlag( "SupportsLightmapping" ), ShaderFlagIf( "overlay", "Overlay" )]
public struct LightmappedGeneric : ISurface
{
	typealias Varyings = BlendPaint;

	Texture2D EnvironmentBrdf;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState BrdfSampler;
	[Feature] bool EnvironmentBrdfLookup;

	[Sampler( Filter.Anisotropic, Address.Wrap, 8 )] SamplerState WrapSampler;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState OcclusionSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;

	[Feature, DepthBias] bool Overlay;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Layer1NormalRoughness;
	Texture2D Layer1AmbientOcclusion;
	[Srgb] Texture2D Layer2Color;
	Texture2D Layer2NormalRoughness;
	Texture2D Layer2AmbientOcclusion;
	Texture2D BlendModulation;
	Texture2D Layer1Detail;
	Texture2D Layer2Detail;
	[Feature, ParameterKey( "Detailtexture" ), Range( 0, 2 )] int DetailMode;
	float2 Layer1DetailScale = 4;
	float2 Layer2DetailScale = 4;
	float4 Layer1DetailTintAndBlend = 1;
	float4 Layer2DetailTintAndBlend = 1;
	[Feature, ParameterKey( "Texturetransforms" )] bool TextureTransforms;
	float2 Layer1TexCoordScale = 1;
	float2 Layer1TexCoordCenter = 0.5;
	float2 Layer1TexCoordOffset;
	float2 Layer1TexCoordScrollSpeed;
	float Layer1TexCoordRotation;
	float2 Layer1NormalTexCoordScale = 1;
	float2 Layer1NormalTexCoordCenter = 0.5;
	float2 Layer1NormalTexCoordOffset;
	float2 Layer1NormalTexCoordScrollSpeed;
	float Layer1NormalTexCoordRotation;
	float2 Layer2TexCoordScale = 1;
	float2 Layer2TexCoordCenter = 0.5;
	float2 Layer2TexCoordOffset;
	float Layer2TexCoordRotation;
	float2 Layer2NormalTexCoordScale = 1;
	float2 Layer2NormalTexCoordCenter = 0.5;
	float2 Layer2NormalTexCoordOffset;
	float Layer2NormalTexCoordRotation;
	float2 BlendModulateTexCoordScale = 1;
	float2 BlendModulateTexCoordCenter = 0.5;
	float2 BlendModulateTexCoordOffset;
	float BlendModulateTexCoordRotation;
	bool FogEnabled = true;
	[Feature] bool SpecularDirect;
	[Feature] bool SpecularIndirect;
	[Feature] bool Layers;
	[Feature, Range( 0, 3 )] int FancyBlending;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	float AlphaTestReference = -1;
	float AntiAliasedEdgeStrength = 1;
	float OpacityScale = 1;
	float VertexColorOpacityScale = 1;
	[Color] float3 ColorTint = 1;
	[Color] float3 Layer1Tint = 1;
	[Color] float3 Layer2Tint = 1;
	[Color] float3 LayerBorderTint = 1;
	float ModelTintAmount = 1;
	float Metalness;
	float BlendSoftness = 0.5;
	float LayerBorderOffset;
	float LayerBorderSoftness = 0.5;
	float LayerBorderStrength = 0.5;
	float BevelBlendWidth = 4;
	float BevelBlendSharpness = 2;
	float BevelBlendStrength;

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		if ( SpecularIndirect && EnvironmentBrdfLookup )
		{
			float roughness = dot( light.Roughness, float2( 0.5 ) );
			light.IndirectDiffuse *= 1 - EnvironmentReflectionFactor( EnvironmentBrdf, BrdfSampler, roughness, dot( o.Normal, i.View ), light.SpecularColor );
		}
		return FinishSpecular( lighting, o, light, SpecularDirect, SpecularIndirect );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateLayers( i, o, ClampSampler );
		else
			EvaluateLayers( i, o, WrapSampler );
	}

	void EvaluateLayers( SurfaceInput<Varyings> i, inout SurfaceOutput o, SamplerState filtering )
	{
		float2 uv = i.Uv;
		float2 normalUv = uv;
		if ( TextureTransforms )
		{
			uv = SecondaryTextureUv( uv, Layer1TexCoordScale, Layer1TexCoordCenter, Layer1TexCoordOffset, Layer1TexCoordRotation );
			normalUv = SecondaryTextureUv( uv, Layer1NormalTexCoordScale, Layer1NormalTexCoordCenter, Layer1NormalTexCoordOffset, Layer1NormalTexCoordRotation );
			uv += frac( i.Time * Layer1TexCoordScrollSpeed );
			normalUv += frac( i.Time * Layer1NormalTexCoordScrollSpeed );
		}
		float4 color = i.Sample( Color, uv, filtering );
		color.rgb *= SrgbGammaToLinear( Layer1Tint );
		float3 normalRoughness = i.Sample( Layer1NormalRoughness, normalUv, filtering ).rgb;
		float ao = i.Sample( Layer1AmbientOcclusion, uv, OcclusionSampler ).r;
		float weight = 0;
		float3 bevelContribution = 0;
		if ( Layers )
		{
			float paint = i.Varyings.Weights.r;
			weight = paint;
			if ( FancyBlending > 0 )
			{
				float2 maskUv = TextureTransforms ? SecondaryTextureUv( uv, BlendModulateTexCoordScale, BlendModulateTexCoordCenter, BlendModulateTexCoordOffset, BlendModulateTexCoordRotation ) : uv;
				float4 modulation = i.Sample( BlendModulation, maskUv, filtering );
				float mask = FancyBlending == 3 ? modulation.a : modulation.g;
				weight = LayerWeight( paint, mask, FancyBlending == 1 ? modulation.r : BlendSoftness );
				if ( FancyBlending > 1 )
				{
					// The original material expression negates the authored offset before the shader subtracts it.
					float edge = LayerWeight( saturate( paint + LayerBorderOffset ), mask, LayerBorderSoftness );
					color.rgb *= lerp( 1.0, SrgbGammaToLinear( LayerBorderTint ), ( 1.0 - abs( 2.0 * edge - 1.0 ) ) * LayerBorderStrength );
					float profile = LayerWeight( paint, mask, BlendSoftness * BevelBlendWidth );
					float3 displaced = i.PositionFromOrigin + i.Normal * ( profile * BevelBlendStrength );
					float3 face = cross( ddx_fine( displaced ), ddy_fine( displaced ) );
					float orientation = dot( face, i.Normal ) < 0.0 ? -1.0 : 1.0;
					float amount = saturate( ( 1.0 - abs( 2.0 * profile - 1.0 ) ) * BevelBlendSharpness );
					bevelContribution = face * ( orientation * amount * rsqrt( max( dot( face, face ), 1e-20 ) ) );
				}
			}
			float2 layer2Uv = TextureTransforms ? SecondaryTextureUv( uv, Layer2TexCoordScale, Layer2TexCoordCenter, Layer2TexCoordOffset, Layer2TexCoordRotation ) : uv;
			float2 normal2Uv = TextureTransforms ? SecondaryTextureUv( uv, Layer2NormalTexCoordScale, Layer2NormalTexCoordCenter, Layer2NormalTexCoordOffset, Layer2NormalTexCoordRotation ) : uv;
			float4 second = i.Sample( Layer2Color, layer2Uv, filtering );
			second.rgb *= SrgbGammaToLinear( Layer2Tint );
			color = lerp( color, second, weight );
			normalRoughness = lerp( normalRoughness, i.Sample( Layer2NormalRoughness, normal2Uv, filtering ).rgb, weight );
			ao = lerp( ao, i.Sample( Layer2AmbientOcclusion, layer2Uv, OcclusionSampler ).r, weight );
		}

		if ( DetailMode > 0 )
		{
			float3 detail = i.Sample( Layer1Detail, uv * Layer1DetailScale, filtering ).rgb * Layer1DetailTintAndBlend.rgb;
			float strength = Layer1DetailTintAndBlend.a;
			if ( DetailMode == 2 && Layers )
			{
				float3 second = i.Sample( Layer2Detail, uv * Layer2DetailScale, filtering ).rgb * Layer2DetailTintAndBlend.rgb;
				detail = lerp( detail, second, weight );
				strength = lerp( strength, Layer2DetailTintAndBlend.a, weight );
			}
			color.rgb *= lerp( 1.0, 2.0 * detail, strength );
		}

		o.Albedo = color.rgb * ColorTint * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		o.Normal = i.NormalFromHemiOctahedron( normalRoughness.rg );
		if ( Layers && FancyBlending > 1 ) o.Normal = normalize( o.Normal + bevelContribution );
		// The lightmapped surface keeps a finite specular lobe on perfectly smooth texels.
		o.Roughness = max( normalRoughness.b, 0.0525 );
		o.Metalness = Metalness;
		o.Fog = FogEnabled;
		o.Specular = SpecularDirect || SpecularIndirect;
		o.AmbientOcclusion = ao;
		o.Opacity = 1;
		o.AlphaTestReference = AlphaTestReference >= 0 ? AlphaTestReference : ( Overlay ? 0.01 : 0.5 );
		if ( AlphaTest || Translucent )
		{
			float fade = i.VertexTint.a * VertexColorOpacityScale;
			o.Opacity = color.a * fade * fade;
			if ( Translucent )
			{
				o.Opacity *= OpacityScale;
				if ( Overlay ) o.Opacity -= o.AlphaTestReference;
				clip( o.Opacity - 0.001 );
			}
		}
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TextureTransforms ? Layer1TexCoordScale : 1.0;
	}
}
