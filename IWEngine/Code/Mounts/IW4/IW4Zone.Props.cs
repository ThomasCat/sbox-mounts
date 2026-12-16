using IWEngine.Formats;
using System.Globalization;
using System.Text.RegularExpressions;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	/// <summary>PhysPreset (0x38): name, type, then mass, bounce, friction and the two force scales from +0xC, and the sound prefix at +0x20.</summary>
	public override PhysPresetData ReadPhysPreset( uint preset )
	{
		if ( !IsValid( preset, 0x38 ) ) return null;
		var name = String( U32( preset ) );
		// a name with a ',' in front stands for a preset another zone holds
		if ( string.IsNullOrEmpty( name ) || name[0] == ',' ) return null;
		return new PhysPresetData
		{
			Name = name,
			Mass = F32( preset + 0xC ),
			Bounce = F32( preset + 0x10 ),
			Friction = F32( preset + 0x14 ),
			BulletForce = F32( preset + 0x18 ),
			ExplosiveForce = F32( preset + 0x1C ),
			SoundPrefix = String( U32( preset + 0x20 ) ),
		};
	}

	/// <summary>The preset a model names at +0x188, or null.</summary>
	public override string ModelPresetName( uint model )
	{
		uint preset = U32( model + 0x188 );
		return IsValid( preset, 4 ) ? String( U32( preset ) )?.TrimStart( ',' ) : null;
	}

	/// <summary>
	/// The loose objects of a collision map: two lists of DynEntityDef (0x70) at +0x150 and +0x158, counted at +0x148 and
	/// +0x14A. Each holds its kind (1 clutter, 2 breakable), a rotation and origin, its model at +0x20, the effect it breaks
	/// with at +0x30, its physics preset at +0x38 and its health at +0x40. Those made of brushes rather than a model are
	/// left out.
	/// </summary>
	public override List<DynEntData> ReadDynEnts( uint clipMap )
	{
		var result = new List<DynEntData>();
		for ( uint list = 0; list < 2; list++ )
		{
			int count = U16( clipMap + 0x148 + list * 2 );
			uint defs = U32( clipMap + 0x150 + list * 8 );
			if ( count <= 0 || !IsValid( defs, 0x70 * count ) ) continue;
			for ( uint i = 0; i < count; i++ )
			{
				uint def = defs + i * 0x70;
				int kind = I32( def );
				var model = NameOf( XAssetType.XModel, U32( def + 0x20 ) );
				if ( kind is not (1 or 2) || string.IsNullOrEmpty( model ) ) continue;

				var ent = new DynEntData { Breaks = kind == 2, Model = model, Health = I32( def + 0x40 ) };
				for ( uint k = 0; k < 4; k++ ) ent.Rotation[k] = F32( def + 4 + k * 4 );
				for ( uint k = 0; k < 3; k++ ) ent.Origin[k] = F32( def + 0x14 + k * 4 );
				ent.DestroyFx = NameOf( XAssetType.Fx, U32( def + 0x30 ) );

				uint preset = U32( def + 0x38 );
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
