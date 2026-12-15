namespace IWEngine.Formats;

/// <summary>One of the sounds a sound alias can play, with how the game plays it.</summary>
public sealed class SoundAliasData
{
	/// <summary>The sound's file, or the name of one held in a zone.</summary>
	public string File;
	public float MinVolume, MaxVolume, MinPitch, MaxPitch, Probability;
	/// <summary>How far it is at its full, and how far it is heard at all.</summary>
	public float MinDistance, MaxDistance;
	public bool Loops;
}

/// <summary>What is heard all over a level: a track that loops, and sounds now and then.</summary>
public sealed class AmbienceData
{
	public string Track;
	/// <summary>The seconds between one sound and the next.</summary>
	public float MinDelay, MaxDelay;
	public List<(string Alias, float Weight)> Events = [];
}
