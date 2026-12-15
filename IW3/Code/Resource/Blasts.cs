using IW3.Formats;

namespace IW3;

public sealed partial class Cod4Mount
{
	string[][] _impacts;

	/// <summary>The multiplayer game's effects for what strikes or goes off at a surface, by kind of impact and surface.</summary>
	string[][] Impacts => _impacts ??= (GetZone( "common_mp" ) is { } loaded ? ZoneReader.ReadImpacts( loaded.Zone ) : null) ?? [];

	internal string ImpactEffect( int row, int surface ) =>
		row >= 0 && row < Impacts.Length && surface >= 0 && surface < Impacts[row].Length ? Impacts[row][surface] : null;

	/// <summary>Reads what throwing something needs before it is thrown, so the first one to go off does not hold up the game.</summary>
	internal void ReadyThrown( ThrowData thrown )
	{
		if ( Application.IsDedicatedServer ) return;
		LoadModel( thrown.Model );
		GetEffect( thrown.BlastEffect );
		if ( thrown.ImpactRow < 0 ) return;
		foreach ( var surface in (string[])["default", "concrete", "dirt", "metal", "wood"] )
			GetEffect( ImpactEffect( thrown.ImpactRow, Cod4Surface.Index( surface ) ) );
	}
}
