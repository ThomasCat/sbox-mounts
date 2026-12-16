using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace IWEngine;

/// <summary>Makes the prefab for one of the game's soldiers: a body, a brain, and the gun he carries.</summary>
sealed class SoldierLoader( string soldier ) : ResourceLoader<IWGameMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		if ( Host.GetSoldier( soldier ) is not { Characters.Count: > 0 } data ) return null;
		var title = Host.SoldierTitle( data );
		var looks = Host.ResourcePath( IWGameMount.CharacterPath( data.Characters[0] ), ".vmdl" );
		var model = Model.Load( looks );
		float height = data.Dog ? 40 : 72, radius = 15;

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", looks );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title );
			root.Tags.Add( "npc" );
			root.NetworkMode = NetworkMode.Object;

			var visuals = new GameObject( root, true, "model" );
			var renderer = visuals.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.CreateAttachments = true;
			var hitboxes = visuals.AddComponent<ModelHitboxes>();
			hitboxes.Renderer = renderer;
			hitboxes.Target = root;

			var hull = new GameObject( root, true, "collider" );
			hull.Tags.Add( "playercontroller" );
			var collider = hull.AddComponent<BoxCollider>();
			collider.Center = Vector3.Up * (height / 2);
			collider.Scale = new Vector3( radius * 2, radius * 2, height );

			var physics = root.AddComponent<Rigidbody>();
			physics.EnableImpactDamage = false;
			physics.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			agent.Acceleration = data.Dog ? 1600 : 1000;
			agent.Separation = 0.5f;
			var navigation = root.AddComponent<NavigationLayer>();
			navigation.MovementMode = NavigationLayer.MovementModes.Kinematic;
			navigation.RunSpeed = 190;
			// the engine's own senses are not used, but its NPCs are made with them
			var senses = root.AddComponent<SensesLayer>();
			senses.SightRange = 8192;
			senses.HearingRange = 512;
			root.AddComponent<SpeechLayer>();
			var animation = root.AddComponent<AnimationLayer>();
			animation.EnableFootstepSounds = false;
			animation.TurnsBody = false;

			var body = root.AddComponent<IWNpcBody>();
			body.GameIdent = Host.Ident;
			body.Renderer = renderer;

			var npc = root.AddComponent<IWNpc>();
			npc.GameIdent = Host.Ident;
			npc.Soldier = soldier;
			npc.Body = body;
			npc.DisplayName = title;
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.Health = HealthOf( data );
			npc.EyeHeight = data.Dog ? 30 : 60;
			npc.Faction = data.Friendly ? Factions.Ally : Factions.Enemy;
			if ( !data.Dog && Host.SoldierWeapon( data ) is { } weapon && GameObject.GetPrefab( Host.ResourcePath( IWGameMount.PickupPath( weapon ), "" ) ) is { } gun )
				npc.ArmWith( gun );
		}
		return _prefab = builder.Create();
	}

	/// <summary>
	/// The health the campaign gives him is for the campaign's weapons, which do twice or more what the multiplayer game's of
	/// the same name do, and it is those that are there to be picked up. So he has half, and takes about as many hits as he
	/// should. Those the story needs alive have less than others in the game, which keeps them from dying some other way. A
	/// dog has the three quarters the game leaves it on its normal setting.
	/// </summary>
	static float HealthOf( SoldierData data ) => data.Dog ? data.Health * 0.75f / 2 : MathF.Max( data.Health, 150 ) / 2;

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
