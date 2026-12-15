using System.Buffers.Binary;

namespace IW4.Formats;

/// <summary>One drawable piece of a model or map: plain arrays, in the game's coordinate space.</summary>
public sealed class SurfaceData
{
	/// <summary>Material name, without the ',' that marks a reference to another zone.</summary>
	public string Material;
	public int Lightmap = -1;
	/// <summary>For a level surface, the reflection probe it reflects.</summary>
	public int Probe;
	/// <summary>For a level surface, the brush model it is part of: 0 for the level itself, others belong to entities.</summary>
	public int BrushModel;
	/// <summary>For a level surface, the one light its baked shadow belongs to, by its place among the level's lights: 0 for none, 1 for the sun, others for lamps.</summary>
	public int PrimaryLight;
	public int VertexCount;
	/// <summary>3 floats per vertex.</summary>
	public float[] Positions, Normals;
	/// <summary>4 floats per vertex, w is the binormal sign.</summary>
	public float[] Tangents;
	/// <summary>2 floats per vertex.</summary>
	public float[] TexCoords, LightmapCoords;
	/// <summary>RGBA per vertex.</summary>
	public byte[] Colors;
	/// <summary>For models with more than one bone: 4 bone indices and 4 weights (summing to 255) per vertex.</summary>
	public byte[] BoneIndices, BoneWeights;
	public int[] Indices;
}

public sealed class BoneData
{
	public string Name;
	public int Parent = -1;
	/// <summary>Bind pose in model space: position, and rotation as x, y, z, w.</summary>
	public float[] Position = new float[3], Rotation = new float[4];
	/// <summary>The stored pose relative to the parent, which animations build on. The view hands store no positions.</summary>
	public float[] LocalPosition = new float[3], LocalRotation = [0, 0, 0, 1];
}

public sealed class LodData
{
	public float Distance;
	public List<SurfaceData> Surfaces = [];
}

public sealed class XModelData
{
	public string Name;
	public List<BoneData> Bones = [];
	/// <summary>Detail levels, the most detailed first.</summary>
	public List<LodData> Lods = [];
	/// <summary>The most detailed level's surfaces.</summary>
	public List<SurfaceData> Surfaces => Lods.Count > 0 ? Lods[0].Surfaces : [];
}

public sealed class MaterialData
{
	public string Name, TechniqueSet;
	public string ColorMap, NormalMap, SpecularMap;
	public bool AlphaTest, Blend, Additive, Multiply, TwoSided;
	/// <summary>How far it is drawn in front of where it lies, from 0 to 2: a sticker or stain laid on another surface.</summary>
	public int DepthOffset;
	/// <summary>How an effect draws with this material, by its emissive technique: 0 blends, 1 adds, 2 screens, 3 is cut out by alpha, 4 bends what is behind it.</summary>
	public int FxBlend;
	/// <summary>How far in front of what is behind it an effect sprite fades in, in units: the game's z feathering. 0 for none.</summary>
	public float Feather;
	/// <summary>
	/// For a material that fades by the angle it is seen at (the falloff techniques): the scale and the offset of the fade,
	/// and the colours it goes between, from edge on to face on. Null for the rest.
	/// </summary>
	public float[] FalloffParms, FalloffBegin, FalloffEnd;
	/// <summary>Drawn at its own brightness whatever the light: effects, lenses and the dots of sights.</summary>
	public bool Unlit;
	/// <summary>The dot of a reflex sight, which is seen through its glass as if far away.</summary>
	public bool Reflex;
	public float[] Tint;
	/// <summary>The colours something to be placed glows in, seen face on and edge on. Null for the rest.</summary>
	public float[] GlowFace, GlowEdge;
	/// <summary>How the surface mirrors: straight on, edge on, how fast one gives way to the other, and the sun's glint.</summary>
	public float[] EnvMapParms;
	/// <summary>Water's colour, how it mirrors (straight on, edge on, power), its wave height, wind speed, gravity and wind direction.</summary>
	public float[] WaterColor, WaterMirror, WaterWaves, WaterWind;
	/// <summary>How fast its pictures slide across it, in their own widths and heights a second, and turn, in radians a second.</summary>
	public float[] Scroll;
	public bool IsSky => TechniqueSet is not null && TechniqueSet.Contains( "sky" );
	/// <summary>
	/// Tool surfaces that only cast shadows or seal the level, which the game never draws, and those with no picture of their
	/// own: heat haze and rippled glass that only bend what is behind them, and materials left without techniques.
	/// </summary>
	public bool IsHidden => TechniqueSet is not null && (TechniqueSet.Contains( "wc_tools" ) || TechniqueSet.Contains( "shadowcaster" ) || TechniqueSet.Contains( "distfalloff" ))
		|| ColorMap is null && (string.IsNullOrEmpty( TechniqueSet ) || TechniqueSet.Contains( "distortion" ));
	public bool IsWater => TechniqueSet is not null && TechniqueSet.Contains( "c_water" );
	/// <summary>Fades as it is seen edge on, as the game's light shafts do.</summary>
	public bool Falloff => TechniqueSet is not null && TechniqueSet.Contains( "falloff" );
}

/// <summary>Pixels stored inside a zone (lightmaps, small images); other images are .iwi files.</summary>
public sealed class EmbeddedImage
{
	public int Width, Height, Levels;
	/// <summary>D3DFORMAT: 21 A8R8G8B8, 22 X8R8G8B8, 28 A8, 50 L8, 51 A8L8, or a DXT1/3/5 fourcc.</summary>
	public int Format;
	public bool Cube;
	public byte[] Data;
}

/// <summary>Decoded PCM samples of a sound stored in a zone.</summary>
public sealed class SoundData
{
	public int Rate, Bits, Channels, Format;
	public byte[] Samples;
}

public sealed class StaticModelData
{
	public string Model;
	public float[] Origin = new float[3];
	/// <summary>The model's forward, left and up axes in the world.</summary>
	public float[] Axis = new float[9];
	public float Scale;
}

public sealed class WorldData
{
	public string Name;
	public List<SurfaceData> Surfaces = [];
	public List<StaticModelData> StaticModels = [];
	/// <summary>Per lightmap: the zone addresses of its primary (sun shadow) and secondary (baked light) images.</summary>
	public List<(uint Primary, uint Secondary)> Lightmaps = [];
	public bool HasSun;
	public float[] SunColor = new float[3], SunDirection = new float[3];
	public string SkyImage;
}

/// <summary>Reads asset contents out of a loaded <see cref="Zone"/>.</summary>
public static partial class ZoneReader
{
	const int Dxt1 = 0x31545844, Dxt3 = 0x33545844, Dxt5 = 0x35545844;

	static string CleanName( string name ) => name is null ? null : name.TrimStart( ',' );

	/// <summary>Name of the asset a pointer leads to, without the reference marker.</summary>
	public static string NameOf( Zone zone, XAssetType type, uint address ) => CleanName( zone.AssetName( type, address ) );

	// ---- models ------------------------------------------------------------------------------

	public static XModelData ReadModel( Zone zone, uint model )
	{
		var data = new XModelData { Name = NameOf( zone, XAssetType.XModel, model ) };
		ReadBones( zone, model, data );

		int surfCount = zone.U8( model + 0xA );
		uint materials = zone.U32( model + 0x58 );
		if ( surfCount == 0 || !zone.IsValid( materials, 8 * surfCount ) ) return data;

		// XModelLodInfo (0x38), four from +0x60: distance, the count and first index of its materials, then its surfaces
		// (XModelSurfs: the surfaces at +8 and their count at +0x10)
		int lodCount = Math.Clamp( (int)zone.U8( model + 0x141 ), 1, 4 );
		for ( uint i = 0; i < lodCount; i++ )
		{
			uint info = model + 0x60 + i * 0x38;
			int count = zone.U16( info + 4 ), first = zone.U16( info + 6 );
			uint held = zone.U32( info + 8 );
			if ( count == 0 || first + count > surfCount || !zone.IsValid( held, 0x30 ) ) continue;
			uint surfs = zone.U32( held + 8 );
			count = Math.Min( count, zone.U16( held + 0x10 ) );
			if ( count == 0 || !zone.IsValid( surfs, 0x58 * count ) ) continue;

			var lod = new LodData { Distance = zone.F32( info ) };
			for ( uint j = 0; j < count; j++ )
			{
				var surface = ReadSurface( zone, surfs + j * 0x58, data.Bones.Count );
				if ( surface is null ) continue;
				surface.Material = NameOf( zone, XAssetType.Material, zone.U32( materials + ((uint)first + j) * 8 ) );
				lod.Surfaces.Add( surface );
			}
			if ( lod.Surfaces.Count > 0 ) data.Lods.Add( lod );
		}
		return data;
	}

	/// <summary>The names of a model's materials alone, without reading its surfaces.</summary>
	public static IEnumerable<string> ModelMaterials( Zone zone, uint model )
	{
		int count = zone.U8( model + 0xA );
		uint materials = zone.U32( model + 0x58 );
		if ( !zone.IsValid( materials, 8 * count ) ) yield break;
		for ( uint i = 0; i < count; i++ ) yield return NameOf( zone, XAssetType.Material, zone.U32( materials + i * 8 ) );
	}

	/// <summary>
	/// Bone names are script strings at +0x28 and parents, for the bones after the roots, the distance back to the parent at
	/// +0x30. The bind pose in model space is at +0x50, 32 bytes a bone: a quaternion then a position.
	/// </summary>
	static void ReadBones( Zone zone, uint model, XModelData data )
	{
		int boneCount = zone.U8( model + 8 ), rootCount = zone.U8( model + 9 );
		uint names = zone.U32( model + 0x28 ), parents = zone.U32( model + 0x30 ), baseMat = zone.U32( model + 0x50 );
		uint quats = zone.U32( model + 0x38 ), trans = zone.U32( model + 0x40 );
		if ( boneCount == 0 || !zone.IsValid( names, 2 * boneCount ) || !zone.IsValid( baseMat, 32 * boneCount ) ) return;
		bool hasParents = boneCount > rootCount && zone.IsValid( parents, boneCount - rootCount );

		for ( uint i = 0; i < boneCount; i++ )
		{
			var bone = new BoneData { Name = zone.ScriptString( zone.U16( names + i * 2 ) ) ?? $"bone{i}" };
			if ( i >= rootCount && hasParents )
			{
				int parent = (int)i - zone.U8( parents + i - (uint)rootCount );
				if ( parent >= 0 && parent < i ) bone.Parent = parent;
			}
			if ( i >= rootCount && zone.IsValid( quats, 8 * (boneCount - rootCount) ) && zone.IsValid( trans, 12 * (boneCount - rootCount) ) )
			{
				uint local = i - (uint)rootCount;
				for ( uint k = 0; k < 4; k++ ) bone.LocalRotation[k] = zone.I16( quats + local * 8 + k * 2 ) / 32767f;
				for ( uint k = 0; k < 3; k++ ) bone.LocalPosition[k] = zone.F32( trans + local * 12 + k * 4 );
			}
			for ( uint k = 0; k < 4; k++ ) bone.Rotation[k] = zone.F32( baseMat + i * 32 + k * 4 );
			for ( uint k = 0; k < 3; k++ ) bone.Position[k] = zone.F32( baseMat + i * 32 + 16 + k * 4 );
			data.Bones.Add( bone );
		}
	}

	/// <summary>
	/// XSurface (0x58). A surface is rigid, with lists of consecutive vertices per bone (16 bytes: the bone as an offset
	/// into 64 byte matrices, then the vertex count), or blended: its vertices are grouped by how many bones move them, and
	/// each has its first bone, then every further bone with its weight out of 65536.
	/// </summary>
	static SurfaceData ReadSurface( Zone zone, uint surf, int boneCount )
	{
		int vertCount = zone.U16( surf + 2 ), triCount = zone.U16( surf + 4 );
		uint tris = zone.U32( surf + 0x10 ), verts = zone.U32( surf + 0x28 );
		if ( vertCount == 0 || triCount == 0 || !zone.IsValid( verts, 32 * vertCount ) || !zone.IsValid( tris, 6 * triCount ) ) return null;

		var s = NewSurface( vertCount, false );
		var v = zone.Span( verts, 32 * vertCount );
		for ( int j = 0; j < vertCount; j++ )
		{
			var p = v.Slice( j * 32, 32 );
			ReadPosition( p, s, j );
			ReadColor( p[16..], s, j );
			s.TexCoords[j * 2] = UnpackTexCoord( BinaryPrimitives.ReadUInt16LittleEndian( p[22..] ) );
			s.TexCoords[j * 2 + 1] = UnpackTexCoord( BinaryPrimitives.ReadUInt16LittleEndian( p[20..] ) );
			ReadFrame( p[24..], BinaryPrimitives.ReadSingleLittleEndian( p[12..] ), s, j );
		}

		var index = zone.Span( tris, 6 * triCount );
		s.Indices = new int[triCount * 3];
		for ( int j = 0; j < s.Indices.Length; j++ ) s.Indices[j] = Math.Min( (int)BinaryPrimitives.ReadUInt16LittleEndian( index[(j * 2)..] ), vertCount - 1 );

		if ( boneCount > 1 ) ReadSkin( zone, surf, s, boneCount );
		return s;
	}

	static void ReadSkin( Zone zone, uint surf, SurfaceData s, int boneCount )
	{
		s.BoneIndices = new byte[s.VertexCount * 4];
		s.BoneWeights = new byte[s.VertexCount * 4];
		for ( int i = 0; i < s.VertexCount; i++ ) s.BoneWeights[i * 4] = 255;
		byte Bone( int offset ) => (byte)Math.Clamp( offset / 64, 0, Math.Min( boneCount, 256 ) - 1 );

		int listCount = zone.I32( surf + 0x30 );
		uint lists = zone.U32( surf + 0x38 );
		if ( listCount > 0 && zone.IsValid( lists, 16 * listCount ) )
		{
			int vertex = 0;
			for ( uint i = 0; i < listCount; i++ )
			{
				byte bone = Bone( zone.U16( lists + i * 16 ) );
				int count = zone.U16( lists + i * 16 + 2 );
				for ( int j = 0; j < count && vertex < s.VertexCount; j++, vertex++ ) s.BoneIndices[vertex * 4] = bone;
			}
			return;
		}

		uint blend = zone.U32( surf + 0x20 );
		int total = 0;
		for ( uint bones = 1; bones <= 4; bones++ ) total += Math.Max( 0, (int)zone.I16( surf + 0x18 + (bones - 1) * 2 ) ) * (int)(bones * 2 - 1);
		if ( total == 0 || !zone.IsValid( blend, total * 2 ) ) return;

		int v = 0;
		uint at = blend;
		for ( uint bones = 1; bones <= 4; bones++ )
		{
			int count = Math.Max( 0, (int)zone.I16( surf + 0x18 + (bones - 1) * 2 ) );
			for ( int j = 0; j < count && v < s.VertexCount; j++, v++ )
			{
				s.BoneIndices[v * 4] = Bone( zone.U16( at ) );
				at += 2;
				int rest = 255;
				for ( int k = 1; k < bones; k++ )
				{
					s.BoneIndices[v * 4 + k] = Bone( zone.U16( at ) );
					int weight = Math.Min( rest, (int)MathF.Round( zone.U16( at + 2 ) * 255f / 65536f ) );
					s.BoneWeights[v * 4 + k] = (byte)weight;
					rest -= weight;
					at += 4;
				}
				s.BoneWeights[v * 4] = (byte)rest;
			}
		}
	}

	/// <summary>The kind of a physics solid that is a cylinder.</summary>
	const int PhysGeomCylinder = 5;

	/// <summary>
	/// The solids a model's physics uses, as hull points in model space: a PhysCollmap at +0x190 holds 0x48 byte
	/// entries with either a brush, whose points are in model space as they are, or a box or cylinder (its kind at +8, axes
	/// at +0xC, centre at +0x30 and half lengths at +0x3C). A cylinder's are its radius twice and then half its length,
	/// which runs along its first axis.
	/// </summary>
	public static List<float[]> ReadPhysicsHulls( Zone zone, uint model )
	{
		var hulls = new List<float[]>();
		uint list = zone.U32( model + 0x190 );
		if ( !zone.IsValid( list, 0x58 ) ) return hulls;
		int count = zone.I32( list + 8 );
		uint geoms = zone.U32( list + 0x10 );
		if ( count <= 0 || count > 256 || !zone.IsValid( geoms, 0x48 * count ) ) return hulls;

		for ( uint i = 0; i < count; i++ )
		{
			uint geom = geoms + i * 0x48;
			uint brush = zone.U32( geom );
			if ( zone.IsValid( brush, 0x58 ) )
			{
				// BrushWrapper (0x58): the box around it, then the brush; its axes and centre are left at nothing
				if ( ReadBrush( zone, brush + 0x18, brush )?.Points is { } solid ) hulls.Add( solid );
				continue;
			}

			var axis = new float[9];
			var offset = new float[3];
			var half = new float[3];
			for ( uint k = 0; k < 9; k++ ) axis[k] = zone.F32( geom + 0xC + k * 4 );
			for ( uint k = 0; k < 3; k++ ) { offset[k] = zone.F32( geom + 0x30 + k * 4 ); half[k] = zone.F32( geom + 0x3C + k * 4 ); }
			if ( half[0] <= 0 || half[1] <= 0 || half[2] <= 0 ) continue;

			float[] local;
			if ( zone.I32( geom + 8 ) == PhysGeomCylinder )
			{
				const int sides = 8;
				local = new float[sides * 6];
				for ( int corner = 0; corner < sides * 2; corner++ )
				{
					float turn = MathF.PI * 2 * (corner / 2) / sides;
					local[corner * 3] = (corner & 1) == 0 ? -half[2] : half[2];
					local[corner * 3 + 1] = MathF.Cos( turn ) * half[0];
					local[corner * 3 + 2] = MathF.Sin( turn ) * half[0];
				}
			}
			else
			{
				local = new float[24];
				for ( int corner = 0; corner < 8; corner++ )
					for ( int k = 0; k < 3; k++ ) local[corner * 3 + k] = ((corner >> k) & 1) == 0 ? -half[k] : half[k];
			}

			var points = new float[local.Length];
			for ( int j = 0; j < local.Length; j += 3 )
				for ( int k = 0; k < 3; k++ )
					points[j + k] = offset[k] + local[j] * axis[k] + local[j + 1] * axis[3 + k] + local[j + 2] * axis[6 + k];
			hulls.Add( points );
		}
		return hulls;
	}

	static SurfaceData NewSurface( int vertCount, bool lightmapped ) => new()
	{
		VertexCount = vertCount,
		Positions = new float[vertCount * 3],
		Normals = new float[vertCount * 3],
		Tangents = new float[vertCount * 4],
		TexCoords = new float[vertCount * 2],
		LightmapCoords = lightmapped ? new float[vertCount * 2] : null,
		Colors = new byte[vertCount * 4],
	};

	static void ReadPosition( ReadOnlySpan<byte> p, SurfaceData s, int j )
	{
		s.Positions[j * 3] = BinaryPrimitives.ReadSingleLittleEndian( p );
		s.Positions[j * 3 + 1] = BinaryPrimitives.ReadSingleLittleEndian( p[4..] );
		s.Positions[j * 3 + 2] = BinaryPrimitives.ReadSingleLittleEndian( p[8..] );
	}

	/// <summary>Colours are stored blue first.</summary>
	static void ReadColor( ReadOnlySpan<byte> p, SurfaceData s, int j )
	{
		s.Colors[j * 4] = p[2];
		s.Colors[j * 4 + 1] = p[1];
		s.Colors[j * 4 + 2] = p[0];
		s.Colors[j * 4 + 3] = p[3];
	}

	/// <summary>Packed normal followed by packed tangent.</summary>
	static void ReadFrame( ReadOnlySpan<byte> p, float binormalSign, SurfaceData s, int j )
	{
		UnpackUnitVec( BinaryPrimitives.ReadUInt32LittleEndian( p ), s.Normals.AsSpan( j * 3, 3 ) );
		UnpackUnitVec( BinaryPrimitives.ReadUInt32LittleEndian( p[4..] ), s.Tangents.AsSpan( j * 4, 3 ) );
		s.Tangents[j * 4 + 3] = binormalSign < 0 ? -1 : 1;
	}

	/// <summary>A unit vector as three bytes around 127, scaled by the fourth.</summary>
	static void UnpackUnitVec( uint packed, Span<float> dest )
	{
		float scale = ((packed >> 24) + 192f) / 32385f;
		dest[0] = ((packed & 0xFF) - 127f) * scale;
		dest[1] = (((packed >> 8) & 0xFF) - 127f) * scale;
		dest[2] = (((packed >> 16) & 0xFF) - 127f) * scale;
	}

	/// <summary>The game's 16 bit float: sign, a 2 bit exponent offset and 13 bits of mantissa.</summary>
	static float UnpackTexCoord( ushort packed )
	{
		if ( packed == 0 ) return 0;
		uint exponentSign = ~((uint)packed << 14) & 0x10000000;
		uint bits = ((((uint)packed & 0x3FFF) << 14) - exponentSign) ^ 0x80000001;
		return BitConverter.UInt32BitsToSingle( (bits >> 1) | (((uint)packed & 0x8000) << 16) );
	}

	// ---- materials and images ----------------------------------------------------------------

	public static MaterialData ReadMaterial( Zone zone, uint material )
	{
		var data = new MaterialData
		{
			Name = NameOf( zone, XAssetType.Material, material ),
			TechniqueSet = NameOf( zone, XAssetType.TechniqueSet, zone.U32( material + 0x58 ) ),
		};

		int textureCount = zone.U8( material + 0x50 );
		uint textures = zone.U32( material + 0x60 );
		string plain = null;
		if ( zone.IsValid( textures, 16 * textureCount ) )
		{
			for ( uint i = 0; i < textureCount; i++ )
			{
				uint texture = textures + i * 16;
				int semantic = zone.U8( texture + 7 );
				if ( semantic == 11 ) continue;
				var image = NameOf( zone, XAssetType.Image, zone.U32( texture + 8 ) );
				if ( string.IsNullOrEmpty( image ) ) continue;
				if ( semantic == 2 ) data.ColorMap ??= image;
				else if ( semantic == 5 ) data.NormalMap ??= image;
				else if ( semantic == 8 ) data.SpecularMap ??= image;
				else if ( semantic == 0 ) plain ??= image;
			}
		}

		// water keeps the settings of its waves (0x60: gravity at +0x30, wind speed, wind direction, height) in place of an
		// image, and its colour and mirroring among the material's constants (32 bytes: a name at +4, four values at +16)
		for ( uint i = 0; i < textureCount && zone.IsValid( textures, 16 * textureCount ); i++ )
		{
			if ( zone.U8( textures + i * 16 + 7 ) != 11 ) continue;
			uint water = zone.U32( textures + i * 16 + 8 );
			if ( !zone.IsValid( water, 0x60 ) ) continue;
			data.WaterWaves = [zone.F32( water + 0x40 ), zone.F32( water + 0x34 ), zone.F32( water + 0x30 )];
			data.WaterWind = [zone.F32( water + 0x38 ), zone.F32( water + 0x3C )];
		}
		int constantCount = zone.U8( material + 0x51 );
		uint constants = zone.U32( material + 0x68 );
		for ( uint i = 0; i < constantCount && zone.IsValid( constants, 32 * constantCount ); i++ )
		{
			uint constant = constants + i * 32;
			var name = System.Text.Encoding.ASCII.GetString( zone.Span( constant + 4, 12 ) ).TrimEnd( '\0' );
			float[] value = [zone.F32( constant + 16 ), zone.F32( constant + 20 ), zone.F32( constant + 24 ), zone.F32( constant + 28 )];
			if ( name == "envMapParms" ) data.EnvMapParms = value;
			if ( name == "uvAnimParms" ) data.Scroll = value;
			if ( name == "featherParms" ) data.Feather = value[1];
			// names are cut to twelve characters: falloffBeginColor, falloffEndColor
			if ( name == "falloffParms" ) data.FalloffParms = value;
			if ( name == "falloffBegin" ) data.FalloffBegin = value;
			if ( name == "falloffEndCo" ) data.FalloffEnd = value;
			if ( name == "colorObjMin" ) data.GlowFace = value;
			if ( name == "colorObjMax" ) data.GlowEdge = value;
			if ( name == "colorTint" ) data.Tint = value;
			else if ( name == "waterColor" ) data.WaterColor = value;
			else if ( name == "envMapParms" && data.WaterWaves is not null ) data.WaterMirror = value;
		}

		// 2D materials, such as icons, hold their one image as a plain texture
		data.ColorMap ??= plain;

		// render state of the unlit technique, or failing that the lit one or the first the material has
		int stateCount = zone.U8( material + 0x52 );
		uint states = zone.U32( material + 0x70 );
		if ( stateCount > 0 && zone.IsValid( states, 8 * stateCount ) )
		{
			int entry = -1;
			foreach ( uint technique in (uint[])[4, 9] )
			{
				int e = zone.U8( material + 0x20 + technique );
				if ( e < stateCount ) { entry = e; break; }
			}
			for ( uint i = 0; entry < 0 && i < 48; i++ )
			{
				int e = zone.U8( material + 0x20 + i );
				if ( e < stateCount ) entry = e;
			}
			if ( entry < 0 ) entry = 0;

			// source and destination factors: 1 zero, 2 one, 3 source colour, 5 source alpha, 6 its inverse
			uint bits = zone.U32( states + (uint)entry * 8 );
			uint src = bits & 0xF, dst = (bits >> 4) & 0xF, op = (bits >> 8) & 7;
			data.Blend = op != 0 && !(src == 2 && dst == 1);
			data.Additive = data.Blend && dst == 2;
			data.Multiply = data.Blend && src == 1 && dst is 3 or 4;
			data.AlphaTest = !data.Blend && (bits & 0x800) == 0 && (bits & 0x3000) != 0;
			data.TwoSided = (bits & 0xC000) == 0x4000;
			// the second word holds the depth state: the polygon offset's level in bits 4 and 5, where 3 is for shadow maps
			int offset = (int)((zone.U32( states + (uint)entry * 8 + 4 ) >> 4) & 3);
			data.DepthOffset = offset == 3 ? 0 : offset;

			// effects draw with the emissive technique; distortion is the only one sorted first
			int emissive = zone.U8( material + 0x20 + 5 );
			uint fx = emissive < stateCount ? zone.U32( states + (uint)emissive * 8 ) : bits;
			uint fxSrc = fx & 0xF, fxDst = (fx >> 4) & 0xF;
			data.FxBlend = zone.U8( material + 9 ) == 0 ? 4 : ((fx >> 8) & 7) == 0 ? 3 : fxDst != 2 ? 0 : fxSrc == 10 ? 2 : 1;
		}

		// lit technique sets name how they blend: b0 layers the surface over what is under it by its vertex alpha, as
		// terrain does to fade one ground into another, whatever the unlit technique read above says
		var set = data.TechniqueSet?.TrimStart( ',' ) ?? "";
		data.Unlit = set.Contains( "unlit" ) || set.Contains( "effect" ) || set.Contains( "reflexsight" );
		if ( set.Contains( "reflexsight" ) )
		{
			data.Reflex = true;
			// a sight's dot is light thrown onto its glass
			data.Additive = data.Blend = true;
			data.AlphaTest = data.Multiply = false;
		}
		if ( (set.StartsWith( "wc_l_" ) || set.StartsWith( "mc_l_" ) || set.StartsWith( "m_l_" )) && set.Contains( "_b0" ) )
		{
			data.Blend = true;
			data.AlphaTest = data.Additive = data.Multiply = false;
		}
		return data;
	}

	/// <summary>The pixels a zone stores for an image, or null when the image is an .iwi file.</summary>
	public static EmbeddedImage ReadImage( Zone zone, uint image )
	{
		// GfxImage (0x28): the stored pixels, the kind at +8 and the size at +0x18; the pixels have 16 bytes of header, with
		// their levels, format at +8 and length at +0xC
		if ( !zone.IsValid( image, 0x28 ) ) return null;
		uint def = zone.U32( image );
		if ( !zone.IsValid( def, 16 ) ) return null;
		int size = zone.I32( def + 12 );
		if ( size <= 0 || !zone.IsValid( def + 16, size ) ) return null;
		return new EmbeddedImage
		{
			Levels = Math.Max( 1, (int)zone.U8( def ) ),
			Width = zone.U16( image + 0x18 ),
			Height = zone.U16( image + 0x1A ),
			Format = zone.I32( def + 8 ),
			Cube = zone.U8( image + 8 ) == 5,
			Data = zone.Span( def + 16, size ).ToArray(),
		};
	}

	/// <summary>The top level of an embedded image as RGBA, or null for formats that need a block decoder.</summary>
	public static byte[] ToRgba( EmbeddedImage image )
	{
		int count = image.Width * image.Height;
		int bytes = image.Format switch { 21 or 22 => 4, 51 => 2, 28 or 50 => 1, _ => 0 };
		if ( bytes == 0 || count <= 0 || image.Data.Length < count * bytes ) return null;

		var rgba = new byte[count * 4];
		var src = image.Data;
		for ( int i = 0; i < count; i++ )
		{
			switch ( image.Format )
			{
				case 21 or 22:
					rgba[i * 4] = src[i * 4 + 2];
					rgba[i * 4 + 1] = src[i * 4 + 1];
					rgba[i * 4 + 2] = src[i * 4];
					rgba[i * 4 + 3] = image.Format == 21 ? src[i * 4 + 3] : (byte)255;
					break;
				case 51:
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = src[i * 2];
					rgba[i * 4 + 3] = src[i * 2 + 1];
					break;
				case 50:
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = src[i];
					rgba[i * 4 + 3] = 255;
					break;
				default:
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = 255;
					rgba[i * 4 + 3] = src[i];
					break;
			}
		}
		return rgba;
	}

	/// <summary>Block compression of an embedded image: 1, 3 or 5 for DXT, otherwise 0.</summary>
	public static int DxtKind( EmbeddedImage image ) => image.Format switch { Dxt1 => 1, Dxt3 => 3, Dxt5 => 5, _ => 0 };

	// ---- world -------------------------------------------------------------------------------

	public static WorldData ReadWorld( Zone zone, uint world )
	{
		var data = new WorldData { Name = zone.String( zone.U32( world ) ) };

		int indexCount = zone.I32( world + 0xF8 ), surfaceCount = zone.I32( world + 0x18 ), vertexCount = zone.I32( world + 0xC8 );
		uint indices = zone.U32( world + 0x100 ), vertices = zone.U32( world + 0xD0 );
		uint surfaces = zone.U32( world + 0x318 );
		data.SkyImage = SkyImage( zone, world );

		// the sun is the first of the level's lights that is one
		if ( ReadLights( zone ).FirstOrDefault( l => l.Kind == LightKind.Sun ) is { } sun )
		{
			data.HasSun = true;
			data.SunColor = sun.Color;
			data.SunDirection = sun.Direction;
		}

		int lightmapCount = zone.I32( world + 0x98 );
		uint lightmaps = zone.U32( world + 0xA0 );
		if ( zone.IsValid( lightmaps, 16 * lightmapCount ) )
		{
			for ( uint i = 0; i < lightmapCount; i++ )
				data.Lightmaps.Add( (zone.U32( lightmaps + i * 16 ), zone.U32( lightmaps + i * 16 + 8 )) );
		}

		if ( zone.IsValid( indices, 2 * indexCount ) && zone.IsValid( vertices, 44 * vertexCount ) && zone.IsValid( surfaces, 0x20 * surfaceCount ) )
		{
			var index = zone.Span( indices, 2 * indexCount );
			var verts = zone.Span( vertices, 44 * vertexCount );

			// GfxBrushModel (0x3C): the count of its surfaces at +0x34 and the first of them at +0x36; the first is the level
			var owners = new int[surfaceCount];
			int brushModelCount = zone.I32( world + 0x160 );
			uint brushModels = zone.U32( world + 0x168 );
			if ( zone.IsValid( brushModels, 0x3C * brushModelCount ) )
			{
				for ( uint m = 1; m < brushModelCount; m++ )
				{
					int count = zone.U16( brushModels + m * 0x3C + 0x34 ), first = zone.U16( brushModels + m * 0x3C + 0x36 );
					for ( int i = first; i < Math.Min( first + count, surfaceCount ); i++ ) owners[i] = (int)m;
				}
			}
			for ( uint i = 0; i < surfaceCount; i++ )
			{
				uint surf = surfaces + i * 0x20;
				int firstVertex = zone.I32( surf + 4 ), window = zone.U16( surf + 8 ), triCount = zone.U16( surf + 0xA ), baseIndex = zone.I32( surf + 0xC );
				if ( window == 0 || triCount == 0 || firstVertex < 0 || baseIndex < 0 ) continue;
				if ( firstVertex + window > vertexCount || baseIndex + triCount * 3 > indexCount ) continue;

				// surfaces drawn together share a window of vertices; take the part this one's triangles use
				int low = int.MaxValue, high = 0;
				for ( int j = 0; j < triCount * 3; j++ )
				{
					int value = BinaryPrimitives.ReadUInt16LittleEndian( index[((baseIndex + j) * 2)..] );
					low = Math.Min( low, value );
					high = Math.Max( high, value );
				}
				if ( high >= window ) continue;
				firstVertex += low;
				int vertCount = high - low + 1;

				var s = NewSurface( vertCount, true );
				s.Material = NameOf( zone, XAssetType.Material, zone.U32( surf + 0x10 ) );
				int lightmap = zone.U8( surf + 0x18 );
				s.Lightmap = lightmap < data.Lightmaps.Count ? lightmap : -1;
				s.Probe = zone.U8( surf + 0x19 );
				s.PrimaryLight = zone.U8( surf + 0x1A );
				s.BrushModel = owners[i];

				for ( int j = 0; j < vertCount; j++ )
				{
					var p = verts.Slice( (firstVertex + j) * 44, 44 );
					ReadPosition( p, s, j );
					ReadColor( p[16..], s, j );
					s.TexCoords[j * 2] = BinaryPrimitives.ReadSingleLittleEndian( p[20..] );
					s.TexCoords[j * 2 + 1] = BinaryPrimitives.ReadSingleLittleEndian( p[24..] );
					s.LightmapCoords[j * 2] = BinaryPrimitives.ReadSingleLittleEndian( p[28..] );
					s.LightmapCoords[j * 2 + 1] = BinaryPrimitives.ReadSingleLittleEndian( p[32..] );
					ReadFrame( p[36..], BinaryPrimitives.ReadSingleLittleEndian( p[12..] ), s, j );
				}

				s.Indices = new int[triCount * 3];
				for ( int j = 0; j < s.Indices.Length; j++ ) s.Indices[j] = BinaryPrimitives.ReadUInt16LittleEndian( index[((baseIndex + j) * 2)..] ) - low;
				data.Surfaces.Add( s );
			}
		}

		int modelCount = zone.I32( world + 0x2A0 );
		uint models = zone.U32( world + 0x328 );
		if ( zone.IsValid( models, 0x58 * modelCount ) )
		{
			for ( uint i = 0; i < modelCount; i++ )
			{
				uint inst = models + i * 0x58;
				var m = new StaticModelData
				{
					Model = NameOf( zone, XAssetType.XModel, zone.U32( inst + 0x38 ) ),
					Scale = zone.F32( inst + 0x30 ),
				};
				if ( string.IsNullOrEmpty( m.Model ) ) continue;
				for ( uint k = 0; k < 3; k++ ) m.Origin[k] = zone.F32( inst + k * 4 );
				for ( uint k = 0; k < 9; k++ ) m.Axis[k] = zone.F32( inst + 0xC + k * 4 );
				data.StaticModels.Add( m );
			}
		}
		return data;
	}

	/// <summary>The name of a world's sky image: the first of its skies (0x20 each, the image at +0x10).</summary>
	public static string SkyImage( Zone zone, uint world )
	{
		uint skies = zone.U32( world + 0x20 );
		return zone.I32( world + 0x1C ) > 0 && zone.IsValid( skies, 0x20 ) ? NameOf( zone, XAssetType.Image, zone.U32( skies + 0x10 ) ) : null;
	}

	/// <summary>The entity string of a MapEnts asset.</summary>
	public static string ReadMapEnts( Zone zone, uint mapEnts )
	{
		uint text = zone.U32( mapEnts + 8 );
		return zone.IsValid( text ) ? zone.String( text ) : "";
	}

	/// <summary>
	/// The boxes of a level's triggers, about the origin of the entity whose model is "?" and the trigger's number. Triggers
	/// (8 bytes each, +0x20, counted at +0x18) name a run of hulls (0x20 each, +0x30), each with the middle of its box and
	/// half its size; a trigger of several is given the box round them all.
	/// </summary>
	public static List<(float[] Min, float[] Max)> ReadTriggerBoxes( Zone zone, uint mapEnts )
	{
		var boxes = new List<(float[], float[])>();
		int count = zone.I32( mapEnts + 0x18 ), hullCount = zone.I32( mapEnts + 0x28 );
		uint triggers = zone.U32( mapEnts + 0x20 ), hulls = zone.U32( mapEnts + 0x30 );
		if ( count <= 0 || !zone.IsValid( triggers, 8 * count ) || hullCount <= 0 || !zone.IsValid( hulls, 0x20 * hullCount ) ) return boxes;
		for ( uint i = 0; i < count; i++ )
		{
			int from = zone.U16( triggers + i * 8 + 6 ), to = Math.Min( from + zone.U16( triggers + i * 8 + 4 ), hullCount );
			float[] min = [0, 0, 0], max = [0, 0, 0];
			for ( int h = from; h < to; h++ )
			{
				uint hull = hulls + (uint)h * 0x20;
				for ( uint k = 0; k < 3; k++ )
				{
					float middle = zone.F32( hull + k * 4 ), half = zone.F32( hull + 0xC + k * 4 );
					min[k] = h == from ? middle - half : MathF.Min( min[k], middle - half );
					max[k] = h == from ? middle + half : MathF.Max( max[k], middle + half );
				}
			}
			boxes.Add( (min, max) );
		}
		return boxes;
	}

	/// <summary>
	/// A LoadedSound's samples (0x40): a WAVEFORMAT from +8 (format, channels, rate at +0xC, bits at +0x16), then their
	/// length at +0x20 and the samples at +0x38.
	/// </summary>
	public static SoundData ReadSound( Zone zone, uint sound )
	{
		if ( !zone.IsValid( sound, 0x40 ) ) return null;
		int length = zone.I32( sound + 0x20 );
		uint data = zone.U32( sound + 0x38 );
		if ( length <= 0 || !zone.IsValid( data, length ) ) return null;
		return new SoundData
		{
			Format = zone.U16( sound + 8 ),
			Channels = zone.U16( sound + 0xA ),
			Rate = zone.I32( sound + 0xC ),
			Bits = zone.U16( sound + 0x16 ),
			Samples = zone.Span( data, length ).ToArray(),
		};
	}
}
