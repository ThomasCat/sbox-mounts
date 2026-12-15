using IWEngine.Formats;

namespace IWEngine.IW3;

sealed partial class IW3Zone
{
	/// <summary>
	/// The sounds of a sound alias list: 0x5C byte entries, each with a file at +16, its least and greatest volume, pitch
	/// and distance from +24, its flags at +48 (the first is that it loops) and how likely it is at +56.
	/// </summary>
	public override List<SoundAliasData> ReadSoundAliases( uint list )
	{
		var sounds = new List<SoundAliasData>();
		uint aliases = U32( list + 4 );
		int count = I32( list + 8 );
		if ( count <= 0 || count > 256 || !IsValid( aliases, 0x5C * count ) ) return sounds;

		for ( uint i = 0; i < count; i++ )
		{
			uint alias = aliases + i * 0x5C;
			if ( SoundAliasFile( alias ) is not { } file ) continue;
			sounds.Add( new SoundAliasData
			{
				File = file,
				MinVolume = F32( alias + 24 ),
				MaxVolume = F32( alias + 28 ),
				MinPitch = F32( alias + 32 ),
				MaxPitch = F32( alias + 36 ),
				MinDistance = F32( alias + 40 ),
				MaxDistance = F32( alias + 44 ),
				Loops = (U32( alias + 48 ) & 1) != 0,
				Probability = F32( alias + 56 ),
			} );
		}
		return sounds;
	}
}
