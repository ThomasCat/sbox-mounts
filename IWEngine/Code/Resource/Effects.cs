using System.Collections.Concurrent;
using IWEngine.Formats;

namespace IWEngine;

public abstract partial class IWGameMount
{
	readonly ConcurrentDictionary<string, FxEffectData> _effects = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, FxMaterial> _effectMaterials = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, Model> _effectModels = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>An effect by its name, such as muzzleflashes/m4_flash_view, or null when no zone has it.</summary>
	internal FxEffectData GetEffect( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( _effects.TryGetValue( name, out var effect ) ) return effect;
		effect = Find( XAssetType.Fx, name, out var zone, out var address ) ? zone.ReadEffect( address ) : null;
		// a level's zone has an empty one in place of each it expects from what is loaded before it
		if ( effect is { Elems.Length: 0 } )
		{
			var key = Key( XAssetType.Fx, name );
			foreach ( var shared in SharedZones )
			{
				if ( !_contents.TryGetValue( shared, out var held ) || !held.ContainsKey( key ) || GetZone( shared ) is not { } loaded || !loaded.Assets.TryGetValue( key, out address ) ) continue;
				if ( loaded.Zone.ReadEffect( address ) is not { Elems.Length: > 0 } whole ) continue;
				effect = whole;
				break;
			}
		}
		return _effects[name] = effect;
	}

	FxEffectData _plateShatter;

	/// <summary>A single plate shattering: the game's effect for a stack of them, without the whole plates it throws.</summary>
	internal FxEffectData PlateShatter
	{
		get
		{
			if ( _plateShatter is not null || GetEffect( "props/plate_shatter_stack" ) is not { } stack ) return _plateShatter;
			static bool Whole( FxElemData e ) => e.Type == FxElemType.Model && e.Visuals.Any( v => v?.StartsWith( "com_plate_round" ) == true );
			int ones = stack.LoopingCount + stack.OneShotCount;
			return _plateShatter = new FxEffectData
			{
				Name = stack.Name,
				LoopingCount = stack.Elems.Take( stack.LoopingCount ).Count( e => !Whole( e ) ),
				OneShotCount = stack.Elems.Take( ones ).Skip( stack.LoopingCount ).Count( e => !Whole( e ) ),
				Elems = stack.Elems.Where( e => !Whole( e ) ).ToArray(),
			};
		}
	}

	/// <summary>
	/// How an effect sprite draws with a material: its image, how it blends, how far it feathers into what is behind it,
	/// and, for a material that fades by the angle it is seen at, the fade (see <see cref="Fade"/>).
	/// </summary>
	internal sealed class FxMaterial
	{
		public Texture Texture;
		public int Blend;
		public float Feather;
		/// <summary>How much nearer the eye it is drawn, in units, so that a glow in an eye is not hidden by the face around it.</summary>
		public float EyeOffset;
		public bool Falloff;
		/// <summary>Some of the game's materials are drawn without fog.</summary>
		public bool NoFog;
		public float FalloffScale, FalloffOffset;
		public Vector3 FalloffBegin, FalloffEnd;

		/// <summary>
		/// The share of a falloff material left at a point of a sprite, by the game's vertex shader: the square of how
		/// squarely the sprite faces the line from the camera, scaled and offset. Its colour goes from the end colour to
		/// the begin colour by the same share.
		/// </summary>
		public float Fade( Vector3 fromCamera, Vector3 normal )
		{
			float facing = Vector3.Dot( fromCamera.Normal, normal );
			return Math.Clamp( facing * facing * FalloffScale + FalloffOffset, 0, 1 );
		}
	}

	internal FxMaterial EffectMaterial( string name )
	{
		if ( _effectMaterials.TryGetValue( name, out var found ) ) return found;
		var data = GetMaterialData( name );
		var material = new FxMaterial
		{
			Texture = data?.ColorMap is { Length: > 0 } image ? LoadImage( image ) : null,
			Blend = data?.FxBlend ?? 0,
			Feather = data?.Feather ?? 0,
			EyeOffset = data?.EyeOffset ?? 0,
			NoFog = data?.TechniqueSet?.Contains( "nofog" ) ?? false,
		};
		if ( data is { Falloff: true, FalloffParms: { } parms } )
		{
			material.Falloff = true;
			(material.FalloffScale, material.FalloffOffset) = (parms[2], parms[3]);
			material.FalloffBegin = data.FalloffBegin is { } begin ? new Vector3( begin[0], begin[1], begin[2] ) : Vector3.One;
			material.FalloffEnd = data.FalloffEnd is { } end ? new Vector3( end[0], end[1], end[2] ) : Vector3.One;
		}
		return _effectMaterials[name] = material;
	}

	internal Model EffectModel( string name )
	{
		if ( _effectModels.TryGetValue( name, out var model ) ) return model;
		model = Has( XAssetType.XModel, name ) ? Model.Load( ResourcePath( ModelPath( name ), ".vmdl" ) ) : null;
		if ( model is not null && model.IsError ) model = null;
		return _effectModels[name] = model;
	}

	/// <summary>
	/// The effects a level places: those of its own createfx script, and those the game's shared script plays at the
	/// level's marked points (burning barrels, lit street lights).
	/// </summary>
	internal List<FxPlacement> PlacedEffects( string map )
	{
		var loaded = GetZone( map );
		if ( loaded is null ) return [];
		var placed = loaded.Zone.ReadPlacedEffects();
		// the shared script is in the zone every multiplayer level loads with
		var script = GetZone( MultiplayerZone ) is { } common ? common.Zone.ReadRawFile( "maps/mp/_global_fx.gsc" ) : null;
		if ( string.IsNullOrEmpty( script ) ) return placed;
		foreach ( var (type, ents) in loaded.Zone.Loaded )
		{
			if ( type != XAssetType.MapEnts ) continue;
			placed.AddRange( Scripts.ReadGlobalEffects( script, loaded.Zone.ReadMapEnts( ents ) ) );
			break;
		}
		return placed;
	}
}
