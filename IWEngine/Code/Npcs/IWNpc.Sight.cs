using Sandbox.Npcs;

namespace IWEngine;

public sealed partial class IWNpc
{
	/// <summary>What he knows of someone he is against.</summary>
	sealed class Contact
	{
		public GameObject Who;
		public bool Player;
		/// <summary>Where they were when last seen or heard.</summary>
		public Vector3 At;
		public bool Visible;
		/// <summary>When they were last seen, last known of at all, came into sight this time, and last hurt him.</summary>
		public float Seen = float.NegativeInfinity, Known = float.NegativeInfinity, Appeared, Hurt = float.NegativeInfinity;
		public float NextLook;
	}

	/// <summary>How long someone is remembered who is neither seen nor heard.</summary>
	const float Memory = 10;
	const float SightRange = 8192;

	readonly Dictionary<GameObject, Contact> _contacts = [];
	Contact _foe;
	float _nextRoll, _nextThreat;

	/// <summary>Who he is fighting.</summary>
	internal GameObject Enemy => _foe?.Who;

	bool EnemyVisible => _foe is { Visible: true };
	float UnseenFor => _foe is null ? float.PositiveInfinity : Time.Now - _foe.Seen;
	float EnemyDistance => _foe is null ? float.PositiveInfinity : WorldPosition.Distance( _foe.At );
	/// <summary>Whether his enemy was seen lately enough to shoot at where he was, in the hope of keeping him there.</summary>
	bool CanSuppress => _foe is { } foe && Time.Now - foe.Seen is > 0 and < Memory;

	static Vector3 EyeOf( GameObject who )
	{
		if ( who.GetComponent<IWNpc>() is { } soldier ) return soldier.Eye;
		if ( who.GetComponent<PlayerController>() is { } player ) return player.EyeTransform.Position;
		return CalculateEyePosition( who );
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		if ( Faction == Factions.Enemy ) { SetRelationship( Factions.Player, Disposition.Hostile ); SetRelationship( Factions.Ally, Disposition.Hostile ); }
		else if ( Faction == Factions.Ally ) { SetRelationship( Factions.Player, Disposition.Friendly ); SetRelationship( Factions.Enemy, Disposition.Hostile ); }
		SetRelationship( Faction, Disposition.Friendly );
	}

	/// <summary>Keeps up with who there is, who of them can be seen, and who is the one to fight.</summary>
	void Look()
	{
		if ( Time.Now >= _nextRoll )
		{
			_nextRoll = Time.Now + 0.5f;
			foreach ( var npc in Scene.GetSystem<NpcSystem>().Npcs ) Meet( npc.GameObject, false );
			if ( !NpcConVars.NoTarget ) foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Meet( player.GameObject, true );
			foreach ( var gone in _contacts.Values.Where( c => !Against( c.Who ) || c.Player && NpcConVars.NoTarget ).ToList() ) Forget( gone );
		}

		foreach ( var contact in _contacts.Values )
		{
			if ( Undead && contact.Who.IsValid() ) (contact.Known, contact.At) = (Time.Now, contact.Who.WorldPosition);
			if ( !contact.Who.IsValid() || Time.Now < contact.NextLook ) continue;
			contact.NextLook = Time.Now + (contact == _foe ? 0.1f : Game.Random.Float( 0.2f, 0.35f ));
			bool was = contact.Visible;
			contact.Visible = CanSee( contact );
			if ( IsDog && contact == _foe && !contact.Visible )
			{
				// a dog needs no sight of who it is after to keep after them
				contact.Known = Time.Now;
				contact.At = contact.Who.WorldPosition;
			}
			if ( !contact.Visible ) continue;
			if ( !was && Time.Now - contact.Seen > 1 )
			{
				contact.Appeared = Time.Now;
				StartMissing( contact );
				if ( Time.Now - contact.Known > Memory ) Tell( contact );
			}
			contact.Seen = contact.Known = Time.Now;
			contact.At = contact.Who.WorldPosition;
		}

		if ( _foe is not null && !Against( _foe.Who ) ) LoseFoe();
		if ( Time.Now < _nextThreat ) return;
		_nextThreat = Time.Now + 0.5f;
		Contact worst = null;
		float most = float.NegativeInfinity;
		foreach ( var contact in _contacts.Values )
		{
			if ( !contact.Visible && Time.Now - contact.Known > Memory * (contact == _foe ? 3 : 1) ) continue;
			float threat = Threat( contact );
			if ( threat > most ) (most, worst) = (threat, contact);
		}
		_foe = worst;
		if ( _suppressed > 0 ) _suppressed = MathF.Max( 0, _suppressed - 0.1f );
	}

	bool Against( GameObject who ) => who.IsValid() && IsLiveTarget( who ) && GetDisposition( who ) == Disposition.Hostile && who.GetComponent<IWNpc>() is not { _gone: true };

	void Meet( GameObject who, bool player )
	{
		if ( !who.IsValid() || who == GameObject || _contacts.ContainsKey( who ) || !Against( who ) ) return;
		_contacts[who] = new Contact { Who = who, Player = player, At = who.WorldPosition };
	}

	void Forget( Contact contact )
	{
		_contacts.Remove( contact.Who );
		if ( contact == _foe ) LoseFoe();
	}

	void LoseFoe()
	{
		if ( _foe is { } foe && !IsLiveTarget( foe.Who ) && Game.Random.Float() < 0.4f ) Call( 5, "inform_killfirm_infantry", "inform_killfirm_generic" );
		_foe = null;
		_nextThreat = 0;
		StopShooting();
	}

	bool CanSee( Contact contact )
	{
		var eye = Eye;
		var head = EyeOf( contact.Who );
		var to = head - eye;
		if ( to.Length > SightRange ) return false;
		// he looks about more once he knows of someone, and cannot miss anyone right beside him
		float around = MathF.Abs( MathX.DeltaDegrees( BodyYaw + (Body.Aim != AimSet.None ? Body.AimYaw : 0), Rotation.LookAt( to.WithZ( 0 ) ).Yaw() ) );
		if ( to.Length > 128 && around > (Time.Now - contact.Known < Memory ? 100 : 60) ) return false;
		var feet = contact.Who.WorldPosition;
		return Clear( eye, head, contact.Who ) || Clear( eye, Vector3.Lerp( feet, head, 0.55f ), contact.Who );
	}

	bool Clear( Vector3 from, Vector3 to, GameObject but )
		=> !Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( but ).WithoutTags( "trigger", "playerclip", "npc", "player", "playercontroller", "debris", "ragdoll", "water" ).Run().Hit;

	/// <summary>How much of someone he could hit, going by what shows of them from the head down.</summary>
	float Exposure( Contact contact )
	{
		var from = Eye;
		var head = EyeOf( contact.Who );
		var feet = contact.Who.WorldPosition;
		float seen = Clear( from, head, contact.Who ) ? 0.1f : 0;
		for ( int i = 1; i <= 3; i++ ) if ( Clear( from, Vector3.Lerp( feet, head, i * 0.25f ), contact.Who ) ) seen += 0.3f;
		return MathF.Max( seen, 0.1f );
	}

	/// <summary>The game's weighing of who to fight: the near before the far, the seen, those who hurt him, and those fewer others are after.</summary>
	float Threat( Contact contact )
	{
		float distance = WorldPosition.Distance( contact.At );
		// the dead go for whoever is nearest
		if ( Undead ) return -distance;
		float near = MathF.Max( 0, 2500 - distance );
		float threat = near * near / 2500;
		if ( contact.Visible ) threat += 500;
		float since = Time.Now - contact.Hurt;
		threat += since < 2 ? 1000 : since < 8 ? 250 : 0;
		threat -= MathF.Min( 1000, 150 * Battle.Attackers( contact.Who, this ) );
		if ( contact.Player ) threat += 150;
		if ( contact == _foe ) threat += contact.Visible ? 400 : 100;
		if ( contact.Who.GetComponent<IWNpc>() is { } other && other._flashedUntil > Time.Now ) threat += 200;
		return threat;
	}

	// ---- what he hears and is told ---------------------------------------------------------------------

	void Learn( GameObject who, Vector3 at )
	{
		if ( !who.IsValid() || !Against( who ) ) return;
		Meet( who, who.GetComponent<PlayerController>() is not null );
		if ( !_contacts.TryGetValue( who, out var contact ) || contact.Visible ) return;
		contact.Known = Time.Now;
		contact.At = at;
	}

	internal void Heard( GameObject who, Vector3 at ) => Learn( who, who.IsValid() ? who.WorldPosition : at );

	/// <summary>He tells those of his side near him of someone he has just seen.</summary>
	void Tell( Contact contact )
	{
		if ( !IsDog && !Undead && Game.Random.Float() < 0.6f ) Call( 4, "threat_infantry_generic", "threat_infantry_exposed", "inform_contact_generic", "order_attack_infantry", "exposed_open", "exposed_acquired", "hostile_burst" );
		foreach ( var soldier in Battle.Soldiers )
			if ( soldier != this && soldier.IsValid() && soldier.SameSide( this ) && soldier.WorldPosition.Distance( WorldPosition ) < IWBattle.NewEnemyRange ) soldier.Learn( contact.Who, contact.Who.WorldPosition );
	}

	/// <summary>How much fire he is under, from none to one.</summary>
	float _suppressed;
	float _whizzed = float.NegativeInfinity;

	bool Suppressed => _suppressed > (Faction == Sandbox.Npcs.Factions.Ally ? 0.75f : 0.5f);

	/// <summary>A bullet went close by his head.</summary>
	internal void Whizzed( GameObject shooter, Vector3 from )
	{
		if ( !Against( shooter ) ) return;
		_suppressed = MathF.Min( 1, _suppressed + 0.15f );
		_whizzed = Time.Now;
		Learn( shooter, shooter.WorldPosition );
	}

	/// <summary>Something blew up not far off.</summary>
	internal void Startled( GameObject by, Vector3 at )
	{
		_whizzed = Time.Now;
		if ( by.IsValid() ) Learn( by.Root, by.Root.WorldPosition );
	}
}
