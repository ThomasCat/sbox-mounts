using IWEngine.Formats;
using System.Buffers.Binary;

namespace IWEngine.T4;

sealed partial class T4Zone
{
	// ---- models ------------------------------------------------------------------------------

	public override XModelData ReadModel( uint model )
	{
		var data = new XModelData { Name = NameOf( XAssetType.XModel, model ) };
		ReadBones( model, data );

		int surfCount = U8( model + 6 );
		uint surfs = U32( model + 0x20 ), materials = U32( model + 0x24 );
		if ( surfCount == 0 || !IsValid( surfs, 64 * surfCount ) || !IsValid( materials, 4 * surfCount ) ) return data;

		// XModelLodInfo (0x1C), four from +0x28: distance, then the count and first index of its surfaces
		int lodCount = Math.Clamp( (int)I16( model + 0xC4 ), 0, 4 );
		var ranges = new List<(float Distance, int First, int Count)>();
		for ( uint i = 0; i < lodCount; i++ )
		{
			uint lod = model + 0x28 + i * 0x1C;
			int count = U16( lod + 4 ), first = U16( lod + 6 );
			if ( count > 0 && first + count <= surfCount ) ranges.Add( (F32( lod ), first, count) );
		}
		if ( ranges.Count == 0 ) ranges.Add( (0, 0, surfCount) );

		foreach ( var (distance, first, count) in ranges )
		{
			var lod = new LodData { Distance = distance };
			for ( uint i = (uint)first; i < first + count; i++ )
			{
				var surface = ReadSurface( surfs + i * 64, data.Bones.Count );
				if ( surface is null ) continue;
				surface.Material = NameOf( XAssetType.Material, U32( materials + i * 4 ) );
				lod.Surfaces.Add( surface );
			}
			if ( lod.Surfaces.Count > 0 ) data.Lods.Add( lod );
		}
		return data;
	}

	/// <summary>The names of a model's materials alone, without reading its surfaces.</summary>
	public override IEnumerable<string> ModelMaterials( uint model )
	{
		int count = U8( model + 6 );
		uint materials = U32( model + 0x24 );
		if ( !IsValid( materials, 4 * count ) ) yield break;
		for ( uint i = 0; i < count; i++ ) yield return NameOf( XAssetType.Material, U32( materials + i * 4 ) );
	}

	/// <summary>
	/// Bone names are script strings at +8 and parents, for the bones after the roots, the distance back to the parent at
	/// +0xC. The bind pose in model space is at +0x1C, 32 bytes a bone: a quaternion then a position.
	/// </summary>
	void ReadBones( uint model, XModelData data )
	{
		int boneCount = U8( model + 4 ), rootCount = U8( model + 5 );
		uint names = U32( model + 8 ), parents = U32( model + 0xC ), baseMat = U32( model + 0x1C );
		uint quats = U32( model + 0x10 ), trans = U32( model + 0x14 );
		if ( boneCount == 0 || !IsValid( names, 2 * boneCount ) || !IsValid( baseMat, 32 * boneCount ) ) return;
		bool hasParents = boneCount > rootCount && IsValid( parents, boneCount - rootCount );

		for ( uint i = 0; i < boneCount; i++ )
		{
			// the bowie knife's bone has an empty name, and the engine never finishes making an object for one like that
			var bone = new BoneData { Name = ScriptString( U16( names + i * 2 ) ) is { Length: > 0 } named ? named : $"bone{i}" };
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
	/// XSurface (0x40). A surface is rigid, with lists of consecutive vertices per bone (12 bytes: the bone as an offset
	/// into 64 byte matrices, then the vertex count), or blended: its vertices are grouped by how many bones move them, and
	/// each has its first bone, then every further bone with its weight out of 65536.
	/// </summary>
	SurfaceData ReadSurface( uint surf, int boneCount )
	{
		int vertCount = U16( surf + 2 ), triCount = U16( surf + 4 );
		uint tris = U32( surf + 12 ), verts = U32( surf + 28 );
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

		int listCount = I32( surf + 0x24 );
		uint lists = U32( surf + 0x28 );
		if ( listCount > 0 && IsValid( lists, 12 * listCount ) )
		{
			int vertex = 0;
			for ( uint i = 0; i < listCount; i++ )
			{
				byte bone = Bone( U16( lists + i * 12 ) );
				int count = U16( lists + i * 12 + 2 );
				for ( int j = 0; j < count && vertex < s.VertexCount; j++, vertex++ ) s.BoneIndices[vertex * 4] = bone;
			}
			return;
		}

		uint blend = U32( surf + 0x18 );
		int total = 0;
		for ( uint bones = 1; bones <= 4; bones++ ) total += Math.Max( 0, (int)I16( surf + 0x10 + (bones - 1) * 2 ) ) * (int)(bones * 2 - 1);
		if ( total == 0 || !IsValid( blend, total * 2 ) ) return;

		int v = 0;
		uint at = blend;
		for ( uint bones = 1; bones <= 4; bones++ )
		{
			int count = Math.Max( 0, (int)I16( surf + 0x10 + (bones - 1) * 2 ) );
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

	/// <summary>
	/// The solids a model's physics uses, as hull points in model space: a PhysGeomList at +0xD8 holds 0x44 byte entries
	/// with either a brush or a box (its axes at +8, centre at +0x2C and half lengths at +0x38).
	/// </summary>
	public override List<float[]> ReadPhysicsHulls( uint model )
	{
		var hulls = new List<float[]>();
		uint list = U32( model + 0xD8 );
		if ( !IsValid( list, 8 ) ) return hulls;
		int count = I32( list );
		uint geoms = U32( list + 4 );
		if ( count <= 0 || count > 256 || !IsValid( geoms, 0x44 * count ) ) return hulls;

		for ( uint i = 0; i < count; i++ )
		{
			uint geom = geoms + i * 0x44;
			var axis = new float[9];
			var offset = new float[3];
			var half = new float[3];
			for ( uint k = 0; k < 9; k++ ) axis[k] = F32( geom + 8 + k * 4 );
			for ( uint k = 0; k < 3; k++ ) { offset[k] = F32( geom + 0x2C + k * 4 ); half[k] = F32( geom + 0x38 + k * 4 ); }

			uint brush = U32( geom );
			float[] local;
			if ( IsValid( brush, 0x50 ) )
			{
				local = ReadBrush( brush )?.Points;
				if ( local is null ) continue;
			}
			else
			{
				if ( half[0] <= 0 || half[1] <= 0 || half[2] <= 0 ) continue;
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
			TechniqueSet = NameOf( XAssetType.TechniqueSet, U32( material + 0x60 ) ),
		};

		int textureCount = U8( material + 0x5B );
		uint textures = U32( material + 0x64 );
		string plain = null;
		if ( IsValid( textures, 16 * textureCount ) )
		{
			for ( uint i = 0; i < textureCount; i++ )
			{
				uint texture = textures + i * 16;
				int semantic = U8( texture + 7 );
				if ( semantic == 11 ) continue;
				var image = NameOf( XAssetType.Image, U32( texture + 12 ) );
				if ( string.IsNullOrEmpty( image ) ) continue;
				// "colorMap1", "normalMap2": the number at the end of its name says which layer it is of
				if ( U8( texture + 5 ) - '0' is var n and (1 or 2) )
				{
					while ( data.Layers.Count < n ) data.Layers.Add( new MaterialLayer() );
					var layer = data.Layers[n - 1];
					if ( semantic == 2 ) layer.ColorMap = image;
					else if ( semantic == 5 ) layer.NormalMap = image;
					else if ( semantic == 8 ) layer.SpecularMap = image;
					continue;
				}
				if ( semantic == 2 ) data.ColorMap ??= image;
				else if ( semantic == 5 ) data.NormalMap ??= image;
				else if ( semantic == 8 ) data.SpecularMap ??= image;
				else if ( semantic == 0 ) plain ??= image;
			}
		}

		// water's ripples and colour are among the material's constants (32 bytes: a name at +4, four values at +16)
		if ( data.TechniqueSet?.Contains( "water" ) == true ) data.Ripples = new();
		int constantCount = U8( material + 0x5C );
		uint constants = U32( material + 0x68 );
		for ( uint i = 0; i < constantCount && IsValid( constants, 32 * constantCount ); i++ )
		{
			uint constant = constants + i * 32;
			var name = System.Text.Encoding.ASCII.GetString( Span( constant + 4, 12 ) ).TrimEnd( '\0' );
			float[] value = [F32( constant + 16 ), F32( constant + 20 ), F32( constant + 24 ), F32( constant + 28 )];
			if ( name.Length > 1 && name[^1] - '1' is var over && over >= 0 && over < data.Layers.Count )
			{
				if ( name.StartsWith( "colorTint" ) ) data.Layers[over].Tint = value;
				else if ( name.StartsWith( "envMapParms" ) ) data.Layers[over].EnvMapParms = value;
				continue;
			}
			if ( name == "envMapParms" ) data.EnvMapParms = value;
			if ( name == "featherParms" ) data.Feather = value[1];
			if ( name == "eyeOffsetPar" ) data.EyeOffset = value[0];
			// names are cut to twelve characters: falloffBeginColor, falloffEndColor
			if ( name == "falloffParms" ) data.FalloffParms = value;
			if ( name == "falloffBegin" ) data.FalloffBegin = value;
			if ( name == "falloffEndCo" ) data.FalloffEnd = value;
			if ( data.Ripples is { } ripples )
			{
				if ( name == "waterParams" ) ripples.Strength = value[0];
				else if ( name == "oceanBumpVal" ) ripples.Size = value[0] * 25; // its vertex shader first takes 0.04 of where each point is
				else if ( name == "waterSkyColo" ) ripples.Sky = value;
				else if ( name == "waterGroundC" ) ripples.Ground = value;
				else if ( name == "waterSunValu" ) ripples.Sun = value;
				else if ( name.StartsWith( "waterScroll" ) && name[^1] - '0' is >= 0 and < 3 and var way ) ripples.Slides[way] = value;
			}
			if ( name == "colorTint" ) data.Tint = value;
			else if ( name == "treeCanopyAm" ) data.CanopyShade = value[0];
			// the open sea's own colour is a red or a green that is never seen, and its sky's is the one it has
			else if ( name == (data.TechniqueSet?.Contains( "water_dynamic" ) == true ? "waterSkyColo" : "waterColor") ) data.WaterColor = value;
		}

		// 2D materials, such as icons, hold their one image as a plain texture
		data.ColorMap ??= plain;

		data.IsWater = data.TechniqueSet?.Contains( "water" ) == true;

		data.Order = U8( material + 5 );

		// render state of the unlit technique, or failing that the lit one or the first the material has
		int stateCount = U8( material + 0x5D );
		uint states = U32( material + 0x6C );
		if ( stateCount > 0 && IsValid( states, 8 * stateCount ) )
		{
			int entry = -1;
			foreach ( uint technique in (uint[])[4, 8] )
			{
				int e = U8( material + 0x20 + technique );
				if ( e < stateCount ) { entry = e; break; }
			}
			for ( uint i = 0; entry < 0 && i < 59; i++ )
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
			// leaves are blended only to fade from one detail level to the next: their depth is drawn first, cut out
			if ( data.IsCanopy ) (data.AlphaTest, data.Blend) = (true, false);
			// the second word holds the depth state: the polygon offset's level in bits 4 and 5, where 3 is for shadow maps
			int offset = (int)((U32( states + (uint)entry * 8 + 4 ) >> 4) & 3);
			data.DepthOffset = offset == 3 ? 0 : offset;

			// effects draw with the emissive technique; distortion is the only one sorted first
			int emissive = U8( material + 0x20 + 5 );
			uint fx = emissive < stateCount ? U32( states + (uint)emissive * 8 ) : bits;
			uint fxSrc = fx & 0xF, fxDst = (fx >> 4) & 0xF;
			data.FxBlend = U8( material + 5 ) == 0 ? 4 : ((fx >> 8) & 7) == 0 ? 3 : fxDst != 2 ? 0 : fxSrc == 10 ? 2 : 1;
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
		// a layer's map is only used where the name has it: what "b1c1" leaves out lies flat or doesn't shine
		for ( int i = 0; i < data.Layers.Count; i++ )
		{
			var part = System.Text.RegularExpressions.Regex.Match( set, $"_([bt]){i + 1}c{i + 1}([a-z0-9]*)" );
			if ( !part.Success ) { data.Layers.RemoveRange( i, data.Layers.Count - i ); break; }
			data.Layers[i].Cut = part.Groups[1].Value == "t";
			if ( !part.Groups[2].Value.Contains( 'n' ) ) data.Layers[i].NormalMap = null;
			if ( !part.Groups[2].Value.Contains( 's' ) ) data.Layers[i].SpecularMap = null;
		}
		if ( (set.StartsWith( "wc_l_" ) || set.StartsWith( "mc_l_" ) || set.StartsWith( "l_" )) && set.Contains( "_b0" ) )
		{
			data.Blend = true;
			data.AlphaTest = data.Additive = data.Multiply = false;
		}
		return data;
	}

	/// <summary>The pixels a zone stores for an image, or null when the image is an .iwi file.</summary>
	public override EmbeddedImage ReadImage( uint image )
	{
		if ( !IsValid( image, 0x24 ) ) return null;
		uint def = U32( image + 4 );
		if ( !IsValid( def, 16 ) ) return null;
		int size = I32( def + 12 );
		if ( size <= 0 || !IsValid( def + 16, size ) ) return null;
		return new EmbeddedImage
		{
			Levels = Math.Max( 1, (int)U8( def ) ),
			Width = I16( def + 2 ),
			Height = I16( def + 4 ),
			Format = I32( def + 8 ),
			Cube = I32( image ) == 5,
			Data = Span( def + 16, size ).ToArray(),
		};
	}

	// ---- world -------------------------------------------------------------------------------

	/// <summary>
	/// Where the layers over a surface lie on it, which the world keeps apart from its vertices. The technique set's kind of
	/// vertex says what is there: coordinates for each layer, then how its normal map turns for those that have one.
	/// </summary>
	void ReadLayers( uint surf, uint world, int low, int count, SurfaceData s )
	{
		uint set = U32( U32( surf + 0x14 ) + 0x60 );
		int kind = IsValid( set, 8 ) ? U8( set + 4 ) : 0;
		// one layer flat or not, then two with none, one or both of them not
		if ( kind is < 1 or > 5 ) return;
		int pairs = kind < 3 ? 1 : 2, turns = kind < 3 ? kind - 1 : kind - 3;
		int stride = pairs * 8 + turns * 4;
		uint layers = U32( world + 0x44 ) + (uint)(I32( surf ) + low * stride);
		if ( !IsValid( layers, stride * count ) ) return;

		var from = Span( layers, stride * count );
		s.LayerCoords = new float[count * 4];
		s.LayerTurns = new byte[count * 8];
		bool second = ReadMaterial( U32( surf + 0x14 ) ).Layers is [{ NormalMap: null }, ..];
		for ( int j = 0; j < count; j++ )
		{
			var v = from.Slice( j * stride, stride );
			for ( int k = 0; k < pairs * 2; k++ ) s.LayerCoords[j * 4 + k] = BinaryPrimitives.ReadSingleLittleEndian( v[(k * 4)..] );
			for ( int k = 0; k < 2; k++ )
			{
				var turn = s.LayerTurns.AsSpan( j * 8 + k * 4, 4 );
				// where only one layer has a normal map, the one turn there is belongs to it
				int at = turns == 2 ? k : turns == 1 && k == (second ? 1 : 0) ? 0 : -1;
				if ( at >= 0 ) v.Slice( pairs * 8 + at * 4, 4 ).CopyTo( turn );
				else (turn[0], turn[1], turn[2], turn[3]) = (255, 128, 128, 255);
			}
		}
	}

	public override WorldData ReadWorld( uint world )
	{
		var data = new WorldData { Name = String( U32( world ) ) };

		int indexCount = I32( world + 0x10 ), surfaceCount = I32( world + 0x18 ), vertexCount = I32( world + 0x34 );
		uint indices = U32( world + 0x14 ), vertices = U32( world + 0x38 );
		uint surfaces = U32( world + 0x2A8 );
		data.SkyImage = NameOf( XAssetType.Image, U32( world + 0x28 ) );

		uint sun = U32( world + 0xD8 );
		if ( IsValid( sun, 0x40 ) )
		{
			data.HasSun = true;
			for ( uint i = 0; i < 3; i++ )
			{
				data.SunColor[i] = F32( sun + 4 + i * 4 );
				data.SunDirection[i] = F32( sun + 0x10 + i * 4 );
			}
		}

		int lightmapCount = I32( world + 0x120 );
		uint lightmaps = U32( world + 0x124 );
		if ( IsValid( lightmaps, 8 * lightmapCount ) )
		{
			for ( uint i = 0; i < lightmapCount; i++ )
				data.Lightmaps.Add( (U32( lightmaps + i * 8 ), U32( lightmaps + i * 8 + 4 )) );
		}

		if ( IsValid( indices, 2 * indexCount ) && IsValid( vertices, 44 * vertexCount ) && IsValid( surfaces, 0x34 * surfaceCount ) )
		{
			var index = Span( indices, 2 * indexCount );
			var verts = Span( vertices, 44 * vertexCount );

			// GfxBrushModel (56 bytes): the count of its surfaces at +48 and the first of them at +52, past a short more than CoD4 has; the first is the level
			var owners = new int[surfaceCount];
			int brushModelCount = I32( world + 0x168 );
			uint brushModels = U32( world + 0x16C );
			if ( IsValid( brushModels, 56 * brushModelCount ) )
			{
				for ( uint m = 1; m < brushModelCount; m++ )
				{
					int count = U16( brushModels + m * 56 + 48 ), first = U16( brushModels + m * 56 + 52 );
					for ( int i = first; i < Math.Min( first + count, surfaceCount ); i++ ) owners[i] = (int)m;
				}
			}
			for ( uint i = 0; i < surfaceCount; i++ )
			{
				uint surf = surfaces + i * 0x34;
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
				s.Material = NameOf( XAssetType.Material, U32( surf + 0x14 ) );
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

				ReadLayers( surf, world, low, vertCount, s );

				s.Indices = new int[triCount * 3];
				for ( int j = 0; j < s.Indices.Length; j++ ) s.Indices[j] = BinaryPrimitives.ReadUInt16LittleEndian( index[((baseIndex + j) * 2)..] ) - low;
				data.Surfaces.Add( s );
			}
		}

		int modelCount = I32( world + 0x25C );
		uint models = U32( world + 0x2B0 );
		if ( IsValid( models, 0x5C * modelCount ) )
		{
			for ( uint i = 0; i < modelCount; i++ )
			{
				uint inst = models + i * 0x5C;
				var m = new StaticModelData
				{
					Model = NameOf( XAssetType.XModel, U32( inst + 0x38 ) ),
					Scale = F32( inst + 0x34 ),
				};
				if ( string.IsNullOrEmpty( m.Model ) ) continue;
				for ( uint k = 0; k < 3; k++ ) m.Origin[k] = F32( inst + 4 + k * 4 );
				for ( uint k = 0; k < 9; k++ ) m.Axis[k] = F32( inst + 0x10 + k * 4 );
				data.StaticModels.Add( m );
			}
		}
		return data;
	}

	/// <summary>The entity string of a MapEnts asset.</summary>
	public override string ReadMapEnts( uint mapEnts )
	{
		uint text = U32( mapEnts + 4 );
		return IsValid( text ) ? String( text ) : "";
	}
}
