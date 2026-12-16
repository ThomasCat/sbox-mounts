using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal class ExplosionPrefab( float delay, float amount, float radius, float impulse, string[] layers, string[] groundLayers, string[] pawnLayers, string airSound, string groundSound ) : ResourceLoader<GameMount>
{
	public float HearingRange { get; init; }
	public float NotifyDelay { get; init; }
	public bool Spit { get; init; }
	public bool ExplosiveDamage { get; init; }
	public bool Burns { get; init; }
	public string FlashFill { get; init; }
	public string FlashOverlay { get; init; }
	public string FlashRing { get; init; }

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Explosion" ) { NetworkMode = NetworkMode.Object };
			var damage = root.AddComponent<RadiusDamage>();
			damage.DamageOnEnabled = false;
			damage.DamageAmount = amount;
			damage.Radius = radius;
			damage.PhysicsForceScale = Spit ? 0 : Units.BlastForceScale( amount, impulse );
			damage.DamageTags.Add( Spit ? "vomit" : "blast" );
			if ( ExplosiveDamage ) damage.DamageTags.Add( "explosion" );
			if ( Burns ) damage.DamageTags.Add( "burn" );
			Explosion explosion;
			if ( FlashOverlay is not null )
			{
				var flash = root.AddComponent<FlashbangExplosion>();
				flash.Fill = Texture.Load( $"mount://{Host.Ident}/textures/{FlashFill}.vtex" );
				flash.Overlay = Texture.Load( $"mount://{Host.Ident}/textures/{FlashOverlay}.vtex" );
				flash.RingPath = $"mount://{Host.Ident}/sounds/{FlashRing}.vsnd";
				explosion = flash;
			}
			else if ( Spit )
			{
				var spit = root.AddComponent<SpitExplosion>();
				spit.Impulse = impulse;
				explosion = spit;
			}
			else explosion = root.AddComponent<Explosion>();
			Configure( root );
			explosion.Delay = delay;
			explosion.HearingRange = HearingRange;
			explosion.NotifyDelay = NotifyDelay;
			explosion.Layers = LoadLayers( layers );
			explosion.GroundLayers = LoadLayers( groundLayers );
			explosion.PawnLayers = LoadLayers( pawnLayers );
			if ( airSound is not null ) explosion.AirSoundPath = $"mount://{Host.Ident}/sounds/{airSound}.vsnd";
			if ( groundSound is not null ) explosion.GroundSoundPath = $"mount://{Host.Ident}/sounds/{groundSound}.vsnd";
		}
		return builder.Create();

		GameObject[] LoadLayers( string[] paths ) => paths.Select( path => GameObject.GetPrefab( $"mount://{Host.Ident}/{path}" ) ).ToArray();
	}

	protected virtual void Configure( GameObject root ) { }
}
