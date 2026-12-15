namespace IWEngine;

/// <summary>
/// The engine's lights made to fade as the game's do: in a near straight line from their middle to nothing at their radius,
/// in stored colour. Left as they come, the engine's are at their full for a hundred units whatever their radius and then
/// drop away, which drew a hard edged disc on whatever was near.
/// </summary>
static class IWLight
{
	// The engine's fade is s( 1 / (l d + q d^2) - 1 / (l r + q r^2) ), never more than one. These meet the game's fade, taken
	// to linear light, half way out, and keep within a few hundredths of it past the middle fifth.
	const float Linear = 0.27f, Quadratic = 0.09f;

	public static void Fade( PointLight light, float radius )
	{
		radius = MathF.Max( radius, 1 );
		light.Radius = radius;
		light.LinearAttenuation = 1 / (Linear * radius);
		light.Attenuation = 0;
	}

	/// <summary>A spot's fade has no straight part to set, so it keeps its full a little further out.</summary>
	public static void Fade( SpotLight light, float radius )
	{
		radius = MathF.Max( radius, 1 );
		light.Radius = radius;
		light.Attenuation = 10000 / (Quadratic * radius * radius);
	}
}
