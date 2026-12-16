using IWEngine.Formats;

namespace IWEngine.IW3;

/// <summary>Call of Duty 4: Modern Warfare (Steam, PC).</summary>
public sealed partial class Cod4Mount : IWGameMount
{
	public override string Ident => "cod4";
	public override string Title => "Call of Duty 4: Modern Warfare";
	internal override int Engine => 3;
	protected override long AppId => 7940;

	protected override Zone ReadZone( string name, Stream file, int upTo ) => IW3Zone.Load( name, file, upTo );

	internal override string StunSoundLevel => "mp_backlot";

	// the room the credits roll in is a level to the game, but there is nothing in it to see or play
	protected override bool IsLevel( string path ) => !path.EndsWith( "/simplecredits" );
}
