using System;

namespace Source1;

partial class MapLoader
{
	private sealed class SpriteEntityLoader : EntityLoader
	{
		public override void Load( EntityBuilder builder, MapEntity entity ) => builder.BuildSprite( entity );
	}

	private sealed class DustMotesEntityLoader : EntityLoader
	{
		public override void Load( EntityBuilder builder, MapEntity entity ) => builder.BuildDustMotes( entity );
	}

	private sealed partial class EntityBuilder
	{
		public void BuildDustMotes( MapEntity entity )
		{
			var path = entity.Get( "model" );
			if ( path?.StartsWith( '*' ) != true || !int.TryParse( path.AsSpan( 1 ), out var index ) || index <= 0 || index >= bsp.Models.Length ) return;
			var bounds = new BBox( bsp.Models[index].Mins, bsp.Models[index].Maxs );
			var go = new GameObject( World, false, entity.Get( "targetname", "func_dustmotes" ) );
			go.LocalPosition = entity.Vector( "origin" ) + bounds.Center;

			var rate = Math.Clamp( entity.Integer( "SpawnRate" ), 0, 4095 );
			var frozen = entity.Integer( "Frozen" ) != 0;
			var lifetime = Math.Clamp( entity.Number( "LifetimeMax" ), 0, 15 );
			var effect = go.AddComponent<ParticleEffect>();
			effect.MaxParticles = frozen ? rate : (int)MathF.Ceiling( rate * lifetime );
			effect.Lifetime = new ParticleFloat( entity.Number( "LifetimeMin" ), lifetime );
			effect.TimeScale = frozen ? 0 : 1;

			var dust = go.AddComponent<MapDustMotes>();
			dust.Mount = owner.Host.Ident;
			dust.Size = bounds.Size;
			dust.Loop = !frozen;
			dust.Burst = frozen ? rate : 0;
			dust.Rate = frozen ? 0 : rate;
			dust.Speed = entity.Number( "SpeedMax" );
			dust.FallSpeed = entity.Number( "FallSpeed" );
			dust.SizeRange = new( entity.Number( "SizeMin" ), entity.Number( "SizeMax" ) );
			dust.Distance = entity.Number( "DistMax" );
			var tint = entity.Vector( "Color", new Vector3( 255 ) ) / 255f;
			dust.Tint = new Color( tint.x, tint.y, tint.z, entity.Number( "Alpha", 255 ) / 255f );
			foreach ( var id in GetModelBrushes( bsp, index ) )
			{
				var brush = bsp.collisionBrushes[id];
				var planes = new List<Vector4>();
				foreach ( var side in bsp.collisionBrushSides.AsSpan( brush.FirstSide, brush.SideCount ) )
				{
					if ( side.Bevel != 0 ) continue;
					var plane = bsp.Planes[side.Plane];
					planes.Add( new Vector4( plane.Normal, plane.Dist - Vector3.Dot( bounds.Center, plane.Normal ) ) );
				}
				dust.Brushes.Add( planes.ToArray() );
			}
			dust.Enabled = entity.Integer( "StartDisabled" ) == 0;
			RegisterEntityIO( entity, dust );
			go.Enabled = true;
		}

		public void BuildSprite( MapEntity entity )
		{
			var model = entity.Get( "model" );
			if ( string.IsNullOrWhiteSpace( model ) ) return;
			var material = VmtFile.NormalizePath( System.IO.Path.ChangeExtension( model, ".vmt" ), ".vmt" );
			var resource = owner.Host.GetContentPath( material, owner.ContentRoot );
			if ( resource is null ) return;
			var name = entity.Get( "targetname" );
			var go = new GameObject( World, false, string.IsNullOrEmpty( name ) ? "env_sprite" : name );
			go.LocalPosition = entity.Vector( "origin" );
			var sprite = go.AddComponent<MapSprite>();
			sprite.Mount = owner.Host.Ident;
			sprite.MaterialPath = resource[($"mount://{owner.Host.Ident}/").Length..];
			sprite.ContentRoot = owner.ContentRoot;
			sprite.Scale = entity.Number( "scale", 1 );
			sprite.RenderMode = entity.Integer( "rendermode" );
			sprite.GlowProxySize = entity.Number( "GlowProxySize", 2 );
			sprite.NoDissipation = entity.Integer( "renderfx" ) == 14;
			var tint = entity.Vector( "rendercolor", new Vector3( 255 ) ) / 255f;
			sprite.Tint = new Color( tint.x, tint.y, tint.z, entity.Number( "renderamt", 255 ) / 255f );
			sprite.StartOn = string.IsNullOrEmpty( name ) || (entity.Integer( "spawnflags" ) & 1) != 0;
			RegisterEntityIO( entity, sprite );
			go.Enabled = true;
		}
	}
}
