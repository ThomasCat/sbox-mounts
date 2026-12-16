namespace IWEngine.Formats;

/// <summary>One of the sounds a sound alias can play, with how the game plays it.</summary>
public sealed class SoundAliasData
{
	/// <summary>The sound's file, or the name of one held in a zone.</summary>
	public string File;
	public float MinVolume, MaxVolume, MinPitch, MaxPitch, Probability;
	/// <summary>How far it is at its full, and how far it is heard at all.</summary>
	public float MinDistance, MaxDistance;
	/// <summary>How it fades from its full to nothing: how far between the two, and how loud there. In a straight line if not given.</summary>
	public float[] Fade;
	/// <summary>The group of sounds it is mixed with and the curve it fades along, by their numbers, where the game has such.</summary>
	public int Bus = -1, Curve = -1;
	public bool Loops;
	/// <summary>Another alias the game plays along with it, if any.</summary>
	public string Secondary;
}

/// <summary>The sounds of a vehicle's engine, and the speed at which it is at its loudest, in units a second.</summary>
public sealed class VehicleSounds
{
	public string IdleLow, IdleHigh, EngineLow, EngineHigh;
	public float Speed;
}

/// <summary>What is heard all over a level: a track that loops, and sounds now and then.</summary>
public sealed class AmbienceData
{
	public string Track;
	/// <summary>The seconds between one sound and the next.</summary>
	public float MinDelay, MaxDelay;
	public List<(string Alias, float Weight)> Events = [];
}
