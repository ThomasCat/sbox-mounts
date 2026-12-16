using IWEngine.Formats;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;
using Vec4 = System.Numerics.Vector4;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	/// <summary>An effect, its elements and what each draws.</summary>
	public override FxEffectData ReadEffect( uint effect )
	{
		int looping = I32( effect + 0x14 ), oneShot = I32( effect + 0x18 ), emitted = I32( effect + 0x1C );
		int count = looping + oneShot + emitted;
		uint elems = U32( effect + 0x20 );
		var data = new FxEffectData
		{
			Name = NameOf( XAssetType.Fx, effect ),
			LoopingCount = looping,
			OneShotCount = oneShot,
			Elems = new FxElemData[Math.Max( count, 0 )],
		};
		if ( count <= 0 || count > 256 || !IsValid( elems, count * 0x120 ) ) { data.Elems = []; return data; }

		for ( int i = 0; i < count; i++ ) data.Elems[i] = ReadElem( elems + (uint)i * 0x120, i < looping );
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

	FxElemData ReadElem( uint p, bool looping )
	{
		FxRange Range( uint offset ) => new( F32( p + offset ), F32( p + offset + 4 ) );
		FxRange IntRange( uint offset ) => new( I32( p + offset ), I32( p + offset + 4 ) );
		string Text( uint pointer ) => pointer != 0 && IsValid( pointer ) ? String( pointer ) : null;

		var e = new FxElemData
		{
			Flags = I32( p ),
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
			AtlasBehavior = U8( p + 0xA8 ),
			AtlasIndex = U8( p + 0xA9 ),
			AtlasFps = U8( p + 0xAA ),
			AtlasLoops = U8( p + 0xAB ),
			AtlasColumnBits = U8( p + 0xAC ),
			AtlasRowBits = U8( p + 0xAD ),
			AtlasEntries = U16( p + 0xAE ),
			Type = ElemTypes[Math.Min( (int)U8( p + 0xB0 ), ElemTypes.Length - 1 )],
			OnImpact = Text( U32( p + 0xE8 ) ),
			CollideMins = new Vec3( F32( p + 0xD0 ), F32( p + 0xD4 ), F32( p + 0xD8 ) ),
			CollideMaxs = new Vec3( F32( p + 0xDC ), F32( p + 0xE0 ), F32( p + 0xE4 ) ),
			OnDeath = Text( U32( p + 0xF0 ) ),
			Emitted = Text( U32( p + 0xF8 ) ),
			EmitDistance = Range( 0x100 ),
			EmitVariance = Range( 0x108 ),
			SortOrder = U8( p + 0x118 ),
			LightingFraction = U8( p + 0x119 ),
		};

		if ( looping )
		{
			e.LoopInterval = I32( p + 4 );
			e.LoopCount = I32( p + 8 );
		}
		else e.OneShotCount = IntRange( 4 );

		for ( uint i = 0; i < 3; i++ )
		{
			e.SpawnOrigin[i] = Range( 0x38 + i * 8 );
			e.SpawnAngles[i] = Range( 0x60 + i * 8 );
			e.AngularVelocity[i] = Range( 0x78 + i * 8 );
		}

		Vec3 Vec( uint at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );

		int velocityCount = U8( p + 0xB2 ) + 1;
		uint velocity = U32( p + 0xB8 );
		e.Velocity = new FxVelocitySample[IsValid( velocity, velocityCount * 0x60 ) ? velocityCount : 0];
		for ( int i = 0; i < e.Velocity.Length; i++ )
		{
			uint s = velocity + (uint)i * 0x60;
			// the samples are of how far an element goes in the time between two of them, as a share of its life, so with more
			// of them it moves that many times faster (FX_IntegrateVelocity)
			float spans = Math.Max( velocityCount - 1, 1 );
			e.Velocity[i] = new FxVelocitySample { Local = Vec( s ) * spans, LocalAmplitude = Vec( s + 0xC ) * spans, World = Vec( s + 0x30 ) * spans, WorldAmplitude = Vec( s + 0x3C ) * spans };
		}

		int visualCount = U8( p + 0xB3 ) + 1;
		uint visual = U32( p + 0xC0 );
		e.Visual = new FxVisualSample[IsValid( visual, visualCount * 0x30 ) ? visualCount : 0];
		for ( int i = 0; i < e.Visual.Length; i++ )
		{
			uint s = visual + (uint)i * 0x30, a = s + 0x18;
			// colours are stored blue, green, red, alpha
			e.Visual[i] = new FxVisualSample
			{
				ColorA = new Vec4( U8( s + 2 ), U8( s + 1 ), U8( s ), U8( s + 3 ) ) / 255f,
				ColorB = new Vec4( U8( a + 2 ), U8( a + 1 ), U8( a ), U8( a + 3 ) ) / 255f,
				RotationDelta = F32( s + 4 ),
				RotationDeltaAmplitude = F32( a + 4 ),
				RotationTotal = F32( s + 8 ),
				RotationTotalAmplitude = F32( a + 8 ),
				Size = new Vec2( F32( s + 0xC ), F32( s + 0x10 ) ),
				SizeAmplitude = new Vec2( F32( a + 0xC ), F32( a + 0x10 ) ),
				Scale = F32( s + 0x14 ),
				ScaleAmplitude = F32( a + 0x14 ),
			};
		}

		// one visual is held in place of the pointer to the list of them
		int visuals = U8( p + 0xB1 );
		var names = new List<string>();
		uint list = U32( p + 0xC8 );
		for ( int i = 0; i < visuals; i++ )
		{
			if ( e.Type is FxElemType.OmniLight or FxElemType.SpotLight ) break;
			if ( e.Type == FxElemType.Decal )
			{
				if ( IsValid( list + (uint)i * 16, 16 ) ) names.Add( NameOf( XAssetType.Material, U32( list + (uint)i * 16 + 8 ) ) );
				continue;
			}
			uint item = visuals == 1 ? list : IsValid( list + (uint)i * 8, 8 ) ? U32( list + (uint)i * 8 ) : 0;
			if ( item == 0 || !IsValid( item ) ) continue;
			names.Add( e.Type switch
			{
				FxElemType.Model => NameOf( XAssetType.XModel, item ),
				FxElemType.Sound or FxElemType.Runner => String( item ),
				_ => NameOf( XAssetType.Material, item ),
			} );
		}
		e.Visuals = names.Where( n => !string.IsNullOrEmpty( n ) ).ToArray();
		if ( e.Type == FxElemType.Trail ) e.Trail = ReadTrail( U32( p + 0x110 ) );
		return e;
	}

	/// <summary>
	/// A trail's shape (0x30): its times and distances, the one between its points as one over it, then 20 byte vertices (a
	/// place, a normal and how far down the image) and the pairs of them that are its edges. Each flat is there twice, once
	/// for either side, of which one will do.
	/// </summary>
	FxTrailData ReadTrail( uint trail )
	{
		if ( !IsValid( trail, 0x30 ) ) return null;
		int vertCount = I32( trail + 0x14 ), indexCount = I32( trail + 0x20 );
		uint verts = U32( trail + 0x18 ), indices = U32( trail + 0x28 );
		if ( vertCount is <= 0 or > 256 || indexCount is <= 0 or > 512 || !IsValid( verts, vertCount * 20 ) || !IsValid( indices, indexCount * 2 ) ) return null;

		var edges = new List<(Vec2 A, Vec2 B, float VA, float VB)>();
		for ( uint i = 0; i + 1 < indexCount; i += 2 )
		{
			uint a = U16( indices + i * 2 ), b = U16( indices + i * 2 + 2 );
			if ( a >= vertCount || b >= vertCount ) continue;
			(a, b) = (verts + a * 20, verts + b * 20);
			var edge = (A: new Vec2( F32( a ), F32( a + 4 ) ), B: new Vec2( F32( b ), F32( b + 4 ) ), VA: F32( a + 16 ), VB: F32( b + 16 ));
			bool Same( Vec2 x, Vec2 y ) => Vec2.DistanceSquared( x, y ) < 0.0001f;
			if ( !edges.Any( e => Same( e.A, edge.A ) && Same( e.B, edge.B ) || Same( e.A, edge.B ) && Same( e.B, edge.A ) ) ) edges.Add( edge );
		}
		float split = F32( trail + 8 );
		return new FxTrailData { ScrollTime = I32( trail ), RepeatDistance = Math.Max( I32( trail + 4 ), 1 ), SplitDistance = split > 0 ? Math.Clamp( 1 / split, 1, 4096 ) : 100, Edges = [.. edges] };
	}

	// level._effect[ "id" ] = loadfx( "path" );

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
