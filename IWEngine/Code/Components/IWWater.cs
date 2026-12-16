namespace IWEngine;

/// <summary>Keeps the waves of whatever water a scene has moving. Water in a level that is not open stands still.</summary>
public sealed class IWWater : GameObjectSystem<IWWater>
{
	readonly Dictionary<Model, Waves[]> _known = [];
	readonly HashSet<Waves> _here = [];
	float _looked = float.NegativeInfinity;

	public IWWater( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 1000, Tick, "IWWater" );
	}

	void Tick()
	{
		if ( Application.IsDedicatedServer || !Waves.Any ) return;

		// water does not come and go often: a level's, or that of something just put down
		if ( MathF.Abs( RealTime.Now - _looked ) > 1 )
		{
			_looked = RealTime.Now;
			_here.Clear();
			foreach ( var renderer in Scene.GetAllComponents<ModelRenderer>() )
			{
				if ( renderer.Model is not { } model ) continue;
				if ( !_known.TryGetValue( model, out var waves ) )
					_known[model] = waves = model.Materials.Select( m => Waves.Of( m?.Name ) ).Where( w => w is not null ).Distinct().ToArray();
				foreach ( var each in waves ) _here.Add( each );
			}
		}
		foreach ( var waves in _here ) waves.Advance( Time.Now );
	}
}
