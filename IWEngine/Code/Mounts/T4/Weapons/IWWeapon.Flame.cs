using IWEngine.Formats;
using IWEngine.T4;

namespace IWEngine;

/// <summary>
/// Flamethrowers, which World at War has: a stream for as long as the trigger is held, from a tank that never runs dry, until
/// it is too hot and has to cool. The host sends burning pieces along with what is seen, and what they pass through burns.
/// </summary>
public sealed partial class IWWeapon
{
	/// <summary>How long what has been burnt goes on burning, how often that hurts and how much.</summary>
	const float AfterburnTime = 5, AfterburnOften = 1, AfterburnDamage = 5;
	const string FlameBone = "tag_flash";

	/// <summary>Whether the stream is on.</summary>
	[Sync] public bool Flaming { get; set; }

	internal bool IsFlamethrower => Info?.Data.FlameTable is not null;
	FlameData _flame;
	FlameData Flame => _flame ??= ContentMount?.GetFlame( Info?.Data.FlameTable );

	float _heat;
	bool _overheated;
	TimeSince _flamed = 10;
	TimeUntil _nextBurn = 0;
	IWFx.Instance _stream;
	GameObject _nozzle;
	SoundHandle _roar;

	/// <summary>The trigger is held: the stream goes on from one shot to the next.</summary>
	void Burn( WeaponInfo info )
	{
		if ( _overheated ) return;
		_flamed = 0;
		TimeSinceShoot = 0;
		if ( Flaming ) return;
		Flaming = true;
		if ( ViewModel.IsValid() && ViewModel.GetComponent<IWWeaponView>() is { } view ) view.Play( "fire" );
	}

	void UpdateFlame()
	{
		if ( !IsFlamethrower )
		{
			if ( _nozzle.IsValid() ) EndFlame();
			return;
		}
		if ( !IsProxy ) WorkFlame( Info.Data );
		if ( Networking.IsHost && Flaming && IsHeld && _nextBurn ) ThrowFlame( Info.Data );
		if ( !Application.IsDedicatedServer ) ShowFlame();
	}

	void WorkFlame( WeaponData data )
	{
		// let go of, put away, or too hot
		if ( Flaming && (!IsHeld || !IsActive || _overheated || _flamed > PrimaryDelay + 0.05f) ) Flaming = false;
		_heat = Math.Clamp( _heat + (Flaming ? data.HeatRate : -data.CoolRate) * Time.Delta, 0, 100 );
		if ( !_overheated && _heat >= 100 )
		{
			_overheated = true;
			Flaming = false;
			PlayAlias( Flame?.CooldownSound );
		}
		else if ( _overheated && _heat <= data.CoolEnough ) _overheated = false;
	}

	void ShowFlame()
	{
		bool on = Flaming && IsHeld && Flame is not null;
		if ( !on )
		{
			if ( _nozzle.IsValid() ) EndFlame();
			return;
		}
		bool begins = !_nozzle.IsValid();
		if ( begins )
		{
			_nozzle = new GameObject( true, "flame" );
			_nozzle.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		}

		// out of the gun as whoever is looking sees it, toward where its holder aims
		var aim = AimRay;
		var from = aim.Position + aim.Forward * 30;
		if ( !Outside && ViewModel.IsValid() && ViewModel.GetComponent<SkinnedModelRenderer>()?.GetBoneObject( FlameBone ) is { } bone ) from = bone.WorldPosition;
		else if ( Outside && TryGetMuzzle( out var muzzle ) ) from = muzzle.Position;
		_nozzle.WorldPosition = from;
		_nozzle.WorldRotation = Rotation.LookAt( aim.Position + aim.Forward * 600 - from );

		if ( begins )
		{
			_stream = IWFx.Play( Scene, ContentMount, Flame.Effect, _nozzle.WorldTransform, _nozzle );
			ContentMount.PlaySound( Flame.IgniteSound, from );
		}
		if ( _roar is not { IsPlaying: true } ) _roar = ContentMount.PlaySound( Flame.LoopSound, from );
		if ( _roar is not null ) _roar.Position = from;
	}

	void EndFlame()
	{
		_stream?.Stop();
		_stream = null;
		_roar?.Stop( 0.15f );
		_roar = null;
		if ( _nozzle.IsValid() )
		{
			if ( IsValid && ContentMount is { } mount && Info?.Data.Sounds.GetValueOrDefault( "flame_stop" ) is { } stop ) mount.PlaySound( stop, _nozzle.WorldPosition );
			_nozzle.Destroy();
		}
		_nozzle = null;
	}

	/// <summary>Sends a burning piece out, every time the weapon would fire.</summary>
	void ThrowFlame( WeaponData data )
	{
		_nextBurn = MathF.Max( data.FireTime, 0.05f );
		if ( Flame is not { } flame || Holder?.GameObject is not { } holder ) return;
		var aim = AimRay;
		_ = FlyFlame( Scene, flame, data, holder, GameObject, aim.Position, aim.Forward * flame.Speed );
	}

	static async Task FlyFlame( Scene scene, FlameData flame, WeaponData data, GameObject holder, GameObject weapon, Vector3 at, Vector3 velocity )
	{
		const float step = 0.05f;
		var burnt = new HashSet<GameObject>();
		for ( float age = 0; age < flame.Life * 0.8f && scene.IsValid(); age += step )
		{
			velocity += Vector3.Down * flame.Gravity * step;
			velocity *= 1 - 0.3f * step;
			var next = at + velocity * step;
			var tr = scene.Trace.Ray( at, next ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", IWGrenade.ThrownTag ).Run();
			at = tr.Hit ? tr.EndPosition + tr.Normal : next;
			float size = MathX.Lerp( flame.StartSize, flame.EndSize, age / flame.Life ) / 2;
			foreach ( var go in scene.FindInPhysics( new Sphere( at, size ) ).ToList() )
			{
				if ( !go.IsValid() || go.GetComponentInParent<IDamageable>() is not Component part || !part.IsValid() || part is IWPlayerClip ) continue;
				var victim = part.GameObject;
				if ( victim == holder || victim.Root == holder.Root || victim.Root == weapon?.Root || !burnt.Add( victim ) ) continue;
				Scorch( victim, holder, weapon, at, data.Damage );
				SetAlight( victim, holder, weapon );
			}
			if ( tr.Hit ) return;
			await GameTask.Delay( (int)(step * 1000) );
		}
	}

	static void Scorch( GameObject victim, GameObject holder, GameObject weapon, Vector3 at, float damage )
	{
		var info = new DamageInfo { Damage = damage, Attacker = holder, Weapon = weapon, Origin = at, Position = IWGrenade.BoundsOf( victim ).ClosestPoint( at ) };
		info.Tags.Add( "burn" );
		foreach ( var part in victim.Components.GetAll<IDamageable>( FindMode.EnabledInSelf ).ToList() ) part.OnDamage( info );
	}

	// who is burning, and until when
	static readonly Dictionary<GameObject, float> Burning = [];

	/// <summary>Sets someone alight, or keeps them so.</summary>
	static void SetAlight( GameObject victim, GameObject holder, GameObject weapon )
	{
		bool already = Burning.TryGetValue( victim, out var until ) && until > Time.Now;
		Burning[victim] = Time.Now + AfterburnTime;
		if ( !already ) _ = GoOn();

		async Task GoOn()
		{
			while ( true )
			{
				await GameTask.Delay( (int)(AfterburnOften * 1000) );
				if ( !victim.IsValid() || !Burning.TryGetValue( victim, out var end ) || Time.Now > end ) break;
				Scorch( victim, holder, weapon, IWGrenade.BoundsOf( victim ).Center, AfterburnDamage );
			}
			Burning.Remove( victim );
		}
	}
}
