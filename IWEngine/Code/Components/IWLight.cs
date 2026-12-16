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

	/// <summary>
	/// How far out a light keeps its full, for the engine's fade to come nearest the fade a picture of the game's shows,
	/// between a quarter and three fifths of the way out. The picture goes from the light outwards, as the screen has it.
	/// </summary>
	static float Fit( Texture fade, bool squared, float otherwise )
	{
		if ( fade is null || fade.Width < 8 || fade.GetPixels() is not { Length: > 0 } pixels ) return otherwise;
		float wanted = 0, has = 0;
		for ( float x = 0.25f; x <= 0.6f; x += 0.05f )
		{
			var pixel = pixels[(int)(x * fade.Width)];
			float own = MathF.Pow( MathF.Max( pixel.r, MathF.Max( pixel.g, pixel.b ) ) / 255f, 2.2f ), ours = 1 / (squared ? x * x : x) - 1;
			wanted += own * ours;
			has += ours * ours;
		}
		return Math.Clamp( wanted / has, 0.005f, 2 );
	}

	public static void Fade( PointLight light, float radius, Texture fade = null )
	{
		radius = MathF.Max( radius, 1 );
		light.Radius = radius;
		light.LinearAttenuation = 1 / (Fit( fade, false, Linear ) * radius);
		light.Attenuation = 0;
	}

	/// <summary>A spot's fade has no straight part to set, so it keeps its full a little further out.</summary>
	public static void Fade( SpotLight light, float radius, Texture fade = null )
	{
		radius = MathF.Max( radius, 1 );
		light.Radius = radius;
		light.Attenuation = 10000 / (Fit( fade, true, Quadratic ) * radius * radius);
	}
}
