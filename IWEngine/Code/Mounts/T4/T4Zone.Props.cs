using IWEngine.Formats;

namespace IWEngine.T4;

sealed partial class T4Zone
{
	/// <summary>PhysPreset (0x30): name, type, then mass, bounce, friction and the two force scales, and the sound prefix at +0x1C.</summary>
	public override PhysPresetData ReadPhysPreset( uint preset )
	{
		if ( !IsValid( preset, 0x30 ) ) return null;
		var name = String( U32( preset ) );
		// a name with a ',' in front stands for a preset another zone holds
		if ( string.IsNullOrEmpty( name ) || name[0] == ',' ) return null;
		return new PhysPresetData
		{
			Name = name,
			Mass = F32( preset + 8 ),
			Bounce = F32( preset + 12 ),
			Friction = F32( preset + 16 ),
			BulletForce = F32( preset + 20 ),
			ExplosiveForce = F32( preset + 24 ),
			SoundPrefix = String( U32( preset + 28 ) ),
		};
	}

	/// <summary>The preset a model names at +0xD4, or null.</summary>
	public override string ModelPresetName( uint model )
	{
		uint preset = U32( model + 0xD4 );
		return IsValid( preset, 4 ) ? String( U32( preset ) )?.TrimStart( ',' ) : null;
	}

	/// <summary>
	/// The loose objects of a collision map: two lists of DynEntityDef (0x54) at +0x110 and +0x114, counted at +0x106
	/// and +0x108. Each holds its kind (1 clutter, 2 breakable), a rotation and origin, its model at +0x20, the effect and
	/// pieces it breaks into at +0x28 and +0x2C, its physics preset at +0x30 and its health at +0x34. Those made of
	/// brushes rather than a model are left out.
	/// </summary>
	public override List<DynEntData> ReadDynEnts( uint clipMap )
	{
		var result = new List<DynEntData>();
		for ( uint list = 0; list < 2; list++ )
		{
			int count = U16( clipMap + 0x106 + list * 2 );
			uint defs = U32( clipMap + 0x110 + list * 4 );
			if ( count <= 0 || !IsValid( defs, 0x54 * count ) ) continue;
			for ( uint i = 0; i < count; i++ )
			{
				uint def = defs + i * 0x54;
				int kind = I32( def );
				var model = NameOf( XAssetType.XModel, U32( def + 0x20 ) );
				if ( kind is not (1 or 2) || string.IsNullOrEmpty( model ) ) continue;

				var ent = new DynEntData { Breaks = kind == 2, Model = model, Health = I32( def + 0x34 ) };
				for ( uint k = 0; k < 4; k++ ) ent.Rotation[k] = F32( def + 4 + k * 4 );
				for ( uint k = 0; k < 3; k++ ) ent.Origin[k] = F32( def + 0x14 + k * 4 );
				ent.DestroyFx = NameOf( XAssetType.Fx, U32( def + 0x28 ) );

				// XModelPieces (12): name, count, then pieces of 16 bytes: a model and its offset
				uint pieces = U32( def + 0x2C );
				if ( IsValid( pieces, 12 ) )
				{
					int pieceCount = I32( pieces + 4 );
					uint first = U32( pieces + 8 );
					for ( uint p = 0; p < pieceCount && IsValid( first, 16 * pieceCount ); p++ )
					{
						var piece = NameOf( XAssetType.XModel, U32( first + p * 16 ) );
						if ( !string.IsNullOrEmpty( piece ) )
							ent.Pieces.Add( (piece, [F32( first + p * 16 + 4 ), F32( first + p * 16 + 8 ), F32( first + p * 16 + 12 )]) );
					}
				}

				uint preset = U32( def + 0x30 );
				if ( IsValid( preset, 4 ) )
				{
					ent.PresetName = String( U32( preset ) )?.TrimStart( ',' );
					ent.Preset = ReadPhysPreset( preset );
				}
				result.Add( ent );
			}
		}
		return result;
	}
}
