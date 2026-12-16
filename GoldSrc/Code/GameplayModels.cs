namespace GoldSrc;

/// <summary>Model paths collected during indexing for gameplay prefabs. The first directory wins,
/// but the base game's model is also selectable when an HD pack overrides it.</summary>
internal sealed class GameplayModels
{
	readonly Dictionary<string, (string Preferred, string Original)> _paths = new( System.StringComparer.OrdinalIgnoreCase );

	public void Add( string name, string path, bool original )
	{
		var pair = _paths.GetValueOrDefault( name );
		_paths[name] = (pair.Preferred ?? path, original ? path : pair.Original);
	}

	public string Find( string name, bool original = false )
	{
		var pair = _paths.GetValueOrDefault( name );
		return original ? pair.Original ?? pair.Preferred : pair.Preferred;
	}

	public readonly record struct Variant( string Path, string Edition )
	{
		public bool Original => Edition == "SD";
		public string Name( string name ) => Original ? $"sd/{name}" : name;
		public string Title( string title ) => Edition is null ? title : $"{title} ({Edition})";
	}

	public IEnumerable<Variant> Variants( string name )
	{
		if ( !_paths.TryGetValue( name, out var pair ) ) yield break;
		var both = pair.Original is not null && pair.Original != pair.Preferred;
		yield return new( pair.Preferred, both ? "HD" : null );
		if ( both ) yield return new( pair.Original, "SD" );
	}
}
