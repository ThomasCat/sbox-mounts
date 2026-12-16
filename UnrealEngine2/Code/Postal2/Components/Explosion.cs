using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public class Explosion : Component
{
	[Property] public RadiusDamage DelayedDamage { get; set; }
	internal const string Noise = "postal2.explosion";
	[Property] public float HearingRange { get; set; }
	[Property] public float NotifyDelay { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public GameObject[] Layers { get; set; }
	[Property] public GameObject[] GroundLayers { get; set; }
	[Property] public GameObject[] PawnLayers { get; set; }
	[Property] public string AirSoundPath { get; set; }
	[Property] public string GroundSoundPath { get; set; }
	public enum Impact : byte { Air, Ground, Pawn }
	[Sync( SyncFlags.FromHost )] Impact Hit { get; set; }
	[Sync( SyncFlags.FromHost )] internal SoundEvent ImpactSound { get; set; }
	TimeUntil? damageTime;
	TimeUntil? notifyTime;

	internal void Ignite( GameObject attacker, bool hitPawn, bool ground )
	{
		Hit = hitPawn ? Impact.Pawn : ground ? Impact.Ground : Impact.Air;
		var blast = GetComponent<RadiusDamage>();
		blast.Attacker = attacker;
		if ( DelayedDamage.IsValid() )
		{
			DelayedDamage.Attacker = attacker;
			blast.Apply();
		}
		damageTime = Delay;
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( ImpactSound is not null ) Sound.Play( ImpactSound, WorldPosition );
		foreach ( var layer in Layers ) layer.Clone( WorldPosition );
		if ( Hit != Impact.Air )
			foreach ( var layer in Hit == Impact.Ground ? GroundLayers : PawnLayers ) layer.Clone( WorldPosition );
		var path = Hit == Impact.Air ? AirSoundPath : GroundSoundPath ?? AirSoundPath;
		var sample = path is null ? null : SoundFile.Load( path );
		if ( sample is null ) return;
		var sound = Sound.PlayFile( sample );
		if ( sound.IsValid() ) sound.Position = WorldPosition;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var blast = DelayedDamage ?? GetComponent<RadiusDamage>();
		if ( damageTime is { } time && time <= 0 )
		{
			damageTime = null;
			Apply( blast );
			notifyTime = NotifyDelay;
		}
		if ( notifyTime is not { } notify || notify > 0 ) return;
		notifyTime = null;
		if ( HearingRange > 0 ) Scene.GetSystem<NpcSystem>().EmitStimulus( Noise, WorldPosition, blast.Attacker, HearingRange );
		GameObject.Destroy();
	}

	protected virtual void Apply( RadiusDamage blast ) => blast.Apply();

	// RadiusDamage and SpitExplosion push moving bodies before OnDamage.
	// A projectile with motion disabled still needs the impulse when it wakes up.
	internal static bool AlreadyPushed( Rigidbody body, in DamageInfo hit ) =>
		body.MotionEnabled && (hit.Tags.Has( "blast" ) || hit.Tags.Has( "explosion" ) || hit.Tags.Has( "vomit" ));
}
