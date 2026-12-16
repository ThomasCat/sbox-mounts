namespace NS2;

public sealed partial class MarineWeapon
{
	bool primary;
	System.Action<string> animationTag;
	TimeUntil bashing;
	SparkAnimationGraph.Playback playback;
	SkinnedModelRenderer view;
	TimeSince deployed;

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		view = ViewModel?.GetComponent<MarineWeaponModel>()?.Renderer;
		if ( !view.IsValid() ) return;

		var mount = Sandbox.Mounting.Directory.Get( "ns2" );
		var model = (ModelLoader)mount.GetByPath( view.Model.ResourcePath );
		playback = Throwable ? new( model.ReadGraph( WeaponPrefab.GrenadeGraph ), model ) : model.CreatePlayback();
		playback.Set( "catalyst_speed", 1 );
		playback.Set( "reload_mult", Kind == WeaponKind.Hmg ? model.SequenceDuration( model.SequenceIndex( "reload" ) ) / ReloadTime : 1 );
		playback.Set( "attack_mult", 1 );
		playback.Set( "idleName", Kind == WeaponKind.Welder ? "idle1" : "idle" );
		playback.Set( "needWelder", 1 );
		playback.Set( "welder", 1 );
		if ( Kind == WeaponKind.Axe ) animationTag = OnAxeTag;
		BindDisplay();
		deployed = 0;
		UpdateGraph();
	}

	void UpdateGraph()
	{
		if ( !view.IsValid() || Owner is not { } player ) return;
		var speed = player.Velocity.WithZ( 0 ).Length;
		var parameters = view.Animation.Parameters;
		parameters.TrySet( "move_speed", (speed / System.MathF.Max( 1, player.RunSpeed )).Clamp( 0, 1 ) );
		parameters.TrySet( "empty", Clip1 == 0 ? 1f : 0f );
		if ( Kind == WeaponKind.Welder ) parameters.TrySet( "welder", 1f );
		// Match the controller's speed selection. A rotated walk vector can round above WalkSpeed.
		bool running = Input.Down( player.AltMoveButton ) != player.RunByDefault;
		bool sprint = running && !player.IsDucking && speed > player.WalkSpeed && !primary && !IsReloading;
		playback.Set( "move", player.IsAirborne ? "jump" : sprint ? "sprint" : speed > 5 ? "run" : "idle" );
		playback.Set( "activity", IsReloading ? "reload" : bashing > 0 ? "secondary" :
			pinPulled.HasValue || primary ? "primary" : "none" );
		if ( UsesClips ) playback.Set( "empty", Clip1 == 0 ? 1 : 0 );
		if ( Kind == WeaponKind.GrenadeLauncher )
		{
			playback.Set( "loaded_shells", Clip1 );
			playback.Set( "reserve_ammo_empty", Ammo1 == 0 ? 1 : 0 );
		}
		if ( Throwable ) playback.Set( "grenadesLeft", Ammo1 );
		playback.Update( deployed, parameters, animationTag );

		// Every accepted press reaches Spark at least once. The graph owns the clip's exit and blend.
		primary = primary && PrimaryAutomatic && !IsReloading && HasPrimaryAmmo()
			&& (WantsPrimaryAttack() || (loop is not null && NextPrimaryFire > 0));
		UpdateDisplay();
	}
}
