using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace IW4;

/// <summary>Makes the prefab for one of the game's soldiers: a body, a brain, and the gun he carries.</summary>
sealed class SoldierLoader( string soldier ) : ResourceLoader<Mw2Mount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		if ( Host.GetSoldier( soldier ) is not { Characters.Count: > 0 } data ) return null;
		var title = Host.SoldierTitle( data );
		var looks = Host.ResourcePath( Mw2Mount.CharacterPath( data.Characters[0] ), ".vmdl" );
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

			var body = root.AddComponent<Mw2NpcBody>();
			body.Renderer = renderer;

			var npc = root.AddComponent<Mw2Npc>();
			npc.Soldier = soldier;
			npc.Body = body;
			npc.DisplayName = title;
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.Health = HealthOf( data );
			npc.EyeHeight = data.Dog ? 30 : 60;
			npc.Faction = data.Friendly ? Factions.Ally : Factions.Enemy;
			if ( !data.Dog )
			{
				// the game deals him one of several as he appears
				var guns = Host.SoldierWeapons( data ).Select( w => GameObject.GetPrefab( Host.ResourcePath( Mw2Mount.PickupPath( w ), "" ) ) ).Where( g => g.IsValid() ).ToList();
				if ( guns.Count > 0 ) npc.ArmWith( guns[0] );
				if ( guns.Count > 1 ) npc.WeaponChoices = guns;
			}
		}
		return _prefab = builder.Create();
	}

	/// <summary>
	/// The health the campaign gives him is for the campaign's weapons. Those he is up against are multiplayer's, which do
	/// less than half of it: an AK-47's bullet is 40 where the campaign has 100, and most are near that. So he has his share,
	/// and takes as many hits as he should. Those the story needs alive have less than others in the game, which keeps them
	/// from dying some other way. A dog has the three quarters the game leaves it on its normal setting.
	/// </summary>
	static float HealthOf( SoldierData data )
	{
		const float stronger = 2.5f;
		return data.Dog ? MathF.Max( data.Health * 0.75f / stronger, 1 ) : MathF.Max( data.Health, 150 ) / stronger;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
