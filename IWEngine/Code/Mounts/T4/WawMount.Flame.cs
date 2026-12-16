using IWEngine.Formats;
using System.Globalization;
using System.Numerics;

namespace IWEngine.T4;

/// <summary>A flamethrower's stream: what it looks like, and what the host needs to know to burn with it.</summary>
sealed class FlameData
{
	public FxEffectData Effect;
	/// <summary>How fast a piece of it goes, how long it lasts, how it falls, and how wide it is to begin with and at its end.</summary>
	public float Speed, Life, Gravity, StartSize, EndSize;
	public string IgniteSound, LoopSound, CooldownSound;
}

// Flamethrowers. The game draws their stream with a system of its own, by a table of numbers for each. Here the table is
// made into an effect like any other: pieces of fire that grow as they go, the jet of fuel, drips, smoke and a light.
public sealed partial class WawMount
{
	readonly Dictionary<string, FlameData> _flames = new( StringComparer.OrdinalIgnoreCase );

	internal override FlameData GetFlame( string table )
	{
		if ( string.IsNullOrEmpty( table ) ) return null;
		if ( _flames.TryGetValue( table, out var known ) ) return known;
		var file = new[] { $"weapons/sp/{table}", $"weapons/mp/{table}" }.Select( ReadFile ).FirstOrDefault( b => b is not null );
		return _flames[table] = file is null ? null : MakeFlame( table, System.Text.Encoding.ASCII.GetString( file ) );
	}

	static FlameData MakeFlame( string name, string text )
	{
		var parts = text.Split( '\\' );
		var table = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 1; i + 1 < parts.Length; i += 2 ) table[parts[i]] = parts[i + 1].Trim();
		float N( string key, float fallback = 0 ) => float.TryParse( table.GetValueOrDefault( "flameVar_" + key ), NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : fallback;
		string S( string key ) => table.GetValueOrDefault( key ) is { Length: > 0 } s ? s : null;

		var flame = new FlameData
		{
			Speed = N( "streamChunkSpeed", 1000 ) * N( "streamChunkDistScalar", 1 ),
			Life = N( "streamChunkDuration", 1.6f ),
			Gravity = (N( "streamChunkGravityStart" ) + N( "streamChunkGravityEnd" )) / 2,
			StartSize = N( "streamChunkStartSize", 10 ),
			EndSize = MathF.Min( N( "streamChunkEndSize", 100 ), N( "streamChunkMaxSize", 1000 ) ),
			IgniteSound = S( "flameIgniteSound" ),
			LoopSound = S( "flameOnLoopSound" ),
			CooldownSound = S( "flameCooldownSound" ),
		};

		const int moves = FxElemData.SpawnRelative | FxElemData.RunRelativeToSpawn | FxElemData.LocalVelocity | FxElemData.Gravity | FxElemData.UseCollision;
		const float ms = 1000, gravity = 800;
		static FxVelocitySample[] Ahead( float from, float to, float strays ) =>
		[
			new() { Local = new Vector3( from / ms, -strays / ms, -strays / ms ), LocalAmplitude = new Vector3( 0, 2 * strays / ms, 2 * strays / ms ) },
			new() { Local = new Vector3( to / ms, -strays / ms, -strays / ms ), LocalAmplitude = new Vector3( 0, 2 * strays / ms, 2 * strays / ms ) },
		];
		static FxVisualSample Look( float size, float alpha, float light = 1, float tall = 0, float turn = 0 )
		{
			var color = new Vector4( light, light, light, alpha );
			return new() { ColorA = color, ColorB = color, Size = new Vector2( size / 2, (tall > 0 ? tall : size) / 2 ), SizeAmplitude = new Vector2( size * 0.04f, 0 ), Scale = 1, RotationTotalAmplitude = turn / ms };
		}

		float speed = flame.Speed, life = flame.Life * ms;
		var fire = new FxElemData
		{
			Type = FxElemType.Billboard, Flags = moves, Looping = true, LoopInterval = 30, LoopCount = int.MaxValue, LifeSpan = new( life * 0.8f, life * 0.2f ),
			Velocity = Ahead( speed, speed * 0.5f, speed * 0.02f ), GravityScale = new( flame.Gravity / gravity, 0 ), Bounce = new( 0.15f, 0.1f ),
			InitialRotation = new( 0, MathF.Tau ), Visuals = [S( "fire" ) ?? "gfx_flamethrower_fire"],
			AtlasColumnBits = 3, AtlasRowBits = 3, AtlasEntries = 64, AtlasBehavior = 1 | 4,
			Visual = [Look( flame.StartSize, 0.2f ), Look( flame.StartSize + (flame.EndSize - flame.StartSize) * 0.33f, 1, turn: 1 ), Look( flame.StartSize + (flame.EndSize - flame.StartSize) * 0.66f, 1, turn: 2 ), Look( flame.EndSize, 0, turn: 3 )],
		};
		// half of the sheet is one burst of fire and half another, each burning out as it ends
		fire.AtlasEntries = 32;
		fire.AtlasBehavior = 4;

		float jet = N( "streamFuelLength", 300 );
		var fuel = new FxElemData
		{
			Type = FxElemType.Tail, Flags = moves & ~FxElemData.UseCollision, Looping = true, LoopInterval = 25, LoopCount = int.MaxValue, LifeSpan = new( jet / speed * ms, 0 ),
			Velocity = Ahead( speed, speed, 4 ), GravityScale = new( flame.Gravity / gravity, 0 ), Visuals = [S( "streamFuel" ) ?? "gfx_flamethrower_stream_fuel2"],
			AtlasColumnBits = 3, AtlasEntries = 8, AtlasBehavior = 1,
			Visual = [Look( N( "streamFuelSizeStart", 3 ), 0.9f, tall: 20 ), Look( N( "streamFuelSizeEnd", 16 ), 0.6f, tall: 90 ), Look( N( "streamFuelSizeEnd", 16 ), 0, tall: 120 )],
		};

		var drips = new FxElemData
		{
			Type = FxElemType.Billboard, Flags = moves, Looping = true, LoopInterval = 130, LoopCount = int.MaxValue, LifeSpan = new( N( "dripsLife", 0.7f ) * ms, N( "dripsLifeRand", 0.9f ) * ms ),
			Velocity = Ahead( speed * N( "dripsSpeedScale", 0.9f ), speed * 0.4f, speed * N( "dripsVelocityAddSideways", 0.05f ) ), GravityScale = new( (N( "dripsGravity", 330 ) + N( "dripsGravityEnd", 420 )) / 2 / gravity, 0 ),
			Bounce = new( 0.1f, 0.1f ), Visuals = [S( "drips" ) ?? "gfx_flamethrower_drips"], AtlasColumnBits = 3, AtlasRowBits = 2, AtlasEntries = 32, AtlasBehavior = 4,
			Visual = [Look( 8, 0.6f ), Look( 22, 1 ), Look( 16, 0 )],
		};

		float dark = N( "smokeMaxAlpha", 0.35f );
		var smoke = new FxElemData
		{
			Type = FxElemType.Billboard, Flags = moves, Looping = true, LoopInterval = 220, LoopCount = int.MaxValue, LifeSpan = new( life, N( "smokeLifeRand", 0.5f ) * ms ),
			Velocity = Ahead( speed, speed * 0.15f, speed * 0.04f ), GravityScale = new( N( "smokeGravity", -170 ) / gravity / 4, 0 ), Bounce = new( 0.1f, 0 ),
			InitialRotation = new( 0, MathF.Tau ), Visuals = ["gfx_flamethrower_smoke_z3"], AtlasColumnBits = 3, AtlasRowBits = 3, AtlasEntries = 64, AtlasIndex = 0, AtlasBehavior = 4,
			Visual = [Look( flame.StartSize, 0 ), Look( flame.EndSize * 0.6f, 0 ), Look( flame.EndSize, dark ), Look( flame.EndSize + N( "smokeEndSizeAdd", 100 ) / 2, 0 )],
		};

		float radius = N( "streamPrimaryLightRadius", 375 );
		var glow = new Vector4( N( "streamPrimaryLightR", 0.7f ), N( "streamPrimaryLightG", 0.4f ), N( "streamPrimaryLightB" ), 1 );
		var brighter = glow + new Vector4( N( "streamPrimaryLightFlutterR" ), N( "streamPrimaryLightFlutterG" ), N( "streamPrimaryLightFlutterB" ), 0 );
		var shine = new FxVisualSample { ColorA = glow, ColorB = brighter, Size = new Vector2( radius, radius ), SizeAmplitude = new Vector2( N( "streamPrimaryLightRadiusFlutter" ), 0 ), Scale = 1 };
		var light = new FxElemData
		{
			Type = FxElemType.OmniLight, Flags = FxElemData.SpawnRelative | FxElemData.RunRelativeToEffect, Looping = true, LoopInterval = 40, LoopCount = int.MaxValue, LifeSpan = new( 45, 0 ),
			SpawnOrigin = [new( 120, 0 ), new( 0, 0 ), new( 10, 0 )], Velocity = [], Visual = [shine, shine], Visuals = [],
		};

		FxElemData[] elements = [fuel, fire, drips, smoke, light];
		flame.Effect = new FxEffectData { Name = name, LoopingCount = elements.Length, Elems = elements };
		return flame;
	}
}
