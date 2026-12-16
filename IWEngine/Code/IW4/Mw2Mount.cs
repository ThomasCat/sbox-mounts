using IWEngine.Formats;

namespace IWEngine.IW4;

/// <summary>Call of Duty: Modern Warfare 2 (2009, Steam, PC).</summary>
public sealed partial class Mw2Mount : IWGameMount
{
	internal const string GameIdent = "mw2";

	/// <summary>The game, mounted or not, for what is only ever its own.</summary>
	internal static Mw2Mount Current => Of( GameIdent ) as Mw2Mount;

	public override string Ident => GameIdent;
	public override string Title => "Call of Duty: Modern Warfare 2";
	internal override int Engine => 4;
	protected override long AppId => 10180;

	protected override Zone ReadZone( string name, Stream file, int upTo ) => IW4Zone.Load( name, file, upTo );

	internal override string StunSoundLevel => MultiplayerSoundZone;

	// the room the credits roll in is a level to the game, but there is nothing in it to see or play
	protected override bool IsLevel( string path ) => !path.EndsWith( "/iw4_credits" );

	protected override void Note( Zone zone, XAssetType type, uint address, string name ) => NoteWords( zone, type, address, name );

	protected override void ForgetOwn()
	{
		Mw2Radar.Forget();
		Mw2RideView.Forget();
		ForgetWords();
	}
}
