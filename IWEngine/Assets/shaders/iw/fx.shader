// HEADER: Description = "Infinity Ward engine effect sprites: a texture times the sprite's colour, blended, added or screened, softened where it meets what is behind it";
// HEADER: DevShader = true;

#include "sbox/pass.slangh"

Mode( Forward );

#include "sbox/common_features.slangh"
#include "sbox/shared.slangh"

struct VertexInput
{
	float3 WorldPosition : POSITION < Semantic( None ); >;
	float4 Color : COLOR0 < Semantic( None ); >;
	float4 TexCoord : TEXCOORD0 < Semantic( None ); >;
};

struct PixelInput
{
	float4 vPositionPs : SV_Position;
	float4 vColor : TEXCOORD1;
	float4 vTexCoord : TEXCOORD2;
	float3 vWorld : TEXCOORD3;
	property float4 vPositionSs { get { return vPositionPs; } }
};

[shader( "vertex" )] PixelInput MainVs( const VertexInput v )
{
	PixelInput i;
	i.vPositionPs = Position3WsToPs( v.WorldPosition );
	i.vColor = v.Color;
	i.vTexCoord = v.TexCoord;
	i.vWorld = v.WorldPosition;
	return i;
}

#define CUSTOM_MATERIAL_INPUTS 1
#include "sbox/pixel.slangh"

Texture2D g_tEffect < Attribute( "EffectTexture" ); SrgbRead( true ); >;
SamplerState g_sEffect < Filter( MIN_MAG_MIP_LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
// the frame as it was before the effects, or part way through a cloud of them, to blend against as the game does
Texture2D g_tFxFrame < Attribute( "FxFrame" ); SrgbRead( false ); >;
SamplerState g_sFxFrame < Filter( MIN_MAG_MIP_POINT ); AddressU( CLAMP ); AddressV( CLAMP ); >;
bool g_bFxFrame < Attribute( "FxFrameValid" ); Default( 0 ); >;

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );

// 0 blends by alpha, 1 adds, 2 screens, 3 is cut out by alpha; screening is added here, as the frame is brighter than
// white where it is lit hard and screening by its inverse would darken it
#if ( D_FX_BLEND == 1 || D_FX_BLEND == 2 )
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
#else
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif
RenderState( SrcBlendAlpha, ZERO );
RenderState( DstBlendAlpha, ONE );

float3 ToStored( float3 c ) { c = max( c, 0 ); return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( c, 1.0 / 2.4 ) - 0.055; }
float3 ToLinear( float3 c ) { c = max( c, 0 ); return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

// The fog at a point: its colour, stored, and how much of what is behind it hides. The game mixes it in stored colour.
float4 LevelFog( float3 world )
{
	float4 fog = Fog::Calculate( world );
	return float4( ToStored( fog.rgb ), fog.a * Fog::GetWeight() );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	DynamicCombo( D_FX_BLEND, 0..3, Sys( ALL ) );

	float4 tex = g_tEffect.Sample( g_sEffect, i.vTexCoord.xy );
	// the game multiplies in stored colour, so the sprite's colour is made linear before it is applied
	float3 color = tex.rgb * ToLinear( i.vColor.rgb );
	float alpha = tex.a * i.vColor.a;

	#if ( D_FX_BLEND == 3 )
		clip( alpha - 0.5 );
		alpha = 1;
	#endif

	// sprites fade where they come close to what is behind them, rather than cutting into it
	float feather = i.vTexCoord.z;
	if ( feather > 0 )
	{
		float3 behind = Depth::GetWorldPosition( i.vPositionSs.xy );
		// one that is drawn nearer the eye than it is softens from where it is
		float gap = distance( behind, g_vCameraPositionWs ) - distance( i.vWorld, g_vCameraPositionWs ) - ( i.vTexCoord.w < -0.5 ? -1 - i.vTexCoord.w : i.vTexCoord.w );
		alpha *= saturate( gap / feather );
	}

	// some of the game's materials are drawn without fog, and have this below zero
	bool foggy = i.vTexCoord.w > -0.5;
	float keep = foggy ? Fog::Transmittance( i.vWorld, i.vPositionSs.xy ) : 1;

	// The game blends into a frame that holds stored (gamma) colour, so an added flame lifts a bright sky far more than
	// adding the same light here would. Where the frame before the effects can be read, what an added sprite would take
	// it to in stored colour is worked out against it, and the difference is added.
	float3 before = 0;
	bool against = g_bFxFrame;
	if ( against )
		before = g_tFxFrame.SampleLevel( g_sFxFrame, i.vPositionSs.xy * g_vInvViewportSize.xy, 0 ).rgb;
	float3 storedBefore = ToStored( before );

	#if ( D_FX_BLEND == 1 || D_FX_BLEND == 2 )
		// adding effects scale their colour by alpha first, and fog hides them as it does what they light
		float3 added = saturate( color ) * alpha * keep;
		if ( !against ) return float4( added, 0 );
		// the sprite's share (its alpha, and what fog leaves of it) scales its stored colour, as in the game: scaled before the
		// colour is stored, a faint puff of smoke came out several times too bright
		float3 reached = min( storedBefore + ToStored( saturate( color ) ) * alpha * keep, max( storedBefore, 1 ) );
		return float4( max( ToLinear( reached ) - before, 0 ), 0 );
	#else
		float3 fogged = color;
		if ( foggy )
		{
			float4 fog = LevelFog( i.vWorld );
			fogged = Fog::GetWeight() > 0
				? ApplyVolumetricFog( ToLinear( lerp( ToStored( color ), fog.rgb, fog.a ) ), i.vWorld, i.vPositionSs.xy )
				: Fog::Apply( i.vWorld, i.vPositionSs.xy, color );
		}
		if ( !against ) return float4( fogged, alpha );
		// The game mixes the sprite into the frame's stored colour, where faint pale smoke over a dark wall lifts it far
		// less than the same mix of linear colour (and dark smoke over a bright sky hides more of it). The blend here is of
		// linear colour, so the share is changed to the one that brings the frame to where the game's mix would. The
		// colour is left alone: a colour worked out against one copy of the frame piled its errors into black where
		// smoke overlapped, while a share stays between nothing and all.
		const float3 weights = float3( 0.2126, 0.7152, 0.0722 );
		float3 reached = ToLinear( lerp( storedBefore, ToStored( saturate( fogged ) ), alpha ) );
		float span = dot( fogged - before, weights );
		float share = saturate( dot( reached - before, weights ) / ( abs( span ) < 1e-4 ? 1e-4 : span ) );
		// where the sprite is nearly the colour of what is behind it the share means little, and its own alpha stands
		return float4( fogged, lerp( alpha, share, saturate( abs( span ) * 25 ) ) );
	#endif
}
