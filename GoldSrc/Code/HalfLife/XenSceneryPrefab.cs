using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

internal sealed class XenSceneryPrefab( string title, string modelPath, Vector3 size, float bottom, bool attacks ) : ResourceLoader<GameMount>
{
	PrefabFile _prefab;

	internal static void Register( MountContext context, GameplayModels models )
	{
		(string Name, string Title, string Model, float Width, float Height, float Bottom)[] plants =
		[
			("xen_tree", "Xen Tree", "tree", 60, 188, 0),
			("xen_hair", "Xen Hair", "hair", 0, 0, 0),
			("xen_spore_small", "Small Xen Spore", "fungus(small)", 32, 64, 0),
			("xen_spore_medium", "Medium Xen Spore", "fungus", 80, 120, 0),
			("xen_spore_large", "Large Xen Spore", "fungus(large)", 96, 130, 110),
		];
		foreach ( var (name, label, model, width, height, floor) in plants )
		{
			if ( models.Find( $"models/{model}.mdl" ) is { } path )
				context.Add( ResourceType.PrefabFile, $"entities/scenery/{name}.prefab",
					new XenSceneryPrefab( label, path, new Vector3( width, width, height ), floor, name == "xen_tree" ) );
		}
	}

	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{modelPath}.vmdl";
		if ( Model.Load( path ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( false, title ) { NetworkMode = NetworkMode.Object };
			var visual = new GameObject( root, true, "Model" );
			var renderer = visual.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			if ( model.AnimationCount > 0 ) renderer.Sequence.Name = model.GetAnimationName( 0 );
			root.AddComponent<XenScenery>().Renderer = renderer;
			if ( attacks && Host.GetByPath( path ) is ModelLoader loader )
				XenTree.Configure( root, renderer, loader );
			if ( size.z > 0 ) AddBox( Vector3.Up * (bottom + size.z * 0.5f), size );
			if ( bottom > 0 )
			{
				// The large spore has five separate GoldSrc leg hulls with walkable gaps.
				foreach ( var offset in new Vector2[] { new( 90, 25 ), new( 25, -75 ), new( -15, 100 ), new( -90, 35 ), new( -90, -60 ) } )
					AddBox( new Vector3( offset.x, offset.y, 60 ), new Vector3( 24, 24, 120 ) );
			}
			root.Enabled = true;

			void AddBox( Vector3 center, Vector3 scale )
			{
				var box = root.AddComponent<BoxCollider>();
				box.Static = true;
				box.Center = center;
				box.Scale = scale;
			}
		}
		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
