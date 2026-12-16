using GoldSrc.HalfLife;

namespace GoldSrc;

public partial class HalfLifeMount
{
	private (TypeDescription Type, WeaponPickupAttribute Pickup)[] _weapons;

	internal override HashSet<string> GetWeaponViewModels()
	{
		_weapons = Game.TypeLibrary.GetTypes<StudioWeapon>()
			.Select( type => (Type: type, Pickup: type.GetAttribute<WeaponPickupAttribute>()) )
			.Where( entry => entry.Pickup?.Mount == Ident ).ToArray();
		return _weapons.SelectMany( entry => entry.Pickup.ViewModelPaths ).ToHashSet( System.StringComparer.OrdinalIgnoreCase );
	}

	private void MountWeapons( MountContext context, GameplayModels models )
	{
		foreach ( var ammo in _weapons.Select( weapon => weapon.Pickup ).Where( pickup => pickup.Ammo is not null ).GroupBy( pickup => pickup.Ammo ) )
			context.Add( ResourceType.GameResource, $"ammo/{ammo.Key}.ammo", new AmmoLoader( ammo.Key, ammo.Max( pickup => pickup.Limit ) ) );

		foreach ( var (type, pickup) in _weapons )
		{
			if ( models.Find( pickup.WorldPickupPath ) is null ) continue;
			var className = Path.GetFileNameWithoutExtension( pickup.PrefabPath );
			var icon = new WeaponIconLoader( className, pickup.HudIcon );
			context.Add( ResourceType.Texture, $"icons/{className}", icon );
			foreach ( var variant in models.Variants( pickup.WorldPickupPath ) )
			{
				var name = variant.Name( className );
				var preview = pickup.PreviewModel is null ? variant.Path : models.Find( pickup.ModelPath( pickup.PreviewModel ), variant.Original ) ?? variant.Path;
				if ( pickup.PreviewPitch != 0 )
				{
					var upright = $"previews/{name}";
					context.Add( ResourceType.Model, upright, new ModelLoader( preview, previewRotation: Rotation.FromPitch( pickup.PreviewPitch ) ) );
					preview = upright;
				}
				var loader = new WeaponPickupLoader( type, variant, preview, icon.Path );
				loader.Tags.Add( "weapon" );
				context.Add( ResourceType.PrefabFile, $"entities/items/{name}.prefab", loader );
			}
		}
		_weapons = null;
	}
}
