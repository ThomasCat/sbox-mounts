namespace UnrealEngine2.Postal2;

internal static class Units
{
	internal const float InchesPerUnit = 100f / (80f * 2.54f);
	// KAddImpulse scales gameplay momentum by 0.01 after converting length.
	// With impulses in gameplay units, one Karma mass unit therefore carries 100 units of mass.
	internal const float GameplayMassPerKarmaMass = 100f;

	// RadiusDamage scales its own push (75 mass, 4 in/s per damage, capped at 400 in/s).
	// Match the authored impulse at the centre and leave falloff and body distribution to s&box.
	internal static float BlastForceScale( float damage, float impulse )
	{
		float baseImpulse = 75f * System.MathF.Min( damage * 4f, 400f );
		return baseImpulse > 0 ? impulse / baseImpulse : 0;
	}
}
