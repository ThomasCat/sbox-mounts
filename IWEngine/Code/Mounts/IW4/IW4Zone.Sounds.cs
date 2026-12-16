using IWEngine.Formats;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	/// <summary>The engine sounds of a VehicleDef: four names from +0x230, each a pointer to the pointer to it, and the speed at +0x250.</summary>
	public override VehicleSounds ReadVehicleSounds( uint vehicle )
	{
		string Name( uint at )
		{
			uint stub = U32( vehicle + at );
			uint text = IsValid( stub, 8 ) ? U32( stub ) : 0;
			return IsValid( text ) ? String( text ) : null;
		}
		return new VehicleSounds { IdleLow = Name( 0x230 ), IdleHigh = Name( 0x238 ), EngineLow = Name( 0x240 ), EngineHigh = Name( 0x248 ), Speed = F32( vehicle + 0x250 ) };
	}

	/// <summary>
	/// The sounds of a sound alias list: 0x88 byte entries, each with a file at +0x28, its least and greatest volume, pitch
	/// and distance from +0x34, its flags at +0x50 (the first is that it loops) and how likely it is at +0x58.
	/// </summary>
	public override List<SoundAliasData> ReadSoundAliases( uint list )
	{
		var sounds = new List<SoundAliasData>();
		uint aliases = U32( list + 8 );
		int count = I32( list + 0x10 );
		if ( count <= 0 || count > 256 || !IsValid( aliases, 0x88 * count ) ) return sounds;

		for ( uint i = 0; i < count; i++ )
		{
			uint alias = aliases + i * 0x88;
			if ( SoundAliasFile( alias ) is not { } file ) continue;
			sounds.Add( new SoundAliasData
			{
				File = file,
				MinVolume = F32( alias + 0x34 ),
				MaxVolume = F32( alias + 0x38 ),
				MinPitch = F32( alias + 0x3C ),
				MaxPitch = F32( alias + 0x40 ),
				MinDistance = F32( alias + 0x44 ),
				MaxDistance = F32( alias + 0x48 ),
				Loops = (U32( alias + 0x50 ) & 1) != 0,
				Probability = F32( alias + 0x58 ),
				Secondary = U32( alias + 0x10 ) is var second && IsValid( second ) ? String( second ) : null,
			} );
		}
		return sounds;
	}
}
