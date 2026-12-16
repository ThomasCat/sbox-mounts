using IW4.Formats;

namespace IW4;

public sealed partial class Mw2Mount
{
	string[][] _impacts;

	/// <summary>The multiplayer game's effects for what strikes or goes off at a surface, by kind of impact and surface.</summary>
	string[][] Impacts => _impacts ??= (GetZone( "common_mp" ) is { } loaded ? ZoneReader.ReadImpacts( loaded.Zone ) : null) ?? [];

	internal string ImpactEffect( int row, int surface ) =>
		row >= 0 && row < Impacts.Length && surface >= 0 && surface < Impacts[row].Length ? Impacts[row][surface] : null;

	// after the surfaces, each row has an effect for a body: hit and killed, in the body and in the head
	const int Wound = 31, FatalWound = 32, HeadWound = 33, FatalHeadWound = 34;

	/// <summary>The row of effects for a bullet, by what the weapon says its bullets are. What comes out behind has the next.</summary>
	static int BulletRow( int impact ) => impact switch { 1 => 0, 5 or 6 => 5, _ => 2 };

	/// <summary>A bullet that strikes someone: a puff of blood where it goes in, and the sound of it.</summary>
	internal void Bleed( Scene scene, WeaponData weapon, Transform at )
	{
		if ( Application.IsDedicatedServer ) return;
		int impact = weapon?.ImpactRow ?? 2;
		Mw2Fx.Play( scene, ImpactEffect( BulletRow( impact ), Wound ), at );
		PlaySound( impact switch { 2 => "bullet_large_flesh", 3 or 4 => "bullet_ap_flesh", _ => "bullet_small_flesh" }, at.Position );
	}

	/// <summary>The bullet that kills someone sprays blood where it goes in, and goes out of the other side of them.</summary>
	internal void BleedOut( Scene scene, int impact, bool head, Vector3 at, Vector3 way )
	{
		if ( Application.IsDedicatedServer ) return;
		int column = head ? FatalHeadWound : FatalWound, row = BulletRow( impact );
		Mw2Fx.Play( scene, ImpactEffect( row, column ), new Transform( at, Rotation.LookAt( -way ) ) );
		Mw2Fx.Play( scene, ImpactEffect( row + 1, column ), new Transform( at + way * (head ? 8 : 12), Rotation.LookAt( way ) ) );
	}

	/// <summary>Reads the effects of hitting someone ahead of the first hit.</summary>
	internal void ReadyWounds()
	{
		if ( Application.IsDedicatedServer ) return;
		foreach ( int row in (int[])[0, 1, 2, 3, 5, 6] )
			for ( int column = Wound; column <= FatalHeadWound; column++ ) GetEffect( ImpactEffect( row, column ) );
	}

	/// <summary>Reads what throwing something needs before it is thrown, so the first one to go off does not hold up the game.</summary>
	internal void ReadyThrown( ThrowData thrown )
	{
		if ( Application.IsDedicatedServer ) return;
		LoadModel( thrown.Model );
		GetEffect( thrown.BlastEffect );
		GetEffect( thrown.Trail );
		if ( thrown.Flight is { } flight ) GetEffect( flight.DudEffect );
		if ( thrown.ImpactRow < 0 ) return;
		foreach ( var surface in (string[])["default", "concrete", "dirt", "metal", "wood"] )
			GetEffect( ImpactEffect( thrown.ImpactRow, Mw2Surface.Index( surface ) ) );
	}
}
