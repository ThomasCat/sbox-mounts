namespace IWEngine.Formats;

/// <summary>One letter of a font: where it is on the sheet, and where it goes from where the line has got to.</summary>
public sealed class FontGlyph
{
	public char Letter;
	/// <summary>From the writing line to the top left of its picture, and how far on the next letter is, in the font's own pixels.</summary>
	public int Left, Top, Advance;
	public int Width, Height;
	/// <summary>Its corners on the sheet, from none to one.</summary>
	public float U0, V0, U1, V1;
}

/// <summary>One of the game's fonts.</summary>
public sealed class FontData
{
	public string Name, Image;
	public int PixelHeight;
	public readonly Dictionary<char, FontGlyph> Glyphs = [];
}
