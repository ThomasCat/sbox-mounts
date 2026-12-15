using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// What a piece of a level's collision is made of in the game's own terms. The engine has fewer surfaces than the game, and
/// grenades bounce, sound and blow up by the game's.
/// </summary>
[Alias( "IW3.Cod4Surface", "Cod4Surface" )]
public sealed class IWSurface : Component
{
	/// <summary>An index into the game's list of surfaces.</summary>
	[Property] public int Type { get; set; }

	internal static int Index( string name ) => Math.Max( 0, Array.IndexOf( Contents.SurfaceTypes, name ) );

	/// <summary>What something hit by a trace is made of, by the name of the engine's surface where it is not a level's own.</summary>
	internal static int Of( in SceneTraceResult tr )
	{
		if ( !tr.Hit ) return 0;
		if ( tr.GameObject.IsValid() )
		{
			if ( tr.GameObject.GetComponent<IWSurface>() is { } known ) return known.Type;
			if ( IWWeapon.IsFlesh( tr ) ) return Index( "flesh" );
		}
		var surface = tr.Surface;
		for ( int i = 0; i < 4 && surface.IsValid(); i++, surface = surface.GetBaseSurface() )
		{
			var name = surface.ResourceName?.ToLowerInvariant() ?? "";
			foreach ( var (part, type) in Names )
				if ( name.Contains( part ) ) return Index( type );
		}
		// most of what is built is of something like concrete
		return Index( "concrete" );
	}

	static readonly (string Part, string Type)[] Names =
	[
		("wood", "wood"), ("fabric", "cloth"), ("cloth", "cloth"), ("carpet", "carpet"), ("grass", "grass"), ("glass", "glass"),
		("metal", "metal"), ("cardboard", "paper"), ("paper", "paper"), ("water", "water"), ("ceramic", "ceramic"), ("tile", "ceramic"),
		("plastic", "plastic"), ("rubber", "rubber"), ("sand", "sand"), ("gravel", "gravel"), ("mud", "mud"), ("snow", "snow"), ("dirt", "dirt"),
		("brick", "brick"), ("plaster", "plaster"), ("asphalt", "asphalt"), ("rock", "rock"), ("stone", "rock"), ("foliage", "foliage"),
	];
}
