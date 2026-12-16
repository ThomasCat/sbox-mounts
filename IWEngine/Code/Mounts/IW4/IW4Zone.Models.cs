using IWEngine.Formats;
using System.Buffers.Binary;

namespace IWEngine.IW4;

sealed partial class IW4Zone
{
	const int Dxt1 = 0x31545844, Dxt3 = 0x33545844, Dxt5 = 0x35545844;

	// ---- models ------------------------------------------------------------------------------

	public override XModelData ReadModel( uint model )
	{
		var data = new XModelData { Name = NameOf( XAssetType.XModel, model ) };
		ReadBones( model, data );

		int surfCount = U8( model + 0xA );
		uint materials = U32( model + 0x58 );
		if ( surfCount == 0 || !IsValid( materials, 8 * surfCount ) ) return data;

		// XModelLodInfo (0x38), four from +0x60: distance, the count and first index of its materials, then its surfaces
		// (XModelSurfs: the surfaces at +8 and their count at +0x10)
		int lodCount = Math.Clamp( (int)U8( model + 0x141 ), 1, 4 );
		for ( uint i = 0; i < lodCount; i++ )
		{
			uint info = model + 0x60 + i * 0x38;
			int count = U16( info + 4 ), first = U16( info + 6 );
			uint held = U32( info + 8 );
			if ( count == 0 || first + count > surfCount || !IsValid( held, 0x30 ) ) continue;
			uint surfs = U32( held + 8 );
			count = Math.Min( count, U16( held + 0x10 ) );
			if ( count == 0 || !IsValid( surfs, 0x58 * count ) ) continue;

			var lod = new LodData { Distance = F32( info ) };
			for ( uint j = 0; j < count; j++ )
			{
				var surface = ReadSurface( surfs + j * 0x58, data.Bones.Count );
				if ( surface is null ) continue;
				surface.Material = NameOf( XAssetType.Material, U32( materials + ((uint)first + j) * 8 ) );
				lod.Surfaces.Add( surface );
			}
			if ( lod.Surfaces.Count > 0 ) data.Lods.Add( lod );
		}
		return data;
	}

	/// <summary>The names of a model's materials alone, without reading its surfaces.</summary>
	public override IEnumerable<string> ModelMaterials( uint model )
	{
		int count = U8( model + 0xA );
		uint materials = U32( model + 0x58 );
		if ( !IsValid( materials, 8 * count ) ) yield break;
		for ( uint i = 0; i < count; i++ ) yield return NameOf( XAssetType.Material, U32( materials + i * 8 ) );
	}

	/// <summary>
	/// Bone names are script strings at +0x28 and parents, for the bones after the roots, the distance back to the parent at
	/// +0x30. The bind pose in model space is at +0x50, 32 bytes a bone: a quaternion then a position.
	/// </summary>
	void ReadBones( uint model, XModelData data )
	{
		int boneCount = U8( model + 8 ), rootCount = U8( model + 9 );
		uint names = U32( model + 0x28 ), parents = U32( model + 0x30 ), baseMat = U32( model + 0x50 );
		uint quats = U32( model + 0x38 ), trans = U32( model + 0x40 );
		if ( boneCount == 0 || !IsValid( names, 2 * boneCount ) || !IsValid( baseMat, 32 * boneCount ) ) return;
		bool hasParents = boneCount > rootCount && IsValid( parents, boneCount - rootCount );

		for ( uint i = 0; i < boneCount; i++ )
		{
			var bone = new BoneData { Name = ScriptString( U16( names + i * 2 ) ) ?? $"bone{i}" };
			if ( i >= rootCount && hasParents )
			{
				int parent = (int)i - U8( parents + i - (uint)rootCount );
				if ( parent >= 0 && parent < i ) bone.Parent = parent;
			}
			if ( i >= rootCount && IsValid( quats, 8 * (boneCount - rootCount) ) && IsValid( trans, 12 * (boneCount - rootCount) ) )
			{
				uint local = i - (uint)rootCount;
				for ( uint k = 0; k < 4; k++ ) bone.LocalRotation[k] = I16( quats + local * 8 + k * 2 ) / 32767f;
				for ( uint k = 0; k < 3; k++ ) bone.LocalPosition[k] = F32( trans + local * 12 + k * 4 );
			}
			for ( uint k = 0; k < 4; k++ ) bone.Rotation[k] = F32( baseMat + i * 32 + k * 4 );
			for ( uint k = 0; k < 3; k++ ) bone.Position[k] = F32( baseMat + i * 32 + 16 + k * 4 );
			data.Bones.Add( bone );
		}
	}

	/// <summary>
	/// XSurface (0x58). A surface is rigid, with lists of consecutive vertices per bone (16 bytes: the bone as an offset
	/// into 64 byte matrices, then the vertex count), or blended: its vertices are grouped by how many bones move them, and
	/// each has its first bone, then every further bone with its weight out of 65536.
	/// </summary>
	SurfaceData ReadSurface( uint surf, int boneCount )
	{
		int vertCount = U16( surf + 2 ), triCount = U16( surf + 4 );
		uint tris = U32( surf + 0x10 ), verts = U32( surf + 0x28 );
		if ( vertCount == 0 || triCount == 0 || !IsValid( verts, 32 * vertCount ) || !IsValid( tris, 6 * triCount ) ) return null;

		var s = NewSurface( vertCount, false );
		var v = Span( verts, 32 * vertCount );
		for ( int j = 0; j < vertCount; j++ )
		{
			var p = v.Slice( j * 32, 32 );
			ReadPosition( p, s, j );
			ReadColor( p[16..], s, j );
			s.TexCoords[j * 2] = UnpackTexCoord( BinaryPrimitives.ReadUInt16LittleEndian( p[22..] ) );
			s.TexCoords[j * 2 + 1] = UnpackTexCoord( BinaryPrimitives.ReadUInt16LittleEndian( p[20..] ) );
			ReadFrame( p[24..], BinaryPrimitives.ReadSingleLittleEndian( p[12..] ), s, j );
		}

		var index = Span( tris, 6 * triCount );
		s.Indices = new int[triCount * 3];
		for ( int j = 0; j < s.Indices.Length; j++ ) s.Indices[j] = Math.Min( (int)BinaryPrimitives.ReadUInt16LittleEndian( index[(j * 2)..] ), vertCount - 1 );

		if ( boneCount > 1 ) ReadSkin( surf, s, boneCount );
		return s;
	}

	void ReadSkin( uint surf, SurfaceData s, int boneCount )
	{
		s.BoneIndices = new byte[s.VertexCount * 4];
		s.BoneWeights = new byte[s.VertexCount * 4];
		for ( int i = 0; i < s.VertexCount; i++ ) s.BoneWeights[i * 4] = 255;
		byte Bone( int offset ) => (byte)Math.Clamp( offset / 64, 0, Math.Min( boneCount, 256 ) - 1 );

		int listCount = I32( surf + 0x30 );
		uint lists = U32( surf + 0x38 );
		if ( listCount > 0 && IsValid( lists, 16 * listCount ) )
		{
			int vertex = 0;
			for ( uint i = 0; i < listCount; i++ )
			{
				byte bone = Bone( U16( lists + i * 16 ) );
				int count = U16( lists + i * 16 + 2 );
				for ( int j = 0; j < count && vertex < s.VertexCount; j++, vertex++ ) s.BoneIndices[vertex * 4] = bone;
			}
			return;
		}

		uint blend = U32( surf + 0x20 );
		int total = 0;
		for ( uint bones = 1; bones <= 4; bones++ ) total += Math.Max( 0, (int)I16( surf + 0x18 + (bones - 1) * 2 ) ) * (int)(bones * 2 - 1);
		if ( total == 0 || !IsValid( blend, total * 2 ) ) return;

		int v = 0;
		uint at = blend;
		for ( uint bones = 1; bones <= 4; bones++ )
		{
			int count = Math.Max( 0, (int)I16( surf + 0x18 + (bones - 1) * 2 ) );
			for ( int j = 0; j < count && v < s.VertexCount; j++, v++ )
			{
				s.BoneIndices[v * 4] = Bone( U16( at ) );
				at += 2;
				int rest = 255;
				for ( int k = 1; k < bones; k++ )
				{
					s.BoneIndices[v * 4 + k] = Bone( U16( at ) );
					int weight = Math.Min( rest, (int)MathF.Round( U16( at + 2 ) * 255f / 65536f ) );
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
	public override List<float[]> ReadPhysicsHulls( uint model )
	{
		var hulls = new List<float[]>();
		uint list = U32( model + 0x190 );
		if ( !IsValid( list, 0x58 ) ) return hulls;
		int count = I32( list + 8 );
		uint geoms = U32( list + 0x10 );
		if ( count <= 0 || count > 256 || !IsValid( geoms, 0x48 * count ) ) return hulls;

		for ( uint i = 0; i < count; i++ )
		{
			uint geom = geoms + i * 0x48;
			uint brush = U32( geom );
			if ( IsValid( brush, 0x58 ) )
			{
				// BrushWrapper (0x58): the box around it, then the brush; its axes and centre are left at nothing
				if ( ReadBrush( brush + 0x18, brush )?.Points is { } solid ) hulls.Add( solid );
				continue;
			}

			var axis = new float[9];
			var offset = new float[3];
			var half = new float[3];
			for ( uint k = 0; k < 9; k++ ) axis[k] = F32( geom + 0xC + k * 4 );
			for ( uint k = 0; k < 3; k++ ) { offset[k] = F32( geom + 0x30 + k * 4 ); half[k] = F32( geom + 0x3C + k * 4 ); }
			if ( half[0] <= 0 || half[1] <= 0 || half[2] <= 0 ) continue;

			float[] local;
			if ( I32( geom + 8 ) == PhysGeomCylinder )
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

	public override MaterialData ReadMaterial( uint material )
	{
		var data = new MaterialData
		{
			Name = NameOf( XAssetType.Material, material ),
			TechniqueSet = NameOf( XAssetType.TechniqueSet, U32( material + 0x58 ) ),
		};

		int textureCount = U8( material + 0x50 );
		uint textures = U32( material + 0x60 );
		string plain = null;
		if ( IsValid( textures, 16 * textureCount ) )
		{
			for ( uint i = 0; i < textureCount; i++ )
			{
				uint texture = textures + i * 16;
				int semantic = U8( texture + 7 );
				if ( semantic == 11 ) continue;
				var image = NameOf( XAssetType.Image, U32( texture + 8 ) );
				if ( string.IsNullOrEmpty( image ) ) continue;
				if ( semantic == 2 ) data.ColorMap ??= image;
				// the first letter of a texture's name tells the detail map from the normal map
				else if ( semantic == 5 && U8( texture + 4 ) == 'd' ) data.DetailMap ??= image;
				else if ( semantic == 5 ) data.NormalMap ??= image;
				else if ( semantic == 8 ) data.SpecularMap ??= image;
				else if ( semantic == 0 ) plain ??= image;
			}
		}

		// water keeps its waves (0x60: the two halves of the waves' heights at +8 and +0x10, their speeds at +0x18, how many each way at +0x20) in place of
		// an image, and its colour and mirroring among the material's constants (32 bytes: a name at +4, four values at +16)
		for ( uint i = 0; i < textureCount && IsValid( textures, 16 * textureCount ); i++ )
		{
			if ( U8( textures + i * 16 + 7 ) != 11 ) continue;
			uint water = U32( textures + i * 16 + 8 );
			if ( IsValid( water, 0x60 ) )
				data.Waves = ReadWaves( I32( water + 0x20 ), I32( water + 0x24 ), U32( water + 8 ), U32( water + 0x10 ), 4, U32( water + 0x18 ) );
		}
		int constantCount = U8( material + 0x51 );
		uint constants = U32( material + 0x68 );
		for ( uint i = 0; i < constantCount && IsValid( constants, 32 * constantCount ); i++ )
		{
			uint constant = constants + i * 32;
			var name = System.Text.Encoding.ASCII.GetString( Span( constant + 4, 12 ) ).TrimEnd( '\0' );
			float[] value = [F32( constant + 16 ), F32( constant + 20 ), F32( constant + 24 ), F32( constant + 28 )];
			if ( name == "envMapParms" ) data.EnvMapParms = value;
			if ( name == "uvAnimParms" ) data.Scroll = value;
			if ( name == "detailScale" ) data.DetailScale = value;
			if ( name == "featherParms" ) data.Feather = value[1];
			// names are cut to twelve characters: falloffBeginColor, falloffEndColor
			if ( name == "falloffParms" ) data.FalloffParms = value;
			if ( name == "falloffBegin" ) data.FalloffBegin = value;
			if ( name == "falloffEndCo" ) data.FalloffEnd = value;
			if ( name == "colorObjMin" ) data.GlowFace = value;
			if ( name == "colorObjMax" ) data.GlowEdge = value;
			if ( name == "colorTint" ) data.Tint = value;
			else if ( name == "waterColor" ) data.WaterColor = value;
		}

		// 2D materials, such as icons, hold their one image as a plain texture
		data.ColorMap ??= plain;

		data.IsWater = data.TechniqueSet?.Contains( "c_water" ) == true;
		// heat haze and rippled glass have none
		data.NoPicture = data.ColorMap is null && (string.IsNullOrEmpty( data.TechniqueSet ) || data.TechniqueSet.Contains( "distortion" ));

		data.Order = U8( material + 9 );

		// render state of the unlit technique, or failing that the lit one or the first the material has
		int stateCount = U8( material + 0x52 );
		uint states = U32( material + 0x70 );
		if ( stateCount > 0 && IsValid( states, 8 * stateCount ) )
		{
			int entry = -1;
			foreach ( uint technique in (uint[])[4, 9] )
			{
				int e = U8( material + 0x20 + technique );
				if ( e < stateCount ) { entry = e; break; }
			}
			for ( uint i = 0; entry < 0 && i < 48; i++ )
			{
				int e = U8( material + 0x20 + i );
				if ( e < stateCount ) entry = e;
			}
			if ( entry < 0 ) entry = 0;

			// source and destination factors: 1 zero, 2 one, 3 source colour, 5 source alpha, 6 its inverse
			uint bits = U32( states + (uint)entry * 8 );
			uint src = bits & 0xF, dst = (bits >> 4) & 0xF, op = (bits >> 8) & 7;
			data.Blend = op != 0 && !(src == 2 && dst == 1);
			data.Additive = data.Blend && dst == 2;
			data.Multiply = data.Blend && src == 1 && dst is 3 or 4;
			data.AlphaTest = !data.Blend && (bits & 0x800) == 0 && (bits & 0x3000) != 0;
			data.TwoSided = (bits & 0xC000) == 0x4000;
			// the second word holds the depth state: the polygon offset's level in bits 4 and 5, where 3 is for shadow maps
			int offset = (int)((U32( states + (uint)entry * 8 + 4 ) >> 4) & 3);
			data.DepthOffset = offset == 3 ? 0 : offset;

			// effects draw with the emissive technique; distortion is the only one sorted first
			int emissive = U8( material + 0x20 + 5 );
			uint fx = emissive < stateCount ? U32( states + (uint)emissive * 8 ) : bits;
			uint fxSrc = fx & 0xF, fxDst = (fx >> 4) & 0xF;
			data.FxBlend = U8( material + 9 ) == 0 ? 4 : ((fx >> 8) & 7) == 0 ? 3 : fxDst != 2 ? 0 : fxSrc == 10 ? 2 : 1;
		}

		// lit technique sets name how they blend: b0 layers the surface over what is under it by its vertex alpha, as
		// terrain does to fade one ground into another, whatever the unlit technique read above says
		var set = data.TechniqueSet?.TrimStart( ',' ) ?? "";
		data.WhiteWater = set.Contains( "o0" );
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
	public override EmbeddedImage ReadImage( uint image )
	{
		// GfxImage (0x28): the stored pixels, the kind at +8 and the size at +0x18; the pixels have 16 bytes of header, with
		// their levels, format at +8 and length at +0xC
		if ( !IsValid( image, 0x28 ) ) return null;
		uint def = U32( image );
		if ( !IsValid( def, 16 ) ) return null;
		int size = I32( def + 12 );
		if ( size <= 0 || !IsValid( def + 16, size ) ) return null;
		return new EmbeddedImage
		{
			Levels = Math.Max( 1, (int)U8( def ) ),
			Width = U16( image + 0x18 ),
			Height = U16( image + 0x1A ),
			Format = I32( def + 8 ),
			Cube = U8( image + 8 ) == 5,
			Data = Span( def + 16, size ).ToArray(),
		};
	}

	// ---- world -------------------------------------------------------------------------------

	public override WorldData ReadWorld( uint world )
	{
		var data = new WorldData { Name = String( U32( world ) ) };

		int indexCount = I32( world + 0xF8 ), surfaceCount = I32( world + 0x18 ), vertexCount = I32( world + 0xC8 );
		uint indices = U32( world + 0x100 ), vertices = U32( world + 0xD0 );
		uint surfaces = U32( world + 0x318 );
		data.SkyImage = SkyImage( world );

		// the sun is the first of the level's lights that is one
		if ( ReadLights().FirstOrDefault( l => l.Kind == LightKind.Sun ) is { } sun )
		{
			data.HasSun = true;
			data.SunColor = sun.Color;
			data.SunDirection = sun.Direction;
		}

		int lightmapCount = I32( world + 0x98 );
		uint lightmaps = U32( world + 0xA0 );
		if ( IsValid( lightmaps, 16 * lightmapCount ) )
		{
			for ( uint i = 0; i < lightmapCount; i++ )
				data.Lightmaps.Add( (U32( lightmaps + i * 16 ), U32( lightmaps + i * 16 + 8 )) );
		}

		if ( IsValid( indices, 2 * indexCount ) && IsValid( vertices, 44 * vertexCount ) && IsValid( surfaces, 0x20 * surfaceCount ) )
		{
			var index = Span( indices, 2 * indexCount );
			var verts = Span( vertices, 44 * vertexCount );

			// GfxBrushModel (0x3C): the count of its surfaces at +0x34 and the first of them at +0x36; the first is the level
			var owners = new int[surfaceCount];
			int brushModelCount = I32( world + 0x160 );
			uint brushModels = U32( world + 0x168 );
			if ( IsValid( brushModels, 0x3C * brushModelCount ) )
			{
				for ( uint m = 1; m < brushModelCount; m++ )
				{
					int count = U16( brushModels + m * 0x3C + 0x34 ), first = U16( brushModels + m * 0x3C + 0x36 );
					for ( int i = first; i < Math.Min( first + count, surfaceCount ); i++ ) owners[i] = (int)m;
				}
			}
			for ( uint i = 0; i < surfaceCount; i++ )
			{
				uint surf = surfaces + i * 0x20;
				int firstVertex = I32( surf + 4 ), window = U16( surf + 8 ), triCount = U16( surf + 0xA ), baseIndex = I32( surf + 0xC );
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
				s.Material = NameOf( XAssetType.Material, U32( surf + 0x10 ) );
				int lightmap = U8( surf + 0x18 );
				s.Lightmap = lightmap < data.Lightmaps.Count ? lightmap : -1;
				s.Probe = U8( surf + 0x19 );
				s.PrimaryLight = U8( surf + 0x1A );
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

		int modelCount = I32( world + 0x2A0 );
		uint models = U32( world + 0x328 );
		if ( IsValid( models, 0x58 * modelCount ) )
		{
			for ( uint i = 0; i < modelCount; i++ )
			{
				uint inst = models + i * 0x58;
				var m = new StaticModelData
				{
					Model = NameOf( XAssetType.XModel, U32( inst + 0x38 ) ),
					Scale = F32( inst + 0x30 ),
				};
				if ( string.IsNullOrEmpty( m.Model ) ) continue;
				for ( uint k = 0; k < 3; k++ ) m.Origin[k] = F32( inst + k * 4 );
				for ( uint k = 0; k < 9; k++ ) m.Axis[k] = F32( inst + 0xC + k * 4 );
				data.StaticModels.Add( m );
			}
		}
		return data;
	}

	/// <summary>The name of a world's sky image: the first of its skies (0x20 each, the image at +0x10).</summary>
	public override string SkyImage( uint world )
	{
		uint skies = U32( world + 0x20 );
		return I32( world + 0x1C ) > 0 && IsValid( skies, 0x20 ) ? NameOf( XAssetType.Image, U32( skies + 0x10 ) ) : null;
	}

	/// <summary>The entity string of a MapEnts asset.</summary>
	public override string ReadMapEnts( uint mapEnts )
	{
		uint text = U32( mapEnts + 8 );
		return IsValid( text ) ? String( text ) : "";
	}

	/// <summary>
	/// The boxes of a level's triggers, about the origin of the entity whose model is "?" and the trigger's number. Triggers
	/// (8 bytes each, +0x20, counted at +0x18) name a run of hulls (0x20 each, +0x30), each with the middle of its box and
	/// half its size; a trigger of several is given the box round them all.
	/// </summary>
	public override List<(float[] Min, float[] Max)> ReadTriggerBoxes( uint mapEnts )
	{
		var boxes = new List<(float[], float[])>();
		int count = I32( mapEnts + 0x18 ), hullCount = I32( mapEnts + 0x28 );
		uint triggers = U32( mapEnts + 0x20 ), hulls = U32( mapEnts + 0x30 );
		if ( count <= 0 || !IsValid( triggers, 8 * count ) || hullCount <= 0 || !IsValid( hulls, 0x20 * hullCount ) ) return boxes;
		for ( uint i = 0; i < count; i++ )
		{
			int from = U16( triggers + i * 8 + 6 ), to = Math.Min( from + U16( triggers + i * 8 + 4 ), hullCount );
			float[] min = [0, 0, 0], max = [0, 0, 0];
			for ( int h = from; h < to; h++ )
			{
				uint hull = hulls + (uint)h * 0x20;
				for ( uint k = 0; k < 3; k++ )
				{
					float middle = F32( hull + k * 4 ), half = F32( hull + 0xC + k * 4 );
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
	public override SoundData ReadSound( uint sound )
	{
		if ( !IsValid( sound, 0x40 ) ) return null;
		int length = I32( sound + 0x20 );
		uint data = U32( sound + 0x38 );
		if ( length <= 0 || !IsValid( data, length ) ) return null;
		return new SoundData
		{
			Format = U16( sound + 8 ),
			Channels = U16( sound + 0xA ),
			Rate = I32( sound + 0xC ),
			Bits = U16( sound + 0x16 ),
			Samples = Span( data, length ).ToArray(),
		};
	}
}
