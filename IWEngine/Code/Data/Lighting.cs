namespace IWEngine.Formats;

public enum LightKind { None, Sun, Spot, Omni }

/// <summary>A light the level was lit with. Its direction points from what it lights back toward the light.</summary>
public sealed class LightData
{
	public LightKind Kind;
	/// <summary>Its place among the level's lights, by which surfaces name it.</summary>
	public int Index;
	/// <summary>How sharply a spot fades across its cone, and the light definition that says how it fades over its radius.</summary>
	public int Exponent;
	public string Definition;
	public bool Shadows;
	public float[] Color = new float[3], Direction = new float[3], Origin = new float[3];
	public float Radius, CosOuter, CosInner;
}

public sealed class ProbeData
{
	public float[] Origin = new float[3];
	/// <summary>The address of the probe's cube image.</summary>
	public uint Image;
}

public sealed class FogData
{
	/// <summary>Where fog starts, and how far past its start it has hidden half of what is behind it.</summary>
	public float Start, Halfway;
	public float[] Color = new float[3];
	/// <summary>
	/// For fog that lies low, as World at War's does: how far up it is half as thick, and where it is as thick as it says.
	/// Below that it is thicker still. No height is fog that is the same all the way up.
	/// </summary>
	public float HalfHeight, Base;
	/// <summary>The most it hides, however far away.</summary>
	public float MaxOpacity = 1;
}
