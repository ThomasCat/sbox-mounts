using Vec2 = System.Numerics.Vector2;

namespace IWEngine.Formats;

/// <summary>A pane of glass that can be broken: a flat outline about its own origin, with the glass through its z axis.</summary>
public sealed class GlassPane
{
	/// <summary>The materials of the pane whole and once it has cracked.</summary>
	public string Material, Cracked;
	/// <summary>Half of how thick the glass is.</summary>
	public float HalfThickness;
	/// <summary>A quaternion, x y z w.</summary>
	public float[] Rotation = new float[4];
	public float[] Origin = new float[3];
	/// <summary>The corners in order, in the pane's plane, and the material's coordinates at each.</summary>
	public Vec2[] Corners, TexCoords;
}
