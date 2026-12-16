using Sandbox;
using System;

namespace SourceEngine2.Base;

abstract partial class GameMount
{
	static void CreateLocalLight( GameObject world, MapLoader.ObjectEntry entity, MapObjects objects )
	{
		var range = entity.GetValue( "range", 1024f );
		if ( range <= 0 ) return;
		var go = Create( world, entity );
		objects.Register( entity, go );
		if ( entity.TypeName is "light_omni" or "light_omni2" )
		{
			var point = go.AddComponent<PointLight>();
			point.Radius = range;
			ConfigureLocalLight( point, entity );
			return;
		}

		// A spot covers the emitting hemisphere of a rectangle. For an orthographic
		// light, frame its footprint at the far plane, without adding another sun.
		var spot = go.AddComponent<SpotLight>();
		spot.Radius = range;
		if ( entity.TypeName == "light_rect" )
		{
			spot.ConeInner = 80;
			spot.ConeOuter = 89;
		}
		else if ( entity.TypeName == "light_ortho" )
		{
			var size = new Vector2( entity.GetValue( "orthowidth", range ), entity.GetValue( "orthoheight", range ) );
			spot.ConeOuter = MathF.Atan2( size.Length * 0.5f, range ).RadianToDegree();
			spot.ConeInner = spot.ConeOuter;
		}
		else
		{
			spot.ConeInner = entity.GetValue( "innerconeangle", 45f );
			spot.ConeOuter = entity.GetValue( "outerconeangle", 60f );
		}
		ConfigureLocalLight( spot, entity );
	}

	static void ConfigureLocalLight( Light light, MapLoader.ObjectEntry entity )
	{
		light.LightColor = LightColor( entity );
		light.Shadows = entity.GetValue<int>( "castshadows" ) == 1;
		if ( light is SpotLight spot && entity.GetString( "lightcookie" ) is { } cookie && cookie.StartsWith( "mount://", StringComparison.Ordinal ) )
			spot.Cookie = entity.GetResource<Texture>( "lightcookie" );

		if ( !entity.GetValue( "renderdiffuse", true ) ) light.Contribution &= ~Light.LightContribution.Diffuse;
		if ( entity.GetValue( "renderspecular", 1 ) == 0 ) light.Contribution &= ~Light.LightContribution.Specular;
		if ( entity.GetValue( "rendertransmissive", 1 ) == 0 ) light.Contribution &= ~Light.LightContribution.Transmissive;

		// Newer light entities store fog intensity in stops. Older lights use a linear multiplier.
		var modern = entity.TypeName is "light_omni2" or "light_rect";
		var mode = modern ? entity.GetValue<int>( "fog" ) : entity.GetValue( "foglighting", 2 );
		light.FogMode = mode < 2 ? Light.FogInfluence.Disabled :
			mode == 3 || entity.GetValue( "fogshadows", -1 ) == 0 ? Light.FogInfluence.WithoutShadows : Light.FogInfluence.Enabled;
		light.FogStrength = modern ? MathF.Pow( 2, entity.GetValue<float>( "fogstrength" ) ) : entity.GetValue( "fogcontributionstrength", 1f );
	}

	static Color LinearColor( MapLoader.ObjectEntry entity, string key ) =>
		((Color32)entity.GetValue( key, Color.White )).ToColor( srgb: true );

	static Color LightColor( MapLoader.ObjectEntry entity )
	{
		var brightness = entity.GetValue( "brightness", 1f );
		if ( entity.TypeName is "light_omni2" or "light_rect" )
			brightness = MathF.Pow( 2, brightness ) * entity.GetValue( "brightnessscale", 1f );

		return (LinearColor( entity, "color" ) * brightness).WithAlpha( 1 );
	}
}
