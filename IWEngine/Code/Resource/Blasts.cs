using IWEngine.Formats;

namespace IWEngine;

public abstract partial class IWGameMount
{
	string[][] _impacts;

	/// <summary>The multiplayer game's effects for what strikes or goes off at a surface, by kind of impact and surface.</summary>
	string[][] Impacts => _impacts ??= (GetZone( MultiplayerZone ) is { } loaded ? loaded.Zone.ReadImpacts() : null) ?? [];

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
			GetEffect( ImpactEffect( thrown.ImpactRow, IWSurface.Index( surface ) ) );
	}
}
