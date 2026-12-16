using IWEngine.Formats;
using IWEngine.T4;

namespace IWEngine;

public abstract partial class IWGameMount
{
	string[][] _impacts;

	/// <summary>The game's effects for what strikes or goes off at a surface, by kind of impact and surface.</summary>
	string[][] Impacts => _impacts ??= (GetZone( ImpactZone ) is { } loaded ? loaded.Zone.ReadImpacts() : null) ?? [];

	internal string ImpactEffect( int row, int surface ) =>
		row >= 0 && row < Impacts.Length && surface >= 0 && surface < Impacts[row].Length ? Impacts[row][surface] : null;

	/// <summary>The row of what is thrown and lands without going off.</summary>
	internal int BounceRow => Engine < 4 ? 8 : 11;
	/// <summary>The row of a grenade going off.</summary>
	internal int GrenadeRow => Engine < 4 ? 9 : 12;
	/// <summary>What is seen of a launched grenade that breaks up, where it has no effect of its own for that.</summary>
	internal string DudEffect( int surface ) => Engine < 4 ? ImpactEffect( 11, surface ) : null;

	/// <summary>Whether its charges have lights and beams on them.</summary>
	internal virtual bool HasChargeLights => true;

	/// <summary>The stream of a flamethrower, by the name of its table.</summary>
	internal virtual FlameData GetFlame( string table ) => null;

	/// <summary>Told of everything thrown as it appears, on every machine.</summary>
	internal virtual void Threw( IWGrenade thrown ) { }

	/// <summary>What a game does besides when something thrown or launched goes off. On the host.</summary>
	internal virtual void WentOff( Scene scene, WeaponData weapon, GameObject thrower, Vector3 origin, GameObject struck ) { }

	// after the surfaces, each row has an effect for a body: hit and killed, in the body and in the head
	int WoundColumn( bool head, bool fatal ) => (Engine < 4 ? FirstSurfaces : Contents.SurfaceTypes.Length) + (head ? 2 : 0) + (fatal ? 1 : 0);
	/// <summary>How many surfaces Call of Duty 4 has.</summary>
	const int FirstSurfaces = 29;

	/// <summary>A bullet that strikes someone: a puff of blood where it goes in, and the sound of it.</summary>
	internal void Bleed( Scene scene, WeaponData weapon, Transform at )
	{
		if ( Application.IsDedicatedServer ) return;
		IWFx.Play( scene, this, ImpactEffect( weapon?.BulletRow ?? 0, WoundColumn( false, false ) ), at );
		PlaySound( $"{weapon?.BulletSound ?? "bullet_small"}_flesh", at.Position );
	}

	/// <summary>The bullet that kills someone sprays blood where it goes in, and goes out of the other side of them.</summary>
	internal void BleedOut( Scene scene, int row, bool head, Vector3 at, Vector3 way )
	{
		if ( Application.IsDedicatedServer ) return;
		int column = WoundColumn( head, true );
		IWFx.Play( scene, this, ImpactEffect( row, column ), new Transform( at, Rotation.LookAt( -way ) ) );
		IWFx.Play( scene, this, ImpactEffect( row + 1, column ), new Transform( at + way * (head ? 8 : 12), Rotation.LookAt( way ) ) );
	}

	/// <summary>Reads the effects of hitting someone ahead of the first hit.</summary>
	internal void ReadyWounds()
	{
		if ( Application.IsDedicatedServer ) return;
		for ( int row = 0; row < 8; row++ )
			for ( int column = WoundColumn( false, false ); column <= WoundColumn( true, true ); column++ ) GetEffect( ImpactEffect( row, column ) );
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
			GetEffect( ImpactEffect( thrown.ImpactRow, IWSurface.Index( surface ) ) );
	}
}
