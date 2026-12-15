using Sandbox.Physics;

namespace IWEngine;

/// <summary>
/// What the game's models stop. A player there moves against brushes and terrain alone: a model, whether scenery, placed
/// by a script or left loose, only stops shots and physics, and levels have brushes of their own round what players are
/// not to walk through. Colliding with the models as well catches players on every brick and bottle.
/// </summary>
[Alias( "IW3.Cod4MapCollision", "Cod4MapCollision" )]
public sealed class IWMapCollision : Component
{
	/// <summary>On whatever stops shots and physics but nothing that walks.</summary>
	internal const string ModelTag = "cod4model";

	/// <summary>Sees to it that a scene has these rules, for what is left about in a level that is not the game's.</summary>
	internal static void Ensure( Scene scene )
	{
		if ( scene.GetAllComponents<IWMapCollision>().Any() ) return;
		var go = scene.CreateObject( true );
		go.Name = "Call of Duty collision rules";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.AddComponent<IWMapCollision>();
	}

	protected override void OnEnabled()
	{
		if ( Scene.PhysicsWorld is not { } world ) return;
		// each scene begins with the project's rules, which other scenes share
		var rules = new CollisionRules();
		if ( world.CollisionRules is { } existing )
		{
			// a trace has room to leave out only eight tags, taken in this order, and Sandbox's own rules fill them all for a
			// player. Ours goes first or it is dropped; what gives way is a tag that nothing solid has
			rules.Defaults = new() { [ModelTag] = CollisionRules.Result.Unset };
			foreach ( var (tag, result) in existing.Defaults.OrderBy( d => d.Key == "sound" ) ) rules.Defaults.TryAdd( tag, result );
			rules.Pairs = new( existing.Pairs );
		}
		foreach ( var walker in (string[])["player", "playercontroller", "npc"] ) rules.Pairs[(ModelTag, walker)] = CollisionRules.Result.Ignore;
		// traces read a copy made ready for them, which saving the rules brings up to date and setting the pairs does not
		rules.Serialize();
		world.CollisionRules = rules;
	}
}
