using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>
/// The monkey bomb once it is thrown (_zombiemode_cymbal_monkey): as soon as it lies still it plays its cymbals and its
/// song, and every one of the dead for a long way round comes to it until it goes off. Every machine has its own.
/// </summary>
[Title( "World at War Monkey Bomb" ), Category( "Call of Duty" ), Hide]
public sealed class WawMonkey : Component
{
	internal const string Weapon = "zombie_cymbal_monkey";
	const string Shape = "weapon_zombie_monkey_bomb", Dance = "o_monkey_bomb";
	/// <summary>How far off the dead hear it, and how long it plays before it has its last word.</summary>
	const float Attracts = 1536, Plays = 6.4f;

	static readonly List<WawMonkey> All = [];

	Vector3 _was;
	TimeSince _moved = 0, _began = 0;
	bool _plays, _spoke;
	Rig _rig;
	RigPose _pose;
	SkinnedModelRenderer _shown;
	SoundHandle _song;

	/// <summary>The nearest of them that can be heard from a place, or null.</summary>
	internal static WawMonkey Near( Scene scene, Vector3 at ) =>
		All.Count == 0 ? null : All.Where( m => m.IsValid() && m.Scene == scene && m.WorldPosition.Distance( at ) < Attracts ).MinBy( m => m.WorldPosition.Distance( at ) );

	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );

	protected override void OnUpdate()
	{
		if ( !_was.AlmostEqual( WorldPosition, 0.1f ) ) (_was, _moved) = (WorldPosition, 0);
		if ( !_plays )
		{
			if ( _moved < 0.1f ) return;
			Begin();
		}
		if ( _began > Plays && !_spoke )
		{
			_spoke = true;
			Sing( "monkey_explo_vox" );
		}
		if ( _pose is null || !_shown.IsValid() || _shown.SceneModel is not { } model || !model.IsValid() || _rig.Clip( Dance ) is not { } clip ) return;
		_pose.Clear();
		_pose.Blend( clip, _spoke ? 0 : _began % clip.Length, 1 );
		_pose.Settle();
		_pose.Finish();
		for ( int i = 0; i < Math.Min( _pose.Model.Length, _shown.Model.BoneCount ); i++ ) model.SetBoneOverride( i, _pose.Model[i] );
	}

	void Begin()
	{
		_plays = true;
		_began = 0;
		// its fuse only counts from here
		if ( Networking.IsHost ) GetComponent<IWGrenade>()?.Rewind();
		if ( Application.IsDedicatedServer || IWGameMount.Of( WawMount.Name ) is not { } mount ) return;
		Sing( "monkey_song" );
		IWFx.Play( Scene, mount, "maps/zombie/fx_zombie_monkey_light", WorldTransform.WithScale( 1 ), GameObject );
		if ( GetComponent<ModelRenderer>() is not { } still || mount.RigOf( Shape ) is not { } rig ) return;
		_rig = rig;
		_pose = new RigPose( rig );
		_shown = AddComponent<SkinnedModelRenderer>();
		_shown.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		_shown.UseAnimGraph = false;
		_shown.Model = still.Model;
		still.Enabled = false;
	}

	void Sing( string alias )
	{
		_song?.Stop( 0.05f );
		_song = IWGameMount.Of( WawMount.Name )?.PlaySound( alias, WorldPosition );
		if ( _song is not null ) _song.Position = WorldPosition + Vector3.Up * 8;
	}

	protected override void OnDestroy() => _song?.Stop( 0.05f );
}
