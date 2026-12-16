using Sandbox.Movement;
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

	// ---- low doorways ------------------------------------------------------------------------------

	readonly Dictionary<MoveModeWalk, (float Own, float Low)> _lowered = [];

	/// <summary>
	/// A player walking up a step is lifted the whole height he can climb before he is moved on, and his head is round: under
	/// something low, such as a shutter left half open, it is lifted past the underside and the way on is then blocked, however
	/// slight the step. So he climbs no higher than there is room for over the ground just ahead of him.
	/// </summary>
	protected override void OnFixedUpdate()
	{
		foreach ( var (walk, (own, low)) in _lowered )
			if ( walk.IsValid() && walk.StepUpHeight == low ) walk.StepUpHeight = own;
		_lowered.Clear();

		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !player.IsOnGround || player.Mode is not MoveModeWalk walk || walk.StepUpHeight <= 0 ) continue;
			var going = player.Velocity.WithZ( 0 );
			if ( going.Length < 1 ) continue;
			// the top of him, reaching on to where he is about to be
			var body = player.BodyBox();
			var top = new BBox( body.Mins.WithZ( body.Maxs.z - HeadHeight ), body.Maxs );
			top = top.AddBBox( top.Translate( going * Time.Delta + going.Normal * 2 ) );
			var at = player.WorldPosition;
			var over = Scene.Trace.Box( top, at, at + Vector3.Up * (walk.StepUpHeight + HeadSpare) ).IgnoreGameObjectHierarchy( player.GameObject ).WithCollisionRules( player.Tags ).Run();
			if ( !over.Hit || over.StartedSolid ) continue;
			float low = MathF.Max( over.Distance - HeadSpare, 0 );
			_lowered[walk] = (walk.StepUpHeight, low);
			walk.StepUpHeight = low;
		}
	}

	// he is lifted a little over the height of the step
	const float HeadHeight = 4, HeadSpare = 0.75f;

	protected override void OnDisabled()
	{
		foreach ( var (walk, (own, low)) in _lowered )
			if ( walk.IsValid() && walk.StepUpHeight == low ) walk.StepUpHeight = own;
		_lowered.Clear();
	}
}
