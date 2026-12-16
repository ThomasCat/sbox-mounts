using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;
using Vec4 = System.Numerics.Vector4;

namespace IW4.Formats;

/// <summary>What an effect element draws or does.</summary>
public enum FxElemType { Billboard, Oriented, Tail, Trail, Cloud, Model, OmniLight, SpotLight, Sound, Decal, Runner }

/// <summary>
/// An effect: elements that spawn on a loop, elements that spawn once when it starts, and elements only other elements
/// emit as they move.
/// </summary>
public sealed class FxEffectData
{
	public string Name;
	public int LoopingCount, OneShotCount;
	public FxElemData[] Elems;
}

/// <summary>A range the game picks from as the base plus a random share of the amplitude.</summary>
public readonly record struct FxRange( float Base, float Amplitude )
{
	public float Pick( float random ) => Base + random * Amplitude;
}

/// <summary>One sample of an element's velocity over its life: moving in its own frame and in the world, in units a millisecond.</summary>
public struct FxVelocitySample
{
	public Vec3 Local, LocalAmplitude, World, WorldAmplitude;
}

/// <summary>One sample of how an element looks over its life: two colours it picks between, then each value and its amplitude.</summary>
public struct FxVisualSample
{
	/// <summary>Red, green, blue and alpha from 0 to 1.</summary>
	public Vec4 ColorA, ColorB;
	public float RotationDelta, RotationDeltaAmplitude, RotationTotal, RotationTotalAmplitude;
	public Vec2 Size, SizeAmplitude;
	public float Scale, ScaleAmplitude;
}

/// <summary>An element of an effect, as the 0x120-byte FxElemDef holds it.</summary>
public sealed class FxElemData
{
	public const int RandomRoll = 0x8, SpawnRelative = 0x2, OffsetMask = 0x30, OffsetSphere = 0x10, OffsetCylinder = 0x20, RunMask = 0xC0,
		RunRelativeToSpawn = 0x40, RunRelativeToEffect = 0x80, RunRelativeToOffset = 0xC0, UseCollision = 0x100, DieOnTouch = 0x200,
		DrawWithViewModel = 0x800, LocalVelocity = 0x1000000, WorldVelocity = 0x2000000, Gravity = 0x4000000,
		ModelPhysics = 0x8000000, NonUniformScale = 0x10000000;

	public int Flags;
	public FxElemType Type;
	public bool Looping;
	/// <summary>A looping element spawns every interval, so many times (int.MaxValue for ever); a one-shot element spawns a count picked from the range.</summary>
	public int LoopInterval, LoopCount;
	public FxRange OneShotCount;
	/// <summary>Distances from the camera: spawning only inside one, fading in beyond one and out within another.</summary>
	public FxRange SpawnRange, FadeIn, FadeOut;
	/// <summary>Milliseconds.</summary>
	public FxRange SpawnDelay, LifeSpan;
	public FxRange[] SpawnOrigin = new FxRange[3], SpawnAngles = new FxRange[3], AngularVelocity = new FxRange[3];
	public FxRange OffsetRadius, OffsetHeight, InitialRotation, GravityScale, Bounce;
	public int AtlasBehavior, AtlasIndex, AtlasFps, AtlasLoops, AtlasColumnBits, AtlasRowBits, AtlasEntries;
	public FxVelocitySample[] Velocity;
	public FxVisualSample[] Visual;
	/// <summary>Material names for sprites, model names, effect names for runners, sound aliases.</summary>
	public string[] Visuals;
	public string OnImpact, OnDeath, Emitted;
	/// <summary>The corners of the box it strikes things with, both nothing for a point.</summary>
	public Vec3 CollideMins, CollideMaxs;
	public FxRange EmitDistance, EmitVariance;
	public int SortOrder, LightingFraction;
	/// <summary>Set for a trail: the shape it is drawn as.</summary>
	public FxTrailData Trail;
}

/// <summary>
/// What a trail is drawn as: a section across the way it goes, carried from each of the points it leaves to the next. The
/// section is of edges, each with the place of its two ends and how far down the image they are. The image runs along the trail.
/// </summary>
public sealed class FxTrailData
{
	/// <summary>Milliseconds the image takes to run its length along the trail, the other way for less than none.</summary>
	public int ScrollTime;
	/// <summary>How much of the trail the image covers, and how far apart its points are.</summary>
	public float RepeatDistance, SplitDistance;
	public (Vec2 A, Vec2 B, float VA, float VB)[] Edges = [];
}

public static partial class ZoneReader
{
	/// <summary>An effect, its elements and what each draws.</summary>
	public static FxEffectData ReadEffect( Zone zone, uint effect )
	{
		int looping = zone.I32( effect + 0x14 ), oneShot = zone.I32( effect + 0x18 ), emitted = zone.I32( effect + 0x1C );
		int count = looping + oneShot + emitted;
		uint elems = zone.U32( effect + 0x20 );
		var data = new FxEffectData
		{
			Name = NameOf( zone, XAssetType.Fx, effect ),
			LoopingCount = looping,
			OneShotCount = oneShot,
			Elems = new FxElemData[Math.Max( count, 0 )],
		};
		if ( count <= 0 || count > 256 || !zone.IsValid( elems, count * 0x120 ) ) { data.Elems = []; return data; }

		for ( int i = 0; i < count; i++ ) data.Elems[i] = ReadElem( zone, elems + (uint)i * 0x120, i < looping );
		return data;
	}

	/// <summary>
	/// The game's element types. It has two kinds of spark that the engine draws as its nearest: a cloud of sparks as a
	/// cloud, and a fountain of them as streaks.
	/// </summary>
	static readonly FxElemType[] ElemTypes =
	[
		FxElemType.Billboard, FxElemType.Oriented, FxElemType.Tail, FxElemType.Trail, FxElemType.Cloud, FxElemType.Cloud, FxElemType.Tail,
		FxElemType.Model, FxElemType.OmniLight, FxElemType.SpotLight, FxElemType.Sound, FxElemType.Decal, FxElemType.Runner,
	];

	static FxElemData ReadElem( Zone zone, uint p, bool looping )
	{
		FxRange Range( uint offset ) => new( zone.F32( p + offset ), zone.F32( p + offset + 4 ) );
		FxRange IntRange( uint offset ) => new( zone.I32( p + offset ), zone.I32( p + offset + 4 ) );
		string Text( uint pointer ) => pointer != 0 && zone.IsValid( pointer ) ? zone.String( pointer ) : null;

		var e = new FxElemData
		{
			Flags = zone.I32( p ),
			Looping = looping,
			SpawnRange = Range( 0x0C ),
			FadeIn = Range( 0x14 ),
			FadeOut = Range( 0x1C ),
			SpawnDelay = IntRange( 0x28 ),
			LifeSpan = IntRange( 0x30 ),
			OffsetRadius = Range( 0x50 ),
			OffsetHeight = Range( 0x58 ),
			InitialRotation = Range( 0x90 ),
			GravityScale = Range( 0x98 ),
			Bounce = Range( 0xA0 ),
			AtlasBehavior = zone.U8( p + 0xA8 ),
			AtlasIndex = zone.U8( p + 0xA9 ),
			AtlasFps = zone.U8( p + 0xAA ),
			AtlasLoops = zone.U8( p + 0xAB ),
			AtlasColumnBits = zone.U8( p + 0xAC ),
			AtlasRowBits = zone.U8( p + 0xAD ),
			AtlasEntries = zone.U16( p + 0xAE ),
			Type = ElemTypes[Math.Min( (int)zone.U8( p + 0xB0 ), ElemTypes.Length - 1 )],
			OnImpact = Text( zone.U32( p + 0xE8 ) ),
			CollideMins = new Vec3( zone.F32( p + 0xD0 ), zone.F32( p + 0xD4 ), zone.F32( p + 0xD8 ) ),
			CollideMaxs = new Vec3( zone.F32( p + 0xDC ), zone.F32( p + 0xE0 ), zone.F32( p + 0xE4 ) ),
			OnDeath = Text( zone.U32( p + 0xF0 ) ),
			Emitted = Text( zone.U32( p + 0xF8 ) ),
			EmitDistance = Range( 0x100 ),
			EmitVariance = Range( 0x108 ),
			SortOrder = zone.U8( p + 0x118 ),
			LightingFraction = zone.U8( p + 0x119 ),
		};

		if ( looping )
		{
			e.LoopInterval = zone.I32( p + 4 );
			e.LoopCount = zone.I32( p + 8 );
		}
		else e.OneShotCount = IntRange( 4 );

		for ( uint i = 0; i < 3; i++ )
		{
			e.SpawnOrigin[i] = Range( 0x38 + i * 8 );
			e.SpawnAngles[i] = Range( 0x60 + i * 8 );
			e.AngularVelocity[i] = Range( 0x78 + i * 8 );
		}

		Vec3 Vec( uint at ) => new( zone.F32( at ), zone.F32( at + 4 ), zone.F32( at + 8 ) );

		int velocityCount = zone.U8( p + 0xB2 ) + 1;
		uint velocity = zone.U32( p + 0xB8 );
		e.Velocity = new FxVelocitySample[zone.IsValid( velocity, velocityCount * 0x60 ) ? velocityCount : 0];
		for ( int i = 0; i < e.Velocity.Length; i++ )
		{
			uint s = velocity + (uint)i * 0x60;
			// the samples are of how far an element goes in the time between two of them, as a share of its life, so with more
			// of them it moves that many times faster (FX_IntegrateVelocity)
			float spans = Math.Max( velocityCount - 1, 1 );
			e.Velocity[i] = new FxVelocitySample { Local = Vec( s ) * spans, LocalAmplitude = Vec( s + 0xC ) * spans, World = Vec( s + 0x30 ) * spans, WorldAmplitude = Vec( s + 0x3C ) * spans };
		}

		int visualCount = zone.U8( p + 0xB3 ) + 1;
		uint visual = zone.U32( p + 0xC0 );
		e.Visual = new FxVisualSample[zone.IsValid( visual, visualCount * 0x30 ) ? visualCount : 0];
		for ( int i = 0; i < e.Visual.Length; i++ )
		{
			uint s = visual + (uint)i * 0x30, a = s + 0x18;
			// colours are stored blue, green, red, alpha
			e.Visual[i] = new FxVisualSample
			{
				ColorA = new Vec4( zone.U8( s + 2 ), zone.U8( s + 1 ), zone.U8( s ), zone.U8( s + 3 ) ) / 255f,
				ColorB = new Vec4( zone.U8( a + 2 ), zone.U8( a + 1 ), zone.U8( a ), zone.U8( a + 3 ) ) / 255f,
				RotationDelta = zone.F32( s + 4 ),
				RotationDeltaAmplitude = zone.F32( a + 4 ),
				RotationTotal = zone.F32( s + 8 ),
				RotationTotalAmplitude = zone.F32( a + 8 ),
				Size = new Vec2( zone.F32( s + 0xC ), zone.F32( s + 0x10 ) ),
				SizeAmplitude = new Vec2( zone.F32( a + 0xC ), zone.F32( a + 0x10 ) ),
				Scale = zone.F32( s + 0x14 ),
				ScaleAmplitude = zone.F32( a + 0x14 ),
			};
		}

		// one visual is held in place of the pointer to the list of them
		int visuals = zone.U8( p + 0xB1 );
		var names = new List<string>();
		uint list = zone.U32( p + 0xC8 );
		for ( int i = 0; i < visuals; i++ )
		{
			if ( e.Type is FxElemType.OmniLight or FxElemType.SpotLight ) break;
			if ( e.Type == FxElemType.Decal )
			{
				if ( zone.IsValid( list + (uint)i * 16, 16 ) ) names.Add( NameOf( zone, XAssetType.Material, zone.U32( list + (uint)i * 16 + 8 ) ) );
				continue;
			}
			uint item = visuals == 1 ? list : zone.IsValid( list + (uint)i * 8, 8 ) ? zone.U32( list + (uint)i * 8 ) : 0;
			if ( item == 0 || !zone.IsValid( item ) ) continue;
			names.Add( e.Type switch
			{
				FxElemType.Model => NameOf( zone, XAssetType.XModel, item ),
				FxElemType.Sound or FxElemType.Runner => zone.String( item ),
				_ => NameOf( zone, XAssetType.Material, item ),
			} );
		}
		e.Visuals = names.Where( n => !string.IsNullOrEmpty( n ) ).ToArray();
		if ( e.Type == FxElemType.Trail ) e.Trail = ReadTrail( zone, zone.U32( p + 0x110 ) );
		return e;
	}

	/// <summary>
	/// A trail's shape (0x30): its times and distances, the one between its points as one over it, then 20 byte vertices (a
	/// place, a normal and how far down the image) and the pairs of them that are its edges. Each flat is there twice, once
	/// for either side, of which one will do.
	/// </summary>
	static FxTrailData ReadTrail( Zone zone, uint trail )
	{
		if ( !zone.IsValid( trail, 0x30 ) ) return null;
		int vertCount = zone.I32( trail + 0x14 ), indexCount = zone.I32( trail + 0x20 );
		uint verts = zone.U32( trail + 0x18 ), indices = zone.U32( trail + 0x28 );
		if ( vertCount is <= 0 or > 256 || indexCount is <= 0 or > 512 || !zone.IsValid( verts, vertCount * 20 ) || !zone.IsValid( indices, indexCount * 2 ) ) return null;

		var edges = new List<(Vec2 A, Vec2 B, float VA, float VB)>();
		for ( uint i = 0; i + 1 < indexCount; i += 2 )
		{
			uint a = zone.U16( indices + i * 2 ), b = zone.U16( indices + i * 2 + 2 );
			if ( a >= vertCount || b >= vertCount ) continue;
			(a, b) = (verts + a * 20, verts + b * 20);
			var edge = (A: new Vec2( zone.F32( a ), zone.F32( a + 4 ) ), B: new Vec2( zone.F32( b ), zone.F32( b + 4 ) ), VA: zone.F32( a + 16 ), VB: zone.F32( b + 16 ));
			bool Same( Vec2 x, Vec2 y ) => Vec2.DistanceSquared( x, y ) < 0.0001f;
			if ( !edges.Any( e => Same( e.A, edge.A ) && Same( e.B, edge.B ) || Same( e.A, edge.B ) && Same( e.B, edge.A ) ) ) edges.Add( edge );
		}
		float split = zone.F32( trail + 8 );
		return new FxTrailData { ScrollTime = zone.I32( trail ), RepeatDistance = Math.Max( zone.I32( trail + 4 ), 1 ), SplitDistance = split > 0 ? Math.Clamp( 1 / split, 1, 4096 ) : 100, Edges = [.. edges] };
	}

	/// <summary>
	/// The effects a level places, from its createfx script: each made by a call to createOneshotEffect or createLoopEffect
	/// with the id of an effect its effects script loads, then given an origin, angles and a delay. Places that only sound,
	/// made by createLoopSound, are among them.
	/// </summary>
	public static List<FxPlacement> ReadPlacedEffects( Zone zone )
	{
		var ids = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var placed = new List<FxPlacement>();
		foreach ( var (type, file) in zone.Loaded )
		{
			if ( type != XAssetType.RawFile ) continue;
			var name = zone.AssetName( type, file ) ?? "";
			if ( !name.EndsWith( "_fx.gsc", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( RawText( zone, file ) is not { } text ) continue;
			if ( name.Contains( "createfx", StringComparison.OrdinalIgnoreCase ) ) ReadCreateFx( text, placed );
			else ReadLoadFx( text, ids );
		}

		// what places only a sound has no effect, and what places an effect may have a sound with it
		foreach ( var p in placed ) p.Effect = ids.GetValueOrDefault( p.Id ?? "" );
		placed.RemoveAll( p => p.Effect is null && p.Sound is null );
		return placed;
	}

	/// <summary>
	/// The effects the game's shared script (maps/mp/_global_fx.gsc) plays in any level: each of its global_FX calls names a
	/// target name and an effect, and the effect plays at every script_struct of the level with that target name. This is
	/// where the fire of a burning barrel and the haze of a lit street light come from: the level's own scripts hold neither.
	/// </summary>
	public static List<FxPlacement> ReadGlobalEffects( string script, string entities )
	{
		var placed = new List<FxPlacement>();
		if ( string.IsNullOrEmpty( script ) || string.IsNullOrEmpty( entities ) ) return placed;

		var effects = new Dictionary<string, (string Effect, string Sound)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var raw in script.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "//" ) ) continue;
			var call = System.Text.RegularExpressions.Regex.Match( line, "^global_FX\\s*\\(\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"(?:\\s*,[^,]*,\\s*\"([^\"]+)\")?", System.Text.RegularExpressions.RegexOptions.IgnoreCase );
			if ( call.Success ) effects[call.Groups[1].Value] = (call.Groups[3].Value, call.Groups[4].Success ? call.Groups[4].Value : null);
		}
		if ( effects.Count == 0 ) return placed;

		static Vec3 Parse( string s )
		{
			var parts = (s ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			float F( int i ) => i < parts.Length && float.TryParse( parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f ) ? f : 0;
			return new Vec3( F( 0 ), F( 1 ), F( 2 ) );
		}

		// entities are blocks of quoted key and value pairs in braces
		foreach ( System.Text.RegularExpressions.Match block in System.Text.RegularExpressions.Regex.Matches( entities, "\\{([^{}]*)\\}" ) )
		{
			var keys = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( System.Text.RegularExpressions.Match pair in System.Text.RegularExpressions.Regex.Matches( block.Groups[1].Value, "\"([^\"]*)\"\\s+\"([^\"]*)\"" ) )
				keys[pair.Groups[1].Value] = pair.Groups[2].Value;
			if ( keys.GetValueOrDefault( "classname" ) != "script_struct" || !effects.TryGetValue( keys.GetValueOrDefault( "targetname" ) ?? "", out var effect ) ) continue;
			// the script starts them all 15 to 20 seconds back, so what loops in them is already under way
			placed.Add( new FxPlacement { Id = keys["targetname"], Effect = effect.Effect, Sound = effect.Sound, Origin = Parse( keys.GetValueOrDefault( "origin" ) ), Angles = Parse( keys.GetValueOrDefault( "angles" ) ), Delay = -15 } );
		}
		return placed;
	}

	// level._effect[ "id" ] = loadfx( "path" );
	static void ReadLoadFx( string text, Dictionary<string, string> ids )
	{
		var match = System.Text.RegularExpressions.Regex.Matches( text, @"_effect\s*\[\s*""([^""]+)""\s*\]\s*=\s*loadfx\s*\(\s*""([^""]+)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase );
		foreach ( System.Text.RegularExpressions.Match m in match ) ids[m.Groups[1].Value] = m.Groups[2].Value;
	}

	static void ReadCreateFx( string text, List<FxPlacement> placed )
	{
		FxPlacement current = null;
		static Vec3 Parse( string s )
		{
			var parts = s.Split( ',' );
			if ( parts.Length < 3 ) return default;
			float F( string v ) => float.TryParse( v.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f ) ? f : 0;
			return new Vec3( F( parts[0] ), F( parts[1] ), F( parts[2] ) );
		}

		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "//" ) ) continue;
			var create = System.Text.RegularExpressions.Regex.Match( line, @"create(\w+)\s*\((?:\s*""([^""]+)"")?", System.Text.RegularExpressions.RegexOptions.IgnoreCase );
			if ( create.Success )
			{
				// what else a script makes, such as an exploder, is not there as the level starts; its settings are its own
				var kind = create.Groups[1].Value.ToLowerInvariant();
				current = new FxPlacement { Id = create.Groups[2].Value, Loop = kind == "loopeffect" };
				if ( kind is "oneshoteffect" or "loopeffect" or "loopsound" ) placed.Add( current );
				continue;
			}
			if ( current is null ) continue;
			var field = System.Text.RegularExpressions.Regex.Match( line, @"\.v\s*\[\s*""(\w+)""\s*\]\s*=\s*(.+?);" );
			if ( !field.Success ) continue;
			var value = field.Groups[2].Value.Trim();
			switch ( field.Groups[1].Value.ToLowerInvariant() )
			{
				case "origin": current.Origin = Parse( value.Trim( '(', ')', ' ' ) ); break;
				case "angles": current.Angles = Parse( value.Trim( '(', ')', ' ' ) ); break;
				case "soundalias": current.Sound = value.Trim( '"' ) is { Length: > 0 } alias && alias != "nil" ? alias : null; break;
				case "delay": float.TryParse( value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out current.Delay ); break;
			}
		}
	}
}

/// <summary>An effect a level places: where, which way, and its delay in seconds (for a looping one, between plays).</summary>
public sealed class FxPlacement
{
	public string Id, Effect;
	/// <summary>The sound alias that loops there, if any.</summary>
	public string Sound;
	public bool Loop;
	public Vec3 Origin, Angles;
	public float Delay;
}
