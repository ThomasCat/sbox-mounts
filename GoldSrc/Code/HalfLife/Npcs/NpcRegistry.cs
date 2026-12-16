namespace GoldSrc.HalfLife;

internal sealed class NpcRegistry : INpcRegistry
{
	readonly (TypeDescription Component, NpcDefinitionAttribute Definition)[] _entries;
	readonly Dictionary<string, NpcDefinitionAttribute> _models;

	internal NpcRegistry()
	{
		_entries = Game.TypeLibrary.GetTypes<Component>()
			.Select( type => (Component: type, Definition: type.GetAttribute<NpcDefinitionAttribute>()) )
			.Where( entry => entry.Definition is not null )
			.ToArray();
		_models = new( System.StringComparer.OrdinalIgnoreCase );
		// Corpses and deployment helpers share models with live NPCs. Use the live NPC's hitbox materials.
		foreach ( var entry in _entries.OrderByDescending( x => x.Component.TargetType.IsAssignableTo( typeof( Npc ) ) ) )
			_models.TryAdd( $"models/{entry.Definition.Model}.mdl", entry.Definition );
	}

	public System.Func<int, char> HitgroupMaterial( string relativePath )
	{
		return _models.TryGetValue( relativePath, out var definition ) ? definition.HitgroupMaterial : null;
	}

	public void Mount( MountContext context, GameplayModels models )
	{
		foreach ( var (component, definition) in _entries )
		foreach ( var variant in models.Variants( $"models/{definition.Model}.mdl" ) )
		{
			var projectile = models.Find( $"models/{definition.ProjectileModel}.mdl", variant.Original );
			var loader = new NpcPrefabLoader( component, definition, variant.Path, projectile, variant.Edition );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{variant.Name( definition.ClassName )}.prefab", loader );

			if ( variant.Original ) continue;
			foreach ( var alias in definition.Aliases )
				context.Add( ResourceType.PrefabFile, $"entities/npcs/{alias}.prefab", new NpcPrefabLoader( component, definition, variant.Path, projectile ) );
		}
	}
}
