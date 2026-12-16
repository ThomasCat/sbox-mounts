using IWEngine.Formats;

namespace IWEngine;

public abstract partial class IWGameMount
{
	string[][] _impacts;

	/// <summary>The multiplayer game's effects for what strikes or goes off at a surface, by kind of impact and surface.</summary>
	string[][] Impacts => _impacts ??= (GetZone( MultiplayerZone ) is { } loaded ? loaded.Zone.ReadImpacts() : null) ?? [];

	internal string ImpactEffect( int row, int surface ) =>
		row >= 0 && row < Impacts.Length && surface >= 0 && surface < Impacts[row].Length ? Impacts[row][surface] : null;

	// after the surfaces, each row has an effect for a body: hit and killed, in the body and in the head
	const int Wound = 29, FatalWound = 30, HeadWound = 31, FatalHeadWound = 32;

	/// <summary>A bullet that strikes someone: a puff of blood where it goes in, and the sound of it.</summary>
	internal void Bleed( Scene scene, WeaponData weapon, Transform at )
	{
		if ( Application.IsDedicatedServer ) return;
		IWFx.Play( scene, this, ImpactEffect( weapon?.BulletRow ?? 0, Wound ), at );
		PlaySound( $"{weapon?.BulletSound ?? "bullet_small"}_flesh", at.Position );
	}

	/// <summary>The bullet that kills someone sprays blood where it goes in, and goes out of the other side of them.</summary>
	internal void BleedOut( Scene scene, int row, bool head, Vector3 at, Vector3 way )
	{
		if ( Application.IsDedicatedServer ) return;
		int column = head ? FatalHeadWound : FatalWound;
		IWFx.Play( scene, this, ImpactEffect( row, column ), new Transform( at, Rotation.LookAt( -way ) ) );
		IWFx.Play( scene, this, ImpactEffect( row + 1, column ), new Transform( at + way * (head ? 8 : 12), Rotation.LookAt( way ) ) );
	}

	/// <summary>Reads the effects of hitting someone ahead of the first hit.</summary>
	internal void ReadyWounds()
	{
		if ( Application.IsDedicatedServer ) return;
		for ( int row = 0; row < 8; row++ )
			for ( int column = Wound; column <= FatalHeadWound; column++ ) GetEffect( ImpactEffect( row, column ) );
	}

	/// <summary>Reads what throwing something needs before it is thrown, so the first one to go off does not hold up the game.</summary>
	internal void ReadyThrown( ThrowData thrown )
	{
		if ( Application.IsDedicatedServer ) return;
		LoadModel( thrown.Model );
		GetEffect( thrown.BlastEffect );
		if ( thrown.Flight is { } flight )
		{
			GetEffect( flight.Trail );
			GetEffect( flight.DudEffect );
		}
		if ( thrown.ImpactRow < 0 ) return;
		foreach ( var surface in (string[])["default", "concrete", "dirt", "metal", "wood"] )
			GetEffect( ImpactEffect( thrown.ImpactRow, IWSurface.Index( surface ) ) );
	}
}
