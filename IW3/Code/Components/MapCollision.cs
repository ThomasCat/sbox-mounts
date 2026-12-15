using Sandbox.Physics;

namespace IW3;

/// <summary>
/// What the game's models stop. A player there moves against brushes and terrain alone: a model, whether scenery, placed
/// by a script or left loose, only stops shots and physics, and levels have brushes of their own round what players are
/// not to walk through. Colliding with the models as well catches players on every brick and bottle.
/// </summary>
public sealed class Cod4MapCollision : Component
{
	/// <summary>On whatever stops shots and physics but nothing that walks.</summary>
	internal const string ModelTag = "cod4model";

	protected override void OnEnabled()
	{
		if ( Scene.PhysicsWorld is not { } world ) return;
		// each scene begins with the project's rules, which other scenes share
		var rules = new CollisionRules();
		if ( world.CollisionRules is { } existing )
		{
			rules.Defaults = new( existing.Defaults );
			rules.Pairs = new( existing.Pairs );
		}
		foreach ( var walker in (string[])["player", "playercontroller", "npc"] ) rules.Pairs[(ModelTag, walker)] = CollisionRules.Result.Ignore;
		// traces read a copy made ready for them, which saving the rules brings up to date and setting the pairs does not
		rules.Serialize();
		world.CollisionRules = rules;
	}
}
