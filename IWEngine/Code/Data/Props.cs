namespace IWEngine.Formats;

/// <summary>How a loose object moves: the game's physics preset.</summary>
public sealed class PhysPresetData
{
	public string Name;
	public float Mass, Bounce, Friction;
	/// <summary>How hard shots and blasts push it.</summary>
	public float BulletForce, ExplosiveForce;
	/// <summary>The start of the names of the sounds it makes when it hits something.</summary>
	public string SoundPrefix;
}

/// <summary>
/// An object a level leaves loose: clutter that physics moves once something disturbs it, or something that breaks.
/// </summary>
public sealed class DynEntData
{
	/// <summary>Whether it breaks when its health is gone, rather than only being knocked about.</summary>
	public bool Breaks;
	public float[] Origin = new float[3];
	/// <summary>x, y, z, w.</summary>
	public float[] Rotation = [0, 0, 0, 1];
	public string Model;
	/// <summary>The effect played where it breaks.</summary>
	public string DestroyFx;
	/// <summary>What it breaks into: models, with where each lies from the object's origin.</summary>
	public List<(string Model, float[] Offset)> Pieces = [];
	/// <summary>The preset's name, with the ',' kept off, and its values where the level's zone holds them.</summary>
	public string PresetName;
	public PhysPresetData Preset;
	public int Health;
}

/// <summary>One state of a destructible's part: what it looks like, and what happens when its health is gone.</summary>
public sealed class DestructibleState
{
	public string Tag, Model;
	public float? Health;
	/// <summary>"no_melee" when blows do it no harm.</summary>
	public string DamageCause;
	/// <summary>The share of a hit on this part that the whole object takes as well.</summary>
	public float? AlsoDamageParent;
	/// <summary>How hard the object's explosion throws this part, as a scale of the explosion's force; none leaves it on.</summary>
	public float? PhysicsOnExplosion;
	public string Fx, FxTag;
	public bool FxUseTagAngles = true;
	public string LoopFx, LoopFxTag;
	public float LoopFxRate;
	public float DrainAmount, DrainInterval;
	/// <summary>Sound aliases, each with the kind of damage it plays for, or null for any.</summary>
	public List<(string Alias, string Cause)> Sounds = [], LoopSounds = [];
	/// <summary>The part comes off as a loose object.</summary>
	public bool Physics;
	public bool Explodes;
	public float ForceMin, ForceMax, Range, MinDamage, MaxDamage;
}

/// <summary>
/// A destructible as the game's script declares it: parts, the first being the object itself, each a run of states.
/// </summary>
public sealed class DestructibleType
{
	public string Name;
	public List<List<DestructibleState>> Parts = [];
	/// <summary>The model the object is placed with: the first its own states name.</summary>
	public string BaseModel => Parts.Count > 0 ? Parts[0].Select( s => s.Model ).FirstOrDefault( m => m is not null ) : null;
}
