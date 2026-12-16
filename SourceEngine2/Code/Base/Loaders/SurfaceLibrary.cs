using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

// The physics data references a game-local surface by hash. A mounted surface has its own
// physics name, so two games can override "metal" without affecting each other.
sealed class SurfaceLibrary( Content content, string file, GameMount game ) : ResourceLoader
{
	readonly Lazy<Dictionary<uint, KV>> definitions = new( () =>
	{
		var result = new Dictionary<uint, KV>();
		foreach ( var bytes in content.ReadLibraries( file ) )
		{
			var data = CompiledResource.Read( bytes ).ReadData();
			foreach ( var entry in data.Items( "SurfacePropertiesList" ).Concat( data.Items( "m_surfacePropertiesList" ) ).OfType<KV>() )
				result.TryAdd( unchecked((uint)Convert.ToInt64( entry["m_nameHash"] )), entry );
		}
		return result;
	} );

	readonly Lazy<Dictionary<string, KV>> events = new( () => content.ReadSoundEvents( game.SurfaceSoundBanks ) );

	protected override object Load() => content.Read( file );

	static string NameOf( KV entry ) => (string)(entry.GetValueOrDefault( "surfacePropertyName" ) ?? entry["m_name"]);

	public Surface Resolve( uint hash ) => definitions.Value.TryGetValue( hash, out var entry )
		? GameResource.Load<Surface>( $"{Path}/{NameOf( entry )}.surface" ) : null;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		if ( name.EndsWith( ".surface", StringComparison.OrdinalIgnoreCase )
			&& definitions.Value.TryGetValue( new StringToken( name[..^8] ).Value, out var entry )
			&& NameOf( entry ).Equals( name[..^8], StringComparison.OrdinalIgnoreCase ) )
			return new SurfaceLoader( this, entry );

		if ( !name.EndsWith( ".sound", StringComparison.OrdinalIgnoreCase ) ) return null;
		var parts = name[..^6].Split( '+', 2 );
		if ( !events.Value.TryGetValue( parts[0], out var sound ) ) return null;
		var track = parts.ElementAtOrDefault( 1 );
		if ( track is "hard" or "soft" )
		{
			if ( !sound.ContainsKey( "vsnd_files_a" ) ) return null;
		}
		else if ( track is not null && !sound.ContainsKey( $"vsnd_files_{track}" ) && !sound.ContainsKey( "base" ) ) return null;
		return new SurfaceSoundLoader( content, events.Value, sound, track );
	}

	public SoundEvent Sound( string name, SoundEvent fallback, string track = null )
	{
		if ( string.IsNullOrEmpty( name ) ) return fallback;
		if ( name.StartsWith( "PhysNull.", StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( !events.Value.ContainsKey( name ) ) return fallback;
		var key = track is null ? name : $"{name}+{track}";
		return GameResource.Load<SoundEvent>( $"{Path}/{key}.sound" ) ?? fallback;
	}

	Surface Create( KV entry )
	{
		var name = NameOf( entry );
		uint parent = unchecked((uint)Convert.ToInt64( entry.GetValueOrDefault( "m_baseNameHash" ) ));
		var basis = parent != 0 && parent != new StringToken( name ).Value ? Resolve( parent ) : null;
		var (native, acoustic) = SurfaceMaterial.Resolve( name.ToLowerInvariant(), basis );
		var effects = native ?? basis ?? Surface.FindByName( "default" );
		var physics = (entry.GetValueOrDefault( "physics" ) ?? entry.GetValueOrDefault( "m_physics" )) as KV;
		var audio = (entry.GetValueOrDefault( "audioparams" ) ?? entry.GetValueOrDefault( "m_audioParams" )) as KV;
		float Value( string key, float fallback ) => Convert.ToSingle( physics?.GetValueOrDefault( key ) ?? physics?.GetValueOrDefault( "m_" + key ) ?? fallback );

		var scrape = effects?.ScrapeEffects ?? new Surface.ScrapeEffectData();
		scrape.RoughnessFactor = Convert.ToSingle( audio?.GetValueOrDefault( "audioroughnessfactor" ) ?? audio?.GetValueOrDefault( "m_roughnessFactor" ) ?? scrape.RoughnessFactor );
		scrape.RoughThreshold = Convert.ToSingle( audio?.GetValueOrDefault( "scrapeRoughThreshold" ) ?? audio?.GetValueOrDefault( "m_roughThreshold" ) ?? scrape.RoughThreshold );
		return new Surface
		{
			BaseSurface = (basis ?? effects)?.ResourcePath,
			Description = (entry.GetValueOrDefault( "description" ) ?? entry.GetValueOrDefault( "m_description" )) as string ?? name,
			Friction = Value( "friction", basis?.Friction ?? 0.8f ),
			Elasticity = Value( "elasticity", basis?.Elasticity ?? 0.25f ),
			Density = Value( "density", basis?.Density ?? 2000 ),
			Tags = effects?.Tags,
			AudioSurface = acoustic,
			Splatter = effects?.Splatter ?? new Surface.SplatterData(),
			PrefabCollection = effects?.PrefabCollection ?? default,
			ScrapeEffects = scrape,
			SoundCollection = Sounds( name, entry, parent == DefaultHash ? effects : basis ?? effects )
		};
	}

	static readonly uint DefaultHash = new StringToken( "default" ).Value;

	Surface.SurfaceSoundCollection Sounds( string name, KV entry, Surface soundBase )
	{
		if ( Application.IsHeadless || name.Equals( "default_silent", StringComparison.OrdinalIgnoreCase ) ) return default;

		var audio = (entry.GetValueOrDefault( "audiosounds" ) ?? entry.GetValueOrDefault( "m_audioSounds" )) as KV;
		string Event( string key, string legacy ) => (audio?.GetValueOrDefault( key ) ?? audio?.GetValueOrDefault( legacy )) as string;

		var sounds = soundBase?.SoundCollection ?? default;
		sounds.FootLeft = Sound( Event( "walkleft", "m_walkStepLeft" ), sounds.FootLeft );
		sounds.FootRight = Sound( Event( "walkright", "m_walkStepRight" ), sounds.FootRight );
		var hard = Event( "impacthard", "m_impactHard" );
		var soft = Event( "impactsoft", "m_impactSoft" );
		if ( !string.IsNullOrEmpty( hard ) && events.Value.TryGetValue( hard, out var layers ) && layers.ContainsKey( "vsnd_files_a" ) )
		{
			// Some events contain several intensity bands instead of separate soft and hard events.
			sounds.ImpactHard = Sound( hard, sounds.ImpactHard, "hard" );
			sounds.ImpactSoft = string.IsNullOrEmpty( soft ) ? Sound( hard, sounds.ImpactSoft, "soft" ) : Sound( soft, sounds.ImpactSoft );
		}
		else
		{
			sounds.ImpactHard = Sound( hard, sounds.ImpactHard );
			sounds.ImpactSoft = Sound( soft, sounds.ImpactSoft );
		}

		sounds.ScrapeRough = Sound( Event( "scraperough", "m_scrapeRough" ), sounds.ScrapeRough );
		sounds.ScrapeSmooth = Sound( Event( "scrapesmooth", "m_scrapeSmooth" ) ?? audio?.GetValueOrDefault( "scrapeSmooth" ) as string, sounds.ScrapeSmooth );
		sounds.Bullet = Sound( Event( "bulletimpact", "m_bulletImpact" ), sounds.Bullet );
		sounds.Break = Sound( Event( "break", "m_break" ), sounds.Break );

		game.ApplySurfaceSounds( name.ToLowerInvariant(), this, ref sounds );
		return sounds;
	}

	sealed class SurfaceLoader( SurfaceLibrary library, KV entry ) : ResourceLoader
	{
		protected override object Load() => library.Create( entry );
	}
}
