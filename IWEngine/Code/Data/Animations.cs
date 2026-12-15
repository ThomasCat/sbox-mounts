namespace IWEngine.Formats;

/// <summary>One bone's keys in an animation. Frames are key frame numbers; values are 4 (rotation) or 3 floats a key.</summary>
public sealed class AnimTrack
{
	public string Bone;
	public int[] RotationFrames;
	public float[] Rotations;
	public int[] TranslationFrames;
	public float[] Translations;
}

public sealed class AnimData
{
	public string Name;
	/// <summary>The number of the last frame.</summary>
	public int FrameCount;
	public float FrameRate;
	public bool Loop;
	public List<AnimTrack> Tracks = [];
	/// <summary>Named events at a fraction of the animation's length.</summary>
	public List<(string Name, float Time)> Notifies = [];

	/// <summary>A track's rotation at a frame as x, y, z, w; false if the track has none.</summary>
	public static bool Rotation( AnimTrack track, float frame, Span<float> result )
	{
		if ( track.RotationFrames is null ) return false;
		Find( track.RotationFrames, frame, out int a, out int b, out float t );
		float dot = 0;
		for ( int k = 0; k < 4; k++ ) dot += track.Rotations[a * 4 + k] * track.Rotations[b * 4 + k];
		float sign = dot < 0 ? -1 : 1, length = 0;
		for ( int k = 0; k < 4; k++ )
		{
			result[k] = track.Rotations[a * 4 + k] * (1 - t) + track.Rotations[b * 4 + k] * t * sign;
			length += result[k] * result[k];
		}
		length = MathF.Sqrt( length );
		if ( length < 1e-6f ) { result[0] = result[1] = result[2] = 0; result[3] = 1; return true; }
		for ( int k = 0; k < 4; k++ ) result[k] /= length;
		return true;
	}

	/// <summary>A track's translation at a frame; false if the track has none.</summary>
	public static bool Translation( AnimTrack track, float frame, Span<float> result )
	{
		if ( track.TranslationFrames is null ) return false;
		Find( track.TranslationFrames, frame, out int a, out int b, out float t );
		for ( int k = 0; k < 3; k++ ) result[k] = track.Translations[a * 3 + k] * (1 - t) + track.Translations[b * 3 + k] * t;
		return true;
	}

	static void Find( int[] frames, float frame, out int a, out int b, out float t )
	{
		a = 0;
		while ( a + 1 < frames.Length && frames[a + 1] <= frame ) a++;
		b = Math.Min( a + 1, frames.Length - 1 );
		int span = frames[b] - frames[a];
		t = span <= 0 ? 0 : Math.Clamp( (frame - frames[a]) / span, 0, 1 );
	}
}
