using IWEngine.Formats;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace IWEngine.T4;

/// <summary>What zombies charges for a weapon, and for its ammunition.</summary>
readonly record struct ZombiePrice( int Weapon, int Ammo );

// What the scripts of the zombies levels say of what they sell. They are read, as none of it is anywhere else.
public sealed partial class WawMount
{
	const string ZombieWeapons = "maps/_zombiemode_weapons.gsc";

	/// <summary>What each weapon costs, by name. The last level's script has the last word.</summary>
	readonly ConcurrentDictionary<string, ZombiePrice> _prices = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What each level's box can give, by the level.</summary>
	readonly ConcurrentDictionary<string, List<string>> _boxes = new( StringComparer.OrdinalIgnoreCase );

	protected override void NoteFile( Zone zone, uint address, string name )
	{
		if ( name.Equals( ZombieWeapons, StringComparison.OrdinalIgnoreCase ) ) ReadPrices( zone.RawFileText( address ) );
		else if ( name.StartsWith( "maps/nazi_zombie_", StringComparison.OrdinalIgnoreCase ) && name.EndsWith( ".gsc", StringComparison.OrdinalIgnoreCase ) )
			ReadBox( PathUtil.StripExtension( name["maps/".Length..] ), zone.RawFileText( address ) );
	}

	/// <summary>add_zombie_weapon( name, hint, cost, voice, voices, ammo cost ), where ammunition is half the weapon's price if it is not given.</summary>
	static readonly Regex PriceLine = new( @"^\s*add_zombie_weapon\(\s*""(\w+)""\s*,\s*&""\w+""\s*,\s*(\d+)\s*(?:,\s*""\w*""\s*(?:,\s*\d+\s*(?:,\s*(\d+)\s*)?)?)?\)", RegexOptions.Multiline );

	/// <summary>include_weapon( name, whether the box has it )</summary>
	static readonly Regex BoxLine = new( @"^\s*include_(?:zombie_)?weapon\(\s*""(\w+)""\s*(,\s*false)?", RegexOptions.Multiline );

	void ReadPrices( string script )
	{
		foreach ( Match line in PriceLine.Matches( script ?? "" ) )
		{
			int cost = int.Parse( line.Groups[2].Value );
			int ammo = line.Groups[3].Success ? int.Parse( line.Groups[3].Value ) : (cost / 2 + 9) / 10 * 10;
			// the levels agree on all but a few, where the later ones ask more
			_prices.AddOrUpdate( line.Groups[1].Value, new ZombiePrice( cost, ammo ), ( _, known ) => cost > known.Weapon ? new ZombiePrice( cost, ammo ) : known );
		}
	}

	void ReadBox( string level, string script )
	{
		var box = BoxLine.Matches( script ?? "" ).Where( m => !m.Groups[2].Success ).Select( m => m.Groups[1].Value ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		if ( box.Count > 0 ) _boxes[level] = box;
	}

	/// <summary>What the box in a level can give.</summary>
	internal IReadOnlyList<string> BoxOf( string level ) =>
		(_boxes.TryGetValue( level ?? "", out var box ) ? box : _boxes.Values.SelectMany( b => b ).Distinct( StringComparer.OrdinalIgnoreCase )).Where( w => GetWeaponData( w ) is { } data && IsUsable( data ) ).ToList();

	internal ZombiePrice PriceOf( string weapon ) => _prices.GetValueOrDefault( weapon ?? "" );
}
