namespace IWEngine.Formats;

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
	/// <summary>
	/// For a surface of several layers, 4 floats per vertex: the coordinates of its second layer and of its third. Null for
	/// the rest. Its colours are then how much there is of each layer: red the first, green the second, blue the third.
	/// </summary>
	public float[] LayerCoords;
	/// <summary>With those, 8 bytes per vertex: how the lean of the second and third layers' normal maps turns, two rows of two for each.</summary>
	public byte[] LayerTurns;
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

/// <summary>One more texture a material lays over its first, faded in by the vertex colours.</summary>
public sealed class MaterialLayer
{
	public string ColorMap, NormalMap, SpecularMap;
	public float[] Tint, EnvMapParms;
	/// <summary>Cut out by its alpha, where others fade by it.</summary>
	public bool Cut;
}

public sealed class MaterialData
{
	public string Name, TechniqueSet;
	public string ColorMap, NormalMap, SpecularMap;
	/// <summary>A finer normal map laid over the first, and how many times over it repeats across and down.</summary>
	public string DetailMap;
	public float[] DetailScale;
	/// <summary>Where it comes in the order the game draws a level in, the lowest first.</summary>
	public int Order;
	public bool AlphaTest, Blend, Additive, Multiply, TwoSided;
	/// <summary>How far it is drawn in front of where it lies, from 0 to 2: a sticker or stain laid on another surface.</summary>
	public int DepthOffset;
	/// <summary>How an effect draws with this material, by its emissive technique: 0 blends, 1 adds, 2 screens, 3 is cut out by alpha, 4 bends what is behind it.</summary>
	public int FxBlend;
	/// <summary>How far in front of what is behind it an effect sprite fades in, in units: the game's z feathering. 0 for none.</summary>
	public float Feather;
	/// <summary>How much nearer the eye an effect sprite is drawn than it is, in units, at the same place and size on the screen. 0 for most.</summary>
	public float EyeOffset;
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
	/// <summary>What is laid over the surface in the same go, at most two. Only World at War has these.</summary>
	public List<MaterialLayer> Layers = [];
	/// <summary>The colours something to be placed glows in, seen face on and edge on. Null for the rest.</summary>
	public float[] GlowFace, GlowEdge;
	/// <summary>How the surface mirrors: straight on, edge on, how fast one gives way to the other, and the sun's glint.</summary>
	public float[] EnvMapParms;
	/// <summary>The colour of water, and the waves on it. Null for the rest.</summary>
	public float[] WaterColor;
	public WaveData Waves;
	/// <summary>What World at War's water has in place of waves. Null for the rest.</summary>
	public RippleData Ripples;
	/// <summary>How fast its pictures slide across it, in their own widths and heights a second, and turn, in radians a second.</summary>
	public float[] Scroll;
	/// <summary>Set for what has no picture of its own: it only bends what is behind it, or was left without techniques.</summary>
	public bool NoPicture;
	public bool IsSky => TechniqueSet is not null && TechniqueSet.Contains( "sky" ) && !IsSkyModel;
	/// <summary>A layer of a sky that is a model: a dome, its clouds or its moon. World at War has these.</summary>
	public bool IsSkyModel => TechniqueSet is not null && TechniqueSet.Contains( "sky_noncubemap" );
	/// <summary>Tool surfaces that only cast shadows or seal the level, which the game never draws.</summary>
	public bool IsHidden => NoPicture || TechniqueSet is not null && (TechniqueSet.Contains( "wc_tools" ) || TechniqueSet.Contains( "shadowcaster" ) || TechniqueSet.Contains( "distfalloff" ) || TechniqueSet.Contains( "projected_decal" ));
	public bool IsWater;
	/// <summary>A flag, which the game's shader waves in the wind.</summary>
	public bool IsFlag => TechniqueSet is not null && TechniqueSet.Contains( "_flag" );
	/// <summary>Foam, which keeps some light of its own in the dark.</summary>
	public bool WhiteWater;
	/// <summary>World at War's leaves and grass: their vertex colours say how each point sways in the wind, and are not seen.</summary>
	public bool IsFoliage => IsCanopy || TechniqueSet is not null && TechniqueSet.Contains( "dfoliage" );
	/// <summary>A tree's leaves, which keep in their vertices' alpha how deep in its crown they are.</summary>
	public bool IsCanopy => TechniqueSet is not null && TechniqueSet.Contains( "treecanopy" );
	/// <summary>How dark a tree's leaves get towards the inside of its crown, from 0 to 1.</summary>
	public float CanopyShade;
	/// <summary>Fades as it is seen edge on, as the game's light shafts do.</summary>
	public bool Falloff => TechniqueSet is not null && TechniqueSet.Contains( "falloff" );
}

/// <summary>
/// The waves of a square of water, as a level comes with them: for each length and direction of wave, its height as a
/// complex number, and how fast it goes round in radians a second.
/// </summary>
public sealed class WaveData
{
	/// <summary>How many waves there are each way: a power of two.</summary>
	public int Size;
	public float[] Real, Imaginary, Speed;
}

/// <summary>A picture of ripples, the material's normal map, that slides over water three ways at once.</summary>
public sealed class RippleData
{
	/// <summary>How far the ripples lean the water, and how many units the picture covers: none where the surface itself says how it lies.</summary>
	public float Strength, Size;
	/// <summary>The three ways it slides, in its own widths and heights a second.</summary>
	public float[][] Slides = [[0, 0], [0, 0], [0, 0]];
	/// <summary>How bright and how wide the sun's glint is.</summary>
	public float[] Sun = [0, 1];
	/// <summary>The colours it mirrors looking up at the sky and low across the ground.</summary>
	public float[] Sky = [0.5f, 0.5f, 0.5f], Ground = [0.5f, 0.5f, 0.5f];
}

/// <summary>Pixels stored inside a zone (lightmaps, small images); other images are .iwi files.</summary>
public sealed class EmbeddedImage
{
	public int Width, Height, Levels;
	/// <summary>D3DFORMAT: 21 A8R8G8B8, 22 X8R8G8B8, 28 A8, 50 L8, 51 A8L8, or a DXT1/3/5 fourcc.</summary>
	public int Format;
	public bool Cube;
	public byte[] Data;

	const int Dxt1 = 0x31545844, Dxt3 = 0x33545844, Dxt5 = 0x35545844;

	/// <summary>Its block compression: 1, 3 or 5 for DXT, otherwise 0.</summary>
	public int DxtKind => Format switch { Dxt1 => 1, Dxt3 => 3, Dxt5 => 5, _ => 0 };

	/// <summary>Its top level as RGBA, or null for formats that need a block decoder.</summary>
	public byte[] ToRgba()
	{
		int count = Width * Height;
		int bytes = Format switch { 21 or 22 => 4, 51 => 2, 28 or 50 => 1, _ => 0 };
		if ( bytes == 0 || count <= 0 || Data.Length < count * bytes ) return null;

		var rgba = new byte[count * 4];
		var src = Data;
		for ( int i = 0; i < count; i++ )
		{
			switch ( Format )
			{
				case 21 or 22:
					rgba[i * 4] = src[i * 4 + 2];
					rgba[i * 4 + 1] = src[i * 4 + 1];
					rgba[i * 4 + 2] = src[i * 4];
					rgba[i * 4 + 3] = Format == 21 ? src[i * 4 + 3] : (byte)255;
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
