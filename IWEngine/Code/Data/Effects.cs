using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;
using Vec4 = System.Numerics.Vector4;

namespace IWEngine.Formats;

/// <summary>What an effect element draws or does.</summary>
public enum FxElemType { Billboard, Oriented, Tail, Trail, Cloud, Model, OmniLight, SpotLight, Sound, Decal, Runner }

/// <summary>
/// An effect: elements that spawn on a loop, elements that spawn once when it starts, and elements only other elements
/// emit as they move.
/// </summary>
public sealed class FxEffectData
{
	public string Name;
	public int LoopingCount, OneShotCount;
	public FxElemData[] Elems;
}

/// <summary>A range the game picks from as the base plus a random share of the amplitude.</summary>
public readonly record struct FxRange( float Base, float Amplitude )
{
	public float Pick( float random ) => Base + random * Amplitude;
}

/// <summary>One sample of an element's velocity over its life: moving in its own frame and in the world, in units a millisecond.</summary>
public struct FxVelocitySample
{
	public Vec3 Local, LocalAmplitude, World, WorldAmplitude;
}

/// <summary>One sample of how an element looks over its life: two colours it picks between, then each value and its amplitude.</summary>
public struct FxVisualSample
{
	/// <summary>Red, green, blue and alpha from 0 to 1.</summary>
	public Vec4 ColorA, ColorB;
	public float RotationDelta, RotationDeltaAmplitude, RotationTotal, RotationTotalAmplitude;
	public Vec2 Size, SizeAmplitude;
	public float Scale, ScaleAmplitude;
}

/// <summary>An element of an effect, as the game's FxElemDef holds it.</summary>
public sealed class FxElemData
{
	public const int RandomRoll = 0x8, SpawnRelative = 0x2, OffsetMask = 0x30, OffsetSphere = 0x10, OffsetCylinder = 0x20, RunMask = 0xC0,
		RunRelativeToSpawn = 0x40, RunRelativeToEffect = 0x80, RunRelativeToOffset = 0xC0, UseCollision = 0x100, DieOnTouch = 0x200,
		DrawWithViewModel = 0x800, LocalVelocity = 0x1000000, WorldVelocity = 0x2000000, Gravity = 0x4000000,
		ModelPhysics = 0x8000000, NonUniformScale = 0x10000000;

	public int Flags;
	public FxElemType Type;
	public bool Looping;
	/// <summary>A looping element spawns every interval, so many times (int.MaxValue for ever); a one-shot element spawns a count picked from the range.</summary>
	public int LoopInterval, LoopCount;
	public FxRange OneShotCount;
	/// <summary>Distances from the camera: spawning only inside one, fading in beyond one and out within another.</summary>
	public FxRange SpawnRange, FadeIn, FadeOut;
	/// <summary>Milliseconds.</summary>
	public FxRange SpawnDelay, LifeSpan;
	public FxRange[] SpawnOrigin = new FxRange[3], SpawnAngles = new FxRange[3], AngularVelocity = new FxRange[3];
	public FxRange OffsetRadius, OffsetHeight, InitialRotation, GravityScale, Bounce;
	public int AtlasBehavior, AtlasIndex, AtlasFps, AtlasLoops, AtlasColumnBits, AtlasRowBits, AtlasEntries;
	public FxVelocitySample[] Velocity;
	public FxVisualSample[] Visual;
	/// <summary>Material names for sprites, model names, effect names for runners, sound aliases.</summary>
	public string[] Visuals;
	public string OnImpact, OnDeath, Emitted;
	/// <summary>The corners of the box it strikes things with, both nothing for a point.</summary>
	public Vec3 CollideMins, CollideMaxs;
	public FxRange EmitDistance, EmitVariance;
	public int SortOrder, LightingFraction;
	/// <summary>Set for a trail: the shape it is drawn as.</summary>
	public FxTrailData Trail;
}

/// <summary>
/// What a trail is drawn as: a section across the way it goes, carried from each of the points it leaves to the next. The
/// section is of edges, each with the place of its two ends and how far down the image they are. The image runs along the trail.
/// </summary>
public sealed class FxTrailData
{
	/// <summary>Milliseconds the image takes to run its length along the trail, the other way for less than none.</summary>
	public int ScrollTime;
	/// <summary>How much of the trail the image covers, and how far apart its points are.</summary>
	public float RepeatDistance, SplitDistance;
	public (Vec2 A, Vec2 B, float VA, float VB)[] Edges = [];
}

/// <summary>An effect a level places: where, which way, and its delay in seconds (for a looping one, between plays).</summary>
public sealed class FxPlacement
{
	public string Id, Effect;
	/// <summary>The sound alias that loops there, if any.</summary>
	public string Sound;
	public bool Loop;
	public Vec3 Origin, Angles;
	public float Delay;
	/// <summary>The number a script sets it off by, or 0 for one that plays from the start.</summary>
	public int Exploder;
}
