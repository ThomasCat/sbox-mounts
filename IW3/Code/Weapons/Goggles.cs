using IW3.Formats;
using System.Collections.Concurrent;

namespace IW3;

public sealed partial class Cod4Mount
{
	internal const string GogglesOverlay = "nightvision_overlay_goggles";
	const string GogglesModel = "viewmodel_nvg", GogglesMaterial = "mc/mtl_nvg_viewmodel";

	readonly ConcurrentDictionary<string, AnimData> _goggleAnims = new( StringComparer.OrdinalIgnoreCase );
	volatile XModelData _goggles;

	/// <summary>The night vision goggles as the hands hold them, or null if the game has none.</summary>
	internal XModelData Goggles => _goggles;

	/// <summary>
	/// Keeps what the goggles need as the zones are gone through. It is little, but spread over the campaign's levels:
	/// looked for when a weapon is first taken out, it would mean opening several of them again.
	/// </summary>
	void NoteGoggles( Zone zone, XAssetType type, uint address, string name )
	{
		try
		{
			if ( type == XAssetType.XAnim && name.Contains( "_nvg_", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( !_goggleAnims.ContainsKey( name ) ) _goggleAnims.TryAdd( name, ZoneReader.ReadAnim( zone, address ) );
			}
			else if ( type == XAssetType.XModel && name == GogglesModel ) _goggles ??= ZoneReader.ReadModel( zone, address );
			else if ( type == XAssetType.Material && name is GogglesOverlay or GogglesMaterial ) _materialData.TryAdd( name, ZoneReader.ReadMaterial( zone, address ) );
		}
		catch ( Exception e ) { Log.Warning( $"{name}: {e.Message}" ); }
	}

	/// <summary>A weapon's animation by its role, or null if it has none.</summary>
	internal AnimData WeaponAnim( WeaponData weapon, string role )
	{
		if ( role is "nvg_on" or "nvg_off" ) return GoggleAnim( weapon, role );
		return weapon.Anims.TryGetValue( role, out var name ) && Find( XAssetType.XAnim, name, out var zone, out var address ) ? ZoneReader.ReadAnim( zone, address ) : null;
	}

	/// <summary>
	/// A gun's animation for putting the goggles on or taking them off. Only the campaign's weapons name theirs, so for
	/// multiplayer's it is found by the gun its idle animation is named after, without its attachments. The few guns the
	/// campaign never has with goggles use those of one held alike.
	/// </summary>
	AnimData GoggleAnim( WeaponData weapon, string role )
	{
		if ( weapon.Anims.TryGetValue( role, out var own ) && _goggleAnims.TryGetValue( own, out var anim ) ) return anim;

		var ending = role == "nvg_on" ? "_nvg_puton" : "_nvg_takeoff";
		var gun = weapon.Anims.GetValueOrDefault( "idle" ) ?? "";
		int idle = gun.IndexOf( "_idle", StringComparison.OrdinalIgnoreCase );
		if ( idle > 0 ) gun = gun[..idle];
		while ( gun.Length > 0 )
		{
			if ( _goggleAnims.TryGetValue( gun + ending, out anim ) ) return anim;
			if ( gun.EndsWith( "silencer", StringComparison.OrdinalIgnoreCase ) ) gun = gun[..^"silencer".Length];
			else if ( gun.EndsWith( "m203", StringComparison.OrdinalIgnoreCase ) ) gun = gun[..^"m203".Length];
			else gun = gun.LastIndexOf( '_' ) is > 0 and var part ? gun[..part] : "";
		}
		return _goggleAnims.GetValueOrDefault( (weapon.BoltAction ? "viewmodel_remington" : "viewmodel_m4") + ending );
	}
}
