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
	/// <summary>The share of a hit on the whole object that this part takes as well.</summary>
	public float? ReceiveFromParent;
	/// <summary>How much more a blast does it than it would a person, where the object sets that itself.</summary>
	public float? SplashScale;
	/// <summary>Effects, each with the bone it plays at, whether it turns with the bone, and the kind of damage it is for.</summary>
	public List<(string Name, string Tag, bool UseTagAngles, string Cause)> Fx = [];
	/// <summary>Effects played again and again, each with its bone and the seconds between.</summary>
	public List<(string Name, string Tag, float Rate)> LoopFx = [];
	public float DrainAmount, DrainInterval;
	/// <summary>Sound aliases, each with the kind of damage it plays for, or null for any.</summary>
	public List<(string Alias, string Cause)> Sounds = [], LoopSounds = [];
	/// <summary>
	/// The parts that come off as loose objects, by their bones, each with the speed it leaves at along the bone's axes. No
	/// bone is the part itself, and no speed is away from whoever hit it.
	/// </summary>
	public List<(string Tag, float[] Velocity)> Physics = [];
	public bool Explodes;
	public float ForceMin, ForceMax, Range, MinDamage, MaxDamage, OriginOffset = 80;
}

/// <summary>
/// A destructible as the game's script declares it: parts, the first being the object itself, each a run of states.
/// </summary>
public sealed class DestructibleType
{
	public string Name;
	/// <summary>The bone that is the object itself: a hit on it is one on the whole, and not on a part.</summary>
	public string BaseTag;
	/// <summary>Whether it is worked as Call of Duty 4 works them, rather than as the games since do.</summary>
	public bool First;
	public List<List<DestructibleState>> Parts = [];
	/// <summary>The model the object is placed with, where the script names it: the first its own states do.</summary>
	public string BaseModel => Parts.Count > 0 ? Parts[0].Select( s => s.Model ).FirstOrDefault( m => m is not null ) : null;
}
